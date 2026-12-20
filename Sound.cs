using NAudio.Wave;
using System.Buffers.Binary;

record Settings(double Pitch,double Robot,double Echo,double Drive,double Gain, double Threshold, double Floor, double Preamp, double Hertz, int Delay, double Bass, double Air, bool Filter, bool Gate, bool Auto, bool Soft, bool Dry, Tone T);

sealed partial class Sound : IDisposable {
    readonly WaveInEvent input = new();
    readonly WaveOutEvent output = new();
    readonly BufferedWaveProvider queue = new(new WaveFormat(48000,16,2)){
        BufferDuration=TimeSpan.FromMilliseconds(180), DiscardOnBufferOverflow=true };
    VoiceLane mainLane=new(),otherLane=new(),oldMain=new(),oldOther=new();
    Settings previous,fadeFrom;
    int fadeLeft;
    const int fadeLength=2400;
    // -1 keeps speech muted until Windows delivers the registered hotkey.
    int talkCode;
    public void SetTalk(bool enabled){
        System.Threading.Interlocked.Exchange(ref talkCode,enabled?-1:0);
    }
    public void BeginTalk(int chord){
        if(chord>0)System.Threading.Interlocked.CompareExchange(ref talkCode,chord,-1);
    }
    public volatile bool Safe,Smooth,Muted;
    double onset=1;
    static double Voice(double x,Settings state,VoiceLane lane,VoiceLane second){
        if(state.Dry)return x;
        double y=lane.Render(x,state);
        return state.T.Alternate==null?y:y+(second.Render(x,state)-y)*state.T.Blend;
    }
    static double Ceiling(double x,bool safe,bool soft){
        if(!safe)return OutputLevel(x,soft);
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
    volatile bool closing;
    public void Start(int mic,int cable,Action<string> failed){
        input.DeviceNumber=mic;
        input.WaveFormat=new WaveFormat(48000,16,1);
        input.BufferMilliseconds=Economy?20:10;
        input.NumberOfBuffers=4;
        local=cable<0;
        if(!local)output.DeviceNumber=cable;
        output.DesiredLatency=Economy?75:36;
        output.NumberOfBuffers=3;
        input.DataAvailable+=Process;
        input.RecordingStopped+=(_,e)=>{if(!closing) failed(e.Exception?.Message??"Микрофон отключён");};
        output.PlaybackStopped+=(_,e)=>{if(!closing) failed(e.Exception?.Message??"Кабель отключён");};
        if(!local){output.Init(queue);output.Play();}
        input.StartRecording();
    }
    byte[] data=[],phones=[];
    float[] block=[],backing=[];
    void Process(object sender,WaveInEventArgs e){lock(sync)ProcessLocked(e);}
    static double OutputLevel(double x,bool soft){
        if(soft&&Math.Abs(x)>.8)return Math.Sign(x)*(.8+.2*Math.Tanh((Math.Abs(x)-.8)*5));
        return Math.Clamp(x,-1,1);
    }
    void ProcessLocked(WaveInEventArgs e){
        if(closing||e.BytesRecorded<2)return;
        var s=State;
        int key=System.Threading.Volatile.Read(ref talkCode);
        bool mute=key!=0&&(key<0||!VoxWindow.TalkDown(key));
        if(key>0&&mute)System.Threading.Interlocked.CompareExchange(ref talkCode,-1,key);
        bool safe=Safe;
        if(mute&&!Muted){
            mainLane.Idle();otherLane.Idle();fadeLeft=hold=0;previous=null;
            onset=env=dc=tracker=baseTone=sibilance=0;speaking=false;
            Array.Clear(roomA);Array.Clear(roomB);bands.Clear();last=null;
            if(model!=IntPtr.Zero){Destroy(model);model=IntPtr.Zero;}
        }
        Muted=mute;
        bool reset=s.Dry!=previousDry||last?.Mode!=s.T.Mode;
        if(!mute&&(reset||(last?.Room>0&&s.T.Room==0))){
            Array.Clear(roomA);Array.Clear(roomB);
        }
        previousDry=s.Dry;
        if(!mute){
            if(previous!=null&&Smooth&&(reset||Math.Abs(previous.Pitch-s.Pitch)>1||
               previous.T.Alternate?.Mode!=s.T.Alternate?.Mode)){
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
        var samples=mute?block:Prepare(s,e);
        if(mute)InPeak=0;
        var play=Playing;
        var sink=Headset;
        bool monitor=Monitor,sendPhones=!local&&sink!=null&&(monitor||play!=null);
        if(gain<0){gain=s.Gain;preamp=s.Preamp;}
        float foldback=Foldback;
        int count=play?.Mix(backing)??0;
        double threshold=mute?s.Threshold:NoiseThreshold(samples,s);
        ActualThreshold=(float)(20*Math.Log10(Math.Max(1e-6,threshold)));
        bool duck=Ducking;
        double peak=0;
        for(int i=0;i<e.BytesRecorded;i+=2){
            double x=0;
            if(!mute){
                x=samples[i/2];
                dc+=.011065*(x-dc);
                if(s.Filter)x-=dc;
                double magnitude=Math.Abs(x);
                env+=(magnitude>env ? .025:.0004)*(magnitude-env);
                // A lower release threshold keeps quiet syllables at the ends of words.
                if(env>=threshold)speaking=true;
                else if(env<threshold*.68)speaking=false;
                if(speaking)hold=5760;
                else if(hold>0)hold--;
                double target=hold>0 ? 1 : s.Floor;
                open+=(target>open ? .013:.00065)*(target-open);
                double wanted=hold>0?Math.Clamp(.135/Math.Max(.001,env),.45,3.6):1;
                autom+=(wanted<autom ? .001:.000032)*(wanted-autom);
                preamp+=.004*(s.Preamp-preamp);
                x*=preamp*(s.Gate?open:1)*(s.Auto?autom:1);
                x=Channel(x,s.T);
                double clean=x;
                x=Voice(clean,s,mainLane,otherLane);
                if(fadeLeft>0){
                    double old=Voice(clean,fadeFrom,oldMain,oldOther);
                    x+=(old-x)*fadeLeft--/fadeLength;
                }
                gain+=.004*(s.Gain-gain);
                x*=gain;
                if(!s.Dry&&s.T.Room>0)x=Reverb(x,s.T.Room);
                if(onset<1){onset=Math.Min(1,onset+1d/240);x*=onset;}
            }
            if(!local&&memory!=null){
                memory[memoryIndex]=(short)(OutputLevel(x,s.Soft)*32767);
                if(++memoryIndex==memory.Length)memoryIndex=0;
                if(memoryCount<memory.Length)memoryCount++;
            }
            double speechGain=duck&&hold>0 ? .24 : 1;
            duckGain+=(speechGain<duckGain ? .0014 : .000085)*(speechGain-duckGain);
            double pad=i/2<count?backing[i/2]+duckGain*play.Music[i/2]:0;
            double voiceSample=x;
            x=Ceiling(x+pad,safe,s.Soft);
            if(sendPhones){
            short listen=(short)(Ceiling((monitor?voiceSample:0)+pad*foldback,safe,s.Soft)*32767);
            BinaryPrimitives.WriteInt16LittleEndian(phones.AsSpan(i*2),listen);
            BinaryPrimitives.WriteInt16LittleEndian(phones.AsSpan(i*2+2),listen);}
            peak=Math.Max(peak,Math.Abs(x));
            if(local){TestOut.Add((float)x);continue;}
            short sample=(short)(x*32767);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i*2),sample);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i*2+2),sample);
        }
        Peak=(float)peak;
        if(play!=null){
            if(count==0&&play.Done&&!play.Paused)System.Threading.Interlocked.CompareExchange(ref Playing,null,play);
        }
        if(!local){
            if(queue.BufferedBytes+data.Length>queue.BufferLength)Overruns++;
            queue.AddSamples(data,0,data.Length);
            if(sendPhones&&sink==Headset)sink.AddSamples(phones,0,phones.Length);
        }
    }
    public void Dispose(){
        closing=true;
        try{input.Dispose();}finally{lock(sync){output.Dispose();if(model!=IntPtr.Zero){Destroy(model);model=IntPtr.Zero;}}}
    }
}
