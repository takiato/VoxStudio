using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

public partial class VoxWindow {
    sealed class CutProvider:ISampleProvider {
        readonly WaveStream source;
        readonly double start;
        readonly bool loop;
        readonly float level;
        readonly long length;
        readonly int rate;
        long remaining;
        readonly long fade;
        public long Length=>length;
        public long Played=>length-System.Threading.Interlocked.Read(ref remaining);
        ISampleProvider reader;
        public WaveFormat WaveFormat{get;}=NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000,1);
        readonly bool balance;
        double energy=.02,adjust=1;
        public CutProvider(WaveStream stream,Clip clip,bool balance=false,int fadeMs=0,double from=0,bool once=false){
            this.balance=balance;
            source=stream;loop=clip.Loop&&!once;level=clip.Level?(float)Math.Clamp(clip.Normalize,.01,4):1;
            start=Math.Clamp(clip.Start,0,99.9)/100;
            double end=Math.Clamp(clip.End/100,start+.0001,1);
            double speed=Math.Clamp(clip.Speed,50,200)/100;
            rate=(int)Math.Round(48000/speed);
            length=Math.Max(1,(long)Math.Round(stream.TotalTime.TotalSeconds*rate*(end-start)));
            fade=Math.Min(length/2,Math.Clamp(fadeMs,0,3000)*48L);
            Rewind(Math.Clamp(from,0,.999));
        }
        void Rewind(double fraction=0){
            long skip=(long)(fraction*length);
            long offset=(long)(source.Length*start+skip*(double)source.WaveFormat.AverageBytesPerSecond/rate);
            if(offset!=0||source.Position!=0)source.Position=offset-offset%source.WaveFormat.BlockAlign;
            reader=ConvertAudio(source);
            if(rate!=48000)reader=new WdlResamplingSampleProvider(reader,rate);
            remaining=length-skip;
        }
        public int Read(float[] buffer,int offset,int count){
            int done=0;bool restarted=false;
            while(done<count){
                int n=remaining>0?reader.Read(buffer,offset+done,(int)Math.Min(remaining,count-done)):0;
                if(n<=0){
                    if(!loop||restarted||length<240)break;
                    Rewind();restarted=true;continue;
                }
                restarted=false;
                if(balance){
                    for(int j=offset+done;j<offset+done+n;j++){
                        double x=buffer[j]*level;
                        energy+=(x*x-energy)*.00035;
                        if((j&63)==0){
                            double target=energy<.00002?1:Math.Clamp(.13/Math.Sqrt(energy),.16,2.5);
                            adjust+=(target-adjust)*(target<adjust ? .18:.012);
                        }
                        buffer[j]=(float)Math.Clamp(x*adjust,-.83,.83);
                    }
                }else if(level!=1)for(int j=offset+done;j<offset+done+n;j++)buffer[j]*=level;
                if(fade>0)for(int j=0;j<n;j++){
                    long edge=Math.Min(length-remaining+j,remaining-j-1);
                    if(edge<fade)buffer[offset+done+j]*=(float)edge/fade;
                }
                remaining-=n;done+=n;
            }
            return done;
        }
    }
    bool repaintFolder,editing,plotReady;
    double clipSeconds;
    float clipPeak;
    Clip editingClip;
    Clip[] editorRows=Array.Empty<Clip>();
    CancellationTokenSource analysisRun;
    readonly Border[] waveBars=new Border[85];
    void SetupClipEditor(){
        for(int i=0;i<waveBars.Length;i++){
            var bar=waveBars[i]=new Border{Width=3.2,Height=4,CornerRadius=new CornerRadius(2),Background=Paint("#484450")};
            Canvas.SetLeft(bar,2+5d*i);Canvas.SetTop(bar,41);SoundPlot.Children.Add(bar);
        }
        CutStart.ValueChanged+=(_,_)=>{if(!editing){if(CutStart.Value>=CutEnd.Value)CutStart.Value=Math.Max(0,CutEnd.Value-.1);ShowCut();}};
        CutEnd.ValueChanged+=(_,_)=>{if(!editing){if(CutEnd.Value<=CutStart.Value)CutEnd.Value=Math.Min(100,CutStart.Value+.1);ShowCut();}};
        ClipSpeed.ValueChanged+=(_,_)=>{if(!editing)ShowCut();};
        Board.AllowDrop=true;
        Board.PreviewDragOver+=(_,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        Board.Drop+=(_,e)=>{
            if(e.Data.GetData(DataFormats.FileDrop) is not string[] paths)return;
            var files=paths.Where(f=>File.Exists(f)&&new[]{".wav",".mp3",".ogg",".oga",".m4a"}.Contains(Path.GetExtension(f).ToLowerInvariant())).ToArray();
            if(files.Length==0){Status.Text="Перетащи аудиофайлы.";return;}
            foreach(string f in files)clips.Insert(0,pickedClip=new Clip{Name=Path.GetFileNameWithoutExtension(f),FileName=f});
            ShelfView(null,null);SavePrefs();Status.Text="Добавлено звуков • "+files.Length;e.Handled=true;
        };
    }
    void RefreshFolders(bool reset=false){
        string old=reset?null:FolderFilter.SelectedItem as string;
        repaintFolder=true;
        var data=clips.Select(c=>c.Folder).Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct().OrderBy(x=>x)
            .Select(x=>"Папка • "+x).Prepend("Недавние").Prepend("Все папки").ToArray();
        FolderFilter.ItemsSource=data;
        FolderFilter.SelectedIndex=Math.Max(0,Array.IndexOf(data,old));repaintFolder=false;
    }
    void FolderChanged(object sender,SelectionChangedEventArgs e){
        if(repaintFolder||web||prefs?.Ex?.Studio==null)return;
        page=0;RenderPads();
    }
    IEnumerable<Clip> FolderItems(){
        if(FolderFilter.SelectedIndex==1)return clips.Where(c=>six.History.Contains(c.Id)).OrderBy(c=>six.History.IndexOf(c.Id));
        if(FolderFilter.SelectedIndex>=2)return clips.Where(c=>"Папка • "+c.Folder==(string)FolderFilter.SelectedItem);
        return clips;
    }
    void RememberSound(Clip c){
        six.History.Remove(c.Id);six.History.Insert(0,c.Id);
        if(six.History.Count>32)six.History.RemoveRange(32,six.History.Count-32);
    }
    void OpenClipEditor(object sender,RoutedEventArgs e){deskIndex=3;Go(5);}
    void RefreshEditor(){
        editing=true;editorRows=clips.ToArray();
        EditItem.ItemsSource=editorRows.Select(c=>c.Name).ToArray();
        EditItem.SelectedIndex=editorRows.Length==0?-1:Math.Max(0,Array.IndexOf(editorRows,pickedClip));
        editing=false;EditChanged(null,null);
    }
    void FillEdit(Clip c){
        editing=true;
        CutStart.Value=c.Start;CutEnd.Value=c.End;ClipSpeed.Value=c.Speed;
        FolderName.Text=c.Folder??"";RepeatClip.IsChecked=c.Loop;LevelClip.IsChecked=c.Level;
        editing=false;ShowCut();
    }
    void ShowCut(){
        CutStartText.Text=$"{clipSeconds*CutStart.Value/100:0.00} с";
        CutEndText.Text=$"{clipSeconds*CutEnd.Value/100:0.00} с";
        ClipSpeedText.Text=ClipSpeed.Value+" %";
        var selected=Paint("#B093FF");var idle=Paint("#4A455F");
        for(int i=0;i<waveBars.Length;i++){
            double value=100d*(i+.5)/waveBars.Length;
            waveBars[i].Background=value>=CutStart.Value&&value<=CutEnd.Value?selected:idle;
        }
        if(plotReady)PlotInfo.Text=$"Фрагмент • {clipSeconds*(CutEnd.Value-CutStart.Value)/ClipSpeed.Value:0.00} с";
    }
    async void EditChanged(object sender,SelectionChangedEventArgs e){
        if(editing||EditItem==null)return;
        analysisRun?.Cancel();plotReady=false;clipSeconds=0;clipPeak=0;
        EditInfo.Text="";
        foreach(var bar in waveBars){bar.Height=4;Canvas.SetTop(bar,41);}
        int index=EditItem.SelectedIndex;
        editingClip=index>=0&&index<editorRows.Length?editorRows[index]:null;
        if(editingClip==null){PlotInfo.Text="Сначала добавь звук.";return;}
        var c=editingClip;FillEdit(c);
        PlotInfo.Text="Строю волну…";
        using var run=new CancellationTokenSource();analysisRun=run;
        try{
            var bins=new float[waveBars.Length];double seconds=0;
            await Task.Run(()=>{
                using var file=OpenTrack(c);
                seconds=file.TotalTime.TotalSeconds;
                if(seconds<=0||!double.IsFinite(seconds))throw new InvalidDataException("Не удалось определить длительность.");
                var src=ConvertAudio(file);var buffer=new float[8192];
                long samples=0;
                while(true){
                    run.Token.ThrowIfCancellationRequested();
                    int n=src.Read(buffer,0,buffer.Length);if(n==0)break;
                    for(int i=0;i<n;i++){
                        int bin=Math.Min(bins.Length-1,(int)((samples+i)*bins.Length/(seconds*48000)));
                        bins[bin]=Math.Max(bins[bin],Math.Abs(buffer[i]));
                    }
                    samples+=n;
                }
            },run.Token);
            if(run.IsCancellationRequested||analysisRun!=run||quitSix)return;
            clipSeconds=seconds;clipPeak=bins.Max();plotReady=true;
            c.Peaks=Enumerable.Range(0,34).Select(i=>(byte)(3+20*bins[i*bins.Length/34]/Math.Max(.001f,clipPeak))).ToArray();
            for(int i=0;i<bins.Length;i++){
                double h=4+76*bins[i]/Math.Max(.001f,clipPeak);
                waveBars[i].Height=h;Canvas.SetTop(waveBars[i],43-h/2);
            }
            ShowCut();
        }catch(OperationCanceledException){}catch(Exception ex){if(analysisRun==run)PlotInfo.Text=ex.Message;}
        finally{if(analysisRun==run)analysisRun=null;}
    }
    bool Draft(Clip target){
        if(!plotReady||editingClip==null){EditInfo.Text="Дождись загрузки звука.";return false;}
        if(CutEnd.Value<=CutStart.Value){EditInfo.Text="Конец должен быть позже начала.";return false;}
        if(RepeatClip.IsChecked==true&&clipSeconds*(CutEnd.Value-CutStart.Value)/ClipSpeed.Value<.05){
            EditInfo.Text="Для повтора выбери хотя бы 0,05 с.";return false;
        }
        target.Start=CutStart.Value;target.End=CutEnd.Value;target.Speed=ClipSpeed.Value;target.Loop=RepeatClip.IsChecked==true;
        target.Level=LevelClip.IsChecked==true;target.Normalize=clipPeak>.0001?Math.Min(4,.82/clipPeak):1;
        target.Folder=FolderName.Text.Trim();return true;
    }
    void EditSave(object s,RoutedEventArgs e){
        if(!Draft(editingClip))return;
        RefreshFolders();RenderPads();SavePrefs();EditInfo.Text=savedOK?"Изменения сохранены в библиотеке.":"Не удалось сохранить.";
    }
    void EditReset(object s,RoutedEventArgs e){if(editingClip!=null)FillEdit(new Clip{Folder=editingClip.Folder});}
    void EditPlay(object s,RoutedEventArgs e){
        if(BlockPreview())return;
        var settings=new Clip();if(!Draft(settings))return;
        try{Silence(null,null);playingClip=editingClip;Listen(OpenTrack(editingClip),LocalVolume(editingClip),settings);}
        catch(Exception ex){StopPreview();EditInfo.Text=ex.Message;}
    }
}