using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NAudio.CoreAudioApi;
using Microsoft.Win32;

sealed class MixGroup {
    public readonly PlayItem[] Tracks;
    public volatile bool Paused;
    public float[] Music=Array.Empty<float>();
    public MixGroup(PlayItem first,MixGroup previous){
        Tracks=previous==null?new[]{first}:previous.Tracks.Where(p=>!p.Finished).Prepend(first).ToArray();
    }
    public bool Done {get{foreach(var item in Tracks)if(!item.Finished)return false;return true;}}
    public int Mix(float[] dest){
        if(Paused)return 0;
        if(Music.Length!=dest.Length)Music=new float[dest.Length];
        Array.Clear(Music);Array.Clear(dest);
        int n=0;
        foreach(var item in Tracks)n=Math.Max(n,item.Take(item.Clip.Music?Music:dest));
        return n;
    }
}
sealed class PlayItem {
    public VoxWindow.Clip Clip;
    public volatile float Gain;
    public volatile bool Canceled;
    public bool Finished=>Canceled||Done&&read==write;
    readonly float[] buf=new float[131072];
    volatile int read,write;
    readonly System.Threading.ManualResetEventSlim room=new(true,0);
    volatile bool waiting;
    public bool Loop;
    public long Position;
    public long Length;
    public double Progress=>Length<=0?0:Math.Clamp((double)(Loop?System.Threading.Interlocked.Read(ref Position)%Length:System.Threading.Interlocked.Read(ref Position))/Length,0,1);
    public volatile bool Done;
    public volatile int TailFrames;
    public int Take(float[] dest){
        if(Canceled)return 0;
        int n=Math.Min(write-read,dest.Length),pos=read;
        float gain=Gain;
        int fade=TailFrames;
        if(fade>0)n=Math.Min(n,fade);
        for(int i=0;i<n;i++)dest[i]+=buf[(int)((uint)(pos+i)%buf.Length)]*gain*(fade>0?(fade-i)/7200f:1f);
        if(fade>0){TailFrames=fade-n;if(n>=fade)Canceled=true;}
        read+=n;
        if(n>0)System.Threading.Interlocked.Add(ref Position,n);
        if(waiting&&write-read<buf.Length/2)room.Set();
        return n;
    }
    public void Pump(ISampleProvider input,Func<bool> alive){
        float[] tmp=new float[4096];
        while(!Canceled&&alive()){
            if(write-read>buf.Length-tmp.Length){
                room.Reset();waiting=true;
                try{while(write-read>buf.Length/2&&!Canceled&&alive())room.Wait(250);}
                finally{waiting=false;}
                continue;
            }
            int n=input.Read(tmp,0,tmp.Length);
            if(n==0)break;
            for(int i=0;i<n;i++)buf[(int)((uint)(write+i)%buf.Length)]=tmp[i];
            write+=n;
        }
        Done=true;
    }
}
public partial class VoxWindow {
    public new class Clip{
        public string Id {get;set;}=Guid.NewGuid().ToString("N");
        public string Name {get;set;}="";
        public string Tint {get;set;}
        public string FileName {get;set;}="";
        public string Source {get;set;}="";
        public string License {get;set;}="";
        public string Url {get;set;}="";
        public string Cover {get;set;}="";
        public int ToneId {get;set;}=-1;
        public bool Hold {get;set;}
        public bool Star {get;set;}
        public bool Music {get;set;}
        public int Volume {get;set;}=75;
        public string Folder {get;set;}="";
        public byte[] Peaks {get;set;}
        public double Start {get;set;}
        public double End {get;set;}=100;
        public double Speed {get;set;}=100;
        public double Normalize {get;set;}=1;
        public bool Loop {get;set;}
        public bool Level {get;set;}
    }
    readonly BufferedWaveProvider headQueue=new(new WaveFormat(48000,16,2)){BufferDuration=TimeSpan.FromMilliseconds(170),DiscardOnBufferOverflow=true};
    WaveOutEvent headset,preview;
    IDisposable opened;
    VolumeSampleProvider listening;
    volatile int generation;
    int page,filter;
    bool web,painting;
    string search="";
    Clip pickedClip,playingClip,airSelection;
    List<Clip> clips=>prefs.Ex.Clips;
    List<Clip> online=new();
    static readonly string[] demo={"Импульс","Аркада","Кристалл","Радар","Космос","Орбита","Монета","Аврора","Финиш"};
    void InitPads(){
        if(!prefs.Ex.Seeded){
            for(int i=0;i<demo.Length;i++)clips.Add(new Clip{Name=demo[i],ToneId=i,Music=i is 4 or 7});
            prefs.Ex.Seeded=true;
        }
        ClipVolume.ValueChanged+=(_,_)=>{
            if(painting||pickedClip==null)return;
            pickedClip.Volume=(int)ClipVolume.Value;
            if(audio?.Playing is MixGroup group)foreach(var part in group.Tracks)if(part.Clip==pickedClip)part.Gain=pickedClip.Volume/100f;
            if(playingClip==pickedClip){
                if(listening!=null)listening.Volume=LocalVolume(pickedClip);
            }
        };
        pickedClip=clips.FirstOrDefault();RefreshFolders();RenderPads();
        var warm=clips.Where(c=>c.Star||six.History.Contains(c.Id)).Where(c=>c.ToneId>=0&&c.ToneId<demo.Length).Take(4).Select(c=>c.ToneId).ToArray();
        if(!verification&&warm.Length>0)_=Task.Run(()=>{foreach(int id in warm)tones.GetOrAdd(id,MakeTone);});
    }
    readonly Dictionary<Clip,(Button Tile,Brush Stroke)> visibleTiles=new();
    void RenderPads(){
        FolderFilter.Visibility=web?Visibility.Collapsed:Visibility.Visible;
        var items=web?online:FolderItems().Where(c=>(filter==0||filter==1&&c.Star||filter==2&&c.Music||filter==3&&!c.Music)
            &&c.Name.Contains(search,StringComparison.OrdinalIgnoreCase)).ToList();
        for(int f=0;f<Filters.Children.Count;f++){
            SelectTab((Button)Filters.Children[f],f==filter);
        }
        int total=Math.Max(1,(items.Count+8)/9);
        page=Math.Clamp(page,0,total-1);
        var visible=items.Skip(page*9).Take(9).ToList();
        if(!visible.Contains(pickedClip))pickedClip=visible.FirstOrDefault();
        ListenClip.IsEnabled=!LocalOff&&pickedClip!=null;
        AirClip.IsEnabled=StarButton.IsEnabled=LocalTools.IsEnabled=ClipVolume.IsEnabled=pickedClip!=null;
        visibleTiles.Clear();Tiles.Children.Clear();
        PadEmpty.Text=items.Count==0?(web?"Введи запрос, например piano или applause, и нажми «Найти».":"Здесь пока нет звуков. Добавь файл или измени фильтр."):"";
        PadInfo.Text=total>1?$"Страница {page+1} из {total}":$"В списке: {items.Count}";
        Filters.Visibility=LocalTools.Visibility=StarButton.Visibility=web?Visibility.Collapsed:Visibility.Visible;
        OnlineTools.Visibility=WebNote.Visibility=web?Visibility.Visible:Visibility.Collapsed;
        SelectTab(WebButton,web);SelectTab(ShelfButton,!web);
        int i=0;
        foreach(var item in visible){
            i++;
            var (color,face)=CardColors(item);
            var stack=new StackPanel{Width=174};
            var top=new DockPanel();
            top.Children.Add(new TextBlock{Text=(item.Star?"★  ":"")+(web?"COMMONS":item.Music?"МУЗЫКА":"ЭФФЕКТ"),Foreground=Paint(color),FontSize=12,FontWeight=FontWeights.Bold});
            top.Children.Add(new TextBlock{Text=web?"↗":"",Foreground=Paint(color),HorizontalAlignment=HorizontalAlignment.Right});
            stack.Children.Add(top);
            stack.Children.Add(new TextBlock{Text=item.Name,FontWeight=FontWeights.SemiBold,FontSize=16,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,6,0,8)});
            var bars=new StackPanel{Orientation=Orientation.Horizontal,Height=24};
            var r=new Random(i*72);var ink=Paint(color);
            for(int j=0;j<34;j++)bars.Children.Add(new System.Windows.Shapes.Rectangle{Width=3,Height=item.Peaks?.Length==34?Math.Clamp((int)item.Peaks[j],3,23):3+r.Next(20),Fill=ink,RadiusX=2,RadiusY=2,Margin=new Thickness(0,0,2,0),Opacity=.75});
            stack.Children.Add(bars);
            var bt=new Button{Style=(Style)FindResource("VoxButton"),Content=stack,ToolTip=item.Name,Margin=new Thickness(5),Padding=new Thickness(9,3,9,3),Background=face,BorderBrush=item==pickedClip?Paint(color):Paint("#333340")};
            if(Photo(item.Cover) is ImageSource pic){
                var art=new DrawingGroup();
                var rect=new Rect(0,0,200,112);
                using(var ctx=art.Open()){
                    ctx.DrawRectangle(face,null,rect);
                    ctx.DrawRectangle(new ImageBrush(pic){Stretch=Stretch.UniformToFill,Opacity=.28},null,rect);
                }
                bt.Background=new DrawingBrush(art);
            }
            if(!web)bt.PreviewMouseRightButtonUp+=(_,args)=>{args.Handled=true;pickedClip=item;ShowSelection();PickCardColor(null,null);};
            visibleTiles[item]=(bt,Paint(color));
            bt.Click+=(_,_)=>{
                pickedClip=item;ShowSelection();
                if(!web)TriggerClip(item);else CancelAudition();
            };
            if(web)Tiles.Children.Add(bt);else {bt.Tag=item;if(FolderFilter.SelectedIndex!=1)EnableSwap(bt,Tiles,SwapSounds);Tiles.Children.Add(BindableTile(bt,item));}
        }
        ShowSelection();
    }
    static readonly Brush IdleTile=Paint("#333340");
    void ShowSelection(){
        foreach(var t in visibleTiles)t.Value.Tile.BorderBrush=t.Key==pickedClip?t.Value.Stroke:IdleTile;
        if(pickedClip!=null&&!web)CardSwatch.Fill=Paint(CardColors(pickedClip).ink);
        painting=true;ClipTitle.Text=pickedClip?.Name??"Выбери звук";ClipTitle.ToolTip=ClipTitle.Text;
        ClipVolume.Maximum=web?100:150;ClipVolume.Value=pickedClip?.Volume??(web?20:75);SelectTab(StarButton,pickedClip?.Star==true);
        StarButton.ToolTip=pickedClip?.Star==true?"Убрать из избранного":"Добавить в избранное";
        GroupClip.Content=pickedClip?.Music==true?"Музыка":"Эффекты";
        Credits.Text=pickedClip?.License??"";
        AirClip.Content=web?"В библиотеку":"В эфир";
        SourceLink.Visibility=string.IsNullOrEmpty(pickedClip?.Source)?Visibility.Collapsed:Visibility.Visible;
        painting=false;BindLabels();UpdatePlayback();
    }
    void ShelfView(object s,RoutedEventArgs e){if(web)CancelAudition();web=false;RefreshFolders(true);page=filter=0;search=Query.Text="";RenderPads();}
    void WebView(object s,RoutedEventArgs e){CancelAudition();web=true;page=0;Query.Clear();RenderPads();Query.Focus();}
    void FilterPad(object s,RoutedEventArgs e){filter=TagInt(s);page=0;RenderPads();}
    void PadBack(object s,RoutedEventArgs e){page--;RenderPads();}
    void PadForward(object s,RoutedEventArgs e){page++;RenderPads();}
    void FavoritePad(object s,RoutedEventArgs e){if(pickedClip!=null){pickedClip.Star=!pickedClip.Star;PinOrder(true,pickedClip.Id,pickedClip.Star);wheelPages[1]=0;RenderPads();SavePrefs();}}
    void ChangeGroup(object s,RoutedEventArgs e){if(pickedClip!=null){pickedClip.Music=!pickedClip.Music;RenderPads();SavePrefs();}}
    void CoverPad(object s,RoutedEventArgs e){if(pickedClip!=null&&PickPhoto() is string file){pickedClip.Cover=file;RenderPads();SavePrefs();}}
    void DeletePad(object s,RoutedEventArgs e){
        if(pickedClip!=null&&Confirm("Убрать звук?",pickedClip.Name,"Исходный файл останется на диске.","Убрать")){
            if(playingClip==pickedClip||audio?.Playing?.Tracks.Any(p=>p.Clip==pickedClip)==true)Silence(null,null);RemoveBinding("p"+pickedClip.Id);comm.ClipOrder.Remove(pickedClip.Id);six.History.Remove(pickedClip.Id);clips.Remove(pickedClip);RefreshFolders();RenderPads();SavePrefs();
        }
    }
    void AddClips(object s,RoutedEventArgs e){
        var dlg=new OpenFileDialog{Multiselect=true,Filter="Аудио|*.wav;*.mp3;*.ogg;*.oga;*.m4a"};
        if(dlg.ShowDialog(this)!=true)return;
        ImportLocal(dlg.FileNames);
    }
    int HeadDevice(){
        using var list=new MMDeviceEnumerator();
        using var endpoint=list.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
        for(int i=0;i<WaveOut.DeviceCount;i++){
            string name=WaveOut.GetCapabilities(i).ProductName;
            if(name.Length>0&&!name.Contains("CABLE",StringComparison.OrdinalIgnoreCase)&&endpoint.FriendlyName.StartsWith(name,StringComparison.OrdinalIgnoreCase))return i;
        }
        throw new InvalidOperationException("Выбери наушники устройством вывода Windows, затем повтори.");
    }
    void EnsureHeadphones(){
        if(LocalOff)return;
        if(headset!=null&&headset.PlaybackState==PlaybackState.Playing)return;
        headset?.Dispose();headset=null;
        try{headset=new WaveOutEvent{DeviceNumber=HeadDevice(),DesiredLatency=55};headset.Init(headQueue);headset.Play();}
        catch(Exception ex){headset?.Dispose();headset=null;Status.Text=ex.Message;}
    }
    void StopPreview(){previewCut=null;preview?.Dispose();preview=null;opened?.Dispose();opened=null;listening=null;}
    bool loadingPreview,waitPaused;
    System.Threading.CancellationTokenSource audition;
    void UpdatePlayback(){
        bool paused=waitPaused||preview?.PlaybackState==PlaybackState.Paused||audio?.Playing?.Paused==true;
        PauseButton.Content=paused?"Продолжить":"Пауза";
        PauseButton.IsEnabled=loadingPreview||audio?.Playing!=null||preview?.PlaybackState is PlaybackState.Playing or PlaybackState.Paused;
        string title=(playingClip?.Name??"");
        if(audio?.Playing is MixGroup mix)title=string.Join(" + ",mix.Tracks.Where(part=>!part.Finished).Select(part=>part.Clip.Name));
        PlayerNote.Text=loadingPreview?(paused?"Загрузка • запуск на паузе":"Загрузка… Нажми «Стоп» для отмены."):
            paused?"На паузе   ·   "+title:preview?.PlaybackState==PlaybackState.Playing?"В наушниках   ·   "+title:audio?.Playing!=null?"В эфире   ·   "+title:
            Sharing?"Демонстрация экрана • без прослушивания":web?"Выбери трек и нажми «Прослушать».":"В эфире звук слышат участники звонка.";
    }
    void PauseTrack(object s,RoutedEventArgs e){
        bool pause=!(waitPaused||preview?.PlaybackState==PlaybackState.Paused||audio?.Playing?.Paused==true);
        if(loadingPreview)waitPaused=pause;
        if(preview!=null){
            if(pause&&preview.PlaybackState==PlaybackState.Playing)preview.Pause();
            else if(!pause&&preview.PlaybackState==PlaybackState.Paused)preview.Play();
        }
        if(audio?.Playing is MixGroup current)current.Paused=pause;
        UpdatePlayback();
    }
    void CancelAudition(){
        previewRequest++;audition?.Cancel();audition=null;
        waitPaused=loadingPreview=false;StopPreview();UpdatePlayback();
    }
    void Silence(object s,RoutedEventArgs e)=>Silence(s,e,s is Button);
    void Silence(object s,RoutedEventArgs e,bool soft){
        if(!advancing)playlistRunning=false;
        if(soft&&Studio.Tail&&audio?.Playing is MixGroup m&&!m.Paused&&m.Tracks.Any(t=>t.Clip.Music&&!t.Finished)){
            foreach(var t in m.Tracks){if(!t.Clip.Music)t.Canceled=true;else if(t.TailFrames==0)t.TailFrames=7200;}
            CancelAudition();airSelection=null;playingClip=null;UpdatePlayback();return;
        }
        generation++;airSelection=null;if(audio!=null)audio.Playing=null;playingClip=null;headQueue.ClearBuffer();CancelAudition();if(s!=null)Status.Text="Саундпад остановлен.";
    }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int,byte[]> tones=new();
    static WaveStream OpenTrack(Clip c){
        if(c.ToneId>=0){
            if(c.ToneId>=demo.Length)throw new IOException("Файл недоступен. Добавь его заново.");
            return new RawSourceWaveStream(new MemoryStream(tones.GetOrAdd(c.ToneId,MakeTone),false),WaveFormat.CreateIeeeFloatWaveFormat(48000,1));
        }
        if(!File.Exists(c.FileName))throw new IOException("Файл недоступен. Добавь его заново.");
        return Path.GetExtension(c.FileName).ToLowerInvariant() is ".ogg" or ".oga"?new NAudio.Vorbis.VorbisWaveReader(c.FileName):new AudioFileReader(c.FileName);
    }
    static byte[] MakeTone(int id){
            double period=.09+.021*id;
            var frequencies=new[]{0,4,7,12,9,7}.Select(step=>(180+id*55)*Math.Pow(2,step/12d)).ToArray();
            var a=new float[48000*(id==4||id==7?4:1)];
            for(int i=0;i<a.Length;i++){
                double t=i/48000d,u=t%period;
                double f=frequencies[(int)(t/period)%6];
                a[i]=(float)(.44*Math.Sin(Math.Tau*f*u)*Math.Exp(-5*u/period)*Math.Min(1,u*300)*Math.Min(1,(a.Length-i)/800d));
            }
            return System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()).ToArray();
    }
    static WaveStream FloatStream(float[] a){
        var b=new byte[a.Length*4];Buffer.BlockCopy(a,0,b,0,b.Length);
        return new RawSourceWaveStream(new MemoryStream(b),WaveFormat.CreateIeeeFloatWaveFormat(48000,1));
    }
    static ISampleProvider ConvertAudio(WaveStream file){
        ISampleProvider src=file.ToSampleProvider();
        if(src.WaveFormat.Channels==2)src=new StereoToMonoSampleProvider(src);
        if(src.WaveFormat.Channels!=1)throw new InvalidDataException("Нужен моно или стереофайл.");
        return src.WaveFormat.SampleRate==48000?src:new WdlResamplingSampleProvider(src,48000);
    }
    void Listen(WaveStream file,float volume,Clip clip=null,double from=0){
        if(BlockPreview()){file.Dispose();return;}
        StopPreview();opened=file;
        listening=new VolumeSampleProvider(clip==null?ConvertAudio(file):(previewCut=new CutProvider(file,clip,comm.Level,Studio.FadeMs,from,advancing))){Volume=volume};
        preview=new WaveOutEvent{DeviceNumber=HeadDevice(),DesiredLatency=100};
        preview.Init(new SampleToWaveProvider16(listening));preview.Play();UpdatePlayback();
    }
    async void PreviewPad(object s,RoutedEventArgs e){
        if(BlockPreview())return;
        Clip c=pickedClip;if(c==null)return;
        Silence(null,null);int token=++previewRequest;
        using var cancel=new System.Threading.CancellationTokenSource();audition=cancel;loadingPreview=true;UpdatePlayback();
        try{
            if(web)await Fetch(c,cancel.Token);
            while(waitPaused&&token==previewRequest)await Task.Delay(75,cancel.Token);
            if(token!=previewRequest)return;
            playingClip=c;Listen(OpenTrack(c),LocalVolume(c),c);if(!web)RememberSound(c);
        }catch(OperationCanceledException)when(cancel.IsCancellationRequested){}
        catch(Exception ex){if(token==previewRequest){StopPreview();Status.Text=ex.Message;}}
        finally{if(token==previewRequest){loadingPreview=waitPaused=false;audition=null;UpdatePlayback();}}
    }
    int previewRequest;
    async void SendPad(object s,RoutedEventArgs e){
        var c=pickedClip;if(c==null)return;
        if(!web){PlayAir(c);return;}
        try{
            await Fetch(c);
            if(!clips.Contains(c))clips.Insert(0,c);
            pickedClip=c;ShelfView(null,null);SavePrefs();Status.Text="Сохранено • "+c.Name;
        }catch(Exception ex){Status.Text=ex.Message;}
    }
    async void PlayAir(Clip c,double from=0,bool replace=false){
        var engine=audio;
        if(engine==null){Status.Text="Сначала включи передачу на нижней панели.";return;}
        if(!advancing)playlistRunning=false;
        var previous=six.Layers&&!replace?audio.Playing:null;
        if(previous!=null&&previous.Tracks.Count(p=>!p.Finished)>=4){Status.Text="Уже звучат четыре трека.";return;}
        if(previous==null)Silence(null,null);else CancelAudition();
        RememberSound(c);EnsureHeadphones();int ticket=generation;
        var play=new PlayItem{Clip=c,Gain=c.Volume/100f};playingClip=c;airSelection=c;
        if(sceneChange&&sceneTrack==c)scenePart=play;
        engine.Playing=new MixGroup(play,previous);UpdatePlayback();
        bool balance=comm.Level,once=advancing;
        int fade=Studio.FadeMs;
        try{await Task.Run(()=>{
            using var src=OpenTrack(c);
            var cut=new CutProvider(src,c,balance,fade,from,once);
            play.Length=cut.Length;play.Position=cut.Played;play.Loop=c.Loop&&!once;
            play.Pump(cut,()=>ticket==generation);
        });}
        catch(Exception ex){LogIssue("pad-decode");play.Done=true;if(ticket==generation)Status.Text=ex.Message;}
    }
}

