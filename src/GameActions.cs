using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

public partial class VoxWindow {
    readonly Dictionary<int,int> mouseKeys=new();
    readonly DispatcherTimer mouseButtons=new(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(20)};
    int pressedMouse;
    void SetupMouseBinds(){
        PreviewMouseDown+=(_,e)=>{
            int vk=e.ChangedButton==MouseButton.XButton1?5:e.ChangedButton==MouseButton.XButton2?6:0;
            if(vk==0||recording<0&&extraCapture==null&&bindingClip==null)return;
            pressedMouse|=1<<vk;e.Handled=true;
            int m=(int)Keyboard.Modifiers,code=(m<<16)|vk;
            if(System.Numerics.BitOperations.PopCount((uint)m)>2){Hint.Text=Status.Text="Максимум три кнопки.";return;}
            if(bindingClip!=null){pendingKey=code;KeyPrompt.Text=KeyText(code);KeyAccept.IsEnabled=true;KeyWarning.Text="";return;}
            if(recording>=0)SetGlobal(code);
            else if(ex5.Keys.TryGetValue(extraCapture,out int prev)&&prev==code&&ext.ContainsValue(extraCapture)){
                extraCapture=null;BindLabels();Status.Text=Hint.Text="Назначение не изменилось.";
            }else SetExtra(Key.None,m,vk);
        };
        mouseButtons.Tick+=(_,_)=>{
            for(int vk=5;vk<=6;vk++){
                if(!Down(vk)){pressedMouse&=~(1<<vk);continue;}
                if((pressedMouse&(1<<vk))!=0)continue;
                pressedMouse|=1<<vk;
                if(recording>=0||extraCapture!=null||bindingClip!=null||confirming||Hub.IsVisible)continue;
                int mods=(Down(18)?1:0)|(Down(17)?2:0)|(Down(16)?4:0)|(Down(91)||Down(92)?8:0);
                int code=vk|(mods<<16);
                int id=mouseKeys.FirstOrDefault(x=>x.Value==code).Key;
                if(id>=500)ExtraAction(id);else if(id>=100)DoAction(id-100);
            }
        };
    }
    public sealed class GameSetup {
        public Profile Preset {get;set;}
        public string Command {get;set;}
        public string Wheel {get;set;}
        public string Folder {get;set;}
        public int Mode {get;set;}
    }
    CustomWheel gameWheel;
    Profile gamePrior,gameActive;
    bool gameDry;
    string oldFolder,gameFolder;
    int oldMode;
    static readonly string[] modes={"Экономичный","Баланс","Игровой","Студийный"};
    void GameEditor(){
        var l=leftPane;var r=rightPane;
        Heading(l,"Профиль приложения");
        Add(l,Caption("Текущий голос и обработка микрофона",14));
        Add(l,Caption(VoiceName.Text,19,"#CCB6FF"));
        Add(l,Caption("Круг вместо стандартного круга голосов"));
        var wheels=Studio.Wheels.ToArray();int selected=0;
        Add(l,SelectBox(wheels.Select(w=>w.Name).Prepend("Обычный круг голосов").ToArray(),0,i=>selected=i));
        Add(l,Caption("Папка саундпада"));
        var folders=clips.Select(c=>c.Folder).Where(f=>!string.IsNullOrWhiteSpace(f)).Distinct().Prepend("Все папки").ToArray();
        int folder=0,mode=Studio.Mode;
        Add(l,SelectBox(folders,0,i=>folder=i));
        Add(l,Caption("Режим обработки при запуске передачи"));
        Add(l,SelectBox(modes,mode,i=>mode=i));
        Add(l,ActionButton("Выбрать приложение и сохранить",()=>{
            var dialog=new OpenFileDialog{Filter="Приложения Windows|*.exe"};
            if(dialog.ShowDialog(this)!=true)return;
            string name=Path.GetFileNameWithoutExtension(dialog.FileName).ToLowerInvariant();
            if(Studio.Games.ContainsKey(name)&&!Confirm("Заменить профиль?",name,"Настройки для этой игры будут обновлены.","Заменить"))return;
            Studio.Games[name]=new(){Command=Studio.Games.GetValueOrDefault(name)?.Command,Preset=Capture("Игра",0),Wheel=selected==0?null:wheels[selected-1].Id,Folder=folder==0?null:folders[folder],Mode=mode};
            SwitchGame.IsChecked=true;previousProgram="";SavePrefs();HubPage(1);
        },"AccentButton"));
        Heading(r,"Автопереключение");
        ToggleRow(r,"Применять при переходе в игру",SwitchGame.IsChecked==true,on=>{SwitchGame.IsChecked=on;previousProgram="";if(!on)ExitGame();});
        Add(r,Caption("При смене окна Vox вернёт прежний голос, круг и папку. Игра не включает микрофон. Профиль меняет буфер только при следующем запуске передачи."));
        var items=Studio.Games.Keys.OrderBy(s=>s).ToArray();
        int idx=0;
        if(items.Length>0){
            Add(r,SelectBox(items,0,i=>idx=i));
            Add(r,Row(ActionButton("Применить голос",()=>RestoreSnapshot(Studio.Games[items[idx]].Preset,null,false)),
                ActionButton("Удалить профиль",()=>{Studio.Games.Remove(items[idx]);previousProgram="";SavePrefs();HubPage(1);},"StopButton")));
        }else Add(r,Caption("Профилей пока нет. Настрой голос и выбери EXE игры слева.",15,"#AE99F5"));
        Heading(r,"Быстрый доступ");
        Add(r,ActionButton("Открыть настройки клавиш",()=>{CloseHub(null,null);ShowOptions(this,null);OpenPage(3);}));
        Add(r,Caption("Для круга, эффекта или звука можно назначить Mouse4 и Mouse5. Кнопки по-прежнему доступны игре."));
        HubInfo.Text="Профили используют имя процесса. Никаких изменений в игру Vox не вносит.";
    }
    void ExitGame(){
        if(gamePrior==null)return;
        currentGame=null;var prior=gamePrior;gamePrior=null;gameWheel=null;gameFolder=null;
        if(!web&&FolderFilter.Items.Contains(oldFolder??""))FolderFilter.SelectedItem=oldFolder;
        Studio.Mode=oldMode;Saver.IsChecked=oldMode==0;
        RestoreSnapshot(prior,gameActive,gameDry);
    }
    void SwitchGameProfile(string current){
        ExitGame();
        if(Studio.Games.TryGetValue(current,out var rule)&&Valid(rule?.Preset)){
            currentGame=rule;gamePrior=Capture("До игры",0);gameActive=active;gameDry=dry;oldMode=Studio.Mode;
            oldFolder=FolderFilter.SelectedItem as string;
            gameFolder=rule.Folder;gameWheel=Studio.Wheels.FirstOrDefault(w=>w.Id==rule.Wheel);
            if(!web){
                string title=rule.Folder==null?"Все папки":"Папка • "+rule.Folder;
                if(FolderFilter.Items.Contains(title))FolderFilter.SelectedItem=title;
            }
            Studio.Mode=Math.Clamp(rule.Mode,0,3);Saver.IsChecked=Studio.Mode==0;
            RestoreSnapshot(rule.Preset,null,false);
        }else if(ex5.Games.TryGetValue(current,out var id))SwitchVoice(id);
    }
    void WheelAction(string id){
        switch(id){
            case "@stop":Silence(this,null);break;
            case "@safe":SafeVoice();break;
            case "@pause":PauseTrack(null,null);break;
            case "@replay":ReplayClick(null,null);break;
            case "@random":
                var pool=SlotList(false).Where(v=>!Studio.Hidden.Contains(v.Voice)&&v.Voice!=VoiceId).ToArray();
                if(pool.Length>0)SwitchVoice(pool[Random.Shared.Next(pool.Length)].Voice);
                break;
            case "@repeat":
                var last=clips.FirstOrDefault(c=>c.Id==six.History.FirstOrDefault());
                if(last!=null)TriggerClip(last);break;
            case "@sound":
                var sounds=FolderItems().ToArray();
                if(sounds.Length>0)TriggerClip(sounds[Random.Shared.Next(sounds.Length)]);break;
            default:if(id.StartsWith("@scene"))RunScene(id[^1]-'0');break;
        }
    }
}
