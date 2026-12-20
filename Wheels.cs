using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using ShapePath=System.Windows.Shapes.Path;

public partial class VoxWindow {
    sealed record Slot(string Name,string Voice,Clip Track,int Art=-1,Profile User=null);
    List<Slot> SlotList(bool sounds){
        if(sounds)return Ordered(clips.OrderByDescending(c=>c.Star),comm.ClipOrder,c=>c.Id).Select(c=>new Slot(c.Name,null,c)).ToList();
        return Ordered(names.Select((n,i)=>new Slot(n,"v"+i,null,i))
            .Concat(prefs.Library.Select(p=>new Slot(PublicName(p),"s"+p.Title,null,-1,p))).OrderByDescending(c=>six.Favorites.Contains(c.Voice)),comm.VoiceOrder,v=>v.Voice).ToList();
    }
    void PinVoice(string id){
        wheelPages[0]=0;
        if(six.Favorites.Remove(id))Status.Text="Голос откреплён.";
        else {six.Favorites.Add(id);Status.Text="Голос закреплён в начале круга.";}
        PinOrder(false,id,six.Favorites.Contains(id));SavePrefs();
    }
    void FavoriteVoice(Button card,string id){
        card.ToolTip="Закрепить или открепить голос  ·  ПКМ";
        card.ToolTipOpening+=(_,_)=>card.ToolTip=(six.Favorites.Contains(id)?"Убрать из начала круга":"В начало круга голосов")+"  ·  ПКМ";
        card.PreviewMouseRightButtonUp+=(_,e)=>{
            e.Handled=true;
            PinVoice(id);
        };
    }
    static readonly string[] soundColors={"#79ECD8","#F895BD","#CDB2FF","#FFD28D","#88BDFD","#FFAC97","#B5E384","#9A9AFF"};
    FrameworkElement WheelArt(Slot slot,int index){
        if(slot.Voice?.StartsWith("@")==true)return Caption(slot.Voice switch{"@stop"=>"■","@safe"=>"FX","@random"=>"?","@sound"=>"♫","@repeat"=>"↻","@pause"=>"Ⅱ","@replay"=>"REC",_=>"S"+(slot.Voice[^1]-'0'+1)},30,"#BAA1FF");
        if(slot.Art>=0)return (FrameworkElement)((DataTemplate)FindResource("WheelVoice"+slot.Art)).LoadContent();
        string file=slot.Track?.Cover;
        if(!Streaming&&slot.User!=null)ex5.Photos.TryGetValue(slot.User.Title,out file);
        if(!string.IsNullOrEmpty(file)&&Photo(file) is ImageSource pic)
            return new Border{Background=new ImageBrush(pic){Stretch=Stretch.UniformToFill},Width=52,Height=52,CornerRadius=new CornerRadius(14)};
        if(slot.User!=null){
            var icon=(Button)Icons.Children[slot.User.Icon];
            var source=(ShapePath)((Canvas)((Viewbox)icon.Content).Child).Children[0];
            var copy=new ShapePath{Data=source.Data,Stroke=source.Stroke,StrokeThickness=1.9,
                StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
            var canvas=new Canvas{Width=24,Height=24};canvas.Children.Add(copy);return canvas;
        }
        var color=slot.Track==null?soundColors[index]:CardColors(slot.Track).ink;
        var bg=new Border{Width=54,Height=54,CornerRadius=new CornerRadius(17),Background=Paint("#23"+color[^6..])};
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        for(int j=0;j<7;j++)row.Children.Add(new Border{Width=3.4,Height=7+Math.Abs(Math.Sin(index*3.3+j*1.62+.3))*23,
            Background=Paint(color),Margin=new Thickness(1.1,0,1.1,0),CornerRadius=new CornerRadius(2)});
        bg.Child=row;return bg;
    }
    sealed class Ring {
        readonly VoxWindow app;
        internal readonly Canvas Root;
        internal readonly List<Slot> Items;
        internal readonly bool Sounds;
        internal int Page,Hot=-1;
        internal readonly CustomWheel Custom;
        int Count=>Custom?.Count??8;
        internal int Pages=>Math.Max(1,(Items.Count+Count-1)/Count);
        internal Slot Choice=>Hot<0?null:Items.ElementAtOrDefault(Page*8+Hot);
        readonly Brush[] fill=new Brush[8];
        T Get<T>(string key) where T:FrameworkElement=>(T)Root.FindName(key);
        internal Ring(VoxWindow app,bool sounds,int page,CustomWheel custom=null){
            Custom=custom;
            this.app=app;Sounds=sounds;Items=custom==null?app.SlotList(sounds):app.ResolveSlots(custom);
            if(custom==null&&!sounds)Items.RemoveAll(v=>app.Studio.Hidden.Contains(v.Voice));
            if(custom==null&&sounds&&app.gameFolder!=null)Items.RemoveAll(v=>v.Track.Folder!=app.gameFolder);
            Page=Math.Clamp(page,0,Pages-1);
            Root=(Canvas)((DataTemplate)app.FindResource("WheelSurface")).LoadContent();
            for(int i=0;i<8;i++)fill[i]=Get<ShapePath>("Slice"+i).Fill;
            if(Count!=8)ResizeSlices();
            var title=Get<TextBlock>("WheelKind");title.MaxWidth=180;title.TextTrimming=TextTrimming.CharacterEllipsis;
            title.Text=custom==null?(sounds?"САУНДПАД":"ГОЛОСА"):app.Streaming?"МОЙ КРУГ":custom.Name;
            DrawPage();
        }
        void ResizeSlices(){
            for(int i=0;i<8;i++){
                var slice=Get<ShapePath>("Slice"+i);
                var panel=(StackPanel)Get<Viewbox>("Art"+i).Parent;
                if(i>=Count){slice.Visibility=panel.Visibility=Visibility.Collapsed;continue;}
                double a=Math.Tau*i/Count,half=Math.PI/Count-.017;
                Point At(double angle,double radius)=>new(260+Math.Sin(angle)*radius,260-Math.Cos(angle)*radius);
                var part=new StreamGeometry();
                using(var c=part.Open()){
                    c.BeginFigure(At(a-half,245),true,true);
                    c.ArcTo(At(a+half,245),new Size(245,245),0,false,SweepDirection.Clockwise,true,false);
                    c.LineTo(At(a+half,112),true,false);
                    c.ArcTo(At(a-half,112),new Size(112,112),0,false,SweepDirection.Counterclockwise,true,false);
                }
                part.Freeze();slice.Data=part;
                var edge=Get<ShapePath>("Edge"+i);
                edge.Data=new PathGeometry(new[]{new PathFigure(At(a-half+.04,249),new PathSegment[]{
                    new ArcSegment(At(a+half-.04,249),new Size(249,249),0,false,SweepDirection.Clockwise,true)},false)});
                Point pos=At(a,178);Canvas.SetLeft(panel,pos.X-56);Canvas.SetTop(panel,pos.Y-39);
            }
        }
        internal int Index(double x,double y){
            return (int)Math.Floor(Math.Atan2(x,-y)*Count/Math.Tau+Count+.5)%Count;
        }
        internal void Turn(int direction){
            if(Pages<=1)return;
            Page=(Page+direction+Pages)%Pages;DrawPage();
        }
        void DrawPage(){
            for(int i=0;i<8;i++){
                var slot=Items.ElementAtOrDefault(Page*8+i);
                Get<Viewbox>("Art"+i).Child=slot==null?null:app.WheelArt(slot,i);
                var word=Get<TextBlock>("Word"+i);
                word.Text=slot?.Name??"";
                bool pinned=slot!=null&&(slot.Track?.Star==true||slot.Voice!=null&&app.six.Favorites.Contains(slot.Voice));
                word.Foreground=pinned?Paint("#FFDB90"):Brushes.White;
                if(pinned)word.Text="★ "+word.Text;
                Get<ShapePath>("Slice"+i).Opacity=slot==null ? .25 : 1;
            }
            Get<TextBlock>("WheelPage").Text=$"{Page+1} из {Pages}";
            Hot=-2;Highlight(-1);
        }
        internal void Highlight(int next){
            if(next==Hot)return;
            Hot=next;
            for(int i=0;i<8;i++){
                var slice=Get<ShapePath>("Slice"+i);
                slice.Fill=i==Hot?(Brush)app.FindResource("SelectedFace"):fill[i];
                slice.Stroke=Paint(i==Hot?"#C8AAFF":"#49435F");
                Get<ShapePath>("Edge"+i).Visibility=i==Hot?Visibility.Visible:Visibility.Collapsed;
            }
            var name=Choice?.Name??(Custom!=null?(Hot<0?"Выбери сектор":"Свободно"):Items.Count==0?"Нет звуков":Sounds?"Выбери звук":"Выбери голос");
            var block=Get<TextBlock>("WheelChoice");
            FitTitle(block,name,184,21,14);
            block.MaxHeight=block.TextWrapping==TextWrapping.Wrap?39:31;
            Get<TextBlock>("WheelHint").Text=Choice==null?"Центр отменяет":Choice.Track==null?"Применить":
                app.audio!=null?"В эфир":app.Sharing?"Прослушивание выкл.":"В наушники";
        }
        internal void Aim(double x,double y,bool preview=false){
            double r=Math.Sqrt(x*x+y*y);
            int next=Index(x,y);
            if(r<112||(preview&&r>248)||Page*8+next>=Items.Count)next=-1;
            Highlight(next);
            var dot=Get<FrameworkElement>("Aim");
            dot.Visibility=preview||r<4?Visibility.Collapsed:Visibility.Visible;
            double scale=Math.Min(1,228/Math.Max(1,r));
            Canvas.SetLeft(dot,254+x*scale);Canvas.SetTop(dot,254+y*scale);
        }
    }
    Ring sampleRing,liveRing;
    readonly int[] wheelPages=new int[2];
    bool showSounds;
    void DisplayRing(){
        var ring=sampleRing=new Ring(this,showSounds,wheelPages[showSounds?1:0]);
        WheelPreview.Child=ring.Root;
        SelectTab(RadialTab0,!showSounds);SelectTab(RadialTab1,showSounds);
        ring.Root.MouseMove+=(_,e)=>{var p=e.GetPosition(ring.Root);ring.Aim(p.X-260,p.Y-260,true);};
        ring.Root.MouseLeave+=(_,_)=>ring.Aim(0,0,true);
        ring.Root.MouseWheel+=(_,e)=>{TurnPreview(e.Delta>0?-1:1);e.Handled=true;};
        ring.Root.MouseRightButtonUp+=(_,e)=>{
            var p=e.GetPosition(ring.Root);ring.Aim(p.X-260,p.Y-260,true);e.Handled=true;
            if(ring.Choice is not Slot slot)return;
            if(slot.Track!=null){
                slot.Track.Star=!slot.Track.Star;PinOrder(true,slot.Track.Id,slot.Track.Star);wheelPages[1]=0;
                Status.Text=slot.Track.Star?"Звук в избранном.":"Звук убран из избранного.";
                RenderPads();SavePrefs();
            }else PinVoice(slot.Voice);
            DisplayRing();
        };
        int origin=-1;
        Point press=default;
        ring.Root.MouseLeftButtonDown+=(_,e)=>{
            press=e.GetPosition(ring.Root);ring.Aim(press.X-260,press.Y-260,true);
            e.Handled=true;
            if(ring.Choice==null)return;
            origin=ring.Page*8+ring.Hot;
            ring.Root.CaptureMouse();
        };
        ring.Root.LostMouseCapture+=(_,_)=>origin=-1;
        ring.Root.MouseLeftButtonUp+=(_,e)=>{
            if(origin<0)return;
            int from=origin;
            var p=e.GetPosition(ring.Root);ring.Aim(p.X-260,p.Y-260,true);
            e.Handled=true;ring.Root.ReleaseMouseCapture();
            if(ring.Choice==null)return;
            int to=ring.Page*8+ring.Hot;
            if(from!=to)SwapSectors(ring,from,to);
            else if((p-press).Length<8)UseSlot(ring.Choice);
        };
    }
    void TurnPreview(int direction){
        sampleRing?.Turn(direction);if(sampleRing!=null)wheelPages[showSounds?1:0]=sampleRing.Page;
    }
    void WheelTab(object s,RoutedEventArgs e){showSounds=TagInt(s)==1;DisplayRing();}
    void WheelPageClick(object s,RoutedEventArgs e)=>TurnPreview(TagInt(s));
    void UseSlot(Slot slot){
        if(testing||slot==null)return;
        if(slot.Track!=null){if(clips.Contains(slot.Track))TriggerClip(slot.Track);}
        else if(slot.Voice.StartsWith("@"))WheelAction(slot.Voice);
        else SwitchVoice(slot.Voice);
    }
    [StructLayout(LayoutKind.Sequential)] struct DeviceRegistration {
        public ushort Page,Usage;public uint Flags; public IntPtr Target;
    }
    [StructLayout(LayoutKind.Sequential)] struct MousePacket {
        public uint Type,Size;public IntPtr Device,Param;
        public ushort Flags,Padding,Buttons;public short Wheel;public uint State;
        public int X,Y;public uint Extra;
    }
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(ref DeviceRegistration data,uint count,uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr input,uint command,out MousePacket packet,ref uint size,uint header);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetWheelStyle(IntPtr h,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")]static extern int SetWheelStyle(IntPtr h,int index,int value);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int cx,int cy,uint flags);
    readonly DispatcherTimer wheelTimer=new(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(16)};
    Window wheelWindow;
    IntPtr wheelOwner;
    int wheelChord,scrollTotal;
    [StructLayout(LayoutKind.Sequential)] struct CursorState {
        public int Size,Flags;public IntPtr Cursor;public int X,Y;
    }
    [DllImport("user32.dll")]static extern bool GetCursorInfo(ref CursorState state);
    bool rawOn,mouseMoved,locked;
    double wheelX,wheelY;
    double rawX,rawY,unit;
    long wheelSince;
    System.Drawing.Point startPoint;
    bool StartMouse(bool on){
        var device=new DeviceRegistration{Page=1,Usage=2,Flags=on?0x100u:1u,Target=on?handle:IntPtr.Zero};
        return RegisterRawInputDevices(ref device,1,(uint)Marshal.SizeOf<DeviceRegistration>());
    }
    // Receive relative mouse movement only while the menu is held. Leave game input untouched.
    void WheelMouse(IntPtr input){
        if(liveRing==null||!rawOn)return;
        uint size=(uint)Marshal.SizeOf<MousePacket>();
        if(GetRawInputData(input,0x10000003,out var p,ref size,(uint)(8+2*IntPtr.Size))!=size||p.Type!=0)return;
        if((p.Flags&1)==0){
            rawX+=p.X/unit;rawY+=p.Y/unit;
            double distance=Math.Sqrt(rawX*rawX+rawY*rawY);
            if(distance>228){rawX*=228/distance;rawY*=228/distance;}
        }
        if((p.Buttons&0x400)!=0){
            scrollTotal+=p.Wheel;
            if(Math.Abs(scrollTotal)>=120){liveRing.Turn(scrollTotal>0?-1:1);scrollTotal=0;}
        }
    }
    static bool Down(int key)=>(GetAsyncKeyState(key)&0x8000)!=0;
    void BeginWheel(bool sounds,int code,CustomWheel custom=null){
        if(quitSix||liveRing!=null||Hub.IsVisible||Guide.IsVisible||Options.IsVisible||TintPanel.IsVisible||bindingClip!=null||testing||confirming||!Down(code&255))return;
        if(sounds&&clips.Count==0){Status.Text="Сначала добавь звук в саундпад.";return;}
        try{
            wheelOwner=GetForegroundWindow();wheelChord=code;startPoint=Forms.Cursor.Position;
            var bounds=Forms.Screen.FromPoint(startPoint).Bounds;
            if(wheelWindow==null){
                wheelWindow=new Window{WindowStyle=WindowStyle.None,AllowsTransparency=true,ResizeMode=ResizeMode.NoResize,
                    WindowStartupLocation=WindowStartupLocation.Manual,ShowInTaskbar=false,Topmost=true,Background=Brushes.Transparent,
                    ShowActivated=false,Focusable=false,IsHitTestVisible=false,Width=520,Height=520};
                var h=new WindowInteropHelper(wheelWindow).EnsureHandle();
                SetWheelStyle(h,-20,GetWheelStyle(h,-20)|0x08000000|0x80|0x20);
            }
            var ring=liveRing=new Ring(this,sounds,custom==null?wheelPages[sounds?1:0]:0,custom);
            var view=new Viewbox{Child=ring.Root,RenderTransformOrigin=new Point(.5,.5)};
            wheelWindow.Content=view;wheelWindow.Opacity=(custom?.Opacity??100)/100d;
            var hwnd=new WindowInteropHelper(wheelWindow).Handle;
            SetWindowPos(hwnd,new IntPtr(-1),bounds.Left+20,bounds.Top+20,0,0,0x11);
            double dpi=VisualTreeHelper.GetDpi(wheelWindow).DpiScaleX;
            int width=(int)Math.Min(520*dpi*(custom?.Size??100)/100,Math.Min(bounds.Width,bounds.Height)*.86);
            unit=width/520d;
            int x=Math.Clamp(startPoint.X-width/2,bounds.Left,bounds.Right-width);
            int y=Math.Clamp(startPoint.Y-width/2,bounds.Top,bounds.Bottom-width);
            if(custom?.Center==true){x=bounds.Left+(bounds.Width-width)/2;y=bounds.Top+(bounds.Height-width)/2;}
            wheelWindow.Width=wheelWindow.Height=width/dpi;
            SetWindowPos(hwnd,new IntPtr(-1),x,y,width,width,0x10);
            wheelX=x+width*.5;wheelY=y+width*.5;
            var cursor=new CursorState{Size=Marshal.SizeOf<CursorState>()};
            locked=custom?.Center==true||GetCursorInfo(ref cursor)&&(cursor.Flags&1)==0;
            mouseMoved=false;rawX=rawY=scrollTotal=0;rawOn=StartMouse(true);wheelSince=Environment.TickCount64;
            wheelWindow.Show();
            if(comm.Motion==1)Fade(view);
            else if(comm.Motion!=3){
                var scale=new ScaleTransform();view.RenderTransform=scale;
                var a=new DoubleAnimation(.89,1,TimeSpan.FromMilliseconds(145)){DecelerationRatio=.9};
                if(comm.Motion==2){a.From=.78;a.Duration=TimeSpan.FromMilliseconds(245);a.EasingFunction=new BackEase{Amplitude=.5,EasingMode=EasingMode.EaseOut};}
                scale.BeginAnimation(ScaleTransform.ScaleXProperty,a);scale.BeginAnimation(ScaleTransform.ScaleYProperty,a);Fade(view);
            }
            wheelTimer.Start();
        }catch(Exception ex){EndWheel(false);Status.Text="Не удалось открыть круг. "+ex.Message;}
    }
    void WheelTick(){
        var ring=liveRing;if(ring==null)return;
        if(Down(27)||GetForegroundWindow()!=wheelOwner||Environment.TickCount64-wheelSince>20000){
            EndWheel(false);return;
        }
        var pos=Forms.Cursor.Position;
        double x=(pos.X-startPoint.X)/unit,y=(pos.Y-startPoint.Y)/unit;
        if(Math.Abs(x)+Math.Abs(y)>7)mouseMoved=true;
        if(rawOn&&!mouseMoved&&Math.Abs(rawX)+Math.Abs(rawY)>24)locked=true;
        if(rawOn&&locked){x=rawX;y=rawY;}
        else if(mouseMoved){x=(pos.X-wheelX)/unit;y=(pos.Y-wheelY)/unit;}
        else x=y=0;
        ring.Aim(x,y);
        if(!ChordDown(wheelChord))EndWheel(true);
    }
    internal static bool ChordDown(int code){
        int mods=code>>16;
        return Down(code&255)&&((mods&1)==0||Down(18))&&((mods&2)==0||Down(17))&&
           ((mods&4)==0||Down(16))&&((mods&8)==0||Down(91)||Down(92));
    }
    void EndWheel(bool apply){
        wheelTimer.Stop();
        if(rawOn){StartMouse(false);rawOn=false;}
        var ring=liveRing;liveRing=null;
        if(wheelWindow!=null){wheelWindow.Hide();wheelWindow.Content=null;}
        if(ring==null)return;
        if(ring.Custom==null)wheelPages[ring.Sounds?1:0]=ring.Page;
        if(apply&&!quitSix&&ring.Choice!=null)UseSlot(ring.Choice);
        if(ring.Custom==null&&!quitSix&&screenId==5&&deskIndex==0){showSounds=ring.Sounds;DisplayRing();}
    }
}