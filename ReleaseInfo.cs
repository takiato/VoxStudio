using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// Trust only the public GitHub repository pinned by the release build.
// Neither the tag nor the release text is used as a path or as command-line data.
internal sealed record ReleaseInfo(Version Number,long AssetId,long Size,string Digest,bool Immutable) {
    const string Setup="VoxStudio-Setup.exe";
    static string Meta(string key)=>typeof(ReleaseInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a=>a.Key==key)?.Value??"";
    internal static readonly string Repo=Meta("VoxReleaseRepo");
    static readonly string RepoId=Meta("VoxReleaseId");
    internal static bool Configured=>Regex.IsMatch(Repo,@"^[A-Za-z0-9-]+/[A-Za-z0-9_.-]+$")&&
        long.TryParse(RepoId,out var number)&&number>0;
    internal static readonly Version Current=typeof(ReleaseInfo).Assembly.GetName().Version;
    internal static string WebPage=>"https://github.com/"+Repo+"/releases";
    static string Api=>"https://api.github.com/repos/"+Repo;
    internal static readonly string Cache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VoxStudio","Updates");
    internal string FilePath=>Path.Combine(Cache,"Vox-"+Number.ToString(3)+"-"+Digest[..12]+".exe");
    internal static bool Installed {
        get{
            using var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\VoxStudio5_is1");
            string dir=key?.GetValue("InstallLocation") as string;
            return !string.IsNullOrWhiteSpace(dir)&&string.Equals(Path.Combine(dir,"Vox.exe"),Environment.ProcessPath,StringComparison.OrdinalIgnoreCase);
        }
    }
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
        Timeout=Timeout.InfiniteTimeSpan,MaxResponseContentBufferSize=1024*1024
    };
    static HttpRequestMessage Request(string url,bool binary=false){
        var request=new HttpRequestMessage(HttpMethod.Get,url);
        request.Headers.UserAgent.ParseAdd("VoxStudio/"+Current.ToString(3));
        request.Headers.Accept.ParseAdd(binary?"application/octet-stream":"application/vnd.github+json");
        return request;
    }
    static async Task<JsonDocument> Get(string url,CancellationToken ct){
        using var req=Request(url);
        using var response=await Client.SendAsync(req,ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
    }
    internal static async Task<ReleaseInfo> Latest(CancellationToken ct){
        if(!Configured)throw new InvalidDataException();
        using var repo=await Get(Api,ct).ConfigureAwait(false);
        if(repo.RootElement.GetProperty("id").GetInt64().ToString()!=RepoId)throw new InvalidDataException();
        using var json=await Get(Api+"/releases/latest",ct).ConfigureAwait(false);
        return Parse(json.RootElement);
    }
    internal static ReleaseInfo Parse(JsonElement root){
        string tag=root.GetProperty("tag_name").GetString()??"";
        if(root.GetProperty("draft").GetBoolean()||root.GetProperty("prerelease").GetBoolean()||
           !Regex.IsMatch(tag,@"^v[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}$")||
           !Version.TryParse(tag[1..]+".0",out var v)||tag!="v"+v.ToString(3))throw new InvalidDataException();
        if(v<=Current)return null;
        bool immutable=root.TryGetProperty("immutable",out var locked)&&locked.ValueKind==JsonValueKind.True;
        foreach(var asset in root.GetProperty("assets").EnumerateArray()){
            if(asset.GetProperty("name").GetString()!=Setup||asset.GetProperty("state").GetString()!="uploaded")continue;
            long size=asset.GetProperty("size").GetInt64(),id=asset.GetProperty("id").GetInt64();
            string hash=asset.TryGetProperty("digest",out var h)?h.GetString()??"":"";
            if(id<=0||size<1||size>400L*1024*1024||!Regex.IsMatch(hash,"^sha256:[0-9a-fA-F]{64}$"))throw new InvalidDataException();
            return new(v,id,size,hash[7..],immutable);
        }
        throw new InvalidDataException();
    }
    internal void Verify(FileStream file){
        if(!Immutable||Number<=Current||file.Length!=Size||
           !string.Equals(Convert.ToHexString(SHA256.HashData(file)),Digest,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }
    internal async Task Download(CancellationToken ct,IProgress<int> progress){
        if(!Configured||!Immutable||Number<=Current)throw new InvalidDataException();
        Directory.CreateDirectory(Cache);
        if(File.Exists(FilePath)){
            try{using var existing=File.OpenRead(FilePath);Verify(existing);return;}
            catch(InvalidDataException){File.Delete(FilePath);}
        }
        string temp=FilePath+"."+Guid.NewGuid().ToString("N")+".part";
        try{
            var url=Api+"/releases/assets/"+AssetId;
            for(int step=0;step<4;step++){
                using var req=Request(url,true);
                using var response=await Client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
                if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308){
                    var next=response.Headers.Location;
                    if(next==null||!next.IsAbsoluteUri||next.Scheme!="https"||!next.IsDefaultPort||next.UserInfo!=""||
                       next.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com"))
                        throw new InvalidDataException();
                    url=next.AbsoluteUri;continue;
                }
                response.EnsureSuccessStatusCode();
                using var stream=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,81920,true)){
                    byte[] data=new byte[81920];int last=-1;
                    while(true){
                        int n=await stream.ReadAsync(data.AsMemory(),ct).ConfigureAwait(false);
                        if(n==0)break;
                        if(file.Position+n>Size)throw new InvalidDataException();
                        await file.WriteAsync(data.AsMemory(0,n),ct).ConfigureAwait(false);
                        int pct=(int)(file.Position*100/Size);
                        if(pct!=last){last=pct;progress.Report(pct);}
                    }
                    file.Position=0;Verify(file);
                }
                ct.ThrowIfCancellationRequested();
                File.Move(temp,FilePath,true);return;
            }
            throw new InvalidDataException();
        }finally{try{File.Delete(temp);}catch(IOException){}}
    }
}