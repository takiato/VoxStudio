using System.Linq;
using NAudio.Wave;
using System.Buffers.Binary;
using System.IO;

sealed partial class Sound {
    // Exercise the actual PCM callback, without opening any device.
    internal static void VerifyVoiceChanges(int[][] presets){
        Settings Preset(int mode){
            var p=presets[mode];
            return new Settings(p[0],p[1]/100d,p[2]/100d,p[3]/10d,p[4]/100d,
                .005,.04,1,76,12480,0,0,false,false,false,false,false,
                new Tone(new double[10],0,0,0,false,mode,null,0,false));
        }
        var bytes=new byte[960];
        var input=new WaveInEventArgs(bytes,bytes.Length);
        void Fill(int block,double amplitude){
            for(int i=0;i<480;i++)
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(2*i),
                    (short)(32767*amplitude*Math.Sin(Math.Tau*173*(480*block+i)/48000)));
        }

        using(var tone=new Sound{local=true,State=Preset(0)}){
            double AtOneK(double gain){
                var gains=new double[10];gains[5]=gain;
                tone.State=tone.State with {T=tone.State.T with {Bands=gains}};
                for(int i=0;i<480;i++)BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(2*i),(short)(1000*Math.Sin(Math.Tau*i/48)));
                for(int n=0;n<10;n++)tone.ProcessLocked(input);
                if(tone.bands.Count!=(gain==0?0:1))throw new InvalidDataException("EQ bypass");
                return 10*Math.Log10(tone.TestOut.TakeLast(480).Average(x=>x*x));
            }
            double flat=AtOneK(0),boost=AtOneK(6.25),removed=AtOneK(0);
            if(Math.Abs(boost-flat-6.25)>.1||Math.Abs(removed-flat)>.01)
                throw new InvalidDataException($"EQ response: {flat}, {boost}, {removed}");
        }
        var sink=new BufferedWaveProvider(new WaveFormat(48000,16,2)){BufferDuration=TimeSpan.FromMilliseconds(80),DiscardOnBufferOverflow=true};
        using(var preview=new Sound{local=true,State=Preset(0),PreviewSink=sink}){
            for(int n=0;n<40;n++){
                if(n==20)preview.State=Preset(3);
                Fill(n,.22);preview.ProcessLocked(input);
                if(sink.BufferedBytes!=1920||preview.queue.BufferedBytes!=0||preview.TestIn.Count+preview.TestOut.Count!=0)
                    throw new InvalidDataException("Preview must stream one frame locally without recording");
                var pcm=new byte[1920];sink.Read(pcm,0,pcm.Length);
                if(!pcm.Any(v=>v!=0))throw new InvalidDataException("Silent preview");
            }
        }
        Array.Clear(bytes);
        foreach(int mode in new[]{7,11,34}){
            using var silent=new Sound{local=true,State=Preset(mode)};
            for(int n=0;n<100;n++)silent.ProcessLocked(input);
            if(silent.TestOut.Exists(x=>x!=0))throw new InvalidDataException("Noise on silence: "+mode);
        }
        int[] voices={0,1,2,3,0,4};
        foreach(bool smooth in new[]{true,false})
        foreach(int dwell in new[]{2,12})
        foreach(double level in new[]{.22,.9}){
            using var s=new Sound{local=true,Smooth=smooth,Safe=true};
            double step=0,energy=0,peak=0;
            float lastSample=0;
            for(int n=0;n<144;n++){
                if(n%dwell==0)s.State=Preset(voices[n/dwell%voices.Length]);
                Fill(n,level);
                s.ProcessLocked(input);
                for(int i=480*n;i<480*(n+1);i++){
                    float x=s.TestOut[i];
                    if(!float.IsFinite(x)||Math.Abs(x)>=1)throw new InvalidDataException("Clipped mic");
                    step=Math.Max(step,Math.Abs(x-lastSample));lastSample=x;
                    peak=Math.Max(peak,Math.Abs(x));energy+=x*x;
                }
            }
            Console.WriteLine($"Voice switches smooth={smooth} every={dwell*10}ms input={level} peak={peak:F5} step={step:F5}");
            if(step>(level<.5?.04:.17)||energy<s.TestOut.Count*.00025)
                throw new InvalidDataException("Voice transition: "+step);
        }

        // A low-level voiced phrase, followed by a quiet ending during the gate hold.
        using var phrase=new Sound{local=true,State=Preset(0) with{Gate=true}};
        for(int n=0;n<22;n++){
            Fill(n,n<14?.018:.002);
            phrase.ProcessLocked(input);
        }
        for(int i=14*480;i<phrase.TestIn.Count;i++)
            if(phrase.TestIn[i]!=phrase.TestOut[i])throw new InvalidDataException("Quiet syllable lost");

        using var autoPhrase=new Sound{local=true,State=Preset(0) with{Gate=true,Auto=true}};
        for(int n=0;n<22;n++){
            Fill(n,n<14?.018:.002);
            autoPhrase.ProcessLocked(input);
        }
        for(int i=14*480;i<phrase.TestOut.Count;i++)
            if(Math.Abs(autoPhrase.TestOut[i])+1e-6<Math.Abs(phrase.TestOut[i]))
                throw new InvalidDataException("Automatic gain lowered the quiet ending");

        // Automatic gain can mistake a steady fan for low speech on an adaptive gate.
        // It must not lift that background, yet a quiet trailing note must survive.
        double Fan(bool auto){
            using var run=new Sound{local=true,Adaptive=true,State=Preset(0) with{
                Auto=auto,Gate=true,Filter=true,Floor=.1}};
            var random=new Random(2121);
            for(int n=0;n<100;n++){
                for(int i=0;i<480;i++){
                    var x=.006*Math.Sin(Math.Tau*175*(n*480+i)/48000)+.004*(random.NextDouble()*2-1);
                    BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(2*i),(short)(x*32767));
                }
                run.ProcessLocked(input);
            }
            return Math.Sqrt(run.TestOut.Skip(24000).Average(x=>x*(double)x));
        }
        if(Fan(true)>Fan(false)*1.12)
            throw new InvalidDataException("Automatic gain amplifies room noise");

        // Read the exact bytes supplied to cable and headphone players.
        var phones=new BufferedWaveProvider(new WaveFormat(48000,16,2));
        using var live=new Sound{State=Preset(0),Headset=phones,Monitor=true};
        var track=new PlayItem{Clip=new VoxWindow.Clip(),Gain=1};
        var pad=new float[480*6];Array.Fill(pad,.125f);
        using var wav=new RawSourceWaveStream(new MemoryStream(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pad.AsSpan()).ToArray()),WaveFormat.CreateIeeeFloatWaveFormat(48000,1));
        track.Pump(wav.ToSampleProvider(),()=>true);
        live.Playing=new MixGroup(track,null);
        var cable=new byte[1920];var localBytes=new byte[1920];
        for(int n=0;n<6;n++){
            if(n==2){live.DetachMonitor();phones.ClearBuffer();}
            if(n==5){live.Headset=phones;live.Monitor=false;}
            Fill(n,.22);live.Process(null,input);
            if(live.queue.BufferedBytes!=1920||live.Overruns!=0)throw new InvalidDataException("Cable block");
            live.queue.Read(cable,0,1920);
            if(phones.BufferedBytes!=(n<2||n==5?1920:0))throw new InvalidDataException("Monitor leak");
            phones.Read(localBytes,0,1920);
            for(int i=0;i<480;i++){
                int sum=(int)((BitConverter.ToInt16(bytes,2*i)/32768d+.125)*32767);
                for(int ch=0;ch<2;ch++){
                    int pos=4*i+2*ch;
                    if(BitConverter.ToInt16(cable,pos)!=sum||
                       BitConverter.ToInt16(localBytes,pos)!=(n<2?sum:n==5?4095:0))
                        throw new InvalidDataException("Mic or pad routing");
                }
            }
        }
    }
}
