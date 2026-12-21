using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using System.Threading.Tasks;

public partial class VoxWindow {
    static bool verification;
    static void VerifyPanels(){
        verification=true;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        // Use the normal WPF dispatcher so asynchronous waveform analysis
        // returns to the same UI thread as it does in Application.Run.
        var frame=new DispatcherFrame();
        Exception failure=null;
        app.DispatcherUnhandledException+=(_,e)=>{failure=e.Exception;e.Handled=true;frame.Continue=false;};
        app.Dispatcher.InvokeAsync(new Action(async ()=>{
            try{
                var shell=new VoxWindow();
                Sound.VerifyVoiceChanges(shell.presets);
                shell.VerifyLayout();
                await shell.VerifyLanguageClick();
                await shell.VerifyPhone();
                shell.VerifyShareSwitch();
                shell.SetDesk(3);
                for(int i=0;i<500&&shell.analysisRun!=null;i++)await Task.Delay(20);
                if(!shell.plotReady)throw new InvalidDataException("Waveform: "+shell.PlotInfo.Text);
            }catch(Exception ex){failure=ex;}
            finally{frame.Continue=false;}
        }));
        Dispatcher.PushFrame(frame);
        if(failure!=null)throw new InvalidOperationException("Panel checks failed",failure);
    }
    void VerifyShareSwitch(){
        // Demo window only. No player, capture device or real profile.
        if(!verification||audio!=null)throw new InvalidDataException("Expected isolated audio test");
        using var test=new Sound{State=Read(),Headset=headQueue,Monitor=true};
        MonitorVoice.IsChecked=true;
        audio=test;
        try{
            headQueue.AddSamples(new byte[1920],0,1920);
            ShareMirror.IsChecked=true;CallChanged(ShareMirror,null);
            if(!Sharing||!LocalOff||!Guarded||MonitorVoice.IsEnabled||test.Monitor||
                test.Headset!=null||headQueue.BufferedBytes!=0||audio!=test)
                throw new InvalidDataException("Share mode did not isolate local monitoring");
            StoreFive();
            if(!ex5.Share)throw new InvalidDataException("Share mode not persisted");
            // Turn sharing off with no open mic, as when leaving a call.
            audio=null;
            ShareMode.IsChecked=false;CallChanged(ShareMode,null);
            if(Sharing||ShareMirror.IsChecked==true)throw new InvalidDataException("Share switches disagree");
            MonitorVoice.IsChecked=false;
            StoreFive();
        }finally{audio=null;}
    }
    void VerifyLayout(){
        var canvas=(FrameworkElement)Content;
        void Layout(){
            canvas.Measure(new Size(1148,724));
            canvas.Arrange(new Rect(0,0,1148,724));
            canvas.UpdateLayout();
        }
        Animate.IsChecked=false;
        Layout();
        var offset=SettingsTop.TranslatePoint(new Point(),PhoneTop);
        var phoneOffset=PhoneTop.TranslatePoint(new Point(),HelpTop);
        if(PhoneTop.ActualWidth!=40||PhoneTop.ActualHeight!=40||Math.Abs(phoneOffset.X-48)>.1||Math.Abs(phoneOffset.Y)>.1)
            throw new InvalidDataException("Phone shortcut layout");
        if(HelpTop.ActualWidth!=40||HelpTop.ActualHeight!=40||SettingsTop.ActualWidth!=40||SettingsTop.ActualHeight!=40||
           Math.Abs(offset.X-48)>.1||Math.Abs(offset.Y)>.1)throw new InvalidDataException("Header button spacing");
        foreach(bool restart in new[]{true,false}){
            var args=InstallerInfo("setup.exe",@"C:\Vox Studio",restart).ArgumentList;
            if(!args.Contains(@"/DIR=C:\Vox Studio")||!args.Contains(restart?"/SILENT":"/VERYSILENT")||
               !args.Contains(restart?"/VOXRESTART=1":"/VOXRESTART=0"))throw new InvalidDataException("Installer options");
        }
        int peak=0;
        for(int i=0;i<sliderSample.Length;i+=4)peak=Math.Max(peak,Math.Abs((int)BitConverter.ToInt16(sliderSample,i)));
        if(peak<100||peak>400||BitConverter.ToInt16(sliderSample,0)!=0||BitConverter.ToInt16(sliderSample,sliderSample.Length-4)!=0)
            throw new InvalidDataException("Slider sound level or fade");
        CheckLanguage();
        VerifyGuideNarration();
        if(new Communication().ShowDiscordPresence||DiscordPresenceOption.IsChecked==true||PlayQuickSample.IsEnabled)
            throw new InvalidDataException("Discord activity or quick sample is not opt-in");
        if(FineEffects.IsExpanded||Knob0.Value!=0||Knob4.Maximum!=180)
            throw new InvalidDataException("Default quick effects layout");
        FineEffects.IsExpanded=true;Layout();
        if(Knob2.ActualHeight<=0||Knob3.ActualHeight<=0)
            throw new InvalidDataException("Expanded fine effects layout");
        EffectsScroll.Height=135;Layout();
        if(EffectsScroll.ScrollableHeight<=0)
            throw new InvalidDataException("Fine effects cannot scroll when clipped");
        double pitch=Knob0.Value;
        var wheel=new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,-120){
            RoutedEvent=UIElement.MouseWheelEvent
        };
        Knob0.RaiseEvent(wheel);Layout();
        if(EffectsScroll.VerticalOffset<=0||Knob0.Value!=pitch)
            throw new InvalidDataException("Mouse wheel should scroll effects without changing pitch");
        EffectsScroll.ScrollToBottom();Layout();
        var bottom=Knob3.TranslatePoint(new Point(0,Knob3.ActualHeight),EffectsScroll);
        if(bottom.Y<=0||bottom.Y>EffectsScroll.ActualHeight+.5)
            throw new InvalidDataException("Last effect remains clipped at the bottom");
        EffectsScroll.ClearValue(FrameworkElement.HeightProperty);
        EffectsScroll.ScrollToTop();
        FineEffects.IsExpanded=false;Layout();
        Home.BeginAnimation(OpacityProperty,null);Bubble.Visibility=Visibility.Collapsed;
        DrawWave();DrawWave();Layout();
        Screenshot("home");
        Hub.Visibility=Visibility.Visible;
        for(int font=0;font<3;font++){
            prefs.TypefaceIndex=font;ApplyTypeface();
            for(int i=0;i<hubTitles.Length;i++){
                HubPage(i);Layout();
                if(HubTabs.DesiredSize.Width>HubBody.ActualWidth+1)throw new InvalidDataException("Too many tabs");
                if(font==0&&i>=5)Screenshot(new[]{"system","phone","actions","community"}[i-5]);
                foreach(var pane in new[]{leftPane,rightPane}){
                    var last=(FrameworkElement)pane.Children[^1];
                    double end=last.TranslatePoint(new Point(0,last.ActualHeight),pane).Y;
                    if(end>HubBody.ActualHeight-29+1||end<100)
                        throw new InvalidDataException($"Panel {i}, font {font}: bottom {end} of {HubBody.ActualHeight-29}");
                }
            }
        }
        prefs.TypefaceIndex=0;ApplyTypeface();
        prefs.English=true;LanguageKey.Content="EN";
        for(int i=0;i<hubTitles.Length;i++){
            HubPage(i);Layout();CheckText(ShellSurface,b=>Relabel(b,null));Layout();
            if(i==6)Screenshot("english");
            if(HubTabs.DesiredSize.Width>HubBody.ActualWidth+1)throw new InvalidDataException("English tabs");
        }
        prefs.English=false;LanguageKey.Content="RU";CheckText(ShellSurface,b=>Relabel(b,null));
        Hub.Visibility=Visibility.Collapsed;
        Options.Visibility=Visibility.Visible;OpenPage(8);
        Page8.BeginAnimation(OpacityProperty,null);
        UpdateState.Text="Установлена последняя версия";
        UpdateDetail.Text="Канал стабильных версий GitHub.";
        AutoInstall.IsEnabled=true;
        Layout();Screenshot("updates");ShowHistory(true);Layout();Screenshot("changes");ShowHistory(false);
        Options.Visibility=Visibility.Collapsed;
        for(int count=4;count<=8;count++){
            var model=new CustomWheel{Count=count};
            model.Slots[0]="v1";model.Slots[1]="p"+clips[0].Id;model.Slots[2]="@stop";
            var ring=new Ring(this,false,0,model);
            for(int i=0;i<count;i++){
                double angle=Math.Tau*i/count;
                ring.Aim(177*Math.Sin(angle),-177*Math.Cos(angle));
                if(ring.Hot!=i||Code(ring.Choice)!=model.Slots[i])throw new InvalidDataException("Selection");
            }
            ring.Aim(0,0);
            if(ring.Choice!=null)throw new InvalidDataException("Centre");
        }
        Hub.Visibility=Visibility.Collapsed;
        clips[0].Tint="#23AE5F";RenderPads();
        if(JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(prefs)).Ex.Clips[0].Tint!=clips[0].Tint)
            throw new InvalidDataException("Card color");
        for(int i=0;i<6;i++){Go(i);Layout();}
        for(int i=0;i<6;i++){if(i!=4)SetDesk(i);Layout();}
        DrawWave();DrawWave();
        playerClock.Stop();
    }
}
