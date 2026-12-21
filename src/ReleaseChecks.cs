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
using System.Windows.Threading;

public partial class VoxWindow {
    async Task VerifyPhone(){
        if(!PrivateLan(IPAddress.Parse("192.168.0.2"))||PrivateLan(IPAddress.Parse("8.8.8.8")))throw new InvalidDataException("LAN range");
        var assets=await RemoteArtwork();
        if(assets.Count<63)throw new InvalidDataException("Missing mobile icons");
        if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true"){
            Directory.CreateDirectory("screens/assets");
            foreach(var pair in assets)File.WriteAllBytes("screens"+pair.Key,pair.Value);
        }
        await using var server=new PhoneServer(IPAddress.Loopback,IPAddress.Parse("255.0.0.0"),assets,(p,ip,cmd)=>new{ok=true});
        await Task.Run(server.Start);
        if(PhoneQr(server.Link).Width<100)throw new InvalidDataException("QR size");
        using var client=new HttpClient(new HttpClientHandler{UseProxy=false}){BaseAddress=new Uri(server.Link.Split('#')[0])};
        var html=await client.GetStringAsync("/");
        foreach(string path in assets.Keys){
            var icon=await client.GetByteArrayAsync(path);
            if(icon.Length<100||!icon.SequenceEqual(assets[path]))throw new InvalidDataException("Remote asset "+path);
        }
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
    async Task VerifyLanguageClick(){
        Chimes.IsChecked=false;
        Go(0,true);Show();UpdateLayout();
        async Task Click(Button button){
            var peer=new System.Windows.Automation.Peers.ButtonAutomationPeer(button);
            ((System.Windows.Automation.Provider.IInvokeProvider)peer).Invoke();
            await Dispatcher.InvokeAsync(()=>UpdateLayout(),DispatcherPriority.ApplicationIdle);
        }
        bool Has(DependencyObject scope,string expected){
            bool ok=false;CheckText(scope,b=>{if(b.IsVisible&&b.Text==expected)ok=true;});return ok;
        }
        void CheckRows(string code){
            static void Gap(FrameworkElement left,FrameworkElement right,int expected){
                var pos=right.TranslatePoint(new Point(0,right.ActualHeight/2),left);
                if(!left.IsVisible||!right.IsVisible||Math.Abs(pos.X-left.ActualWidth-expected)>1||Math.Abs(pos.Y-left.ActualHeight/2)>1.5)
                    throw new InvalidDataException($"Toolbar {left.Name}/{right.Name} gap {pos.X-left.ActualWidth}, y {pos.Y-left.ActualHeight/2}");
            }
            int scale=Studio.Scale,theme=ex5.Theme;
            ApplyScale(75);ex5.Theme=code=="en"?2:0;PaintLook();
            FineEffects.IsExpanded=true;UpdateLayout();EffectsScroll.ScrollToBottom();UpdateLayout();
            Gap(Mic,ListenSelf,12);Gap(ListenSelf,Toggle,12);Gap(DownRow,SaveVoiceTop,12);
            if(((TextBlock)FineEffects.Header).Foreground!=Resources["SoftInk"])throw new InvalidDataException("Header contrast");
            if(EffectsScroll.Template.FindName("PART_VerticalScrollBar",EffectsScroll) is not System.Windows.Controls.Primitives.ScrollBar bar||
                bar.Template.FindName("PART_Track",bar) is not System.Windows.Controls.Primitives.Track track||track.Thumb==null||bar.Width!=14)
                throw new InvalidDataException("Effects scroll style");
            var horizontal=new System.Windows.Controls.Primitives.ScrollBar{
                Style=(Style)FindResource(typeof(System.Windows.Controls.Primitives.ScrollBar)),
                Orientation=Orientation.Horizontal,Width=150,Maximum=100,ViewportSize=25};
            horizontal.Measure(new Size(150,14));horizontal.Arrange(new Rect(0,0,150,14));
            if(horizontal.Template.FindName("PART_Track",horizontal) is not System.Windows.Controls.Primitives.Track h||
                h.IsDirectionReversed||h.Orientation!=Orientation.Horizontal||h.Thumb.ActualWidth<=0)
                throw new InvalidDataException("Horizontal scrollbar");
            Screenshot("ui-voices-"+code);
            FineEffects.IsExpanded=false;EffectsScroll.ScrollToTop();Go(1,true);UpdateLayout();
            Gap(PadFind,FolderFilter,6);Gap(FolderFilter,(Button)Filters.Children[0],6);
            Screenshot("ui-pads-"+code);
            Go(2,true);MixView(0);UpdateLayout();
            VerifyEqualizer(code);
            Go(0,true);ApplyScale(scale);ex5.Theme=theme;PaintLook();UpdateLayout();
        }
        int changes=0;
        var watch=new PreviewRouteWatch("phones",()=>changes++);
        watch.OnDefaultDeviceChanged(NAudio.CoreAudioApi.DataFlow.Render,NAudio.CoreAudioApi.Role.Multimedia,"phones");
        watch.OnDeviceRemoved("other");
        if(changes!=0)throw new InvalidDataException("Unrelated endpoint interrupted preview");
        watch.OnDefaultDeviceChanged(NAudio.CoreAudioApi.DataFlow.Render,NAudio.CoreAudioApi.Role.Multimedia,"cable");
        watch.OnDeviceStateChanged("phones",NAudio.CoreAudioApi.DeviceState.Unplugged);
        if(changes!=2)throw new InvalidDataException("Missed headphone route changes");
        CheckRows("ru");
        using(var active=new Sound{State=Read()}){
            audio=active;
            await Click(ListenSelf);
            if(audio!=active||quickSound!=null||quickOutput!=null)throw new InvalidDataException("Preview interrupted transmission");
            audio=null;
        }
        foreach(var guard in new[]{ShareMode,StreamMode,MuteLocal,EchoGuard}){
            bool? saved=guard.IsChecked;
            guard.IsChecked=false;
            quickFromHome=true;
            quickSound=new Sound{PreviewSink=new NAudio.Wave.BufferedWaveProvider(new NAudio.Wave.WaveFormat(48000,16,2))};
            double previous=Knob4.Value;
            Knob4.Value=previous==70?80:70;
            if(quickSound.State?.Gain!=Knob4.Value/100)throw new InvalidDataException("Stale preview effect settings");
            Knob4.Value=previous;
            guard.IsChecked=true;
            if(quickSound!=null)throw new InvalidDataException("Preview survived "+guard.Name);
            guard.IsChecked=saved;
        }
        ListenSelfStatus.Text="";
        var position=ListenSelf.TranslatePoint(new Point(),Mic);
        if(!ListenSelf.IsVisible||Mic.ActualWidth<=0||position.X<Mic.ActualWidth||Math.Abs(position.Y)>.1)
            throw new InvalidDataException("Listen button is not beside the microphone");
        ShareMode.IsChecked=true;
        await Click(ListenSelf);
        if(quickRun!=null||quickSound!=null||quickOutput!=null||string.IsNullOrEmpty(ListenSelfStatus.Text))
            throw new InvalidDataException("Home preview allowed during screen sharing");
        ShareMode.IsChecked=false;
        ListenSelfStatus.Text="";
        await Click(LanguageKey);
        if(!Has(ListenSelf,"Hear myself"))
            throw new InvalidDataException("EN home preview label");
        if(!prefs.English||!Has(ShellSurface,"ACTIVE VOICE")||!Has(ShellSurface,"Effects")||!Has(ShellSurface,"Game Studio"))
            throw new InvalidDataException("EN home labels");
        CheckRows("en");
        await Click(PhoneTop);
        if(HubTabs.IsVisible||HubTabs.Children[6].Visibility!=Visibility.Collapsed)
            throw new InvalidDataException("Duplicate phone navigation");
        if(hubIndex!=6||!Hub.IsVisible)throw new InvalidDataException("Phone shortcut");
        await Dispatcher.InvokeAsync(()=>UpdateLayout(),DispatcherPriority.ApplicationIdle);
        if(!Has(Hub,"Phone remote")||!Has(Hub,"Show QR code"))throw new InvalidDataException("EN new panel");
        foreach(var child in rightPane.Children.OfType<ComboBox>()){
            if(child.Template.FindName("micGlyph",child) is FrameworkElement image&&image.IsVisible)
                throw new InvalidDataException("Network picker has a microphone");
        }
        await Click(HubDone);
        if(Hub.IsVisible||!Home.IsEnabled||!Hero.IsVisible)throw new InvalidDataException("Phone return");
        await Click(LanguageKey);
        if(prefs.English||!Has(ShellSurface,"АКТИВНЫЙ ГОЛОС")||!Has(ShellSurface,"Эффекты")||!Has(ShellSurface,"Игровая студия"))
            throw new InvalidDataException("RU home labels");
        Hide();
    }
    void VerifyEqualizer(string code){
        var original=CaptureMix();int mask=hiddenBands;
        FlatEq(this,null);
        foreach(string invalid in new[]{"","NaN","1e1","12.1","-13","4,5.1","abc"})
            if(ParseGain(invalid,out _))throw new InvalidDataException("Invalid gain accepted: "+invalid);
        EditGain(5);gainEditor.Text=code=="ru"?"6,25":"6.25";FinishGain(true);
        if(CurrentTone().Bands[5]!=6.25)throw new InvalidDataException("Gain edit failed");
        EditGain(5);gainEditor.Text="-12";FinishGain(false);
        ChangeBand(3,-3.5);ChangeBand(7,2);ChangeBand(3,0,true);
        var saved=JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(new Preferences{Last=Capture("EQ",0)})).Last;
        if(!Valid(saved)||saved.Mix.Length!=14)throw new InvalidDataException("EQ profile compatibility");
        FlatEq(this,null);
        if(hiddenBands!=0||eq.Any(v=>v!=0))throw new InvalidDataException("EQ reset");
        UndoEq();
        if(!HiddenBand(3)||eq[5]!=6.25)throw new InvalidDataException("EQ undo");
        RestoreMix(saved.Mix);
        if(hiddenBands!=0||eq[5]!=6.25)throw new InvalidDataException("Old EQ preset");
        RestoreMix(saved.Mix,saved.HiddenBands);
        if(!HiddenBand(3)||handles[3].Visibility!=Visibility.Hidden||eq[3]!=0||eq[5]!=6.25||eq[7]!=2)
            throw new InvalidDataException("EQ saved state");
        UpdateLayout();Screenshot("ui-eq-"+code);
        ChangeBand(3,0);
        if(HiddenBand(3)||eq[3]!=0)throw new InvalidDataException("Restore EQ point");
        RestoreMix(original,mask);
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
