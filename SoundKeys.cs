using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

public partial class VoxWindow {
    Clip bindingClip;
    int pendingKey;
    bool confirming;
    bool Confirm(string title,string name,string detail,string action){
        var root=(Border)((DataTemplate)FindResource("ConfirmPanel")).LoadContent();
        var dlg=new Window{Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.WidthAndHeight,
            AllowsTransparency=true,Background=Brushes.Transparent,Content=root,ShowInTaskbar=false,Title=title};
        ((TextBlock)root.FindName("TitleText")).Text=title;
        var item=(TextBlock)root.FindName("ItemText");item.Text=name;item.ToolTip=name;
        ((TextBlock)root.FindName("DetailText")).Text=detail;
        var ok=(Button)root.FindName("Accept");ok.Content=action;
        if(action=="Заменить")ok.Background=Paint("#7145D8");
        ok.Click+=(_,_)=>dlg.DialogResult=true;
        dlg.Loaded+=(_,_)=>((Button)root.FindName("Cancel")).Focus();
        confirming=true;
        try{return dlg.ShowDialog()==true;}finally{confirming=false;}
    }
    Grid BindableTile(Button tile,Clip c){
        var wrapper=new Grid();
        wrapper.Children.Add(tile);
        string label=ex5.Keys.TryGetValue("p"+c.Id,out int code)?KeyText(code).Replace(" + ","+"):"Бинд";
        bool conflict=code!=0&&handle!=IntPtr.Zero&&!ext.ContainsValue("p"+c.Id);
        if(conflict)label="Занято";
        var key=new Button{Style=(Style)FindResource("Flat"),VerticalAlignment=VerticalAlignment.Top,
            HorizontalAlignment=HorizontalAlignment.Right,Height=25,MaxWidth=98,Padding=new Thickness(6,0,6,0),FontSize=12,
            Margin=new Thickness(0,13,14,0),Background=Paint(code==0?"#52090913":"#C225193F"),
            BorderBrush=Paint(conflict?"#B16274":code==0?"#25FFFFFF":"#967BCF"),BorderThickness=new Thickness(1),
            Content=code==0?(object)label:new TextBlock{Text=label,TextTrimming=TextTrimming.CharacterEllipsis},ContentTemplate=code==0?(DataTemplate)FindResource("Label.bind"):null,
            Foreground=Paint(conflict?"#FFAFBC":code==0?"#E8E5F6":"#F5EDFF"),
            ToolTip=code==0?"Назначить клавиши":KeyText(code)};
        key.Click+=(_,_)=>OpenSoundKey(c);wrapper.Children.Add(key);return wrapper;
    }
    void OpenSoundKey(Clip clip){
        CancelBind();extraCapture=null;bindingClip=pickedClip=clip;
        KeyTrack.Text=clip.Name;KeyTrack.ToolTip=clip.Name;
        bool bound=ex5.Keys.TryGetValue("p"+clip.Id,out pendingKey);
        KeyClear.IsEnabled=bound;KeyAccept.IsEnabled=false;
        KeyPrompt.Text=bound?KeyText(pendingKey):"Нажми клавишу";
        KeyWarning.Text=bound&&!ext.ContainsValue("p"+clip.Id)?"Сочетание занято. Выбери другое.":"";
        Home.IsEnabled=false;KeyOverlay.Visibility=Visibility.Visible;
        KeyOverlay.Focusable=true;Keyboard.Focus(KeyOverlay);Fade(KeyOverlay);
    }
    void CancelSoundKey(object sender,RoutedEventArgs e){
        bindingClip=null;KeyOverlay.Visibility=Visibility.Collapsed;
        Home.IsEnabled=true;RenderPads();ClipBind.Focus();
    }
    void CaptureSoundKey(KeyEventArgs e,Key k){
        e.Handled=true;
        if(e.IsRepeat)return;
        if(k==Key.Escape){CancelSoundKey(null,null);return;}
        if(k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)return;
        int mods=(int)Keyboard.Modifiers,vk=KeyInterop.VirtualKeyFromKey(k);
        KeyAccept.IsEnabled=false;
        if(vk<=0||vk>255||vk==123||System.Numerics.BitOperations.PopCount((uint)mods)>2){
            KeyWarning.Text="Выбери другую клавишу и до двух модификаторов.";return;
        }
        pendingKey=(mods<<16)|vk;
        KeyPrompt.Text=KeyText(pendingKey);KeyWarning.Text="";
        KeyAccept.IsEnabled=true;
    }
    void ApplySoundKey(object sender,RoutedEventArgs e){
        if(bindingClip==null||pendingKey==0)return;
        string id="p"+bindingClip.Id;
        if(!ex5.Keys.TryGetValue(id,out int prev)||prev!=pendingKey||!ext.ContainsValue(id)){
            if(!Register(nextId,pendingKey)){KeyWarning.Text="Сочетание занято или зарезервировано Windows.";return;}
            RemoveBinding(id);ext[nextId++]=id;ex5.Keys[id]=pendingKey;SavePrefs();
        }
        CancelSoundKey(null,null);
    }
    void ClearSoundKey(object sender,RoutedEventArgs e){
        if(bindingClip==null)return;
        RemoveBinding("p"+bindingClip.Id);SavePrefs();CancelSoundKey(null,null);
    }
    void TriggerClip(Clip item){
        if(audio!=null){PlayAir(item);return;}
        if(BlockPreview())return;
        try{Silence(null,null);playingClip=item;Listen(OpenTrack(item),LocalVolume(item),item);RememberSound(item);}
        catch(Exception err){StopPreview();Status.Text=err.Message;}
    }
}
