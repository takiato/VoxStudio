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
        Page6.IsVisibleChanged+=(_,_)=>{if(!Page6.IsVisible&&!quickFromHome)EndQuickSound();};
        ListenSelf.IsVisibleChanged+=(_,_)=>{if(!ListenSelf.IsVisible&&quickFromHome)EndQuickSound();};
        Home.IsEnabledChanged+=(_,_)=>{if(!Home.IsEnabled&&quickFromHome)EndQuickSound();};
        RefreshDiscordPresence();
    }
    void PulseCallExtras(){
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
        var output=quickOutput;quickOutput=null;
        var stream=quickStream;quickStream=null;
        var device=quickDevice;quickDevice=null;
        try{output?.Dispose();}catch(Exception){}
        try{(stream as IDisposable)?.Dispose();}catch(Exception){}
        try{device?.Dispose();}catch(Exception){}
    }
    void EndQuickSound(){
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
    void ResetListenButton()=>ListenSelf.Content="Прослушать себя";
    async void ListenFromHome(object sender,RoutedEventArgs e){
        if(quickFromHome&&(quickRun!=null||quickOutput!=null)){
            EndQuickSound();ListenSelfStatus.Text="Локальная запись остановлена.";return;
        }
        await RecordQuickSound(true);
    }
    async void RunQuickSound(object sender,RoutedEventArgs e)=>await RecordQuickSound(false);
    async Task RecordQuickSound(bool fromHome){
        if(quickRun!=null)return;
        StopGuideNarration();
        EndQuickSound();
        quickFromHome=fromHome;
        if(!fromHome)CheckCall(null,null);
        int selected=Mic.SelectedIndex;
        if(!SafeQuickSound){QuickStatus("Для записи останови передачу и выключи режим стримера или демонстрации.");return;}
        if(selected<0||selected>=ids.Count||Mic.SelectedItem is not string device||SystemInput(device)||IsCable(device,"Output")){
            QuickStatus("Сначала выбери физический микрофон.");return;}
        using var run=new CancellationTokenSource();quickRun=run;
        bool wasMicEnabled=Mic.IsEnabled,wasToggleEnabled=Toggle.IsEnabled;
        RunQuickSample.IsEnabled=false;Mic.IsEnabled=false;Toggle.IsEnabled=false;
        if(fromHome)ListenSelf.Content="Остановить прослушивание";
        try{
            int id=ids[selected];
            if(id<0||id>=WaveInEvent.DeviceCount||WaveInEvent.GetCapabilities(id).ProductName!=device){QuickStatus("Список устройств изменился. Обнови его и повтори проверку.");return;}
            string failure=null;
            var sample=new Sound{State=Read() with {Dry=false}};
            if(fromHome){
                sample.Adaptive=six.Smart;sample.Shout=Studio.Shout;sample.Match=Studio.Match;
                sample.Safe=comm.Limit;sample.Smooth=comm.Smooth;
            }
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
            if(fromHome){
                QuickStatus("Воспроизведение только в наушниках.");
                PlayQuickSound(null,null);
            }else{
                PlayQuickSample.IsEnabled=true;
                QuickStatus(sample.NoModel?"Микрофон и обработка работают; RNNoise недоступен. Передача в Discord не проверялась.":
                    "Микрофон и обработка работают. Запись не отправлялась в Discord.");
            }
        }catch(OperationCanceledException){QuickStatus("Локальная запись остановлена.");}
        catch(Exception){QuickStatus("Не удалось записать звук. Проверь микрофон и повтори.");}
        finally{
            var recording=quickSound;quickSound=null;quickRun=null;
            try{recording?.Dispose();}catch(Exception){}
            RunQuickSample.IsEnabled=true;Toggle.IsEnabled=wasToggleEnabled;Mic.IsEnabled=wasMicEnabled;
            if(fromHome&&quickOutput==null){quickSample=null;ResetListenButton();}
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
                if(quickFromHome){
                    quickSample=null;ResetListenButton();
                    QuickStatus("Прослушивание завершено.");
                }
            });
            output.Init(stream);output.Play();
        }catch(Exception){StopQuickPlayback();QuickStatus("Выбери обычные наушники устройством вывода Windows, затем повтори.");}
    }
}
