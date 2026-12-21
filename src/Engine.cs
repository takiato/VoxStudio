using System.Runtime.InteropServices;
using NAudio.Wave;
using NAudio.Dsp;
record Tone(double[] Bands,double Comp,double Ess,double Room,bool Neural,int Mode,Layer Alternate,double Blend,bool Early,int ColorShift=0,bool Transients=false,bool Tails=false);
sealed partial class Sound {
    public volatile bool Monitor;
    public volatile BufferedWaveProvider Headset;
    public volatile MixGroup Playing;
    public readonly List<float> TestIn=new(),TestOut=new();
    public int BufferMs=>(int)queue.BufferedDuration.TotalMilliseconds+TargetMs+input.BufferMilliseconds+(State.Dry||State.Pitch==0?0:25)+(State.T.Neural&&!NoModel?10:0);
    readonly object sync=new();
    bool local;
    IntPtr model;
    public volatile bool NoModel;
    [DllImport("rnnoise",EntryPoint="rnnoise_create",CallingConvention=CallingConvention.Cdecl)]static extern IntPtr Create(IntPtr m);
    [DllImport("rnnoise",EntryPoint="rnnoise_destroy",CallingConvention=CallingConvention.Cdecl)]static extern void Destroy(IntPtr m);
    [DllImport("rnnoise",EntryPoint="rnnoise_process_frame",CallingConvention=CallingConvention.Cdecl)]static extern float RunFrame(IntPtr m,[Out]float[] output,[In]float[] input);
    [DllImport("rnnoise",EntryPoint="rnnoise_init",CallingConvention=CallingConvention.Cdecl)]static extern int ResetFrame(IntPtr state,IntPtr weights);
    bool noiseActive,canReset=true;
    void ResetNoise(){
        noiseActive=false;
        if(model==IntPtr.Zero)return;
        // Never leak old speech into the next push-to-talk session.
        if(canReset)try{if(ResetFrame(model,IntPtr.Zero)==0)return;}
        catch(EntryPointNotFoundException){canReset=false;}
        Destroy(model);model=IntPtr.Zero;
    }
    readonly float[] frame=new float[480],result=new float[480];
    static readonly float[] hz={31,62,125,250,500,1000,2000,4000,8000,16000};
    readonly List<BiQuadFilter> bands=new();
    Tone last;
    static float DetectTransient(float[] samples){
        double power=1e-8,delta=0,peak=0;float prev=0;
        foreach(float x in samples){double d=x-prev;delta+=d*d;power+=x*x;peak=Math.Max(peak,Math.Abs(x));prev=x;}
        return peak>.01&&peak*peak*samples.Length>power*24&&delta>power*.38?.3f:1;
    }
    float[] Prepare(Settings s,WaveInEventArgs e){
        if(!ReferenceEquals(s.T,last)&&(last==null||last.ColorShift!=s.T.ColorShift||!s.T.Bands.AsSpan().SequenceEqual(last.Bands))){
            bands.Clear();
            if(s.T.ColorShift!=0){
                double amount=Math.Clamp(s.T.ColorShift,-100,100)/100d;
                foreach(float f in new[]{570f,1450f,2600f}){
                    bands.Add(BiQuadFilter.PeakingEQ(48000,f,2.1f,-4f));
                    bands.Add(BiQuadFilter.PeakingEQ(48000,(float)(f*Math.Pow(1.32,amount)),2.1f,4f));
                }
            }
            for(int i=0;i<10;i++)if(s.T.Bands[i]!=0)bands.Add(BiQuadFilter.PeakingEQ(48000,hz[i],1.35f,(float)s.T.Bands[i]));
        }
        last=s.T;
        var a=block;
        float inLevel=0;for(int i=0;i<a.Length;i++){a[i]=BitConverter.ToInt16(e.Buffer,i*2);inLevel=Math.Max(inLevel,Math.Abs(a[i]));}InPeak=inLevel/32768f;
        if(local&&PreviewSink==null)foreach(float x in a)TestIn.Add(x/32768f);
        if(s.T.Neural&&!NoModel){
            try{
                if(model==IntPtr.Zero)model=Create(IntPtr.Zero);
                if(model==IntPtr.Zero)throw new InvalidOperationException();
                noiseActive=true;
                for(int start=0;start+480<=a.Length;start+=480){
                    Array.Copy(a,start,frame,0,480);RunFrame(model,result,frame);Array.Copy(result,0,a,start,480);
                }
            }catch{NoModel=true;}
        }
        for(int i=0;i<a.Length;i++)a[i]/=32768f;
        return a;
    }
    double tracker,baseTone,sibilance;
    double Channel(double x,Tone t){
        foreach(var f in bands)x=f.Transform((float)x);
        if(t.Comp==0&&t.Ess==0)return x;
        baseTone+=.48*(x-baseTone);
        double hiss=x-baseTone;
        sibilance+=.01*(Math.Abs(hiss)-sibilance);
        x-=t.Ess*hiss*Math.Clamp((sibilance-.012)*22,0,1);
        tracker+=(Math.Abs(x)>tracker ? .012 : .0004)*(Math.Abs(x)-tracker);
        if(t.Comp==0)return x;
        double makeup=x*(1+.4*t.Comp);
        return tracker<=.14?makeup:makeup/Math.Pow(tracker/.14,t.Comp*.85);
    }
    readonly float[] roomA=new float[1637],roomB=new float[2357];
    int aIndex,bIndex;
    double Reverb(double x,double amount){
        double a=roomA[aIndex],b=roomB[bIndex];
        roomA[aIndex]=(float)(x+.62*b);roomB[bIndex]=(float)(x+.53*a);
        aIndex=(aIndex+1)%roomA.Length;bIndex=(bIndex+1)%roomB.Length;
        return x*(1-.23*amount)+(a+b)*.26*amount;
    }
}
