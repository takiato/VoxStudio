using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

public partial class VoxWindow {
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool RegisterHotKey(IntPtr hwnd,int id,uint flags,uint vk);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    IntPtr handle;
    HwndSource source;
    Forms.NotifyIcon tray;
    Window trayPopup;
    System.Drawing.Icon trayIcon;
    bool exit;
    Button[] keyButtons;
    int recording=-1;
    readonly bool[] keyConflict=new bool[3];
    string bindIssue{
        get{
            int i=Array.IndexOf(keyConflict,true);
            return i<0?"":"Сочетание "+KeyText(prefs.Hotkeys[i])+" занято. Выбери другое.";
        }
    }
    const string runPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
    string StartupCommand=>"\""+Environment.ProcessPath+"\"";
    void SetupShell(){
        keyButtons=new[]{Bind0,Bind1,Bind2};
        try{
            using var key=Registry.CurrentUser.OpenSubKey(runPath);
            RunLogin.IsChecked=string.Equals(key?.GetValue("VoxStudio") as string,StartupCommand,StringComparison.OrdinalIgnoreCase);
        }catch{RunLogin.IsEnabled=false;}
        RunLogin.Click+=(_,_)=>{
            try{
                using var key=Registry.CurrentUser.CreateSubKey(runPath);
                if(RunLogin.IsChecked==true)key.SetValue("VoxStudio",StartupCommand);
                else key.DeleteValue("VoxStudio",false);
                Hint.Text="Параметры запуска обновлены.";
            }catch{RunLogin.IsChecked=RunLogin.IsChecked!=true;Hint.Text="Windows не разрешила изменить автозапуск.";}
        };
        if(verification)return;
        SourceInitialized+=(_,_)=>{
            handle=new WindowInteropHelper(this).Handle;
            source=HwndSource.FromHwnd(handle);source.AddHook(HotMessage);
            for(int i=0;i<3;i++){
                if(!Register(i,prefs.Hotkeys[i])){
                    keyConflict[i]=true;Status.Text=bindIssue;
                }
            }
            RegisterExtras();CancelBind();
            try{
                using var stream=Application.GetResourceStream(new Uri("brand.ico",UriKind.Relative)).Stream;
                using var icon=new System.Drawing.Icon(stream,32,32);
                trayIcon=(System.Drawing.Icon)icon.Clone();
                tray=new Forms.NotifyIcon{Icon=trayIcon,Text="Vox Studio",Visible=true};
                tray.MouseUp+=(_,e)=>{if(e.Button==Forms.MouseButtons.Right&&!trayPending){trayPending=true;Dispatcher.InvokeAsync(()=>{try{ShowTray();}finally{trayPending=false;}});}};
                tray.BalloonTipClicked+=(_,_)=>{if(available!=null&&UpdateAlerts.IsChecked==true)Dispatcher.InvokeAsync(()=>OpenUpdatePage(null,null));};
                tray.MouseDoubleClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left)RestoreWindow();};UpdateTray();
            }catch{Status.Text="Значок в трее недоступен.";CloseTray.IsEnabled=StartHidden.IsEnabled=false;}
        };
        ContentRendered+=FirstRender;
        PreviewKeyDown+=RecordKey;
        Deactivated+=(_,_)=>{CancelBind();extraCapture=null;BindLabels();};
        Closing+=(_,e)=>{
            if(!exit&&tray?.Visible==true&&CloseTray.IsChecked==true){
                e.Cancel=true;SavePrefs();Hide();
            }
        };
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized&&tray?.Visible==true)Hide();};
        Application.Current.SessionEnding+=(_,_)=>{endingSession=true;exit=true;};
    }
    void FirstRender(object sender,EventArgs e){
        ContentRendered-=FirstRender;
        ShowTour();
        if(showAfterUpdate)Status.Text="Установлена Vox Studio "+ReleaseInfo.Current.ToString(3);
        else if(prefs.Ex.Toured&&StartHidden.IsChecked==true&&tray?.Visible==true)Hide();
    }
    bool trayPending;
    Window CreateTray(){
        var root=(Border)((DataTemplate)FindResource("TrayPanel")).LoadContent();
        var menu=new Window{
            WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=System.Windows.Media.Brushes.Transparent,
            ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Topmost=true,Content=root,
            SizeToContent=SizeToContent.Manual,WindowStartupLocation=WindowStartupLocation.Manual,
            ShowActivated=true,UseLayoutRounding=true,SnapsToDevicePixels=true};
        void Run(int i,Action action){
            var button=(Button)root.FindName("Tray"+i);
            button.Click+=(_,_)=>{menu.Hide();action();};
        }
        Run(0,RestoreWindow);
        Run(1,()=>DoAction(0));
        Run(2,()=>DoAction(1));
        Run(3,()=>MiniClick(null,null));
        Run(4,()=>{RestoreWindow();if(!Guide.IsVisible&&!Options.IsVisible&&!TintPanel.IsVisible&&!KeyOverlay.IsVisible)ShowOptions(this,null);});
        Run(5,()=>{exit=true;Close();});
        menu.Deactivated+=(_,_)=>{if(menu.IsVisible&&!exit)menu.Hide();};
        menu.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)menu.Hide();};
        return menu;
    }
    void ShowTray(){
        if(exit||trayPopup?.IsVisible==true)return;
        var menu=trayPopup??=CreateTray();
        var root=(Border)menu.Content;
        ((TextBlock)root.FindName("TrayStatus")).Text=audio==null?"Передача остановлена":audio.Muted?"Речь выключена • жду клавишу":dry?"Обычный голос":"В эфире   •   "+VoiceName.Text;
        ((TextBlock)root.FindName("TrayText1")).Text=audio==null?"Включить голос":dry?"Включить эффекты":"Обычный голос";
        ((Button)root.FindName("Tray3")).IsEnabled=!Streaming;
        ((TextBlock)root.FindName("TrayText3")).Text=Streaming?"Скрыто на стриме":mini==null?"Открыть мини-панель":"Закрыть мини-панель";
        ((Button)root.FindName("Tray2")).IsEnabled=audio!=null||renew;
        ((Button)root.FindName("Tray1")).IsEnabled=!testing&&!Guide.IsVisible;
        root.Measure(new Size(268,double.PositiveInfinity));
        menu.Width=268;
        menu.Height=Math.Ceiling(root.DesiredSize.Height);
        var pos=Forms.Cursor.Position;
        var bounds=Forms.Screen.FromPoint(pos).WorkingArea;
        var d=System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
        menu.Left=Math.Round(Math.Max(bounds.Left/d+5,Math.Min(pos.X/d-14,bounds.Right/d-menu.Width-7)));
        menu.Top=Math.Round(Math.Max(bounds.Top/d+4,Math.Min(pos.Y/d-menu.Height-6,bounds.Bottom/d-menu.Height-7)));
        menu.Show();
    }
    void UpdateTray(){RefreshMini();
        if(tray!=null)tray.Text="Vox Studio • "+(audio==null?Tr("передача остановлена"):audio.Muted?Tr("жду клавишу"):dry?Tr("обычный голос"):Tr("эффекты включены"));
    }
    void RestoreWindow(){
        Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();
    }
    void DisposeShell(){
        foreach(var id in ext.Keys)ReleaseKey(id);
        for(int i=0;i<3;i++)ReleaseKey(100+i);
        source?.RemoveHook(HotMessage);
        tray?.Dispose();trayPopup?.Close();trayIcon?.Dispose();

    }
    bool Register(int i,int code){
        if(code==0)return true;
        int id=i>=500?i:100+i;
        if((code&255) is not (5 or 6))return RegisterHotKey(handle,id,(uint)((code>>16)&15)|0x4000u,(uint)(code&255));
        if(mouseKeys.ContainsValue(code))return false;
        mouseKeys[id]=code;mouseButtons.Start();return true;
    }
    void ReleaseKey(int id){
        if(!mouseKeys.Remove(id))UnregisterHotKey(handle,id);
        if(mouseKeys.Count==0)mouseButtons.Stop();
    }
    IntPtr HotMessage(IntPtr window,int msg,IntPtr param,IntPtr data,ref bool handled){
        if(msg==0xFF&&liveRing!=null)WheelMouse(data);
        if(msg==0x312&&(confirming||Hub.IsVisible&&extraCapture==null)){handled=true;return IntPtr.Zero;}
        if(msg==0x312&&bindingClip!=null){handled=true;KeyAccept.IsEnabled=false;KeyWarning.Text="Эта комбинация уже используется в Vox.";return IntPtr.Zero;}
        if(msg==0x312&&(recording>=0||extraCapture!=null)){
            handled=true;
            bool same=recording>=0?param.ToInt32()==100+recording:
                ext.TryGetValue(param.ToInt32(),out string owner)&&owner==extraCapture;
            if(same){extraCapture=null;CancelBind();BindLabels();Status.Text=Hint.Text="Назначение не изменилось.";}
            else Status.Text=Hint.Text="Это сочетание уже занято в Vox. Нажми другое или Esc.";
            return IntPtr.Zero;
        }
        if(msg==0x312&&param.ToInt64()>=500){handled=true;int id=param.ToInt32();if(recording<0&&extraCapture==null)Dispatcher.InvokeAsync(()=>ExtraAction(id));return IntPtr.Zero;}
        if(msg==0x312 && param.ToInt64()>=100 && param.ToInt64()<=102){
            handled=true;
            int i=param.ToInt32()-100;
            if(recording<0&&extraCapture==null)Dispatcher.InvokeAsync(()=>DoAction(i));
        }
        return IntPtr.Zero;
    }
    void DoAction(int i){
        if(liveRing!=null)EndWheel(false);
        if(i==0&&quiet){SafeVoice();return;}
        if(i==2){if(IsVisible&&tray?.Visible==true)Hide();else RestoreWindow();return;}
        if(i==1){Stop();UpdateReport();Status.Text="Передача остановлена.";return;}
        if(Guide.IsVisible||testing)return;
        if(audio==null){
            if(!scanned||!Ready)Scan();
            if(Ready)Switch(null,null);
            if(audio==null)RestoreWindow();
        }else{
            dry=!dry;RefreshAudio();
            Status.Text=dry?"Голосовые эффекты выключены. Микрофон продолжает передачу.":"Голосовые эффекты включены.";
        }
    }
    static string KeyText(int code){
        if(code==0)return "Не задано";
        int m=code>>16;
        return ((m&2)!=0?"Ctrl + ":"")+((m&4)!=0?"Shift + ":"")+((m&1)!=0?"Alt + ":"")+((m&8)!=0?"Win + ":"")+((code&255) is 5 or 6?"Mouse"+((code&255)-1):(code&255) is >=48 and <=57?((char)(code&255)).ToString():KeyInterop.KeyFromVirtualKey(code&255).ToString());
    }
    void CancelBind(){
        recording=-1;
        if(keyButtons!=null&&prefs.Hotkeys?.Length==3)
            for(int i=0;i<3;i++){
                string text=(keyConflict[i]?"Занято • ":"")+KeyText(prefs.Hotkeys[i]);
                keyButtons[i].ToolTip=text;
                keyButtons[i].Content=new TextBlock{Text=text,MaxWidth=196,TextTrimming=TextTrimming.CharacterEllipsis};
            }
    }
    void BindKey(object sender,RoutedEventArgs e){
        extraCapture=null;BindLabels();CancelBind();recording=int.Parse((string)((Button)sender).Tag);
        keyButtons[recording].Focus();keyButtons[recording].Content="Нажми клавиши…";Hint.Text="Delete снимает назначение, Esc отменяет ввод.";
    }
    void ClearKey(object sender,RoutedEventArgs e){
        string tag=(string)((Button)sender).Tag;
        extraCapture=null;CancelBind();
        if(tag is "!Voices" or "!Sounds" or "!Silence" or "!Safe")RemoveBinding(tag);
        else ClearGlobal(int.Parse(tag));
        BindLabels();SavePrefs();
        if(savedOK)Hint.Text="Назначение снято.";
    }
    void ClearGlobal(int i){
        ReleaseKey(100+i);
        keyConflict[i]=false;prefs.Hotkeys[i]=0;CancelBind();
    }
    void RecordKey(object sender,KeyEventArgs e){
        var k=e.Key==Key.System?e.SystemKey:e.Key;
        if(Hub.IsVisible&&extraCapture==null&&k==Key.Escape){CloseHub(null,null);e.Handled=true;return;}
        if(Options.IsVisible&&k==Key.Escape&&extraCapture==null&&recording<0&&SettingsSearch.Text.Length>0){SettingsSearch.Clear();e.Handled=true;return;}
        if(bindingClip!=null){CaptureSoundKey(e,k);return;}
        if(extraCapture!=null){ReadExtra(e,k);return;}
        if(recording<0){
            if(k==Key.Escape&&Options.IsVisible)ShowOptions(null,null);
            return;
        }
        e.Handled=true;
        if(e.IsRepeat)return;
        if(k==Key.Escape){CancelBind();Hint.Text="";return;}
        if(k==Key.Delete){ClearGlobal(recording);SavePrefs();if(savedOK)Hint.Text="Назначение снято.";return;}
        if(k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)return;
        int m=(int)Keyboard.Modifiers;
        if(System.Numerics.BitOperations.PopCount((uint)m)>2){Hint.Text="Максимум три клавиши.";return;}
        int vk=KeyInterop.VirtualKeyFromKey(k);
        if(vk<=0||vk>254||vk==123){Hint.Text="Эта клавиша недоступна.";return;}
        SetGlobal((m<<16)|vk);
    }
    void SetGlobal(int code){
        int i=recording;
        if(code==prefs.Hotkeys[i]&&!keyConflict[i]){CancelBind();Hint.Text="";return;}
        ReleaseKey(100+i);
        if(Register(i,code)){
            prefs.Hotkeys[i]=code;keyConflict[i]=false;Hint.Text="Назначено    "+KeyText(code);SavePrefs();
        }else{
            keyConflict[i]=!Register(i,prefs.Hotkeys[i]);
            Hint.Text="Комбинация занята или зарезервирована Windows.";
        }
        CancelBind();
    }
}


