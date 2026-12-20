using System.IO;
using System.Windows;
using System.Threading.Tasks;
using NAudio.Wave;
sealed partial class Sound {
    public volatile bool Adaptive,Ducking;
    public volatile float Foldback=1,ActualThreshold;
    public volatile int Overruns;
    double noiseEstimate=.00035,duckGain=1;
    short[] memory;
    int memoryIndex,memoryCount;
    public void SetMemory(bool enabled,int seconds=30){
        lock(sync){
            if(enabled&&memory?.Length!=48000*seconds){memory=new short[48000*seconds];memoryIndex=memoryCount=0;}
            if(!enabled){memory=null;memoryIndex=memoryCount=0;}
        }
    }
    public short[] Snapshot(){
        lock(sync){
            if(memory==null||memoryCount==0)return Array.Empty<short>();
            var result=new short[memoryCount];
            int start=(memoryIndex-memoryCount+memory.Length)%memory.Length;
            int n=Math.Min(memoryCount,memory.Length-start);
            Array.Copy(memory,start,result,0,n);
            Array.Copy(memory,0,result,n,memoryCount-n);
            return result;
        }
    }
    double NoiseThreshold(float[] samples,Settings s){
        if(!Adaptive||!s.Gate)return s.Threshold;
        double energy=0;
        for(int i=0;i<samples.Length;i++)energy+=samples[i]*samples[i];
        double rms=Math.Sqrt(energy/Math.Max(samples.Length,1));
        if(rms<s.Threshold*.88&&hold==0){
            double factor=rms<noiseEstimate ? .035 : .006;
            noiseEstimate+=factor*(Math.Min(rms,s.Threshold*.7)-noiseEstimate);
        }
        return Math.Clamp(noiseEstimate*3.1,s.Threshold*.62,s.Threshold*1.85);
    }
}
public partial class VoxWindow {
    bool savingReplay;
    async void ReplayClick(object sender,RoutedEventArgs e){
        if(savingReplay)return;
        var samples=audio?.Snapshot();
        if(samples==null||samples.Length==0){
            Status.Text=ReplayInfo.Text="Включи запись фрагмента и передачу голоса.";return;
        }
        savingReplay=true;
        try{
            var name="Мой голос "+DateTime.Now.ToString("dd.MM HH-mm-ss");
            var dir=Path.Combine(Path.GetDirectoryName(path),"Sounds");
            string file=Path.Combine(dir,Guid.NewGuid().ToString("N")+".wav");
            await Task.Run(()=>{
                Directory.CreateDirectory(dir);
                using var writer=new WaveFileWriter(file,new WaveFormat(48000,16,1));
                var bytes=new byte[samples.Length*2];Buffer.BlockCopy(samples,0,bytes,0,bytes.Length);
                writer.Write(bytes,0,bytes.Length);
            });
            if(quitSix)return;
            var clip=new Clip{Name=name,FileName=file,Folder="Мои записи"};
            clips.Insert(0,clip);RefreshFolders();RenderPads();SavePrefs();
            if(savedOK){
                Status.Text=ReplayInfo.Text=$"В саундпаде • {samples.Length/48000d:0.0} с";
                if(sender is System.Windows.Controls.Button&&screenId==5&&deskIndex==2){
                    pickedClip=clip;SetDesk(3);
                }
            }
        }catch(Exception ex){Status.Text=ReplayInfo.Text=ex.Message;}
        finally{savingReplay=false;}
    }
}
