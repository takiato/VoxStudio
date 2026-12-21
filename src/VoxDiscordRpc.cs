using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// Local Discord desktop Rich Presence, never a bot or authenticated Discord API.
sealed class VoxDiscordRpc {
    enum Op { Handshake, Frame, Close, Ping, Pong }
    static readonly string appId=ReadConfig("VOX_DISCORD_APPLICATION_ID","VoxDiscordApplicationId");
    static readonly string asset=ReadConfig("VOX_DISCORD_ASSET_KEY","VoxDiscordAssetKey");
    static string ReadConfig(string env,string key)=>
        (Environment.GetEnvironmentVariable(env)??typeof(VoxDiscordRpc).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a=>a.Key==key)?.Value)?.Trim();
    internal static bool Configured {get;}=!string.IsNullOrEmpty(appId)&&appId.Length<=20&&appId.All(c=>c is >= '0' and <= '9')&&ulong.TryParse(appId,NumberStyles.None,CultureInfo.InvariantCulture,out ulong n)&&n!=0;
    static bool HasAsset {get;}=!string.IsNullOrEmpty(asset)&&asset.Length<=32&&asset.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');
    readonly SemaphoreSlim changed=new(0,1);
    string requested;
    int started,closed,connection;
    internal bool Connected=>Volatile.Read(ref connection)==1;
    void Wake(){try{changed.Release();}catch(SemaphoreFullException){}}
    internal void Set(string details){
        if(!Configured||Volatile.Read(ref closed)!=0)return;
        if(Interlocked.Exchange(ref requested,details)==details)return;
        if(Interlocked.Exchange(ref started,1)==0)_=Task.Run(Run);
        Wake();
    }
    internal void End(){Interlocked.Exchange(ref closed,1);Interlocked.Exchange(ref requested,null);if(Volatile.Read(ref started)!=0)Wake();}
    bool Wanted()=>Volatile.Read(ref requested)!=null&&Volatile.Read(ref closed)==0;
    static bool TransportFailure(Exception e)=>e is IOException or TimeoutException or OperationCanceledException or JsonException or UnauthorizedAccessException or InvalidOperationException;
    async Task Run(){
        NamedPipeClientStream pipe=null;
        string applied=null;
        long nextPublish=0;
        try{
            while(true){
                var desired=Volatile.Read(ref requested);
                if(Volatile.Read(ref closed)!=0)break;
                if(desired==null){
                    if(pipe!=null){await Clear(pipe);pipe.Dispose();pipe=null;}
                    applied=null;Volatile.Write(ref connection,0);
                    await changed.WaitAsync();continue;
                }
                try{
                    if(pipe==null){pipe=await Connect(Wanted);applied=null;}
                    if(!Wanted())continue;
                    if(applied!=desired||!await changed.WaitAsync(TimeSpan.FromSeconds(30))){
                        while(Wanted()){
                            long remaining=nextPublish-Environment.TickCount64;
                            if(remaining<=0)break;
                            await changed.WaitAsync(TimeSpan.FromMilliseconds(remaining));
                        }
                        desired=Volatile.Read(ref requested);
                        if(desired==null||Volatile.Read(ref closed)!=0)continue;
                        nextPublish=Environment.TickCount64+5000;
                        await Publish(pipe,desired);applied=desired;Volatile.Write(ref connection,1);
                    }
                }catch(Exception e) when(TransportFailure(e)){
                    pipe?.Dispose();pipe=null;applied=null;Volatile.Write(ref connection,0);
                    if(Wanted())await changed.WaitAsync(TimeSpan.FromSeconds(6));
                }
            }
        }finally{if(pipe!=null){await Clear(pipe);pipe.Dispose();}Volatile.Write(ref connection,0);}
    }
    static async Task<NamedPipeClientStream> Connect(Func<bool> wanted){
        for(int i=0;i<10&&wanted();i++){
            var candidate=new NamedPipeClientStream(".",$"discord-ipc-{i}",PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
            try{
                await candidate.ConnectAsync(70);
                using var deadline=new CancellationTokenSource(900);
                await Write(candidate,Op.Handshake,JsonSerializer.SerializeToUtf8Bytes(new {v=1,client_id=appId}),deadline.Token);
                await WaitFor(candidate,null,deadline.Token);
                return candidate;
            }catch(Exception e) when(TransportFailure(e)){candidate.Dispose();}
            catch{candidate.Dispose();throw;}
        }
        throw new TimeoutException();
    }
    static async Task Publish(Stream pipe,string details){
        using var deadline=new CancellationTokenSource(900);
        string nonce=Guid.NewGuid().ToString("N");
        object activity=details==null?null:HasAsset
            ?new {details,type=0,assets=new {large_image=asset,large_text="Vox Studio"}}
            :new {details,type=0};
        await Write(pipe,Op.Frame,JsonSerializer.SerializeToUtf8Bytes(new {cmd="SET_ACTIVITY",args=new {pid=Environment.ProcessId,activity},nonce}),deadline.Token);
        await WaitFor(pipe,nonce,deadline.Token);
    }
    static async Task Clear(Stream pipe){
        try{await Publish(pipe,null);}catch(Exception e) when(TransportFailure(e)){}
    }
    static async Task WaitFor(Stream pipe,string nonce,CancellationToken cancel){
        var header=new byte[8];
        while(true){
            await pipe.ReadExactlyAsync(header,cancel);
            var op=(Op)BinaryPrimitives.ReadInt32LittleEndian(header);
            int size=BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
            if(size<0||size>64*1024||op==Op.Close)throw new IOException("Discord RPC disconnected");
            var payload=new byte[size];await pipe.ReadExactlyAsync(payload,cancel);
            if(op==Op.Ping){await Write(pipe,Op.Pong,payload,cancel);continue;}
            if(op!=Op.Frame)continue;
            using var json=JsonDocument.Parse(payload);var frame=json.RootElement;
            if(frame.ValueKind!=JsonValueKind.Object)throw new IOException("Invalid Discord RPC frame");
            if(nonce==null){
                if(frame.TryGetProperty("evt",out var evt)&&evt.ValueKind==JsonValueKind.String&&evt.GetString()=="READY")return;
            }else if(frame.TryGetProperty("nonce",out var n)&&n.ValueKind==JsonValueKind.String&&n.GetString()==nonce){
                if(frame.TryGetProperty("evt",out var evt)&&evt.ValueKind==JsonValueKind.String&&evt.GetString()=="ERROR")throw new IOException("Discord declined the activity");
                if(frame.TryGetProperty("cmd",out var cmd)&&cmd.ValueKind==JsonValueKind.String&&cmd.GetString()=="SET_ACTIVITY")return;
            }
        }
    }
    static async Task Write(Stream pipe,Op op,byte[] payload,CancellationToken cancel){
        var packet=new byte[8+payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(packet,(int)op);BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4),payload.Length);
        payload.CopyTo(packet,8);await pipe.WriteAsync(packet,cancel);await pipe.FlushAsync(cancel);
    }
}
