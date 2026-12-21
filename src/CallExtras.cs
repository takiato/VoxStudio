using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using NAudio.CoreAudioApi;
using NAudio.Wave;

public partial class VoxWindow {
    readonly VoxDiscordRpc discordPresence=new();
    string presenceLabel;
    Sound quickSound;
    MMDeviceEnumerator previewDevices;
    PreviewRouteWatch previewWatch;
    sealed class PreviewRouteWatch(string id,Action lost):NAudio.CoreAudioApi.Interfaces.IMMNotificationClient {
        public void OnDefaultDeviceChanged(DataFlow flow,Role role,string next){
            if(flow==DataFlow.Render&&role==Role.Multimedia&&next!=id)lost();
        }
        public void OnDeviceStateChanged(string endpoint,DeviceState state){
            if(endpoint==id&&state!=DeviceState.Active)lost();
        }
        public void OnDeviceRemoved(string endpoint){if(endpoint==id)lost();}
        public void OnDeviceAdded(string endpoint){}
        public void OnPropertyValueChanged(string endpoint,PropertyKey key){}
    }
    WasapiOut quickOutput;
    MMDevice quickDevice;
    IWaveProvider quickStream;
    float[] quickSample;
    CancellationTokenSource quickRun;
    bool quickFromHome;
    void InitCallExtras(){
        DiscordPresenceOption.IsChecked=comm.ShowDiscordPresence;
        DiscordPresenceOption.Click+=(_,_)=>{
            comm.ShowDiscordPresence=DiscordPresenceOption.IsChecked==true;
            SavePrefs();RefreshDiscordPresence();
        };
        MuteLocal.Checked+=(_,_)=>EndQuickSound();
        ShareMode.Checked+=(_,_)=>EndQuickSound();
        StreamMode.Checked+=(_,_)=>EndQuickSound();
        EchoGuard.Checked+=(_,_)=>StopHomePreview();
        Mic.SelectionChanged+=(_,_)=>StopHomePreview();
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized)StopHomePreview();};
        Page6.IsVisibleChanged+=(_,_)=>{if(!Page6.IsVisible&&!quickFromHome)EndQuickSound();};
        ListenSelf.IsVisibleChanged+=(_,_)=>{if(!ListenSelf.IsVisible&&quickFromHome)EndQuickSound();};
        Home.IsEnabledChanged+=(_,_)=>{if(!Home.IsEnabled&&quickFromHome)EndQuickSound();};
        RefreshDiscordPresence();
    }
    long nextRouteCheck;
    void PulseCallExtras(){
        // Notifications stop the preview immediately. Revalidate the endpoint as a fallback.
        if(quickSound?.PreviewSink!=null&&Environment.TickCount64>=nextRouteCheck){
            nextRouteCheck=Environment.TickCount64+1000;
            try{
                using var check=OpenGuideHeadphones();
                if(Guarded||quickDevice?.State!=DeviceState.Active||check.ID!=quickDevice.ID)StopHomePreview();
            }catch(Exception){StopHomePreview();}
        }
        if((quickRun!=null||quickSample!=null||quickOutput!=null)&&!SafeQuickSound)EndQuickSound();
        RefreshDiscordPresence();
    }
    void RefreshDiscordPresence(){
        bool paused=Streaming||Sharing;
        bool enabled=!verification&&comm.ShowDiscordPresence&&!paused;
        var details=enabled?(audio?.Playing!=null?(prefs.English?"Soundpad":"Саундпад"):
            audio!=null?(prefs.English?"Voice processing":"Обработка голоса"):
            (prefs.English?"Vox Studio is running":"Vox Studio запущен")):null;
        discordPresence.Set(details);
        if(!Page6.IsVisible)return;
        string next=!comm.ShowDiscordPresence?"Выключено. Названия звуков и пресетов не показываются.":
            paused?"Активность скрыта в режиме стримера или демонстрации.":
            !VoxDiscordRpc.Configured?"Для активности нужен Application ID Vox Studio.":
            discordPresence.Connected?"Активность передана. Её видимость зависит от настроек Discord.":
            "Ожидает настольный Discord.";
        if(next!=presenceLabel){presenceLabel=next;DiscordPresenceReport.Text=next;}
    }
    void OpenQuickSound(object sender,RoutedEventArgs e){
        if(!Options.IsVisible)ShowOptions(sender,e);
        else OpenPage(6);
    }
    void StopQuickPlayback(){
        if(previewDevices!=null){
            try{previewDevices.UnregisterEndpointNotificationCallback(previewWatch);}catch(Exception){}
            previewDevices.Dispose();previewDevices=null;previewWatch=null;
        }
        var output=quickOutput;quickOutput=null;
        var stream=quickStream;quickStream=null;
        var device=quickDevice;quickDevice=null;
        try{output?.Dispose();}catch(Exception){}
        try{(stream as IDisposable)?.Dispose();}catch(Exception){}
        try{device?.Dispose();}catch(Exception){}
    }
    void EndQuickSound(){
        if(quickSound?.PreviewSink!=null)ListenSelfStatus.Text="";
        quickRun?.Cancel();
        var recording=quickSound;quickSound=null;quickSample=null;
        try{recording?.Dispose();}catch(Exception){}
        StopQuickPlayback();PlayQuickSample.IsEnabled=false;ResetListenButton();
    }
    bool SafeQuickSound=>(quickFromHome
        ? ListenSelf.IsVisible&&Home.IsEnabled&&!Guide.IsVisible&&WindowState!=WindowState.Minimized
        : Page6.IsVisible)&&!Sharing&&!Streaming&&!LocalOff&&audio==null&&!renew&&!testing;
    void QuickStatus(string text){
        if(quickFromHome)ListenSelfStatus.Text=text;
        else QuickSoundResult.Text=text;
    }
    void ResetListenButton()=>ListenSelf.Content=Tr("Прослушать себя");
    void StopHomePreview(){
        if(quickSound?.PreviewSink!=null)EndQuickSound();
    }
    void ListenFromHome(object sender,RoutedEventArgs e){
        if(quickSound?.PreviewSink!=null){StopHomePreview();return;}
        void Report(string message)=>ListenSelfStatus.Text=Tr(message);
        if(audio!=null||renew){Report("Сначала останови передачу.");return;}
        if(testing||quickRun!=null||probe!=null){Report("Дождись завершения теста.");return;}
        quickFromHome=true;
        if(!SafeQuickSound||Guarded){Report("Прослушивание заблокировано настройками защиты или звука.");return;}
        int selected=Mic.SelectedIndex;
        if(selected<0||selected>=ids.Count||Mic.SelectedItem is not string device||SystemInput(device)||IsCable(device,"Output")){
            Report("Сначала выбери физический микрофон.");return;
        }
        StopGuideNarration();EndQuickSound();
        try{
            int id=ids[selected];
            if(id<0||id>=WaveInEvent.DeviceCount||WaveInEvent.GetCapabilities(id).ProductName!=device){
                Report("Список устройств изменился. Обнови его и повтори проверку.");return;
            }
            quickDevice=OpenGuideHeadphones();
            var sink=new BufferedWaveProvider(new WaveFormat(48000,16,2)){
                BufferDuration=TimeSpan.FromMilliseconds(80),DiscardOnBufferOverflow=true,ReadFully=true};
            var sample=new Sound{PreviewSink=sink,State=Read() with {Dry=false},Adaptive=six.Smart,
                Shout=Studio.Shout,Match=Studio.Match,Safe=comm.Limit,Smooth=comm.Smooth};
            quickSound=sample;
            var output=new WasapiOut(quickDevice,AudioClientShareMode.Shared,true,30);
            quickOutput=output;
            void Lost()=>Dispatcher.InvokeAsync(()=>{
                if(quickSound!=sample)return;
                EndQuickSound();Report("Проверь микрофон и наушники.");
            });
            previewDevices=new MMDeviceEnumerator();
            previewWatch=new PreviewRouteWatch(quickDevice.ID,Lost);
            previewDevices.RegisterEndpointNotificationCallback(previewWatch);
            using(var check=OpenGuideHeadphones())
                if(check.ID!=quickDevice.ID)throw new InvalidOperationException("Playback device changed");
            output.PlaybackStopped+=(_,_)=>Lost();
            output.Init(sink);
            sample.Start(id,-1,_=>Lost());
            output.Play();
            ListenSelf.Content=Tr("Остановить");
            Report("Слушаешь себя в наушниках. Нажми ещё раз, чтобы остановить.");
        }catch(Exception){
            EndQuickSound();Report("Проверь микрофон и наушники.");
        }
    }
    async void RunQuickSound(object sender,RoutedEventArgs e)=>await RecordQuickSound();
    async Task RecordQuickSound(){
        if(quickRun!=null)return;
        StopGuideNarration();
        EndQuickSound();
        quickFromHome=false;
        CheckCall(null,null);
        int selected=Mic.SelectedIndex;
        if(!SafeQuickSound){QuickStatus("Для записи останови передачу и выключи режим стримера или демонстрации.");return;}
        if(selected<0||selected>=ids.Count||Mic.SelectedItem is not string device||SystemInput(device)||IsCable(device,"Output")){
            QuickStatus("Сначала выбери физический микрофон.");return;}
        using var run=new CancellationTokenSource();quickRun=run;
        bool wasMicEnabled=Mic.IsEnabled,wasToggleEnabled=Toggle.IsEnabled;
        RunQuickSample.IsEnabled=false;Mic.IsEnabled=false;Toggle.IsEnabled=false;
        try{
            int id=ids[selected];
            if(id<0||id>=WaveInEvent.DeviceCount||WaveInEvent.GetCapabilities(id).ProductName!=device){QuickStatus("Список устройств изменился. Обнови его и повтори проверку.");return;}
            string failure=null;
            var sample=new Sound{State=Read() with {Dry=false}};
            quickSound=sample;
            // Negative cable index selects the local-only DSP path. No data reaches VB-CABLE.
            sample.Start(id,-1,m=>Interlocked.Exchange(ref failure,m));
            for(int step=0;step<6;step++){
                QuickStatus(Tr("Говори обычным голосом")+" • "+(3-step/2)+" "+Tr("сек."));
                await Task.Delay(500,run.Token);
                if(!SafeQuickSound||Mic.SelectedIndex!=selected)throw new OperationCanceledException();
                if(Volatile.Read(ref failure)!=null){QuickStatus("Не удалось записать звук. Проверь микрофон и повтори.");return;}
            }
            quickSound=null;sample.Dispose();
            if(sample.TestIn.Count<48000||!sample.TestIn.Any(x=>Math.Abs(x)>.01f)){
                QuickStatus("Сигнал микрофона не обнаружен или слишком тихий.");return;}
            if(!sample.TestOut.Any(x=>Math.Abs(x)>.002f)){
                QuickStatus("Микрофон слышно, но после обработки сигнала нет. Проверь громкость и порог шума.");return;}
            quickSample=sample.TestOut.ToArray();
                PlayQuickSample.IsEnabled=true;
                QuickStatus(sample.NoModel?"Микрофон и обработка работают; RNNoise недоступен. Передача в Discord не проверялась.":
                    "Микрофон и обработка работают. Запись не отправлялась в Discord.");
        }catch(OperationCanceledException){QuickStatus("Локальная запись остановлена.");}
        catch(Exception){QuickStatus("Не удалось записать звук. Проверь микрофон и повтори.");}
        finally{
            var recording=quickSound;quickSound=null;quickRun=null;
            try{recording?.Dispose();}catch(Exception){}
            RunQuickSample.IsEnabled=true;Toggle.IsEnabled=wasToggleEnabled;Mic.IsEnabled=wasMicEnabled;
        }
    }
    void PlayQuickSound(object sender,RoutedEventArgs e){
        if(quickSample==null||!SafeQuickSound)return;
        StopQuickPlayback();
        try{
            quickDevice=OpenGuideHeadphones();
            var stream=FloatStream(quickSample);
            quickStream=stream;
            var output=new WasapiOut(quickDevice,AudioClientShareMode.Shared,true,100);
            quickOutput=output;
            output.PlaybackStopped+=(_,_)=>_ = Dispatcher.InvokeAsync(()=>{
                if(!ReferenceEquals(quickOutput,output))return;
                StopQuickPlayback();
            });
            output.Init(stream);output.Play();
        }catch(Exception){StopQuickPlayback();QuickStatus("Выбери обычные наушники устройством вывода Windows, затем повтори.");}
    }
}
