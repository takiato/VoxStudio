using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Input;
using NAudio.Wave;
using NAudio.CoreAudioApi;

public partial class VoxWindow {
    public sealed class Scenario {
        public string Voice {get;set;}
        public string Track {get;set;}
        public int Seconds {get;set;}=5;
    }
    public sealed class StudioOptions {
        public List<string> Favorites {get;set;}=new();
        public List<string> History {get;set;}=new();
        public Scenario[] Scenes {get;set;}=new Scenario[]{new(),new(),new()};
        public bool Smart {get;set;}
        public bool Duck {get;set;}
        public bool Layers {get;set;}
        public double Return {get;set;}=100;
        public bool Initialized {get;set;}
    }
    StudioOptions six=>ex5.Studio;
    int deskIndex,sceneIndex;
    Button[] deskKeys;
    bool quitSix;
    void InitSix(){
        ex5.Studio??=new();six.History??=new();six.Favorites??=new();
        if(six.Scenes?.Length!=3)six.Scenes=new Scenario[]{new(),new(),new()};
        for(int i=0;i<3;i++)six.Scenes[i]??=new();
        if(!six.Initialized){
            void Default(string action,int number){
                int code=0x60000|number;
                if(!ex5.Keys.ContainsValue(code)&&prefs.Hotkeys?.Contains(code)!=true)ex5.Keys["!"+action]=code;
            }
            Default("Voices",49);Default("Sounds",50);Default("Silence",48);six.Initialized=true;
        }
        deskKeys=new[]{SixVoices,SixSounds,SixSilence,SixSafe,GameVoices,GameSounds,GameSilence,GameSafe,SixScene0,SixScene1,SixScene2,SixReplay,TalkKey};
        wheelTimer.Tick+=(_,_)=>WheelTick();
        sceneTimer.Tick+=(_,_)=>FinishScene(true);
        SceneDuration.ValueChanged+=(_,_)=>SceneDurationText.Text=SceneDuration.Value+" с";
        PadReturn.Value=Math.Clamp(six.Return,0,150);PadReturnText.Text=PadReturn.Value+" %";
        PadReturn.ValueChanged+=(_,_)=>{PadReturnText.Text=PadReturn.Value+" %";six.Return=PadReturn.Value;SyncAudioOptions();};
        AutoFloor.IsChecked=six.Smart;DuckMusic.IsChecked=six.Duck;LayerTracks.IsChecked=six.Layers;
        foreach(Button b in Cards.Children)FavoriteVoice(b,"v"+b.Tag);
        SetupClipEditor();SetupBlend();
    }
    void EndSix(){
        quitSix=true;playerClock.Stop();mouseButtons.Stop();sceneTimer.Stop();analysisRun?.Cancel();EndWheel(false);wheelWindow?.Close();
    }
    void RefreshDeskKeys(){
        if(deskKeys==null)return;
        foreach(var b in deskKeys){
            string id=(string)b.Tag;
            bool exists=ex5.Keys.TryGetValue(id,out int code);
            bool conflict=exists&&handle!=IntPtr.Zero&&!ext.ContainsValue(id);
            string value=exists?KeyText(code):"Назначить";
            b.ToolTip=conflict?"Занято • "+value:value;
            b.Content=new TextBlock{Text=conflict?"Занято • "+value:value,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=191};
        }
        QuickTip.Text=audio!=null?"Саундпад отправит звук в звонок.":Sharing?"Прослушивание при демонстрации отключено.":"До начала передачи звук слышишь только ты.";
    }
    void RunDeskKey(string command){
        if(command=="!Panic"){EndWheel(false);ResetAir();return;}
        if(command=="!Silence"){EndWheel(false);FinishScene(true);Silence(null,null);return;}
        if(command=="!Safe"){EndWheel(false);SafeVoice();return;}
        if((quiet&&!command.StartsWith("!Wheel"))||liveRing!=null||bindingClip!=null||confirming||Options.IsVisible||TintPanel.IsVisible||Keyboard.FocusedElement is TextBox&&IsActive)return;
        if(command=="!Find"){OpenFinder();return;}
        if(command=="!Context"){
            if(currentGame?.Command is string code)UseSlot(WheelChoices().Find(x=>Code(x)==code));
            return;
        }
        if(command.StartsWith("!Wheel")){
            var custom=Studio.Wheels.FirstOrDefault(w=>w.Key==command);
            if(custom!=null)BeginWheel(false,ex5.Keys[command],custom);
        }else if(command is "!Voices" or "!Sounds")BeginWheel(command=="!Sounds",ex5.Keys[command],command=="!Voices"?gameWheel:null);
        else if(command=="!Replay")ReplayClick(null,null);
        else if(command.StartsWith("!Scene")&&int.TryParse(command.Substring(6),out int n)&&n>=0&&n<3)RunScene(n);
    }
    void GoWheels(object s,RoutedEventArgs e){
        if(Options.IsVisible)ShowOptions(null,null);
        deskIndex=0;Go(5);
    }
    void DeskTab(object s,RoutedEventArgs e)=>SetDesk(TagInt(s));
    void SetDesk(int index){
        extraCapture=null;BindLabels();deskIndex=index;
        var pages=new[]{QuickPage0,QuickPage1,QuickPage2,QuickPage3,QuickPage4,QuickPage5};
        var buttons=new[]{DeskNav0,DeskNav1,DeskNav2,DeskNav3,DeskNav4,DeskNav5};
        for(int i=0;i<pages.Length;i++){
            pages[i].Visibility=index==i?Visibility.Visible:Visibility.Collapsed;SelectTab(buttons[i],index==i);
        }
        RefreshDeskKeys();
        if(index==0)DisplayRing();
        if(index==1)LoadScene(sceneIndex);
        if(index==3)RefreshEditor();else analysisRun?.Cancel();
        if(index==4)DoctorClick(null,null);
        if(index==5)BaseArt.Child=(FrameworkElement)((DataTemplate)FindResource("WheelVoice"+voice)).LoadContent();
        if(Animate.IsChecked==true)Fade(pages[index]);
    }
    string[] sceneVoices,sceneClips;
    void MacroTab(object s,RoutedEventArgs e)=>LoadScene(TagInt(s));
    void LoadScene(int index){
        sceneIndex=index;var scene=six.Scenes[index];
        var buttons=new[]{Scenario0,Scenario1,Scenario2};
        for(int i=0;i<buttons.Length;i++)SelectTab(buttons[i],index==i);
        var voices=SlotList(false);
        sceneVoices=voices.Select(v=>v.Voice).Prepend(null).ToArray();
        sceneClips=clips.Select(c=>c.Id).Prepend(null).ToArray();
        SceneVoice.ItemsSource=voices.Select(v=>v.Name+(v.User!=null?" · свой":"")).Prepend("Оставить голос").ToArray();
        SceneSound.ItemsSource=clips.Select(c=>c.Name).Prepend("Без звука").ToArray();
        SceneVoice.SelectedIndex=Math.Max(0,Array.IndexOf(sceneVoices,scene.Voice));
        SceneSound.SelectedIndex=Math.Max(0,Array.IndexOf(sceneClips,scene.Track));
        SceneDuration.Value=Math.Clamp(scene.Seconds,1,60);SceneDurationText.Text=SceneDuration.Value+" с";
        SceneInfo.Text=sceneTimer.IsEnabled?"Сценарий выполняется.":"Настрой слот и нажми «Сохранить сценарий».";
    }
    void SceneSave(object s,RoutedEventArgs e){
        if(SceneVoice.SelectedIndex<0||SceneSound.SelectedIndex<0)return;
        six.Scenes[sceneIndex]=new Scenario{Voice=sceneVoices[SceneVoice.SelectedIndex],Track=sceneClips[SceneSound.SelectedIndex],Seconds=(int)SceneDuration.Value};
        SavePrefs();SceneInfo.Text=savedOK?"Сценарий "+(sceneIndex+1)+" сохранён.":"Не удалось сохранить.";
    }
    readonly DispatcherTimer sceneTimer=new();
    Profile scenePrior,safePrior;
    Profile priorActive,safeActive;
    bool priorDry,safeDry,sceneChange,quiet;
    bool miniVisible;
    Clip sceneTrack;
    PlayItem scenePart;
    int sceneGeneration;
    void RunSceneClick(object s,RoutedEventArgs e)=>RunScene(sceneIndex);
    void CancelSceneClick(object s,RoutedEventArgs e)=>FinishScene(true);
    void RunScene(int index){
        if(testing||quiet)return;
        var scene=six.Scenes[index];var sound=clips.FirstOrDefault(c=>c.Id==scene.Track);
        if((scene.Track!=null&&sound==null)||(scene.Voice!=null&&!SlotList(false).Any(v=>v.Voice==scene.Voice))){
            Status.Text=SceneInfo.Text="Один из элементов удалён. Сохрани сценарий заново.";return;
        }
        if(scene.Voice==null&&sound==null){Status.Text=SceneInfo.Text="Сначала сохрани голос или звук.";return;}
        if(sound!=null&&Sharing&&audio==null){BlockPreview();return;}
        FinishScene(true);
        scenePrior=Capture("До сценария",0);priorActive=active;priorDry=dry;sceneTrack=sound;
        sceneChange=true;
        try{
            if(scene.Voice!=null){SwitchVoice(scene.Voice);dry=false;RefreshAudio();}
            if(sound!=null){Silence(null,null);TriggerClip(sound);}
            sceneGeneration=generation;
        }finally{sceneChange=false;}
        sceneTimer.Interval=TimeSpan.FromSeconds(Math.Clamp(scene.Seconds,1,60));sceneTimer.Start();
        SceneInfo.Text="Запущен сценарий "+(index+1)+" на "+scene.Seconds+" с.";
    }
    void RestoreSnapshot(Profile p,Profile entry,bool bypass){
        sceneChange=true;
        try{
            RestoreSound(p);active=prefs.Library.Contains(entry)?entry:null;
            if(active!=null){NameActive();MineClick(null,null);}else FactoryClick(null,null);
            dry=bypass||ext.ContainsValue("hold")&&heldKey==0;RefreshAudio();
        }finally{sceneChange=false;}
    }
    void FinishScene(bool restore){
        if(scenePrior==null)return;
        sceneTimer.Stop();var prev=scenePrior;scenePrior=null;
        if(scenePart!=null){scenePart.Canceled=true;scenePart=null;if(audio?.Playing?.Done==true){audio.Playing=null;headQueue.ClearBuffer();UpdatePlayback();}}
        else if(sceneTrack!=null&&playingClip==sceneTrack&&sceneGeneration==generation)Silence(null,null);
        sceneTrack=null;
        if(restore)RestoreSnapshot(prev,priorActive,priorDry);
        SceneInfo.Text="Сценарий завершён.";
    }
    void SafeVoice(){
        if(testing)return;
        if(!quiet){
            FinishScene(true);Silence(null,null);safePrior=Capture("До паузы",0);safeActive=active;safeDry=dry;
            quiet=true;flash?.Hide();miniVisible=mini?.IsVisible==true;mini?.Hide();heldKey=0;
            dry=true;RefreshAudio();Status.Text="Обычный голос. Микрофон остаётся в текущем режиме.";
        }else{
            quiet=false;RestoreSnapshot(safePrior,safeActive,safeDry);
            if(miniVisible&&!Streaming)mini?.Show();safePrior=null;Status.Text="Прежний голос восстановлен.";
        }
    }
    void ShowMix6(object s,RoutedEventArgs e){Go(2);MixView(1);}
    void SixOption(object s,RoutedEventArgs e){
        six.Smart=AutoFloor.IsChecked==true;six.Duck=DuckMusic.IsChecked==true;six.Layers=LayerTracks.IsChecked==true;
        DuckMirror.IsChecked=six.Duck;
        if(s==AutoFloor&&six.Smart)Gate.IsChecked=true;
        SyncAudioOptions();SavePrefs();
    }
    void SyncAudioOptions(){
        if(audio!=null){
            audio.Shout=Studio.Shout;audio.Match=Studio.Match;
            audio.PadLevel=Studio.Pad/100f;audio.DuckLevel=Studio.Duck/100f;
            audio.Adaptive=six.Smart;audio.Ducking=six.Duck;audio.Foldback=(float)(six.Return/100);
            audio.Safe=comm.Limit;audio.Smooth=comm.Smooth;
            audio.SetMemory(ReplayOn.IsChecked==true,comm.Seconds);
        }
        if(listening!=null&&playingClip!=null)listening.Volume=LocalVolume(playingClip);
    }
    float LocalVolume(Clip c)=>(float)(Math.Clamp(c.Volume,0,150)*six.Return/10000);
    void MicScene(object s,RoutedEventArgs e){
        if(testing)return;
        int i=TagInt(s);bool off=i==5;
        Gate.IsChecked=LowCut.IsChecked=Limit.IsChecked=!off;
        Agc.IsChecked=i is 1 or 2 or 3 or 4;
        NoiseAI.IsChecked=i is 1 or 2 or 4;
        AutoFloor.IsChecked=six.Smart=i is 1 or 4;
        Tune0.Value=new[]{-54,-48,-50,-59,-40,-65}[i];Tune1.Value=new[]{18,31,22,16,38,0}[i];
        Tune2.Value=i==3?4:0;
        Comp.Value=new[]{23,37,41,48,34,0}[i];DeEss.Value=new[]{28,25,36,14,34,0}[i];
        SyncAudioOptions();RefreshAudio();SavePrefs();Status.Text="Профиль микрофона • "+((Button)s).Content;
    }
    long lastUpdate;
    double lastCpu;
    void Performance(){
        using var proc=Process.GetCurrentProcess();
        long now=Environment.TickCount64;double cpu=proc.TotalProcessorTime.TotalMilliseconds;
        string load=lastUpdate>0&&now>lastUpdate?Math.Clamp(100*(cpu-lastCpu)/(now-lastUpdate)/Environment.ProcessorCount,0,100).ToString("0.0")+" %":"замер…";
        lastCpu=cpu;lastUpdate=now;
        PerfReport.Text="Процессор   "+load+"     •     Память   "+proc.WorkingSet64/1048576+" МБ\n"+
           (audio==null?"Передача выключена":$"Буферы ≈ {audio.BufferMs} мс     •     48 кГц\nПорог   {audio.ActualThreshold:0} dB   •   Переполнения   {audio.Overruns}")+
           "\n"+(Sharing?"Демонстрация экрана":"Обычный режим");
    }
    void DoctorClick(object s,RoutedEventArgs e){
        var report=new List<string>();
        void Line(bool ok,string yes,string no)=>report.Add(ok?"✓   "+yes:"!   "+no);
        try{
            string name=Mic.SelectedItem as string;
            var inputs=Enumerable.Range(0,WaveInEvent.DeviceCount).Select(i=>WaveInEvent.GetCapabilities(i).ProductName).ToArray();
            Line(name!=null&&inputs.Contains(name)&&!SystemInput(name),"Вход • "+name,"Проверь выбор физического микрофона.");
            var route=CableRoute.Find();
            Line(inputs.Any(n=>IsCable(n,"Output"))&&route!=null,
                "Оба устройства VB-CABLE найдены.","Проверь VB-CABLE в настройках устройств.");
            using var devices=new MMDeviceEnumerator();
            foreach(var role in new[]{Role.Multimedia,Role.Communications}){
                try{
                    using var output=devices.GetDefaultAudioEndpoint(DataFlow.Render,role);
                    if((audio?.Route??route)?.Matches(output.ID)==true){
                        bool calls=role==Role.Communications;
                        report.Insert(0,prefs.English
                            ?(calls?"! Windows calls use VB-CABLE. Select headphones for calls.":"! Windows audio uses VB-CABLE. Select headphones for playback.")
                            :(calls?"! Связь Windows идёт в VB-CABLE. Выбери наушники для связи.":"! Звук Windows идёт в VB-CABLE. Выбери наушники для вывода."));
                    }
                }catch(Exception){report.Add(prefs.English?"? Cannot verify Windows output":"? Не удалось проверить выход Windows");}
            }
            try{HeadDevice();report.Add("✓   Выход Windows отделён от кабеля.");}catch{report.Add("!   Проверь выбор наушников в Windows.");}
            Line(ex5.Keys.All(k=>ext.ContainsValue(k.Key))&&string.IsNullOrEmpty(bindIssue),"Конфликтов клавиш не обнаружено.","Есть занятые сочетания клавиш.");
            Line(audio?.NoModel!=true,"Ошибок RNNoise не зарегистрировано.","RNNoise не загружен.");
            Line(audio?.Peak<.98||audio==null,"Сейчас нет пиков у предела.","Снизь усиление микрофона.");
        }catch(Exception err){report.Add(err.Message);}
        DoctorReport.Text=string.Join("\n",report);Performance();
    }
    void SaveDaily(){
        if(!File.Exists(path))return;
        try{
            string dir=Path.Combine(Path.GetDirectoryName(path),"Backups");Directory.CreateDirectory(dir);
            string copy=Path.Combine(dir,"settings-"+DateTime.Today.ToString("yyyyMMdd")+".json");
            if(File.Exists(copy))return;
            File.Copy(path,copy);
            foreach(string older in Directory.GetFiles(dir,"settings-????????.json").Where(f=>Path.GetFileNameWithoutExtension(f)[9..].All(char.IsDigit)).OrderByDescending(f=>f).Skip(3))File.Delete(older);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
}