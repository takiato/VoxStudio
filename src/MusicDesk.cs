using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NAudio.Wave;

public partial class VoxWindow {
    CutProvider previewCut;
    bool playlistRunning,playlistAir,advancing;
    string listName;
    readonly Queue<Clip> queueNext=new();
    readonly DispatcherTimer playerClock=new(){Interval=TimeSpan.FromMilliseconds(175)};
    void MusicEditor(){
        var l=leftPane;var r=rightPane;
        if(Studio.Lists.Count==0)Studio.Lists.Add("Мой плейлист",new());
        if(listName==null||!Studio.Lists.ContainsKey(listName))listName=Studio.Lists.Keys.First();
        var list=Studio.Lists[listName];
        list.RemoveAll(id=>!clips.Any(c=>c.Id==id));
        Heading(l,"Плейлисты");
        var namesList=Studio.Lists.Keys.ToArray();
        Add(l,SelectBox(namesList,Array.IndexOf(namesList,listName),i=>{listName=namesList[i];HubPage(2);}));
        var title=InputBox("","Название нового списка");
        Add(l,Row(InputFrame(title),ActionButton("+ Создать список",()=>{
            string t=title.Text.Trim();if(t.Length==0||Studio.Lists.ContainsKey(t)){HubInfo.Text="Введи новое название слева.";return;}
            Studio.Lists[t]=new();listName=t;HubPage(2);
        })));
        Add(l,Caption("Звуки из библиотеки"));
        var all=clips.ToArray();int selected=Math.Max(0,Array.IndexOf(all,pickedClip));
        Add(l,SelectBox(all.Select(c=>c.Name).ToArray(),selected,i=>selected=i));
        Add(l,Row(ActionButton("+ В очередь",()=>{if(all.Length>0){list.Add(all[selected].Id);HubPage(2);}}),
            ActionButton("Удалить список",()=>{if(Confirm("Удалить плейлист?",listName,"Звуки останутся в библиотеке.","Удалить")){Studio.Lists.Remove(listName);HubPage(2);}},"StopButton")));
        Add(l,Caption("Порядок воспроизведения   ·   "+list.Count));
        var entries=list.Select(id=>clips.First(c=>c.Id==id)).ToArray();
        int idx=0;
        Add(l,SelectBox(entries.Select((c,i)=>(i+1)+"   "+c.Name).ToArray(),0,i=>idx=i));
        Add(l,Row(ActionButton("Убрать трек",()=>{if(list.Count!=0){list.RemoveAt(idx);HubPage(2);}}),
            ActionButton("Начать отсюда",()=>StartQueue(entries.Skip(idx),false))));
        Add(l,ActionButton("Отправить очередь в эфир",()=>StartQueue(entries.Skip(idx),true),"AccentButton"));
        Heading(r,"Воспроизведение");
        transportLabel=Caption("");transportLabel.TextTrimming=TextTrimming.CharacterEllipsis;transportLabel.TextWrapping=TextWrapping.NoWrap;Add(r,transportLabel);
        seekBar=new Slider{Style=(Style)FindResource("VoxSlider"),Minimum=0,Maximum=100,Height=24,IsMoveToPointEnabled=true};
        seekBar.PreviewMouseLeftButtonDown+=(_,_)=>seeking=true;
        seekBar.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent,new System.Windows.Input.MouseButtonEventHandler((_,_)=>{
            if(seeking){seeking=false;Seek(seekBar.Value/100);}
        }),true);
        seekBar.LostMouseCapture+=(_,_)=>seeking=false;
        Add(r,seekBar);
        Add(r,Row(ActionButton("Пауза / пуск",()=>PauseTrack(null,null)),ActionButton("Дальше",()=>{if(playlistRunning)Advance();}),ActionButton("Стоп",()=>Silence(null,null,true),"StopButton")));
        RangeRow(r,"Громкость в эфире",0,150,Studio.Pad,x=>{Studio.Pad=x;SyncAudioOptions();});
        RangeRow(r,"У себя в наушниках",0,150,(int)six.Return,x=>PadReturn.Value=x);
        RangeRow(r,"Плавное начало и конец",0,3000,Studio.FadeMs,x=>Studio.FadeMs=x," мс");
        ToggleRow(r,"Приглушать музыку во время речи",six.Duck,on=>{DuckMusic.IsChecked=DuckMirror.IsChecked=six.Duck=on;SyncAudioOptions();});
        RangeRow(r,"Оставлять громкость музыки на уровне",0,100,Studio.Duck,x=>{Studio.Duck=x;SyncAudioOptions();});
        Add(r,Row(ActionButton("Повторить последний",()=>WheelAction("@repeat")),ActionButton("Случайный звук",()=>WheelAction("@sound"))));
        UpdateTransport();playerClock.Start();
        HubInfo.Text="«Начать отсюда» играет только в наушниках. В эфир очередь отправляется отдельной кнопкой.";
    }
    void StartQueue(IEnumerable<Clip> sequence,bool air){
        var items=sequence.ToArray();
        if(items.Length==0){HubInfo.Text="Сначала добавь звуки в очередь.";return;}
        if(air&&audio==null){HubInfo.Text="Сначала включи передачу микрофона.";return;}
        if(!air&&BlockPreview())return;
        queueNext.Clear();foreach(var c in items)queueNext.Enqueue(c);
        playlistRunning=true;playlistAir=air;Advance();playerClock.Start();
    }
    void Advance(){
        advancing=true;
        try{
            Silence(null,null);
            while(queueNext.Count>0){
                var clip=queueNext.Dequeue();
                if(!clips.Contains(clip))continue;
                if(playlistAir){if(audio==null)break;PlayAir(clip,0,true);}
                else{
                    if(LocalOff)break;
                    playingClip=clip;Listen(OpenTrack(clip),LocalVolume(clip),clip);RememberSound(clip);
                }
                return;
            }
            playlistRunning=false;
        }catch(Exception err){playlistRunning=false;Status.Text=err.Message;}
        finally{advancing=false;}
    }
    void Seek(double fraction){
        if(playingClip==null||loadingPreview||scenePrior!=null)return;
        var clip=playingClip;
        bool paused=preview?.PlaybackState==PlaybackState.Paused||audio?.Playing?.Paused==true;
        advancing=playlistRunning;
        try{
            if(previewCut!=null&&preview!=null)Listen(OpenTrack(clip),LocalVolume(clip),clip,fraction);
            else if(audio?.Playing?.Tracks.Length==1)PlayAir(clip,fraction,true);
            else return;
            if(paused)PauseTrack(null,null);
        }catch(Exception err){Status.Text=err.Message;}
        finally{advancing=false;}
    }
    void UpdateTransport(){
        if(playlistRunning&&(playlistAir?audio?.Playing==null:preview==null||preview.PlaybackState==PlaybackState.Stopped))Advance();
        if(!Hub.IsVisible||hubIndex!=2||seekBar==null){
            if(!playlistRunning)playerClock.Stop();return;
        }
        var play=audio?.Playing;
        bool previewing=previewCut!=null&&preview?.PlaybackState is PlaybackState.Playing or PlaybackState.Paused;
        var track=play?.Tracks.Length==1?play.Tracks[0]:null;
        double fraction=previewing?(double)previewCut.Played/previewCut.Length:track?.Progress??0;
        seekBar.IsEnabled=(previewing||track!=null)&&scenePrior==null;
        if(!seeking)seekBar.Value=fraction*100;
        transportLabel.Text=(previewing?"Наушники":play!=null?"В эфире":"Остановлено")+
            (play?.Paused==true||preview?.PlaybackState==PlaybackState.Paused?" · Пауза":"")+
            (previewing||play!=null?"   ·   "+playingClip?.Name:"");
    }
}
