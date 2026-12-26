using NAudio.Wave;
using System.IO;
using System.Buffers.Binary;

// Invoked by release CI with synthetic audio only. No audio devices or user settings.
sealed partial class Sound {
    internal static void VerifyBuses(){
        CableRoute.Verify();
        foreach(bool quiet in new[]{false,true})
        foreach(bool music in new[]{false,true})
        foreach(int size in new[]{480,960}){
            var bands=new double[10];bands[4]=6;bands[6]=-4;
            var tone=new Tone(bands,.7,.4,.5,true,3,new Layer(6,5,.3,.2,1.3,1),.3,false);
            var cfg=new Settings(-4,.65,.25,1.5,.22,.003,.1,1.8,58,2100,.4,.2,true,true,true,true,false,tone);
            using var mic=new Sound{local=true,State=cfg,Match=true,Shout=true};
            using var mix=new Sound{local=true,State=cfg,Match=true,Shout=true};
            mic.SetTalk(quiet);mix.SetTalk(quiet);
            var clip=new VoxWindow.Clip{Music=music};
            var track=new PlayItem{Clip=clip,Gain=1};
            const int blocks=24;
            var source=new float[blocks*size];
            for(int i=0;i<source.Length;i++)source[i]=(float)((quiet?.93:.035)*Math.Sin(i*.17));
            using var wav=new RawSourceWaveStream(new MemoryStream(System.Runtime.InteropServices.MemoryMarshal.AsBytes(source.AsSpan()).ToArray()),WaveFormat.CreateIeeeFloatWaveFormat(48000,1));
            track.Pump(wav.ToSampleProvider(),()=>true);
            mix.Playing=new MixGroup(track,null);
            var bytes=new byte[size*2];
            for(int k=0;k<blocks;k++){
                if(k==8)mic.State=mix.State=cfg with{Pitch=7,Robot=.1,Echo=.7};
                if(k==16)mic.State=mix.State=cfg with{Dry=true};
                for(int i=0;i<size;i++)BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(2*i),(short)(3800*Math.Sin(.04*(size*k+i))));
                var e=new WaveInEventArgs(bytes,bytes.Length);
                mic.ProcessLocked(e);mix.ProcessLocked(e);
            }
            if(!quiet&&(mic.NoModel||mix.NoModel))throw new InvalidDataException("RNNoise unavailable");
            if(mix.TestOut.Count!=source.Length||!track.Finished)throw new InvalidDataException("Frame count");
            for(int i=0;i<source.Length;i++){
                float expect=Math.Clamp(mic.TestOut[i]+source[i],-1,1);
                if(!float.IsFinite(mix.TestOut[i])||Math.Abs(mix.TestOut[i]-expect)>1e-5)
                    throw new InvalidDataException("Soundboard isolation failed at "+i);
            }
        }
    }
}
