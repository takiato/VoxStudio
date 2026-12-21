using System.Linq;
using System.Windows;
using System.Windows.Media.Animation;
using System.IO;
using System.Text.Json;
using NAudio.CoreAudioApi;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.Wave;

public partial class VoxWindow:Window {
    [STAThread] public static void Main(string[] args){
        if(args.Length==1&&args[0]=="--verify-audio"){
            try{Sound.VerifyBuses();VerifyPanels();}
            catch(Exception e){Console.Error.WriteLine(e);if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")File.WriteAllText(Path.Combine(Path.GetTempPath(),"vox-ci.log"),e.ToString());Environment.ExitCode=1;}
            return;
        }
        if(args.Contains("--remove-startup")){
            using var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(runPath,true);
            if(string.Equals(key?.GetValue("VoxStudio") as string,"\""+Environment.ProcessPath+"\"",StringComparison.OrdinalIgnoreCase))key.DeleteValue("VoxStudio",false);
            return;
        }
        showAfterUpdate=args.Contains("--after-update");
        bool fromSetup=showAfterUpdate||args.Contains("--after-setup");
        if(!fromSetup&&(MutexExists(HandoffMutex)||MutexExists(SetupMutexName)))return;
        using var instance=new System.Threading.Mutex(false,@"Local\VoxStudio5",out bool first);
        if(!first){MessageBox.Show("Vox уже работает. Открой его через значок в трее.","Vox");return;}
        if(!fromSetup&&(MutexExists(HandoffMutex)||MutexExists(SetupMutexName)))return;
        new Application{ShutdownMode=ShutdownMode.OnMainWindowClose}.Run(new VoxWindow());
        if(onExit==null)return;
        using var pending=new System.Threading.Mutex(false,HandoffMutex);
        instance.Dispose();
        RunUpdateAfterExit();
    }
    readonly List<int> ids=new();
    readonly List<Slider> sliders=new();
    readonly int[][] presets={
        new[]{0,0,0,0,100},new[]{-7,0,12,18,95},new[]{7,0,0,0,100},
        new[]{-2,85,10,25,100},new[]{-10,30,42,55,80},new[]{4,12,78,0,90},new[]{-2,0,0,5,90},new[]{0,4,6,13,82},new[]{-5,24,0,8,90},new[]{-2,68,20,15,83},new[]{0,0,72,0,87},new[]{0,0,0,4,92},new[]{5,38,32,0,86},new[]{-11,16,14,20,80},new[]{0,0,0,6,100},new[]{2,12,9,0,94},
        new[]{-2,21,22,3,97},
        new[]{-3,5,5,21,94},
        new[]{-9,24,31,29,83},
        new[]{1,0,2,7,103},
        new[]{-2,12,34,1,104},
        new[]{0,9,13,34,87},
        new[]{-6,8,24,19,88},
        new[]{4,0,33,0,90},
        new[]{-5,22,7,17,88},
        new[]{-3,0,4,1,97},
        new[]{-11,0,18,12,90},
        new[]{6,7,10,11,85},
        new[]{-2,52,21,7,93},
        new[]{1,0,18,0,85},
        new[]{-8,0,0,8,93},
        new[]{5,0,8,1,100},
        new[]{3,45,27,6,86},
        new[]{-4,12,52,3,86},
        new[]{0,0,8,17,91},
        new[]{2,18,16,5,96}};
    int cable=-1;
    Sound audio;
    static Brush Paint(string color)=>(Brush)new BrushConverter().ConvertFromString(color);
    public VoxWindow(){
        InitializeComponent();
        names = new string[] {"Оригинал","Бас","Бурундук","Робот","Демон","Призрак","Радиоведущий","Рация","Аноним","Киборг","Пещера","Винил","Пришелец","Монстр","Телефон","Глитч","Космонавт","Военный","Дракон","Диспетчер","Под водой","Мегафон","Злодей","Ангел","Зомби","Старик","Великан","Клоун","Киберпанк","Хор","Сабвуфер","Аниме","Орбита","Фантом","Ретро FM","Лёд"};
        marks=new[]{Mark0,Mark1,Mark2,Mark3,Mark4,Mark5,Mark6,Mark7,Mark8,Mark9,Mark10,Mark11,Mark12,Mark13,Mark14,Mark15,Mark16,Mark17,Mark18,Mark19,Mark20,Mark21,Mark22,Mark23,Mark24,Mark25,Mark26,Mark27,Mark28,Mark29,Mark30,Mark31,Mark32,Mark33,Mark34,Mark35};
        var values=new[]{Value0,Value1,Value2,Value3,Value4};
        sliders.AddRange(new[]{Knob0,Knob1,Knob2,Knob3,Knob4});
        for(int i=0;i<5;i++){
            var value=values[i];
            string unit=i==0?" пт":" %";
            var slider=sliders[i];
            slider.ValueChanged+=(_,_)=>{
                value.Text=slider.Value.ToString("0")+unit;
                if(audio!=null&&!changingVoice&&!restoring)audio.State=Read();
                if(quickSound?.PreviewSink!=null&&!changingVoice&&!restoring)quickSound.State=Read() with {Dry=false};
                if(probe!=null&&!changingVoice&&!restoring)probe.State=Read() with {Dry=false};
            };
        }
        var screen=SystemParameters.WorkArea;
        Width=Math.Min(Width,Math.Min(screen.Width*.95,screen.Height*.94*1148/724));
        Height=Width*724/1148;
        MinWidth=MaxWidth=Width;MinHeight=MaxHeight=Height;
        SetupPanels();
        InitWave();
        if(verification)prefs.Scan=false;else LoadPrefs();
        SetupLanguage();MuteLocal.IsChecked=prefs.Silent;ApplyTypeface();InitFive();InitUpdates();DrawWave();
        SelectVoice(Math.Clamp(prefs.Voice,0,names.Length-1));
        if(prefs.Save && prefs.Values?.Length==5)
            for(int i=0;i<5;i++)sliders[i].Value=prefs.Values[i];
        RestoreExtras();
        InitGuideNarration();
        ShowRow(VoiceRow(voice)-1,false);
        if(prefs.Scan) Scan(); else Idle();
        Fade(Home);
        timer.Interval=TimeSpan.FromMilliseconds(45);
        timer.Tick+=(_,_)=>{
            Pulse();
            int ms=heldKey!=0||holds.Count>0?35:currentGame!=null&&Studio.GameEco?150:IsVisible&&WindowState!=WindowState.Minimized?(Saver.IsChecked==true?67:45):250;
            if(timer.Interval.TotalMilliseconds!=ms)timer.Interval=TimeSpan.FromMilliseconds(ms);
        };
        timer.Start();
        Closed+=(_,_)=>{EndUpdates();timer.Stop();SavePrefs();Stop();EndFive();DisposeShell();};
    }
    Settings Read()=>new(sliders[0].Value,sliders[1].Value/100,sliders[2].Value/100,sliders[3].Value/10,sliders[4].Value/100,
        Db(Tune0.Value),Db(-Tune1.Value),Db(Tune2.Value),Tune3.Value,(int)Tune4.Value*48,Db(Tune5.Value)-1,Db(Tune6.Value)-1,
        LowCut.IsChecked==true,Gate.IsChecked==true,Agc.IsChecked==true,Limit.IsChecked==true,dry,CurrentTone());
    bool changingVoice;
    static void FitTitle(TextBlock label,string text,double width,double largest,double smallest){
        label.Text=text;
        var typeface=new Typeface(label.FontFamily,label.FontStyle,label.FontWeight,label.FontStretch);
        var layout=new FormattedText(text,System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,typeface,largest,label.Foreground,VisualTreeHelper.GetDpi(label).PixelsPerDip);
        double fit=Math.Floor(2*largest*(width-3)/Math.Max(1,layout.WidthIncludingTrailingWhitespace))/2;
        label.FontSize=Math.Clamp(fit,smallest,largest);
        label.TextWrapping=fit<smallest?TextWrapping.Wrap:TextWrapping.NoWrap;
    }
    void SetVoiceTitle(string text){
        FitTitle(VoiceName,text,VoiceName.Width,42,19);
        VoiceName.ToolTip=VoiceName.FontSize<42?text:null;
    }
    void SelectVoice(int n){
        if(!sceneChange&&scenePrior!=null)FinishScene(false);
        if(quiet&&!sceneChange){quiet=false;safePrior=null;if(miniVisible&&!Streaming)mini?.Show();}
        int previous=voice;
        changingVoice=true;
        active=null;dry=ext.ContainsValue("hold")&&heldKey==0;
        if(!restoring)ClearBlend(null,null);
        voice=n;if(screenId==5&&deskIndex==5)BaseArt.Child=(FrameworkElement)((DataTemplate)FindResource("WheelVoice"+voice)).LoadContent();SetVoiceTitle(names[n]);
        Fade(Controls);
        for(int i=0;i<5;i++)sliders[i].Value=presets[n][i];
        changingVoice=false;
        for(int i=0;i<names.Length;i++){
            var card=factoryButtons[i];
            if(cardPaints.ContainsKey(card)&&i!=n&&i!=previous)continue;
            card.BorderBrush=Paint(i==n?"#AF8AFF":"#30303A");
            marks[i].Visibility=i==n?Visibility.Visible:Visibility.Collapsed;
            if(!cardPaints.ContainsKey(card))cardPaints[card]=card.Background;
            card.Background=n==i?new LinearGradientBrush(Color.FromRgb(69,50,111),Color.FromRgb(44,34,71),55):i==0?Paint("#282238"):cardPaints[card];
        }
        Fade(VoiceName);
        Fade(marks[n]);
        int row=VoiceRow(n);if(row<rowIndex||row>rowIndex+1)ShowRow(row<rowIndex?row:row-1,true);
        var motion=new TranslateTransform();
        VoiceName.RenderTransform=motion;
        motion.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(16,0,TimeSpan.FromMilliseconds(280)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
        accent=.36; RefreshAudio(); if(!restoring)ChangedVoice();
    }
    readonly DispatcherTimer timer=new();
    Color accentColor;
    readonly Border[] marks;
    void Choose(object sender,RoutedEventArgs e)=>SelectVoice(int.Parse((string)((Button)sender).Tag));
    void DragTitle(object sender,System.Windows.Input.MouseButtonEventArgs e){
        if(e.ClickCount==1&&e.LeftButton==System.Windows.Input.MouseButtonState.Pressed)DragMove();
    }
    void Minimize(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void ExitApp(object sender,RoutedEventArgs e)=>Close();
    readonly System.Windows.Shapes.Path[] lines=new System.Windows.Shapes.Path[46];
    double phase,level,accent;
    readonly double[] envWave=new double[181],sinA=new double[181],cosA=new double[181],sinB=new double[181],cosB=new double[181];
    void InitWave(){
        for(int i=0;i<=180;i++){
            double t=i/180d;
            envWave[i]=Math.Sin(Math.PI*t);
            (sinA[i],cosA[i])=Math.SinCos(13*t);
            (sinB[i],cosB[i])=Math.SinCos(23*t);
        }
        var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
        foreach(var (at,hex) in new[]{(0d,"#008C55FF"),(.24,"#AC75FF"),(.49,"#E598FF"),(.72,"#8272FF"),(.9,"#67D4FF"),(1d,"#178BAAFF")})
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(hex),at));
        brush.Freeze();
        for(int j=0;j<lines.Length;j++){
            lines[j]=new System.Windows.Shapes.Path{Stroke=brush,StrokeThickness=1.1,Opacity=.35+.55*Math.Pow(j/45d,4)};
            Wave.Children.Add(lines[j]);
        }
        for(int i=0;i<bars.Length;i++){
            var scale=bars[i]=new ScaleTransform(1,.16);
            var rect=new System.Windows.Shapes.Rectangle{Width=6.4,Height=140,RadiusX=3,RadiusY=3,Fill=new SolidColorBrush(Color.FromRgb((byte)(167-84*i/72),(byte)(99+91*i/72),249)),RenderTransformOrigin=new Point(.5,.5),RenderTransform=scale,Visibility=Visibility.Collapsed};
            Canvas.SetTop(rect,15);Canvas.SetLeft(rect,285+i*9.65);Wave.Children.Add(rect);
        }
        DrawWave();
    }
    readonly StreamGeometry[] curves=new StreamGeometry[46];
    readonly ScaleTransform[] bars=new ScaleTransform[72];
    int displayed=-1;
    void DrawWave(){
        if(WindowState==WindowState.Minimized || Options.IsVisible)return;
        level=Math.Max(level*.84,audio?.Peak??0);
        phase+=.018+level*.095;
        accent*=.85;
        double gain=audio==null ? .96+accent*.18:.24+.83*Math.Sqrt(level);
        int mode=prefs.Ex?.Visual??0;
        if(displayed!=mode){
            displayed=mode;
            for(int i=0;i<Wave.Children.Count;i++)
                Wave.Children[i].Visibility=((i>=lines.Length)==(mode==1))?Visibility.Visible:Visibility.Collapsed;
        }
        if(mode==1){
            for(int i=0;i<bars.Length;i++){
                double a=.44+.24*Math.Sin(.39*i+phase*2)+.26*Math.Cos(.92*i-phase*3);
                double h=.04+gain*Math.Sin((i+1)*Math.PI/73)*Math.Abs(a);
                bars[i].ScaleY+=.32*(h-bars[i].ScaleY);
            }
            return;
        }
        for(int j=0;j<lines.Length;j++){
            double u=j/45d;
            var (sa,ca)=Math.SinCos(3*u+1+phase);
            var (sb,cb)=Math.SinCos(-2*u-phase*.68);
            var curve=curves[j]??=new StreamGeometry();
            using(var ctx=curve.Open()){
                ctx.BeginFigure(new Point(265,85),false,false);
                for(int i=1;i<=180;i++){
                    double t=i/180d;
                    double y=85+gain*envWave[i]*(53*(sinA[i]*ca+cosA[i]*sa)+21*(sinB[i]*cb+cosB[i]*sb)+10*(2*u-1));
                    if(mode==2)y=85+(y-85)*.55+(u-.5)*70;
                    ctx.LineTo(new Point(265+740*t,y),true,true);
                }
            }
            if(lines[j].Data!=curve)lines[j].Data=curve;
        }
    }
    string[] names;
    int voice;
    bool scanning, scanned, hasReturn;
    public class Preferences {
        public Extras Ex {get;set;}=new();
        public bool English {get;set;}
        public bool CheckReleases {get;set;}=true;
        public bool InstallOnExit {get;set;}
        public int TypefaceIndex {get;set;}
        public List<Profile> Library {get;set;}=new();
        public Profile Last {get;set;}
        public string Selected {get;set;}
        public bool CloseTray {get;set;}=true;
        public bool StartHidden {get;set;}
        public bool Animate {get;set;}=true;
        public bool Chimes {get;set;}=true;
        public bool Silent {get;set;}
        public int[] Hotkeys {get;set;}=new[]{0x60056,0,0};
        public bool Remember {get;set;}=true;
        public bool Scan {get;set;}=true;
        public bool Save {get;set;}=true;
        public string Device {get;set;}
        public int Voice {get;set;}
        public double[] Values {get;set;}
    }
    Preferences prefs=new();
    readonly string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VoxStudio","settings.json");
    void LoadPrefs(){
        try{if(File.Exists(path))prefs=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path))??new();}catch(Exception){prefs=new();}
        prefs.Ex??=new();
        prefs.Ex.Keys??=new();prefs.Ex.Clips??=new();prefs.Ex.Games??=new();prefs.Ex.Photos??=new();
        prefs.Ex.Clips.RemoveAll(c=>c==null||string.IsNullOrWhiteSpace(c.Id)||string.IsNullOrWhiteSpace(c.Name));
        ResolveArchive();
        Remember.IsChecked=prefs.Remember;
        SaveVoice.IsChecked=prefs.Save;
        CheckOnStart.IsChecked=prefs.Scan;
    }
    void SavePrefs(){
        if(verification)return;
        StoreFive();
        prefs.CloseTray=CloseTray.IsChecked==true;
        prefs.StartHidden=StartHidden.IsChecked==true;
        prefs.Chimes=Chimes.IsChecked==true;prefs.Silent=MuteLocal.IsChecked==true;
        prefs.Animate=Animate.IsChecked==true;
        prefs.Remember=Remember.IsChecked==true;
        prefs.Scan=CheckOnStart.IsChecked==true;
        prefs.Save=SaveVoice.IsChecked==true;
        if(!prefs.Remember)prefs.Device=null;
        else if(Mic.SelectedItem is string device)prefs.Device=device;
        prefs.Voice=prefs.Save?voice:0;
        prefs.Values=prefs.Save?sliders.Select(x=>x.Value).ToArray():null;
        prefs.Last=prefs.Save?(gamePrior??scenePrior??safePrior??Capture("Последний",0)):null;
        prefs.Selected=prefs.Save?(gamePrior!=null?gameActive:scenePrior!=null?priorActive:safePrior!=null?safeActive:active)?.Title:null;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            SaveDaily();File.WriteAllText(path+".tmp",JsonSerializer.Serialize(prefs));
            File.Move(path+".tmp",path,true);savedOK=true;
        }catch(Exception){savedOK=false;Hint.Text=Status.Text="Не удалось сохранить настройки.";}
    }
    static void Fade(UIElement item){if(!verification)item.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.25,1,TimeSpan.FromMilliseconds(230)){FillBehavior=FillBehavior.Stop});}
    void ResetVoice(object sender,RoutedEventArgs e){if(active!=null)Apply(active);else SelectVoice(voice);}
    void ShowOptions(object sender,RoutedEventArgs e){
        bool open=Options.Visibility!=Visibility.Visible;
        Options.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        Home.IsEnabled=!open;
        if(open){
            SyncTalk();SettingsSearch.Clear();OpenPage(sender==null?0:6);
            Fade(Options);
            Sheet.RenderTransform=new TranslateTransform();
            Sheet.RenderTransform.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(26,0,TimeSpan.FromMilliseconds(260)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
        }else {extraCapture=null;CancelBind();BindLabels();SavePrefs();}
    }
    void OpenDriver(object sender,RoutedEventArgs e){
        try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://vb-audio.com/Cable/"){UseShellExecute=true});}
        catch(Exception){MessageBox.Show("Откройте https://vb-audio.com/Cable/ в браузере.","VB-CABLE");}
    }
    void Idle(){
        scanned=false;Driver.Visibility=Visibility.Visible;
        Toggle.ContentTemplate=(DataTemplate)FindResource("Label.refresh");Toggle.Content="Проверить устройства";
        Diagnostics.Text=Status.Text="Запустите проверку устройств перед передачей.";
    }
    void MicChanged(object sender,SelectionChangedEventArgs e){
        if(!scanning && Mic.SelectedItem is string device){
            if(Guarded&&SystemInput(device)){Mic.SelectedIndex=-1;Status.Text="Защита от эха • выбери физический микрофон.";UpdateReport();return;}
            prefs.Device=device;
            UpdateReport();
        }
    }
    void AutoSetup(object sender,RoutedEventArgs e){SavePrefs();Scan();}
    static bool IsCable(string name,string part)=>name.StartsWith("CABLE "+part,StringComparison.OrdinalIgnoreCase);
    string DefaultMic(){
        try{
            using var devices=new MMDeviceEnumerator();
            using var mic=devices.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Communications);
            return mic.FriendlyName;
        }catch(Exception){return "";}
    }
    bool Ready=>cable>=0&&hasReturn&&Mic.SelectedIndex>=0;
    void UpdateReport(){
        bool connected=cable>=0&&hasReturn;


        Diagnostics.Text=$"Микрофон • {Mic.SelectedItem??"не найден"}\nCABLE Input • {(cable>=0?"найден":"не найден")}\nCABLE Output • {(hasReturn?"найден":"не найден")}";
        Driver.Visibility=connected?Visibility.Collapsed:Visibility.Visible;
        Toggle.ContentTemplate=(DataTemplate)FindResource(Ready?"Label.mic":"Label.refresh");Toggle.Content=Ready?"Включить голос":"Повторить проверку";
        NotifyDriver();
    }
    void Scan(){
        if(testing||quickRun!=null){Hint.Text="Дождись завершения теста.";return;}
        Stop();scanning=true;
        Mic.Items.Clear();ids.Clear();cable=-1;hasReturn=false;
        try{
            string preferred=DefaultMic();
            int match=-1;
            for(int i=0;i<WaveInEvent.DeviceCount;i++){
                string name=WaveInEvent.GetCapabilities(i).ProductName;
                if(IsCable(name,"Output")){hasReturn=true;continue;}
                if(string.IsNullOrWhiteSpace(name)||name.Contains("VB-Audio",StringComparison.OrdinalIgnoreCase))continue;
                if(preferred.StartsWith(name,StringComparison.OrdinalIgnoreCase)&&(!Guarded||!SystemInput(name)))match=ids.Count;
                ids.Add(i);Mic.Items.Add(name);
            }
            int saved=Remember.IsChecked==true&&prefs.Device!=null?Mic.Items.IndexOf(prefs.Device):-1;
            if(ids.Count>0){
                if(Guarded&&saved>=0&&SystemInput(Mic.Items[saved] as string))saved=-1;
                int first=0;
                while(Guarded&&first<ids.Count&&SystemInput(Mic.Items[first] as string))first++;
                Mic.SelectedIndex=saved>=0?saved:match>=0?match:first<ids.Count?first:-1;
            }
            for(int i=0;i<WaveOut.DeviceCount;i++){
                if(IsCable(WaveOut.GetCapabilities(i).ProductName,"Input")){cable=i;break;}
            }
            scanned=true;UpdateReport();
        }catch(Exception ex){Idle();Diagnostics.Text=Status.Text=ex.Message;}
        finally{scanning=false;}
    }
    void Stop(){
        heldKey=0;
        renew=false;generation++;playlistRunning=false;var old=audio;audio=null;
        try{old?.SetMemory(false);old?.Dispose();}catch(Exception ex){Status.Text=ex.Message;}
        if(old!=null){
            if(Studio.BufferAssist&&(old.Overruns>=2||old.LateBlocks>=5))Studio.Cushion=Math.Min(36,Studio.Cushion+12);
            headset?.Dispose();headset=null;headQueue.ClearBuffer();airSelection=null;
            if(preview==null)playingClip=null;
            UpdatePlayback();
        }
        Mic.IsEnabled=true;Toggle.ClearValue(BackgroundProperty);Toggle.ClearValue(ForegroundProperty);Toggle.ContentTemplate=(DataTemplate)FindResource("Label.mic");Toggle.Content="Включить голос";
        Lamp.Fill=Paint("#B0A6C7");Live.Text="В ожидании";Quality.Text="48 кГц";Quality.Foreground=lowSignal;wasMuted=false;peakUntil=voiceUntil=0;dry=false;UpdateTray();RefreshDeskKeys();
    }
    void Switch(object sender,RoutedEventArgs e){
        if(Guide.Visibility==Visibility.Visible)return;
        if(testing||quickRun!=null){Status.Text="Дождись завершения теста.";return;}
        if(audio!=null){Stop();Status.Text="Передача остановлена.";return;}
        if(comm.Push&&!ext.ContainsValue("!Talk")){Status.Text="Назначь клавишу речи в разделе «Игра и стрим».";return;}
        if(!scanned||!Ready){alerted=false;Scan();return;}
        try{
            if(Guarded&&SystemInput(Mic.SelectedItem as string)){Status.Text="Выбери физический микрофон вместо системного звука.";return;}
            reconnectName=Mic.SelectedItem as string;int id=ids[Mic.SelectedIndex];
            if(WaveInEvent.GetCapabilities(id).ProductName!=(string)Mic.SelectedItem||
               !WaveOut.GetCapabilities(cable).ProductName.StartsWith("CABLE Input",StringComparison.OrdinalIgnoreCase)){Scan();return;}
            EndQuickSound();StopGuideNarration();
            dry=quiet||ext.ContainsValue("hold");var current=new Sound{Economy=Saver.IsChecked==true,Mode=Studio.Mode,UseWasapi=Studio.Wasapi,Cushion=Studio.BufferAssist?Math.Clamp(Studio.Cushion,0,36):0,State=Read(),Headset=LocalOff?null:headQueue,Monitor=!Guarded&&MonitorVoice.IsChecked==true};
            audio=current;SyncTalk();SyncAudioOptions();
            current.Start(id,cable,msg=>Dispatcher.InvokeAsync(()=>{if(audio==current){LogIssue("audio-disconnected");Stop();due=Environment.TickCount64+3500;renew=AutoConnect.IsChecked==true;Status.Text=msg;}}));
            Lamp.Fill=Paint("#59E6C0");Live.Text="В эфире";Mic.IsEnabled=false;Toggle.Background=Paint("#A23962");Toggle.Foreground=Brushes.White;Toggle.ContentTemplate=(DataTemplate)FindResource("Label.stop");Toggle.Content="Остановить";
            RefreshAudio();RefreshDeskKeys();if(current.Monitor)EnsureHeadphones();
        }catch(Exception ex){LogIssue("audio-start");Stop();Status.Text="Не удалось включить звук. "+ex.Message;}
    }
}





