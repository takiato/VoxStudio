using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NAudio.Wave;
using NAudio.CoreAudioApi;

public partial class VoxWindow {
    public sealed class Communication {
        public bool Protect {get;set;}
        public bool Limit {get;set;}=true;
        public bool Stream {get;set;}
        public bool ShowDiscordPresence {get;set;}
        public bool Push {get;set;}
        public bool Smooth {get;set;}=true;
        public bool Level {get;set;}
        public int Motion {get;set;}
        public int Seconds {get;set;}=30;
        public List<string> VoiceOrder {get;set;}=new();
        public List<string> ClipOrder {get;set;}=new();
        public List<string> Rail {get;set;}=new();
        public List<string> Factory {get;set;}=new();
    }
    Communication comm=>ex5.Call;
    bool Guarded=>Sharing||EchoGuard.IsChecked==true;
    bool Streaming=>StreamMode.IsChecked==true;
    string PublicName(Profile p)=>Streaming?"Пресет "+(1+prefs.Library.IndexOf(p)):p.Title;
    bool resumePanel;
    void InitCall(){
        ex5.Call??=new();
        comm.VoiceOrder??=new();comm.ClipOrder??=new();comm.Rail??=new();comm.Factory??=new();
        EchoGuard.IsChecked=Sharing||comm.Protect;
        SafeLevel.IsChecked=comm.Limit;
        ShareMirror.IsChecked=Sharing;
        DuckMirror.IsChecked=six.Duck;
        StreamMode.IsChecked=comm.Stream;
        TalkMode.IsChecked=comm.Push;
        SmoothVoices.IsChecked=comm.Smooth;
        LevelPads.IsChecked=comm.Level;
        RingMotion.ItemsSource=new[]{"Приближение","Проявление","Пружина","Без анимации"};
        RingMotion.SelectedIndex=comm.Motion=Math.Clamp(comm.Motion,0,3);
        ReplayLength.ItemsSource=new[]{"15 секунд","30 секунд","60 секунд"};
        if(comm.Push)TalkMode.ToolTip="Когда настройки открыты, голос не передаётся.";
        if(comm.Seconds is not (15 or 30 or 60))comm.Seconds=30;
        ReplayLength.SelectedIndex=comm.Seconds==15?0:comm.Seconds==60?2:1;
        ReplayOn.Content=$"Запоминать последние {comm.Seconds} секунд голоса";
        wasGuarded=Guarded;MonitorVoice.IsEnabled=!Guarded&&!LocalOff;
        EchoGuard.IsEnabled=!Sharing;EchoGuard.ToolTip=Sharing?"При демонстрации защита уже действует":null;
        MonitorVoice.ToolTip=Guarded?"Отключено в настройках Discord и связи":null;
        foreach(var box in new[]{EchoGuard,ShareMirror,ShareMode,SafeLevel,DuckMirror,StreamMode,TalkMode,SmoothVoices,LevelPads})
            box.Click+=CallChanged;
        RingMotion.SelectionChanged+=CallChanged;
        ReplayLength.SelectionChanged+=CallChanged;
        SettingsSearch.TextChanged+=(_,_)=>FilterSettings();
        SetupOrder();
        InitCallExtras();
    }
    void FilterSettings(){
        string query=SettingsSearch.Text.Trim();
        SearchHint.Visibility=query.Length==0?Visibility.Visible:Visibility.Collapsed;
        int first=-1;
        string Collect(DependencyObject node){
            string text=node switch{TextBlock t=>t.Text,ContentControl c=>c.Content as string,_=>""};
            foreach(object child in LogicalTreeHelper.GetChildren(node))
                if(child is DependencyObject d)text+=" "+Collect(d);
            return text+" "+Tr(text);
        }
        foreach(int i in new[]{6,7,3,4,5,8}){
            string extra=i switch{6=>" эхо дискорд кабель шум трансляция",7=>" ptt push to talk стример пады запись анимация",3=>" бинды хоткеи переназначить саундпад клавиши в игре",4=>" драйвер микрофон",5=>" автозапуск трей",8=>" github версия скачать уведомления обновление автообновления",_=>""};
            bool ok=query.Length==0||(navigation[i].Content+extra+" "+Tr((string)navigation[i].Content)+" "+Tr(extra.Trim())+" "+Collect(pages[i])).Contains(query,StringComparison.OrdinalIgnoreCase);
            navigation[i].Visibility=ok?Visibility.Visible:Visibility.Collapsed;
            if(ok&&first<0)first=i;
        }
        if(first<0)Hint.Text="Совпадений нет. Попробуй «эхо» или «запись».";
        else if(query.Length!=0&&pages[first].Visibility!=Visibility.Visible)OpenPage(first);
        else Hint.Text="";
    }
    void CallChanged(object sender,RoutedEventArgs e){
        if(sender==ShareMirror)ShareMode.IsChecked=ShareMirror.IsChecked;
        if(sender==ShareMode)ShareMirror.IsChecked=ShareMode.IsChecked;
        if(sender==DuckMirror)DuckMusic.IsChecked=six.Duck=DuckMirror.IsChecked==true;
        if(sender==LevelPads)Hint.Text="Выравнивание применяется при следующем запуске звука.";
        if(sender==TalkMode&&TalkMode.IsChecked!=true&&(audio!=null||renew)){
            Stop();Hint.Text="Передача остановлена. Включи её снова для разговора без удержания.";
        }
        if(sender==TalkMode&&TalkMode.IsChecked==true&&!ext.ContainsValue("!Talk")){
            TalkMode.IsChecked=false;Hint.Text="Сначала назначь свободную клавишу удержания.";return;
        }
        if(sender==EchoGuard)comm.Protect=EchoGuard.IsChecked==true;
        EchoGuard.IsChecked=Sharing||comm.Protect;
        comm.Limit=SafeLevel.IsChecked==true;
        comm.Stream=Streaming;
        comm.Push=TalkMode.IsChecked==true;
        comm.Smooth=SmoothVoices.IsChecked==true;
        comm.Level=LevelPads.IsChecked==true;
        comm.Motion=RingMotion.SelectedIndex;
        if(sender==ReplayLength){
            comm.Seconds=ReplayLength.SelectedIndex switch{0=>15,2=>60,_=>30};
            ReplayOn.Content=$"Запоминать последние {comm.Seconds} секунд голоса";
            if(ReplayOn.IsChecked==true)Hint.Text="Длина изменена. Запись фрагмента начата заново.";
        }
        if(sender==EchoGuard||sender==ShareMode||sender==ShareMirror){
            EchoGuard.IsEnabled=!Sharing;EchoGuard.ToolTip=Sharing?"При демонстрации защита уже действует":null;
            SetSharing();CheckCall(null,null);RefreshDeskKeys();UpdatePlayback();
        }
        if(sender==StreamMode){
            trayPopup?.Hide();
            if(Streaming){
                resumePanel=mini?.IsVisible==true;mini?.Hide();flash?.Hide();Bubble.Visibility=Visibility.Collapsed;
                DriverNotice.Visibility=Visibility.Collapsed;
            }else if(resumePanel&&!quiet)mini?.Show();
            if(active!=null)NameActive();
            RenderCards();BindLabels();UpdateTray();
            if(screenId==5&&deskIndex==0)DisplayRing();
            if(screenId==5&&deskIndex==1)LoadScene(sceneIndex);
        }
        if(sender==TalkMode)SyncTalk();
        PulseCallExtras();
        SyncAudioOptions();SavePrefs();
    }
    void CheckCall(object sender,RoutedEventArgs e){
        string error=null;
        try{
            int selected=Mic.SelectedIndex;
            if(selected<0||selected>=ids.Count||ids[selected]>=WaveInEvent.DeviceCount||
               WaveInEvent.GetCapabilities(ids[selected]).ProductName!=Mic.SelectedItem as string)
                error="Выбери микрофон в Vox. Если его нет, обнови список устройств.";
            else if(SystemInput(Mic.SelectedItem as string))error="Выбран системный звук. Переключись на физический микрофон.";
            else if(!Enumerable.Range(0,WaveInEvent.DeviceCount).Any(i=>IsCable(WaveInEvent.GetCapabilities(i).ProductName,"Output"))||
                    !Enumerable.Range(0,WaveOut.DeviceCount).Any(i=>IsCable(WaveOut.GetCapabilities(i).ProductName,"Input")))
                error="Проверь оба устройства VB-CABLE в разделе «Устройства».";
            else{
                HeadDevice();
                using var list=new MMDeviceEnumerator();
                using var output=list.GetDefaultAudioEndpoint(DataFlow.Render,Role.Communications);
                if(output.FriendlyName.Contains("CABLE",StringComparison.OrdinalIgnoreCase))
                    error="Звук связи Windows идёт в кабель. Выбери наушники для связи.";
            }
        }catch{error="Проверь наушники и устройство связи по умолчанию в Windows.";}
        CallReport.Foreground=Paint(error==null?"#87E8D3":"#FFC18D");
        CallReport.Text=error??"Микрофон и VB-CABLE доступны в Windows. Discord и звук трансляции проверяются отдельно.";
    }
    long signalAt,peakUntil,voiceUntil;
    bool wasMuted;
    static readonly Brush lowSignal=Paint("#C9C1E1"),goodSignal=Paint("#75EDCB"),highSignal=Paint("#FFA88E");
    void UpdateSignal(long now){
        if(audio==null)return;
        bool mute=audio.Muted;
        if(mute!=wasMuted){
            wasMuted=mute;
            Live.Text=audio.PhoneMute?"Микрофон выкл.":mute?"Жду клавишу":dry?"Без эффектов":"В эфире";
            UpdateTray();
        }
        if(!IsVisible||screenId!=0||WindowState==WindowState.Minimized||Options.IsVisible)return;
        if(audio.InPeak>.97)peakUntil=now+900;
        if(audio.InPeak>.032)voiceUntil=now+460;
        if(now<signalAt)return;
        signalAt=now+135;
        Quality.Text=mute?"Речь выкл.":now<peakUntil?"Перегруз":now<voiceUntil?"Сигнал в норме":audio.InPeak<.002?"Тишина":"Тихий вход";
        Quality.Foreground=mute?lowSignal:now<peakUntil?highSignal:now<voiceUntil?goodSignal:lowSignal;
    }
    void SyncTalk()=>audio?.SetTalk(comm.Push);
    internal static bool TalkDown(int code){
        int mods=(Down(18)?1:0)|(Down(17)?2:0)|(Down(16)?4:0)|(Down(91)||Down(92)?8:0);
        return Down(code&255)&&mods==(code>>16);
    }
}
