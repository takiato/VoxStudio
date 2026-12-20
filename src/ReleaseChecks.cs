using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

public partial class VoxWindow {
    static async Task VerifyPhone(){
        if(!PrivateLan(IPAddress.Parse("192.168.0.2"))||PrivateLan(IPAddress.Parse("8.8.8.8")))throw new InvalidDataException("LAN range");
        await using var server=new PhoneServer(IPAddress.Loopback,IPAddress.Parse("255.0.0.0"),(p,ip,cmd)=>new{ok=true});
        await Task.Run(server.Start);
        if(PhoneQr(server.Link).Width<100)throw new InvalidDataException("QR size");
        using var client=new HttpClient(new HttpClientHandler{UseProxy=false}){BaseAddress=new Uri(server.Link.Split('#')[0])};
        var html=await client.GetStringAsync("/");
        if(!html.Contains("Vox Studio")||html.Contains(server.Ticket))throw new InvalidDataException("Remote page");
        async Task<string> Post(string key,string command,bool allowed,string origin=null){
            using var request=new HttpRequestMessage(HttpMethod.Post,"/api");
            request.Headers.Add("Origin",origin??client.BaseAddress.GetLeftPart(UriPartial.Authority));
            request.Headers.Add("X-Vox-Key",key);request.Headers.Add("X-Vox-Action",command);
            using var response=await client.SendAsync(request);
            if(response.StatusCode!=(allowed?HttpStatusCode.OK:HttpStatusCode.Forbidden))
                throw new InvalidDataException($"Remote {command} returned {response.StatusCode}");
            return await response.Content.ReadAsStringAsync();
        }
        string ticket=server.Ticket;
        await Post(ticket,"state",false);
        await Post(ticket,"pair",false,"https://example.org");
        await Post(new string('0',48),"pair",false);
        await Post(ticket,"pair",true);
        if(server.Connected||server.Pending==null)throw new InvalidDataException("Approval required");
        server.Approve();
        using var data=JsonDocument.Parse(await Post(ticket,"pair",true));
        var key=data.RootElement.GetProperty("key").GetString();
        await Post(key,"state",true);
        await Post(ticket,"pair",false);
        await Post(ticket,"state",false);
    }
    static void CheckText(DependencyObject node,Action<TextBlock> check){
        if(node is TextBlock label){check(label);return;}
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)CheckText(VisualTreeHelper.GetChild(node,i),check);
    }
    void CheckLanguage(){
        var label=Caption("Настройки");
        WatchLabel(label,null);ChangeLanguage(null,null);
        if(label.Text!="Settings")throw new InvalidDataException("English switch");
        label.Text="Саундпад";
        if(label.Text!="Soundpad")throw new InvalidDataException("English dynamic label");
        ChangeLanguage(null,null);ForgetLabel(label,null);
        if(label.Text!="Саундпад")throw new InvalidDataException("Russian switch");
    }
    void Screenshot(string name){
        if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true")return;
        string folder=Path.Combine(Environment.CurrentDirectory,"screens");
        Directory.CreateDirectory(folder);
        Bubble.Visibility=Visibility.Collapsed;
        ShellSurface.UpdateLayout();
        var target=new RenderTargetBitmap(1148,724,96,96,PixelFormats.Pbgra32);
        target.Render(ShellSurface);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(target));
        using var file=File.Create(Path.Combine(folder,name+".png"));png.Save(file);
    }
}
