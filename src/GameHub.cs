using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using Microsoft.Win32;

public partial class VoxWindow {
    public sealed class CustomWheel {
        public string Id {get;set;}=Guid.NewGuid().ToString("N");
        public string Name {get;set;}="Новый круг";
        public int Count {get;set;}=8;
        public string[] Slots {get;set;}=new string[8];
        public int Size {get;set;}=100;
        public int Opacity {get;set;}=97;
        public bool Center {get;set;}
        public string Key=>"!Wheel"+Id;
    }
    public sealed class Workspace {
        public List<CustomWheel> Wheels {get;set;}=new();
        public Dictionary<string,GameSetup> Games {get;set;}=new();
        public int Mode {get;set;}=1;
        public int Pad {get;set;}=100;
        public int Duck {get;set;}=24;
        public int FadeMs {get;set;}
        public int Scale {get;set;}=100;
        public List<string> Searches {get;set;}=new();
        public List<string> Hidden {get;set;}=new();
        public Dictionary<string,List<string>> Lists {get;set;}=new();
        public DateTime Postpone {get;set;}
        public int Cushion {get;set;}
        public bool BufferAssist {get;set;}=true;
        public bool Log {get;set;}
        public List<string> Likes {get;set;}=new();
        public bool GameEco {get;set;}=true;
        public int UiVolume {get;set;}=70;
        public bool Press {get;set;}=true;
        public bool Hover {get;set;}=true;
        public bool Slide {get;set;}=true;
        public bool Shout {get;set;}
        public bool Match {get;set;}
        public bool Tail {get;set;}=true;
        public bool Wasapi {get;set;}
    }
    Workspace Studio=>ex5.Workspace;
    int hubIndex,sector;
    CustomWheel draft;
    Button customBind;
    TextBlock statsText,transportLabel;
    Slider seekBar;
    bool seeking;
    StackPanel leftPane,rightPane;
    readonly string[] hubTitles={"Мои круги","Игры","Саундпад","Голоса","Звук","Система","Телефон","Действия","Community"};
    void InitHub(){
        ex5.Workspace??=new(){Mode=ex5.Eco?0:1};
        Studio.Wheels??=new();Studio.Games??=new();Studio.Searches??=new();Studio.Hidden??=new();
        Studio.Lists??=new();
        Studio.Wheels.RemoveAll(w=>w==null||w.Slots?.Length!=8||string.IsNullOrEmpty(w.Id));
        foreach(var w in Studio.Wheels){
            w.Count=Math.Clamp(w.Count,4,8);w.Size=Math.Clamp(w.Size,60,130);w.Opacity=Math.Clamp(w.Opacity,45,100);
        }
        Studio.Mode=Math.Clamp(Studio.Mode,0,3);
        if(Studio.Wheels.Count==0){
            var w=new CustomWheel{Name="Быстрый доступ",Count=6};
            w.Slots=new[]{"v0","v3","v1","@random","@stop","@safe",null,null};Studio.Wheels.Add(w);
        }
        draft=Studio.Wheels[0];
        for(int i=0;i<hubTitles.Length;i++){
            int tab=i;
            var b=ActionButton(hubTitles[i],()=>HubPage(tab),"TabButton");
            b.Margin=new Thickness(0,0,6,0);b.Padding=new Thickness(10,5,10,5);
            if(tab==6)b.Visibility=Visibility.Collapsed; // Preserve the existing phone route.
            HubTabs.Children.Add(b);
        }
        Saver.Click+=(_,_)=>Studio.Mode=Saver.IsChecked==true?0:1;
        playerClock.Tick+=(_,_)=>UpdateTransport();SetupMouseBinds();ApplyScale(Studio.Scale);
    }
    void OpenHub(object sender,RoutedEventArgs e){
        if(testing||Options.IsVisible||Guide.IsVisible||liveRing!=null||confirming||bindingClip!=null)return;
        Home.IsEnabled=false;SideRail.IsEnabled=false;
        Hub.Visibility=Visibility.Visible;HubPage(sender is Button b&&b.Tag is string tag?int.Parse(tag):0);
        (hubIndex==6?HubDone:(Button)HubTabs.Children[hubIndex]).Focus();
        if(Animate.IsChecked==true)Fade(HubPanel);
    }
    void CloseHub(object sender,RoutedEventArgs e){
        extraCapture=null;CancelBind();BindLabels();
        Hub.Visibility=Visibility.Collapsed;if(phone!=null&&!phone.Connected)DisconnectPhone();Home.IsEnabled=SideRail.IsEnabled=true;
        HubBody.Children.Clear();customBind=null;statsText=transportLabel=null;seekBar=null;
        SavePrefs();(hubIndex==6?PhoneTop:SettingsTop).Focus();
    }
    void HubPage(int number){
        toolKeys.Clear();hubIndex=number;
        HubBody.Margin=new Thickness(0,number==6?14:0,0,0);
        HubTabs.Visibility=number==6?Visibility.Collapsed:Visibility.Visible;
        HubHeading.Text=Tr(number==6?"Пульт на телефоне":"Игровая студия");
        extraCapture=null;CancelBind();
        HubBody.Children.Clear();HubInfo.Text="";
        statsText=transportLabel=null;seekBar=null;customBind=null;
        for(int i=0;i<hubTitles.Length;i++)SelectTab((Button)HubTabs.Children[i],i==number);
        StackPanel Pane(int col){
            var p=new StackPanel();
            var card=new Border{Child=new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},Background=Paint("#22222D"),CornerRadius=new CornerRadius(17),
                BorderBrush=Paint("#333343"),BorderThickness=new Thickness(1),Padding=new Thickness(18,14,18,12)};
            Grid.SetColumn(card,col);HubBody.Children.Add(card);return p;
        }
        leftPane=Pane(0);rightPane=Pane(2);
        switch(number){
            case 0:WheelEditor();break;
            case 1:GameEditor();break;
            case 2:MusicEditor();break;
            case 3:VoiceExplorer();break;
            case 4:SoundEditor();break;
            case 5:SystemEditor();break;
            case 6:PhoneEditor();break;
            case 7:ToolsEditor();break;
            case 8:CommunityEditor();break;
        }
        if(Animate.IsChecked==true)Fade(HubBody);
        ScheduleLabels();
    }
    static TextBlock Caption(string s,int size=14,string color="#C4C2D6")=>new(){
        Text=s,FontSize=size,Foreground=Paint(color),TextWrapping=TextWrapping.Wrap,
        FontWeight=size>=16?FontWeights.Bold:FontWeights.Medium,VerticalAlignment=VerticalAlignment.Center};
    static void Add(Panel p,FrameworkElement child,int gap=8){
        child.Margin=new Thickness(0,0,0,gap);p.Children.Add(child);
    }
    static void Heading(Panel p,string text)=>Add(p,Caption(text,19,"#FAF8FF"),12);
    Button ActionButton(string text,Action action,string style="SoftButton"){
        var b=new Button{Content=text,Style=(Style)FindResource(style),Height=37,Padding=new Thickness(8,3,8,3),FontSize=14};
        b.Click+=(_,_)=>action();return b;
    }
    static Grid Row(params FrameworkElement[] kids){
        var g=new Grid();
        for(int i=0;i<kids.Length;i++){
            var el=kids[i];g.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(el,i);el.Margin=new Thickness(i==0?0:4,0,i==kids.Length-1?0:4,0);
            g.Children.Add(el);
        }
        return g;
    }
    ComboBox SelectBox(string[] labels,int index,Action<int> change){
        var box=new ComboBox{Style=(Style)FindResource("VoxComboBox"),Height=38,FontSize=14,ItemsSource=labels,
            SelectedIndex=labels.Length==0?-1:Math.Clamp(index,0,labels.Length-1)};
        box.SelectionChanged+=(_,_)=>{if(box.SelectedIndex>=0)change(box.SelectedIndex);};return box;
    }
    TextBox InputBox(string value,string tip){
        return new TextBox{Text=value,ToolTip=tip,Background=Brushes.Transparent,Foreground=Brushes.White,
            BorderThickness=new Thickness(0),CaretBrush=Brushes.White,VerticalContentAlignment=VerticalAlignment.Center,
            MaxLength=36,FontSize=15};
    }
    static Border InputFrame(TextBox box)=>new(){Child=box,Background=Paint("#16161E"),BorderBrush=Paint("#474758"),
        BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Height=38,Padding=new Thickness(12,0,12,0)};
    void ToggleRow(Panel p,string title,bool initial,Action<bool> apply){
        var check=new CheckBox{Style=(Style)FindResource("VoxSetting"),Content=title,IsChecked=initial,Height=29,FontSize=14};
        check.Click+=(_,_)=>apply(check.IsChecked==true);Add(p,check);
    }
    Slider RangeRow(Panel p,string title,int min,int max,int current,Action<int> change,string unit=" %"){
        var number=Caption(current+unit,14,"#C5ADFF");number.HorizontalAlignment=HorizontalAlignment.Right;
        var h=new DockPanel();DockPanel.SetDock(number,Dock.Right);h.Children.Add(number);h.Children.Add(Caption(title,14,"#F1EEFF"));Add(p,h,0);
        var slider=new Slider{Style=(Style)FindResource("VoxSlider"),Minimum=min,Maximum=max,Value=current,Height=23,IsSnapToTickEnabled=true,TickFrequency=1};
        slider.ValueChanged+=(_,_)=>{number.Text=(int)slider.Value+unit;change((int)slider.Value);};
        Add(p,slider,6);return slider;
    }
    List<Slot> WheelChoices(){
        var choices=new List<Slot>{new("Пустой сектор",null,null)};
        foreach(var a in new[]{("Стоп","@stop"),("Обычный голос","@safe"),("Случайный голос","@random"),("Случайный звук","@sound"),("Повторить","@repeat"),("Пауза","@pause"),("Запомнить","@replay")})
            choices.Add(new Slot(a.Item1,a.Item2,null));
        for(int i=0;i<3;i++)choices.Add(new Slot("Сценарий "+(i+1),"@scene"+i,null));
        choices.AddRange(SlotList(false));choices.AddRange(SlotList(true));return choices;
    }
    static string Code(Slot slot)=>slot?.Track==null?slot?.Voice:"p"+slot.Track.Id;
    List<Slot> ResolveSlots(CustomWheel w){
        var choices=WheelChoices();
        return w.Slots.Take(w.Count).Select(id=>id==null?null:choices.Find(x=>Code(x)==id)).ToList();
    }
    void WheelEditor(){
        var l=leftPane;var r=rightPane;
        if(!Studio.Wheels.Contains(draft))draft=Studio.Wheels[0];
        var w=draft;sector=Math.Min(sector,w.Count-1);
        var ring=new Ring(this,false,0,w);
        Add(l,SelectBox(Studio.Wheels.Select(x=>x.Name).ToArray(),Studio.Wheels.IndexOf(w),i=>{draft=Studio.Wheels[i];sector=0;HubPage(0);}),4);
        var view=new Viewbox{Height=343,Child=ring.Root};
        ring.Root.MouseLeftButtonDown+=(_,e)=>{
            var pt=e.GetPosition(ring.Root);
            if((pt-new Point(260,260)).Length<110)return;
            sector=ring.Index(pt.X-260,pt.Y-260);HubPage(0);e.Handled=true;
        };
        ring.Highlight(sector);Add(l,view,3);
        Add(l,Caption("Нажми на сектор и выбери содержимое справа."),0);
        Heading(r,"Редактор круга");
        var name=InputBox(w.Name,"Название круга");name.MaxLength=20;
        name.TextChanged+=(_,_)=>{if(name.Text.Trim().Length>0)w.Name=name.Text.Trim();};
        name.LostKeyboardFocus+=(_,_)=>{int i=Studio.Wheels.IndexOf(w);if(i>=0&&l.Children[0] is ComboBox b&&b.ItemsSource is string[] labels&&i<labels.Length){labels[i]=w.Name;b.Items.Refresh();}};
        Add(r,Row(InputFrame(name),SelectBox(Enumerable.Range(4,5).Select(i=>i+(i==4?" сектора":" секторов")).ToArray(),w.Count-4,i=>{w.Count=i+4;HubPage(0);})));
        var choices=WheelChoices();
        var assigned=choices.FindIndex(v=>Code(v)==w.Slots[sector]);
        Add(r,Caption("Сектор "+(sector+1)+"   ·   "+(assigned<0?"Элемент удалён":"Голос, звук или действие")),4);
        Add(r,SelectBox(choices.Select(v=>(v.Track!=null?"Звук   ·   ":v.Voice==null?"":v.Voice.StartsWith("@")?"Действие   ·   ":"Голос   ·   ")+v.Name).ToArray(),assigned,i=>{w.Slots[sector]=Code(choices[i]);HubPage(0);}));
        Add(r,Caption("Для открытия удерживай клавишу или Mouse4 / Mouse5"),4);
        var shortcut=customBind=ActionButton("Назначить",()=>{});
        shortcut.Tag=w.Key;shortcut.Click+=ExtraKey;RefreshCustomKey();
        Add(r,Row(shortcut,ActionButton("Снять назначение",()=>{RemoveBinding(w.Key);SavePrefs();HubPage(0);})));
        RangeRow(r,"Размер",60,130,w.Size,i=>w.Size=i);
        RangeRow(r,"Непрозрачность",45,100,w.Opacity,i=>w.Opacity=i);
        ToggleRow(r,"Открывать в центре экрана",w.Center,on=>w.Center=on);
        var remove=ActionButton("Удалить",()=>{
            if(!Confirm("Удалить круг?",w.Name,"Пресеты и звуки останутся в библиотеке.","Удалить"))return;
            RemoveBinding(w.Key);Studio.Wheels.Remove(w);foreach(var g in Studio.Games.Values)if(g.Wheel==w.Id)g.Wheel=null;
            SavePrefs();HubPage(0);
        },"StopButton");remove.IsEnabled=Studio.Wheels.Count>1;
        Add(r,Row(ActionButton("+ Новый круг",()=>{
            draft=new CustomWheel{Name="Круг "+(Studio.Wheels.Count+1)};sector=0;Studio.Wheels.Add(draft);HubPage(0);
        },"AccentButton"),remove),0);
        HubInfo.Text="Пустые сектора ничего не запускают. Отпусти клавишу над центром, чтобы отменить выбор.";
    }
    void RefreshCustomKey(){
        if(customBind==null)return;
        var id=(string)customBind.Tag;
        customBind.Content=ex5.Keys.TryGetValue(id,out var code)?(ext.ContainsValue(id)?"":"Занято · ")+KeyText(code):"Назначить";
    }
}
