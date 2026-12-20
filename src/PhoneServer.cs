using System.IO;
using System.Net;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;

// Created only after explicit consent. No API for arbitrary URLs, files, processes or audio streams.
internal sealed class PhoneServer : IAsyncDisposable {
    readonly WebApplication app;
    readonly string page;
    readonly Dictionary<string,byte[]> artwork;
    readonly IPAddress address,mask;
    readonly Func<PhoneServer,string,string,object> onRequest;
    string origin;
    public string Link=>origin+"/#"+Ticket;
    internal string Ticket{get;private set;}=Secret();
    string session,peer;
    long next;
    public long Deadline {get;private set;}=Environment.TickCount64+120000;
    public string Pending {get;private set;}
    public bool Connected=>session!=null;
    public bool Expired=>Environment.TickCount64>=Deadline;
    static string Secret()=>Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    public PhoneServer(IPAddress ip,IPAddress subnet,Dictionary<string,byte[]> assets,Func<PhoneServer,string,string,object> dispatch){
        artwork=assets;address=ip;mask=subnet;onRequest=dispatch;
        using var reader=new StreamReader(typeof(PhoneServer).Assembly.GetManifestResourceStream("remote.html"));
        page=reader.ReadToEnd();
        var builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions{Args=Array.Empty<string>(),ContentRootPath=AppContext.BaseDirectory});
        builder.Logging.ClearProviders();
        builder.Services.Configure<HostOptions>(o=>o.ShutdownTimeout=TimeSpan.FromSeconds(2));
        builder.WebHost.ConfigureKestrel(o=>{
            o.AddServerHeader=false;o.Limits.MaxConcurrentConnections=12;o.Limits.MaxRequestBodySize=0;
            o.Limits.MaxRequestHeadersTotalSize=8192;o.Limits.RequestHeadersTimeout=TimeSpan.FromSeconds(4);
            o.Limits.KeepAliveTimeout=TimeSpan.FromSeconds(10);
            o.Listen(ip,0);
        });
        app=builder.Build();
        app.Run(Handle);
    }
    public async Task Start(){
        await app.StartAsync().ConfigureAwait(false);
        origin=app.Urls.Single();
        if(!origin.StartsWith("http://"+address+":",StringComparison.Ordinal))throw new IOException();
    }
    public async ValueTask DisposeAsync(){
        Deadline=0;
        try{await app.StopAsync().ConfigureAwait(false);}finally{await app.DisposeAsync().ConfigureAwait(false);}
    }
    bool Local(IPAddress ip){
        if(ip==null||ip.AddressFamily!=address.AddressFamily)return false;
        var a=address.GetAddressBytes();var b=ip.GetAddressBytes();var m=mask.GetAddressBytes();
        for(int i=0;i<a.Length;i++)if((a[i]&m[i])!=(b[i]&m[i]))return false;
        return true;
    }
    async Task Handle(HttpContext ctx){
        var r=ctx.Request;var res=ctx.Response;
        string nonce=Secret();
        res.Headers["Content-Security-Policy"]="default-src 'none'; connect-src 'self'; img-src 'self'; font-src 'self'; script-src 'nonce-"+nonce+"'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
        res.Headers["X-Content-Type-Options"]="nosniff";res.Headers["Referrer-Policy"]="no-referrer";res.Headers.CacheControl="no-store";
        var ip=ctx.Connection.RemoteIpAddress;
        if(Expired||!Local(ip)||"http://"+r.Host!=origin||r.QueryString.HasValue){res.StatusCode=403;return;}
        if(r.Method=="GET"&&r.Path.Value is string name&&artwork.TryGetValue(name,out var bytes)){
            res.ContentType=name.EndsWith(".ttf")?"font/ttf":name.EndsWith(".txt")?"text/plain; charset=utf-8":"image/png";
            res.Headers.CacheControl="private, max-age=14400";
            res.ContentLength=bytes.Length;
            await res.Body.WriteAsync(bytes,ctx.RequestAborted);return;
        }
        if(r.Method=="GET"&&r.Path=="/"){
            res.ContentType="text/html; charset=utf-8";
            await res.WriteAsync(page.Replace("NONCE_VALUE",nonce));return;
        }
        if(r.Method!="POST"||r.Path!="/api"||r.Headers.Origin.ToString()!=origin||r.ContentLength is >0){res.StatusCode=403;return;}
        var auth=r.Headers["X-Vox-Key"].ToString();
        var cmd=r.Headers["X-Vox-Action"].ToString();
        if(auth.Length!=48||cmd.Length is <1 or >96){res.StatusCode=403;return;}
        object data=await System.Windows.Application.Current.Dispatcher.InvokeAsync(()=>Request(ip.ToString(),auth,cmd));
        if(data==null){res.StatusCode=403;return;}
        res.ContentType="application/json";
        await res.WriteAsync(System.Text.Json.JsonSerializer.Serialize(data));
    }
    // All pairing and command state lives on the WPF dispatcher.
    internal object Request(string ip,string auth,string cmd){
        if(Expired)return null;
        if(cmd=="pair"&&auth==Ticket&&(Pending==null||Pending==ip)){
            if(Connected&&ip==peer){Ticket=null;return new{key=session};}
            if(Pending==null){Pending=ip;onRequest(this,ip,"pair");}
            return new{waiting=true};
        }
        if(ip!=peer||auth!=session||session==null)return null;
        long now=Environment.TickCount64;
        if(now<next&&cmd is not ("stop" or "mute"))return new{busy=true};
        if(cmd!="state")next=now+90;
        return onRequest(this,ip,cmd);
    }
    public void Approve(){
        if(Pending==null||Connected||Expired)return;
        peer=Pending;session=Secret();Deadline=Environment.TickCount64+4*60*60*1000;
    }
}
