using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

public partial class VoxWindow {
    Window finder;
    readonly List<Button> toolKeys=new();
    readonly Dictionary<int,(PlayItem play,NAudio.Wave.WaveOutEvent output)> holds=new();
    GameSetup currentGame;
    void InterfaceSounds(Panel r){
        Heading(r,"Звуки интерфейса");
        RangeRow(r,"Громкость интерфейса",0,100,Studio.UiVolume,v=>Studio.UiVolume=v);
        ToggleRow(r,"Наведение на голос",Studio.Hover,v=>Studio.Hover=v);
        ToggleRow(r,"Нажатия кнопок",Studio.Press,v=>Studio.Press=v);
        ToggleRow(r,"Отпускание ползунков",Studio.Slide,v=>Studio.Slide=v);
    }
    void ToolShortcut(Panel p,string title,string key){
        var b=ActionButton("",()=>{});b.Tag=key;b.Click+=ExtraKey;toolKeys.Add(b);
        Add(p,Row(Caption(title),b));ToolLabels();
    }
    void ToolLabels(){
        foreach(var b in toolKeys)b.Content=ex5.Keys.TryGetValue((string)b.Tag,out var code)?KeyText(code):"Назначить";
    }
    void ToolsEditor(){
        var l=leftPane;var r=rightPane;
        Heading(l,"Быстрые действия");
        ToolShortcut(l,"Поиск в игре","!Find");
        ToolShortcut(l,"Действие по игре","!Context");
        ToolShortcut(l,"Обычный голос","!Panic");
        Add(l,Caption("Закрепи одну клавишу, затем выбери разные действия для своих игровых профилей."));
        var games=Studio.Games.Keys.OrderBy(s=>s).ToArray();
        if(games.Length==0)Add(l,ActionButton("Создать профиль игры",()=>HubPage(1)));
        else{
            var box=new StackPanel();int g=0;
            void Target(){
                box.Children.Clear();
                var rule=Studio.Games[games[g]];var choices=WheelChoices();
                Add(box,SelectBox(choices.Select(c=>c.Name).ToArray(),choices.FindIndex(x=>Code(x)==rule.Command),i=>rule.Command=Code(choices[i])));
            }
            Add(l,SelectBox(games,0,i=>{g=i;Target();}));Target();Add(l,box,0);
        }
        Add(l,ActionButton("Открыть быстрый поиск",()=>{CloseHub(null,null);OpenFinder();},"AccentButton"));
        ToggleRow(l,"Экономить ресурсы во время игры",Studio.GameEco,x=>Studio.GameEco=x);
        Heading(r,"Звук по удержанию");
        Add(r,Caption("Отпусти назначенную клавишу звука, чтобы остановить только этот клип. Нажатие на карточку работает как обычно."));
        var list=clips.ToArray();int index=Math.Max(0,Array.IndexOf(list,pickedClip));
        if(list.Length>0){
            var box=new StackPanel();
            void Refresh(){
                box.Children.Clear();var c=list[index];
                ToggleRow(box,"Играть, пока держу клавишу",c.Hold,b=>c.Hold=b);
                Add(box,Caption(ex5.Keys.TryGetValue("p"+c.Id,out var code)?KeyText(code):"Назначь клавишу в саундпаде."));
            }
            Add(r,SelectBox(list.Select(c=>c.Name).ToArray(),index,i=>{index=i;Refresh();}));Refresh();Add(r,box);
        }
        Heading(r,"Защита голоса");
        ToggleRow(r,"Ослаблять крик до смешивания",Studio.Shout,x=>{Studio.Shout=x;SyncAudioOptions();});
        ToggleRow(r,"Выравнивать голоса после эффектов",Studio.Match,x=>{Studio.Match=x;SyncAudioOptions();});
        ToggleRow(r,"Плавно останавливать музыку",Studio.Tail,x=>Studio.Tail=x);
        Add(r,Caption("Обычный голос останавливает звуки и снимает эффекты. Очистка остаётся включённой."));
        HubInfo.Text="Назначение клавиш сохраняется сразу. Delete снимает сочетание, Esc отменяет ввод.";
    }
    void ResetAir(){
        if(testing)return;
        if(quiet)SafeVoice();
        FinishScene(true);Silence(null,null);heldKey=0;roulette=false;
        FactoryClick(null,null);SelectVoice(0);dry=true;RefreshAudio();
    }
    void OpenFinder(){
        if(finder!=null){finder.Close();return;}
        if(Streaming||Sharing||testing||quiet||liveRing!=null||Options.IsVisible||Guide.IsVisible)return;
        var panel=new StackPanel();var searchBox=InputBox("","Поиск");searchBox.MaxLength=80;
        Heading(panel,"Голоса и звуки");Add(panel,InputFrame(searchBox));
        var results=new StackPanel();Add(panel,results);
        var opts=SlotList(false).Concat(SlotList(true)).ToArray();int cursor=0;Slot[] hits=[];
        var popup=finder=Floating(panel,470,421);popup.ShowActivated=true;popup.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        popup.Closed+=(_,_)=>finder=null;popup.Deactivated+=(_,_)=>{if(popup.IsVisible)popup.Close();};
        void Run(Slot target){popup.Close();if(!Streaming&&!Sharing&&!testing)UseSlot(target);}
        void Filter(){
            var q=searchBox.Text.Trim();
            hits=opts.Where(x=>x.Name.Contains(q,StringComparison.OrdinalIgnoreCase)||Tr(x.Name).Contains(q,StringComparison.OrdinalIgnoreCase)).Take(6).ToArray();
            cursor=Math.Clamp(cursor,0,Math.Max(0,hits.Length-1));results.Children.Clear();
            foreach(var entry in hits){
                var b=ActionButton((entry.Track==null?"◈   ":"♫   ")+(entry.User==null&&entry.Track==null?Tr(entry.Name):entry.Name),()=>Run(entry),entry==hits[cursor]?"AccentButton":"SoftButton");
                Add(results,b);
            }
            if(hits.Length==0)Add(results,Caption("Ничего не найдено"));
        }
        searchBox.TextChanged+=(_,_)=>{cursor=0;Filter();};
        popup.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape)popup.Close();
            else if(e.Key==Key.Enter&&hits.Length>0)Run(hits[cursor]);
            else if(e.Key is Key.Up or Key.Down){cursor+=e.Key==Key.Down?1:-1;Filter();}
            else return;
            e.Handled=true;
        };
        Add(panel,Caption("↑ ↓    Enter    Esc",13));Filter();popup.Show();popup.Activate();searchBox.Focus();
    }
    void PlayKey(Clip item,int code){
        if(!item.Hold){TriggerClip(item);return;}
        var before=audio?.Playing;var prior=preview;
        TriggerClip(item);
        var now=audio?.Playing;
        if(now!=before&&now!=null)holds[code]=(now.Tracks[0],null);
        else if(preview!=prior&&preview!=null)holds[code]=(null,preview);
        timer.Interval=TimeSpan.FromMilliseconds(35);
    }
    void ReleaseSounds(){
        if(holds.Count==0)return;
        foreach(var pair in holds.ToArray()){
            if(ChordDown(pair.Key))continue;
            holds.Remove(pair.Key);
            if(pair.Value.play!=null)pair.Value.play.Canceled=true;
            if(pair.Value.output!=null&&preview==pair.Value.output)CancelAudition();
        }
    }
    void ImportLocal(string[] files){
        int added=0;
        foreach(var file in files.Take(200)){
            if(!Path.IsPathFullyQualified(file)||file.StartsWith(@"\\")||
               Path.GetExtension(file).ToLowerInvariant() is not (".mp3" or ".ogg" or ".oga" or ".m4a" or ".wav")||!File.Exists(file))continue;
            clips.Insert(0,pickedClip=new Clip{Name=Path.GetFileNameWithoutExtension(file),FileName=file});added++;
        }
        if(added==0){Status.Text="Нет поддерживаемых аудиофайлов.";return;}
        Go(1);FolderFilter.SelectedIndex=0;filter=0;Query.Text="";ShelfView(null,null);SavePrefs();
        Status.Text="Добавлено звуков: "+added;
    }
    void SetupDrop(){
        Home.AllowDrop=true;
        Home.PreviewDragOver+=(_,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Effects=DragDropEffects.Copy;e.Handled=true;}};
        Home.PreviewDrop+=(_,e)=>{
            if(!Home.IsEnabled||Guide.IsVisible||testing||confirming||Hub.IsVisible||Options.IsVisible)return;
            if(e.Data.GetData(DataFormats.FileDrop) is string[] files){e.Handled=true;ImportLocal(files);}
        };
    }
}
