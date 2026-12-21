using NAudio.Wave;
using System.Buffers.Binary;

record Settings(double Pitch,double Robot,double Echo,double Drive,double Gain, double Threshold, double Floor, double Preamp, double Hertz, int Delay, double Bass, double Air, bool Filter, bool Gate, bool Auto, bool Soft, bool Dry, Tone T);

sealed partial class Sound : IDisposable {
    // Separate bounded PCM sink for headphone-only preview. Never create a cable output here.
    internal BufferedWaveProvider PreviewSink {get;init;}
    readonly WaveInEvent input = new();
    IWavePlayer output;
    NAudio.CoreAudioApi.MMDevice endpoint;
    public bool UseWasapi;
    public int Cushion;
    public string Backend=>output is WasapiOut?"WASAPI":"WaveOut";
    readonly BufferedWaveProvider queue = new(new WaveFormat(48000,16,2)){
        BufferDuration=TimeSpan.FromMilliseconds(180), DiscardOnBufferOverflow=true };
    VoiceLane mainLane=new(),otherLane=new(),oldMain=new(),oldOther=new();
    Settings previous,fadeFrom;
    int fadeLeft;
    const int spliceLength=96; // 2 ms at 48 kHz
    int spliceLeft;
    double spliceStart,lastVoice;
    const int fadeLength=2400;
    // -1 keeps speech muted until Windows delivers the registered hotkey.
    int talkCode;
    internal void DetachMonitor(){
        // Wait for the last in-flight AddSamples before the UI clears the
        // headphone queue. The cable and the playing tracks stay attached.
        lock(sync){
            Monitor=false;
            Headset=null;
        }
    }
    public void SetTalk(bool enabled){
        System.Threading.Interlocked.Exchange(ref talkCode,enabled?-1:0);
    }
    public void BeginTalk(int chord){
        if(chord>0)System.Threading.Interlocked.CompareExchange(ref talkCode,chord,-1);
    }
    public volatile bool Safe,Smooth,Muted,PhoneMute,Shout,Match;
    double voiceEnergy=.018,matchGain=1,guardGain=1;
    double onset=1;
    static double Voice(double x,Settings state,VoiceLane lane,VoiceLane second){
        if(state.Dry)return x;
        double y=lane.Render(x,state);
        return state.T.Alternate==null?y:y+(second.Render(x,state)-y)*state.T.Blend;
    }
    static double Master(double x,bool safe){
        if(!safe)return Math.Clamp(x,-1,1);
        double a=Math.Abs(x);
        return a<=.55?x:Math.CopySign(.55+.24*Math.Tanh((a-.55)/.24),x);
    }
    double dc,env,open=1,autom=1;
    double gain=-1,preamp=-1;
    bool speaking;
    int hold;
    bool previousDry;
    public volatile Settings State;
    public volatile float Peak,InPeak;
    public bool Economy;
    public int Mode;
    public volatile float DuckLevel=.24f,PadLevel=1,BlockCost,MaxBlock;
    public volatile int LateBlocks;
    float sentLevel=1;
    public int FrameMs=>Economy?20:10;
    public int TargetMs=>(Economy?75:Mode switch{2=>24,3=>60,_=>36})+Cushion;
    volatile bool closing;
    public void Start(int mic,int cable,Action<string> failed){
        if(PreviewSink!=null&&cable>=0)throw new InvalidOperationException("Local preview only");
        input.DeviceNumber=mic;
        input.WaveFormat=new WaveFormat(48000,16,1);
        input.BufferMilliseconds=FrameMs;
        input.NumberOfBuffers=4;
        local=cable<0;
        if(!local&&UseWasapi){
            try{
                using var devices=new NAudio.CoreAudioApi.MMDeviceEnumerator();
                string cableName=WaveOut.GetCapabilities(cable).ProductName;
                foreach(var dev in devices.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Render,NAudio.CoreAudioApi.DeviceState.Active)){
                    if(endpoint==null&&cableName.Length>0&&dev.FriendlyName.StartsWith(cableName,StringComparison.OrdinalIgnoreCase))endpoint=dev;
                    else dev.Dispose();
                }
                if(endpoint!=null){
                    output=new WasapiOut(endpoint,NAudio.CoreAudioApi.AudioClientShareMode.Shared,true,TargetMs);
                    output.Init(queue);
                }
            }catch{output?.Dispose();output=null;endpoint?.Dispose();endpoint=null;}
        }
        if(!local&&output==null){
            output=new WaveOutEvent{DeviceNumber=cable,DesiredLatency=TargetMs,NumberOfBuffers=3};
            output.Init(queue);
        }
        input.DataAvailable+=Process;
        input.RecordingStopped+=(_,e)=>{if(!closing) failed(e.Exception?.Message??"Микрофон отключён");};
        if(!local)output.PlaybackStopped+=(_,e)=>{if(!closing) failed(e.Exception?.Message??"Кабель отключён");};
        if(!local)output.Play();
        input.StartRecording();
    }
    byte[] data=[],phones=[];
    float[] block=[],backing=[];
    void Process(object sender,WaveInEventArgs e){
        long start=System.Diagnostics.Stopwatch.GetTimestamp();
        lock(sync)ProcessLocked(e);
        float cost=(float)System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        BlockCost+=(cost-BlockCost)*.04f;MaxBlock=Math.Max(cost,MaxBlock*.998f);
        if(e.BytesRecorded>0&&cost>e.BytesRecorded/96f)LateBlocks++;
    }
    static double OutputLevel(double x,bool soft){
        if(soft&&Math.Abs(x)>.8)return Math.Sign(x)*(.8+.2*Math.Tanh((Math.Abs(x)-.8)*5));
        return Math.Clamp(x,-1,1);
    }
    void ProcessLocked(WaveInEventArgs e){
        if(closing||e.BytesRecorded<2)return;
        var s=State;
        int key=System.Threading.Volatile.Read(ref talkCode);
        bool mute=PhoneMute||key!=0&&(key<0||!VoxWindow.TalkDown(key));
        if(key>0&&mute)System.Threading.Interlocked.CompareExchange(ref talkCode,-1,key);
        bool safe=Safe,shout=Shout,match=Match;
        if(mute&&!Muted){
            voiceEnergy=.018;matchGain=guardGain=1;
            mainLane.Idle();otherLane.Idle();fadeLeft=hold=0;previous=null;
            spliceLeft=0;lastVoice=spliceStart=0;
            onset=env=dc=tracker=baseTone=sibilance=0;speaking=false;
            Array.Clear(roomA);Array.Clear(roomB);bands.Clear();last=null;
            ResetNoise();
        }
        Muted=mute;
        bool reset=s.Dry!=previousDry||last?.Mode!=s.T.Mode;
        if(!mute&&(reset||(last?.Room>0&&s.T.Room==0))){
            Array.Clear(roomA);Array.Clear(roomB);
        }
        previousDry=s.Dry;
        if(!mute){
            bool switching=previous!=null&&(reset||Math.Abs(previous.Pitch-s.Pitch)>1||
               previous.T.Alternate?.Mode!=s.T.Alternate?.Mode);
            // Interrupted crossfades discard one of the two lanes. Join the
            // actual last mic value to the new signal, never the soundboard.
            if((switching&&(!Smooth||fadeLeft>0))||(!Smooth&&fadeLeft>0)){
                spliceStart=lastVoice;spliceLeft=spliceLength;
            }
            if(switching&&Smooth){
                (mainLane,oldMain)=(oldMain,mainLane);
                (otherLane,oldOther)=(oldOther,otherLane);
                mainLane.Idle();otherLane.Idle();fadeFrom=previous;fadeLeft=fadeLength;
            }
            if(!Smooth)fadeLeft=0;
            previous=s;
            mainLane.Prepare(s,null);
            if(s.T.Alternate!=null)otherLane.Prepare(s,s.T.Alternate);else otherLane.Idle();
        }
        if(data.Length!=e.BytesRecorded*2){data=new byte[e.BytesRecorded*2];phones=new byte[data.Length];block=new float[e.BytesRecorded/2];backing=new float[block.Length];}
        if(!s.T.Neural&&noiseActive)ResetNoise();
        var samples=mute?block:Prepare(s,e);
        if(mute)InPeak=0;
        float transient=mute||!s.T.Transients?1:DetectTransient(samples);
        var play=Playing;
        var sink=Headset;
        bool monitor=Monitor,sendPhones=!local&&sink!=null&&(monitor||play!=null);
        if(gain<0){gain=s.Gain;preamp=s.Preamp;}
        float foldback=Foldback;
        int count=play?.Mix(backing)??0;
        double threshold=mute?s.Threshold:NoiseThreshold(samples,s);
        double boostFloor=Math.Max(.012,threshold*2);
        ActualThreshold=(float)(20*Math.Log10(Math.Max(1e-6,threshold)));
        bool duck=Ducking;float targetDuck=DuckLevel,targetPad=PadLevel;
        double peak=0;
        for(int i=0;i<e.BytesRecorded;i+=2){
            double x=0;
            if(!mute){
                x=samples[i/2]*transient;
                dc+=.011065*(x-dc);
                if(s.Filter)x-=dc;
                double magnitude=Math.Abs(x);
                env+=(magnitude>env ? .025:.0004)*(magnitude-env);
                // A lower release threshold keeps quiet syllables at the ends of words.
                if(env>=threshold)speaking=true;
                else if(env<threshold*.68)speaking=false;
                if(speaking)hold=5760;
                else if(hold>0)hold--;
                double target=hold>0 ? (s.T.Tails&&!speaking?.42:1) : s.Floor;
                open+=(target>open ? .013:.00065)*(target-open);
                if(s.Auto){
                    double wanted=hold>0?Math.Clamp(.135/Math.Max(.001,env),.45,3.6):1;
                    autom+=(wanted<autom ? .001:.000032)*(wanted-autom);
                }else autom=1;
                preamp+=.004*(s.Preamp-preamp);
                // Keep leveling from lifting steady room noise when the gate
                // mistakes it for low speech. Taper only upward gain; do not
                // mute quiet endings or change the downward limiter.
                double level=autom;
                if(level>1){
                    double clear=Math.Clamp((env-boostFloor)/boostFloor,0,1);
                    level=1+(level-1)*clear*clear*(3-2*clear);
                }
                x*=preamp*(s.Gate?open:1)*level;
                x=Channel(x,s.T);
                double clean=x;
                x=Voice(clean,s,mainLane,otherLane);
                if(fadeLeft>0){
                    double old=Voice(clean,fadeFrom,oldMain,oldOther);
                    x+=(old-x)*fadeLeft--/fadeLength;
                }
                if(spliceLeft>0){
                    double t=spliceLeft--/(double)spliceLength;
                    x+=(spliceStart-x)*t*t*(3-2*t);
                }
                lastVoice=x;
                if(match){
                    voiceEnergy+=(x*x-voiceEnergy)*.00016;
                    if((i&63)==0){
                        double targetLevel=voiceEnergy<.0005?1:Math.Clamp(.135/Math.Sqrt(voiceEnergy),.45,1.65);
                        matchGain+=(targetLevel-matchGain)*(targetLevel<matchGain?.07:.005);
                    }
                    x*=matchGain;
                }else matchGain=1;
                gain+=.004*(s.Gain-gain);
                x*=gain;
                if(!s.Dry&&s.T.Room>0)x=Reverb(x,s.T.Room);
                if(shout){
                    double goal=.68/Math.Max(.68,Math.Abs(x));
                    guardGain+=(goal-guardGain)*(goal<guardGain?.36:.00013);
                    x=Math.Clamp(x*guardGain,-.85,.85);
                }else guardGain=1;
                if(onset<1){onset=Math.Min(1,onset+1d/240);x*=onset;}
            }
            // The mic bus ends here. No microphone DSP runs on the soundboard.
            double voiceSample=s.Soft?OutputLevel(x,true):x;
            if(!local&&memory!=null){
                memory[memoryIndex]=(short)(Math.Clamp(voiceSample,-1,1)*32767);
                if(++memoryIndex==memory.Length)memoryIndex=0;
                if(memoryCount<memory.Length)memoryCount++;
            }
            double speechGain=duck&&!mute&&hold>0 ? targetDuck : 1;
            duckGain+=(speechGain<duckGain ? .0014 : .000085)*(speechGain-duckGain);
            double pad=i/2<count?backing[i/2]+duckGain*play.Music[i/2]:0;
            sentLevel+=(targetPad-sentLevel)*.01f;
            x=Master(voiceSample+pad*sentLevel,safe);
            if(sendPhones){
            short listen=(short)(Master((monitor?voiceSample:0)+pad*foldback,safe)*32767);
            BinaryPrimitives.WriteInt16LittleEndian(phones.AsSpan(i*2),listen);
            BinaryPrimitives.WriteInt16LittleEndian(phones.AsSpan(i*2+2),listen);}
            peak=Math.Max(peak,Math.Abs(x));
            if(local&&PreviewSink==null){TestOut.Add((float)x);continue;}
            short sample=(short)(x*32767);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i*2),sample);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i*2+2),sample);
        }
        Peak=(float)peak;
        if(play!=null){
            if(count==0&&play.Done&&!play.Paused)System.Threading.Interlocked.CompareExchange(ref Playing,null,play);
        }
        if(local)PreviewSink?.AddSamples(data,0,data.Length);
        else{
            if(queue.BufferedBytes+data.Length>queue.BufferLength)Overruns++;
            queue.AddSamples(data,0,data.Length);
            if(sendPhones&&sink==Headset)sink.AddSamples(phones,0,phones.Length);
        }
    }
    public void Dispose(){
        closing=true;
        try{input.Dispose();}finally{lock(sync){output?.Dispose();endpoint?.Dispose();if(model!=IntPtr.Zero){Destroy(model);model=IntPtr.Zero;}}}
    }
}
