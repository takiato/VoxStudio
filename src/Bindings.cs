using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;
public partial class VoxWindow {
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    string extraCapture,previousProgram="";
    readonly Dictionary<int,string> ext=new();
    int nextId=500,heldKey;
    bool renew;
    string reconnectName;
    long due;
    Window mini,flash;
    TextBlock miniLabel,flashLabel;
    Viewbox noticeArt;
    string VoiceId=>active==null?"v"+voice:"s"+active.Title;
    void BindLabels(){
        ToolLabels();RefreshCustomKey();RefreshDeskKeys();TargetName.Text=VoiceName.Text;
        string Get(string id,string fallback)=>ex5.Keys.TryGetValue(id,out var code)?
            (handle!=IntPtr.Zero&&!ext.ContainsValue(id)?"Занято":KeyText(code)):fallback;
        VoiceBind.Content=Get(VoiceId,"Назначить сочетание");
        HoldBind.Content=Get("hold","Удерживать для эффекта");
        string assignment=pickedClip==null?"Бинд":Get("p"+pickedClip.Id,"Бинд");
        ClipBind.ToolTip=assignment;
        ClipBind.Content=assignment.Replace(" + ","+");
        RuleLabel.Text=ex5.Games.FirstOrDefault(pair=>pair.Value==VoiceId).Key??"Нет привязки";
    }
    void RegisterExtras(){
        foreach(var p in ex5.Keys.ToArray()){
            if(p.Value==0||!Register(nextId,p.Value)){Status.Text="Занято сочетание "+KeyText(p.Value);continue;}
            ext[nextId++]=p.Key;
        }
        RenderPads();
    }
    void ExtraKey(object sender,RoutedEventArgs e){
        CancelBind();
        var b=(Button)sender;
        if((string)b.Tag=="pad"){if(pickedClip!=null)OpenSoundKey(pickedClip);return;}
        if(extraCapture!=null&&Equals(extraCapture,b.Tag)){extraCapture=null;BindLabels();Hint.Text=Status.Text="Назначение отменено.";return;}
        BindLabels();extraCapture=((string)b.Tag).StartsWith("!")?(string)b.Tag:(string)b.Tag switch{"voice"=>VoiceId,"hold"=>"hold",_=>"p"+pickedClip.Id};
        b.Focus();b.Content="Нажми…";Hint.Text=Status.Text="Введи сочетание. Delete снимает назначение, Esc отменяет.";
    }
    void RemoveBinding(string id){
        int i=ext.FirstOrDefault(k=>k.Value==id).Key;
        if(i>0){ReleaseKey(i);ext.Remove(i);}ex5.Keys.Remove(id);
    }
    void ReadExtra(KeyEventArgs e,Key key){
        e.Handled=true;
        if(e.IsRepeat||key is Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)return;
        SetExtra(key,(int)Keyboard.Modifiers,KeyInterop.VirtualKeyFromKey(key));
    }
    void SetExtra(Key key,int m,int vk){
        var id=extraCapture;extraCapture=null;
        if(key==Key.Delete){
            if(id=="!Talk"&&comm.Push){Hint.Text="Перед снятием клавиши отключи режим удержания.";BindLabels();return;}
            RemoveBinding(id);
            if(id=="hold"){heldKey=0;dry=false;RefreshAudio();}
            SavePrefs();if(savedOK)Hint.Text=Status.Text="Назначение снято.";
        }
        else if(key==Key.Escape)Hint.Text=Status.Text="Назначение отменено.";
        else{

            if(vk<=0||vk>=255||vk==123||System.Numerics.BitOperations.PopCount((uint)m)>2||!Register(nextId,(m<<16)|vk))Status.Text=Hint.Text="Комбинация недоступна или занята. Прежняя привязка сохранена.";
            else{
                RemoveBinding(id);ext[nextId++]=id;ex5.Keys[id]=(m<<16)|vk;SavePrefs();if(savedOK)Hint.Text=Status.Text="Сохранено • "+KeyText((m<<16)|vk);
                if(id=="!Talk"){SyncTalk();if(savedOK)Hint.Text="Клавиша речи сохранена.";}
                if(id=="hold"&&audio!=null){dry=true;RefreshAudio();}
            }
        }
        BindLabels();
    }
    void ExtraAction(int id){
        if(quitSix||Hub.IsVisible||!ext.TryGetValue(id,out string command)||Guide.IsVisible||testing&&command!="!Silence")return;
        if(command=="!Talk"){
            if(audio!=null&&comm.Push&&!Options.IsVisible&&!confirming&&bindingClip==null&&
               !(IsActive&&Keyboard.FocusedElement is TextBox)&&ex5.Keys.TryGetValue(command,out int code)&&TalkDown(code))
                audio.BeginTalk(code);
            return;
        }
        if(command.StartsWith("!")){RunDeskKey(command);return;}
        if(liveRing!=null||quiet)return;
        if(command=="hold"){
            if(audio==null){Status.Text="Включи передачу перед использованием клавиши удержания.";return;}
            timer.Interval=TimeSpan.FromMilliseconds(45);heldKey=ex5.Keys[command];dry=false;RefreshAudio();
        }else if(command.StartsWith("p")){
            var item=clips.FirstOrDefault(c=>"p"+c.Id==command);
            if(item!=null&&ex5.Keys.TryGetValue(command,out int chord))PlayKey(item,chord);
        }else SwitchVoice(command);
    }
    void HoldTick(){
        if(heldKey!=0&&!ChordDown(heldKey)){
            heldKey=0;if(audio!=null){dry=true;RefreshAudio();}
        }
    }
    void SwitchVoice(string id){
        if(id.StartsWith("v")&&int.TryParse(id.Substring(1),out int index)&&index>=0&&index<names.Length){
            FactoryClick(null,null);SelectVoice(index);
        }else{
            var p=prefs.Library.FirstOrDefault(v=>"s"+v.Title==id);
            if(p!=null)Apply(p);
        }
    }
    void GameRule(object sender,RoutedEventArgs e){
        var dlg=new OpenFileDialog{Filter="Программа|*.exe"};
        if(dlg.ShowDialog(this)==true){
            ForgetGame(null,null);
            ex5.Games[Path.GetFileNameWithoutExtension(dlg.FileName).ToLowerInvariant()]=VoiceId;
            SwitchGame.IsChecked=true;BindLabels();SavePrefs();
        }
    }
    void ForgetGame(object sender,RoutedEventArgs e){
        foreach(var p in ex5.Games.Where(p=>p.Value==VoiceId).ToArray())ex5.Games.Remove(p.Key);
        BindLabels();SavePrefs();
    }
    void BackgroundTasks(){
        long now=Environment.TickCount64;
        if(screenId==5&&deskIndex==4&&IsVisible)Performance();
        if(uiOutput!=null&&now-lastClick>2200){uiOutput.Dispose();uiOutput=null;}
        if(preview?.PlaybackState==NAudio.Wave.PlaybackState.Stopped)StopPreview();if(screenId==1)UpdatePlayback();if(mini!=null)RefreshMini();
        if(headset!=null&&(audio==null||(!audio.Monitor&&audio.Playing==null))){headset.Dispose();headset=null;headQueue.ClearBuffer();}
        if(audio!=null){
            if(audio.NoModel&&NoiseAI.IsChecked==true){NoiseAI.IsChecked=false;RefreshAudio();Status.Text="RNNoise не загружен. Доступно ослабление шума в паузах.";}
            if(screenId==2)Latency.Text="Буфер ≈ "+audio.BufferMs+" мс";
        }else Latency.Text=testing?"Идёт замер":"Нет сигнала";
        if(renew&&now>due&&!testing&&AutoConnect.IsChecked==true){
            due=now+5000;Scan();
            int index=Mic.Items.IndexOf(reconnectName);
            if(index>=0&&cable>=0&&hasReturn&&(!Guarded||!SystemInput(reconnectName))){Mic.SelectedIndex=index;Switch(null,null);}
            renew=audio==null;
        }
        StudioTick();RefreshNotice();PhoneTick();
        if(Hub.IsVisible||Options.IsVisible||Guide.IsVisible||extraCapture!=null||recording>=0||quiet||scenePrior!=null||liveRing!=null||confirming||bindingClip!=null||SwitchGame.IsChecked!=true||ex5.Games.Count==0&&Studio.Games.Count==0&&gamePrior==null||testing)return;
        try{
            GetWindowThreadProcessId(GetForegroundWindow(),out uint pid);
            using var process=Process.GetProcessById((int)pid);
            var current=process.ProcessName.ToLowerInvariant();
            if(previousProgram!=current)SwitchGameProfile(current);
            previousProgram=current;
        }catch(ArgumentException){}catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
    }
    Window Floating(UIElement content,double width,double height){
        var work=SystemParameters.WorkArea;
        return new Window{FontFamily=FontFamily,UseLayoutRounding=true,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Width=width,Height=height,
            Background=Brushes.Transparent,AllowsTransparency=true,Foreground=Brushes.White,ShowActivated=false,Topmost=true,ShowInTaskbar=false,Left=work.Right-width-25,Top=work.Top+36,
            Content=new Border{Background=Paint("#F327233A"),BorderBrush=Paint("#936BF4"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(17),Padding=new Thickness(12),Child=content}};
    }
    void ChangedVoice(){
        BindLabels();
        if(ext.ContainsValue("hold")&&heldKey==0){dry=true;RefreshAudio();}
        if(Streaming||quiet||starting||Guide.IsVisible||Popups.IsChecked!=true)return;
        if(flash==null){
            flashLabel=new TextBlock{FontFamily=FontFamily,FontSize=14,FontWeight=FontWeights.SemiBold,MaxWidth=150,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
            var badge=new StackPanel{Orientation=Orientation.Horizontal};
            noticeArt=new Viewbox{Width=25,Height=25,Margin=new Thickness(0,0,8,0)};
            badge.Children.Add(noticeArt);badge.Children.Add(flashLabel);
            flash=Floating(badge,180,38);
            var outline=(Border)flash.Content;
            outline.Padding=new Thickness(13,0,13,0);outline.Background=Paint("#FC211D2D");outline.CornerRadius=new CornerRadius(19);outline.BorderBrush=Paint("#635582");
            flash.IsHitTestVisible=false;flash.Focusable=false;flash.Closed+=(_,_)=>flash=null;
        }
        noticeArt.Child=WheelArt(new Slot(VoiceName.Text,VoiceId,null,active==null?voice:-1,active),0);
        flashLabel.Text=VoiceName.Text;
        flashLabel.Measure(new Size(150,30));
        flash.Width=Math.Clamp(flashLabel.DesiredSize.Width+63,105,215);
        flash.Left=SystemParameters.WorkArea.Right-flash.Width-18;
        flash.Top=SystemParameters.WorkArea.Top+(mini==null?18:116);
        if(!flash.IsVisible)flash.Show();
        Fade((UIElement)flash.Content);endNotice=Environment.TickCount64+1050;
    }
    Border miniContent;
    void RefreshMini(){
        if(miniContent==null)return;
        bool live=audio!=null;
        var fx=(Button)miniContent.FindName("MiniFx");
        var mic=(Button)miniContent.FindName("MiniMic");
        fx.Background=Paint(live&&!dry?"#7146DC":"#30303D");
        fx.IsEnabled=live;
        fx.ToolTip=dry?"Включить эффекты":"Обычный голос";
        mic.Background=Paint(live?"#183B36":"#402630");
        mic.ToolTip=live?"Остановить передачу":"Включить микрофон";
        ((System.Windows.Shapes.Path)miniContent.FindName("MiniMicIcon")).Stroke=Paint(live?"#6AE7BF":"#FF9BAC");
        ((UIElement)miniContent.FindName("MutedLine")).Visibility=live?Visibility.Collapsed:Visibility.Visible;
        ((System.Windows.Shapes.Ellipse)miniContent.FindName("MiniLight")).Fill=Paint(live?"#65E3BD":"#FC8DA7");
        var line=(TextBlock)miniContent.FindName("MiniState");
        line.TextTrimming=TextTrimming.CharacterEllipsis;
        line.Text=live&&audio.PhoneMute?"Микрофон выкл.":audio?.Playing!=null&&playingClip!=null?"♫ "+playingClip.Name:!live?"Выключен":audio.Muted?"Жду клавишу":dry?"Без эффектов":"В эфире";
    }
    void MiniClick(object sender,RoutedEventArgs e){
        if(Streaming){Status.Text="Мини-панель скрыта в режиме стримера.";return;}
        if(mini!=null){mini.Close();return;}
        miniContent=(Border)((DataTemplate)FindResource("MiniSurface")).LoadContent();
        miniLabel=(TextBlock)miniContent.FindName("MiniVoice");
        miniLabel.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Text"){Source=VoiceName});
        miniLabel.SetBinding(ToolTipProperty,new System.Windows.Data.Binding("Text"){Source=VoiceName});
        var work=SystemParameters.WorkArea;
        var panel=mini=new Window{WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Width=292,Height=60,
            Background=Brushes.Transparent,AllowsTransparency=true,ShowActivated=false,Topmost=true,
            ShowInTaskbar=false,UseLayoutRounding=true,SnapsToDevicePixels=true,Left=work.Right-310,Top=work.Top+18,Content=miniContent};
        ((Button)miniContent.FindName("MiniDismiss")).Click+=(_,_)=>panel.Close();
        ((Button)miniContent.FindName("MiniFx")).Click+=(_,_)=>DoAction(0);
        ((Button)miniContent.FindName("MiniMic")).Click+=(_,_)=>{
            if(audio!=null)DoAction(1);
            else if(!testing){Switch(null,null);if(audio==null)RestoreWindow();}
        };
        panel.MouseLeftButtonDown+=(_,args)=>{
            if(args.ClickCount==2)RestoreWindow();
            else if(args.LeftButton==System.Windows.Input.MouseButtonState.Pressed)panel.DragMove();
        };
        var logo=((Grid)miniContent.Child).Children[0] as FrameworkElement;
        logo.Cursor=Cursors.Hand;logo.ToolTip="Избранные голоса и звуки";
        var quick=new System.Windows.Controls.Primitives.Popup{PlacementTarget=logo,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,AllowsTransparency=true,StaysOpen=false,PopupAnimation=System.Windows.Controls.Primitives.PopupAnimation.Fade};
        logo.MouseLeftButtonDown+=(_,ev)=>{
            ev.Handled=true;
            var grid=new StackPanel();
            void Section(string title,IEnumerable<Slot> slots){
                Heading(grid,title);
                foreach(var entry in slots.Take(4)){
                    Add(grid,ActionButton(entry.Name,()=>{quick.IsOpen=false;UseSlot(entry);}));
                }
            }
            Section("Голоса",SlotList(false).Where(v=>!Studio.Hidden.Contains(v.Voice)).OrderByDescending(v=>six.Favorites.Contains(v.Voice)));
            Section("Звуки",SlotList(true).OrderByDescending(v=>v.Track.Star));
            Add(grid,ActionButton("Остановить звуки",()=>{quick.IsOpen=false;Silence(null,null);},"StopButton"));
            quick.Child=new Border{Child=grid,Background=Paint("#191921"),CornerRadius=new CornerRadius(14),Width=235,Padding=new Thickness(14)};
            quick.IsOpen=true;
        };
        panel.IsVisibleChanged+=(_,_)=>{if(!panel.IsVisible)quick.IsOpen=false;};
        panel.Closed+=(_,_)=>{quick.IsOpen=false;mini=null;miniContent=null;miniLabel=null;};
        RefreshMini();panel.Show();
    }
}
