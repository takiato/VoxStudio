using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.IO;
using System.Linq;
using System.Speech.Synthesis;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

public partial class VoxWindow {
    readonly SemaphoreSlim guideVoiceSynth=new(1,1);
    CancellationTokenSource guideVoiceRequest;
    MMDevice guideVoiceEndpoint;
    WasapiOut guideVoiceOutput;
    WaveFileReader guideVoiceReader;

    const string GuideVoiceHint="Только в наушниках, не в эфире.";
    const string GuideVoiceBlocked="Останови передачу и выключи режим стримера или демонстрации.";
    const string GuideVoiceNoAudio="Включи локальный звук и выбери наушники в Windows.";
    const string GuideVoiceNoVoice="Нет установленного голоса для языка интерфейса. Текст подсказок остаётся доступен.";
    const string GuideVoiceUnavailable="Озвучка недоступна. Текст подсказок остаётся доступен.";

    void InitGuideNarration(){
        SyncGuideNarration();
        Guide.IsVisibleChanged+=(_,_)=>{if(!Guide.IsVisible)StopGuideNarration();};
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized)StopGuideNarration();};
        Closed+=(_,_)=>StopGuideNarration();
        StreamMode.Checked+=(_,_)=>StopGuideNarration();
        ShareMode.Checked+=(_,_)=>StopGuideNarration();
        MuteLocal.Checked+=(_,_)=>StopGuideNarration();
    }

    void ToggleGuideNarration(object sender,RoutedEventArgs e){
        ex5.GuideVoice=ReferenceEquals(sender,GuideNarration)
            ?GuideNarration.IsChecked==true:SettingsGuideNarration.IsChecked==true;
        SyncGuideNarration();
        SavePrefs();
        if(ex5.GuideVoice&&Guide.IsVisible&&steps!=null&&step>=0&&step<steps.Length)PlayGuideNarration();
        else StopGuideNarration();
    }

    void SyncGuideNarration(){
        GuideNarration.IsChecked=SettingsGuideNarration.IsChecked=ex5.GuideVoice;
        GuideNarrationStatus.Text=GuideVoiceHint;
    }

    bool CanNarrateGuide()=>!verification&&ex5.GuideVoice&&Guide.IsVisible
        &&WindowState!=WindowState.Minimized&&audio==null&&!Streaming&&!LocalOff&&!renew&&!testing&&quickRun==null&&quickOutput==null;

    async void PlayGuideNarration(){
        StopGuideNarration();
        GuideNarrationStatus.Text=GuideVoiceHint;
        if(!ex5.GuideVoice||verification||!Guide.IsVisible)return;
        if(!CanNarrateGuide()){
            GuideNarrationStatus.Text=audio!=null||Streaming||Sharing?GuideVoiceBlocked:GuideVoiceNoAudio;
            return;
        }

        // Check before synthesizing, then verify the exact current endpoint again before playback.
        try{using var testOutput=OpenGuideHeadphones();}
        catch(Exception){GuideNarrationStatus.Text=GuideVoiceNoAudio;return;}

        var part=steps[step];
        var message=Tr(part.Header)+". "+Tr(part.Description)+" "+Tr(part.Tip);
        var culture=prefs.English?"en":"ru";
        var request=new CancellationTokenSource();
        guideVoiceRequest=request;
        var token=request.Token;
        try{
            byte[] wave=await MakeGuideVoice(message,culture,token);
            if(!ReferenceEquals(guideVoiceRequest,request)||!CanNarrateGuide()||token.IsCancellationRequested)return;
            if(wave==null){GuideNarrationStatus.Text=GuideVoiceNoVoice;return;}
            try{guideVoiceEndpoint=OpenGuideHeadphones();}
            catch(Exception){GuideNarrationStatus.Text=GuideVoiceNoAudio;return;}
            var endpoint=guideVoiceEndpoint;
            guideVoiceReader=new WaveFileReader(new MemoryStream(wave,false));
            var output=new WasapiOut(endpoint,AudioClientShareMode.Shared,false,55);
            guideVoiceOutput=output;
            output.PlaybackStopped+=(sender,args)=>{
                _=Dispatcher.InvokeAsync(()=>{
                    if(!ReferenceEquals(guideVoiceOutput,output))return;
                    ReleaseGuideVoiceOutput();
                    if(args.Exception!=null&&CanNarrateGuide())GuideNarrationStatus.Text=GuideVoiceUnavailable;
                });
            };
            output.Init(guideVoiceReader);
            output.Play();
        }catch(OperationCanceledException){}
        catch(Exception){
            if(ReferenceEquals(guideVoiceRequest,request)){
                ReleaseGuideVoiceOutput();
                if(CanNarrateGuide())GuideNarrationStatus.Text=GuideVoiceUnavailable;
            }
        }finally{
            if(ReferenceEquals(guideVoiceRequest,request))guideVoiceRequest=null;
            request.Dispose();
        }
    }

    async Task<byte[]> MakeGuideVoice(string message,string culture,CancellationToken cancel){
        await guideVoiceSynth.WaitAsync(cancel);
        try{
            return await Task.Run(()=>{
                cancel.ThrowIfCancellationRequested();
                using var speaker=new SpeechSynthesizer {Volume=68};
                var selected=speaker.GetInstalledVoices().FirstOrDefault(v=>
                    v.Enabled&&v.VoiceInfo.Culture.TwoLetterISOLanguageName==culture);
                if(selected==null)return null;
                speaker.SelectVoice(selected.VoiceInfo.Name);
                using var audioBytes=new MemoryStream();
                speaker.SetOutputToWaveStream(audioBytes);
                speaker.Speak(message);
                speaker.SetOutputToNull();
                cancel.ThrowIfCancellationRequested();
                return audioBytes.ToArray();
            },cancel);
        }finally{guideVoiceSynth.Release();}
    }

    void StopGuideNarration(){
        var pending=guideVoiceRequest;guideVoiceRequest=null;pending?.Cancel();
        ReleaseGuideVoiceOutput();
    }

    void ReleaseGuideVoiceOutput(){
        var output=guideVoiceOutput;guideVoiceOutput=null;
        var reader=guideVoiceReader;guideVoiceReader=null;
        var endpoint=guideVoiceEndpoint;guideVoiceEndpoint=null;
        try{output?.Dispose();}catch(Exception){}
        try{reader?.Dispose();}catch(Exception){}
        try{endpoint?.Dispose();}catch(Exception){}
    }

    void VerifyGuideNarration(){
        if(new Extras().GuideVoice||GuideNarration.IsChecked==true||SettingsGuideNarration.IsChecked==true)
            throw new InvalidDataException("Guide narration must be opt-in");
        if(!IsGuideHeadset(3u,"Headphones","Realtek")||!IsGuideHeadset(5,"USB Headset","USB Audio")||
           IsGuideHeadset(3u,"Headphones","SteelSeries Sonar")||IsGuideHeadset(1,"Speakers","Realtek")||IsGuideHeadset(null,"Unknown","Audio")||
           IsGuideHeadset(3u,"CABLE Input","VB-Audio")||IsGuideHeadset(5,"Headset","Virtual Audio"))
            throw new InvalidDataException("Guide narration audio safety filter");
    }
}
