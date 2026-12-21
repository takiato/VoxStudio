using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using NAudio.Wave;

public partial class VoxWindow {
    void ApplyTypeface(){
        int index=prefs.TypefaceIndex=Math.Clamp(prefs.TypefaceIndex,0,2);
        var selected=(FontFamily)FindResource("Face"+index);
        var reading=index==0?FontWeights.SemiBold:index==1?FontWeights.Medium:FontWeights.Normal;
        // Floating panels are separate windows and resolve resources through the application.
        Application.Current.Resources["VoxType"]=Resources["VoxType"]=selected;
        Application.Current.Resources["DescriptionWeight"]=Resources["DescriptionWeight"]=reading;
        SelectTab(Typeface0,index==0);SelectTab(Typeface1,index==1);SelectTab(Typeface2,index==2);
        if(flash!=null)flash.FontFamily=selected;
        if(flashLabel!=null)flashLabel.FontFamily=selected;
    }
    void ChangeTypeface(object sender,RoutedEventArgs e){
        int next=TagInt(sender);
        if(next==prefs.TypefaceIndex)return;
        prefs.TypefaceIndex=next;ApplyTypeface();
        SetVoiceTitle(VoiceName.Text);
        if(liveRing!=null)EndWheel(false);
        SavePrefs();
    }
    WaveOutEvent uiOutput;
    BufferedWaveProvider uiBuffer;
    long nextHover,lastClick;
    readonly byte[] hoverSample=TickSound(820,.047),clickSample=TickSound(450,.032);
    static byte[] TickSound(double hz,double seconds){
        var bytes=new byte[4*(int)(48000*seconds)];
        for(int i=0;i<bytes.Length/4;i++){
            double t=i/48000.0;
            short v=(short)(1800*Math.Sin(Math.Tau*hz*t*(1-3*t))*Math.Exp(-95*t)*Math.Min(1,t*1100));
            bytes[4*i]=bytes[4*i+2]=(byte)v;bytes[4*i+1]=bytes[4*i+3]=(byte)(v>>8);
        }
        return bytes;
    }
    void HoverSound(object sender,System.Windows.Input.MouseEventArgs e)=>ClickTone(true);
    // One low, softly faded note at the end of a gesture, independent of pitch.
    static readonly byte[] sliderSample=SliderSample();
    static byte[] SliderSample(){
        const int frames=2880;
        var bytes=new byte[4*frames];
        for(int i=0;i<frames;i++){
            double t=i/48000d;
            double fade=Math.Sin(Math.PI*i/(frames-1));
            short v=(short)(390*fade*fade*Math.Sin(Math.Tau*240*t));
            bytes[4*i]=bytes[4*i+2]=(byte)v;
            bytes[4*i+1]=bytes[4*i+3]=(byte)(v>>8);
        }
        return bytes;
    }
    long nextTick;
    Slider pendingSlider;
    static bool SliderKey(Key key)=>key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End;
    void SliderTick(object sender,RoutedPropertyChangedEventArgs<double> e){
        if(e.OriginalSource is not Slider bar||bar==seekBar||restoring||changingVoice||starting||!bar.IsVisible||
           LocalOff||Chimes.IsChecked!=true)return;
        if(bar.IsMouseCaptureWithin||bar.IsKeyboardFocusWithin&&
           (Keyboard.IsKeyDown(Key.Left)||Keyboard.IsKeyDown(Key.Right)||Keyboard.IsKeyDown(Key.Up)||Keyboard.IsKeyDown(Key.Down)||
            Keyboard.IsKeyDown(Key.PageUp)||Keyboard.IsKeyDown(Key.PageDown)||Keyboard.IsKeyDown(Key.Home)||Keyboard.IsKeyDown(Key.End)))
            pendingSlider=bar;
    }
    void EndSliderGesture(){
        var bar=pendingSlider;
        pendingSlider=null;
        long now=Environment.TickCount64;
        if(bar?.IsVisible!=true||!IsActive||now<nextTick)return;
        nextTick=now+220;
        ClickTone(false,sliderSample);
    }
    void ClickTone(bool hover,byte[] tick=null){
        if(LocalOff||Chimes.IsChecked!=true||!IsVisible||Studio==null||Studio.UiVolume<=0||
            !(tick!=null?Studio.Slide:hover?Studio.Hover:Studio.Press))return;
        long now=Environment.TickCount64;
        if(hover&&now<nextHover)return;
        if(hover)nextHover=now+105;
        try{
            if(uiOutput==null){
                uiBuffer=new BufferedWaveProvider(new WaveFormat(48000,16,2)){DiscardOnBufferOverflow=true,BufferDuration=TimeSpan.FromMilliseconds(300)};
                uiOutput=new WaveOutEvent{DeviceNumber=HeadDevice(),DesiredLatency=45,NumberOfBuffers=3};
                uiOutput.Init(uiBuffer);uiOutput.Play();
            }
            var chunk=tick??(hover?hoverSample:clickSample);
            if(Studio.UiVolume!=100){
                var scaled=new byte[chunk.Length];int level=Math.Clamp(Studio.UiVolume,0,100);
                for(int i=0;i<scaled.Length;i+=2){
                    int v=BitConverter.ToInt16(chunk,i)*level/100;scaled[i]=(byte)v;scaled[i+1]=(byte)(v>>8);
                }
                chunk=scaled;
            }
            uiBuffer.AddSamples(chunk,0,chunk.Length);lastClick=now;
        }catch{uiOutput?.Dispose();uiOutput=null;}
    }
    void SelectTheme(object s,RoutedEventArgs e){ex5.Theme=TagInt(s);ex5.Accent=null;PaintLook();}
    double hue,sat,light;
    bool tintBusy;
    void InitializePalette(){
        Hex.TextChanged+=(_,_)=>{
            if(tintBusy)return;
            if(ParseTint(Hex.Text,out var color)){FromColor(color);PaintSample(false);}
            else TintError.Text="Введи 6 символов HEX, например #7952ED";
        };
        PreviewKeyDown+=(_,e)=>{
            if(TintPanel.IsVisible){
                if(e.Key==System.Windows.Input.Key.Escape){CancelTint(null,null);e.Handled=true;}
                else if(e.Key==System.Windows.Input.Key.Enter){AcceptTint(null,null);e.Handled=true;}
            }else if(Guide.IsVisible&&e.Key==System.Windows.Input.Key.Escape){FinishGuide(null,null);e.Handled=true;}
        };
    }
    static bool ParseTint(string input,out Color result){
        result=Colors.Black;
        string t=input.Trim().TrimStart('#');
        if(t.Length!=6||!int.TryParse(t,System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out int num))return false;
        result=Color.FromRgb((byte)(num>>16),(byte)(num>>8),(byte)num);return true;
    }
    Clip tintClip;
    static readonly string[] cardPalette={"#8851FC","#10BDA3","#F7518C","#477BFF","#FD8B38","#22A5EF","#C54FF4","#E44C57","#57B75B","#DDAC1B","#4D5BE8","#9F68FA","#0CBAC9","#EA607A","#91A73F","#5A8DDF"};
    static (string ink,Brush face) CardColors(Clip clip){
        if(!ParseTint(clip.Tint??"",out Color c)){
            // Clip IDs are random. Stable fallback also works for old libraries.
            uint n=0;foreach(char ch in clip.Id)n=unchecked(n*31+ch);
            ParseTint(cardPalette[n%cardPalette.Length],out c);
        }
        Color Mix(byte b,double amount){
            byte Channel(byte x)=>(byte)(x*amount+b*(1-amount));
            return Color.FromRgb(Channel(c.R),Channel(c.G),Channel(c.B));
        }
        var brush=new LinearGradientBrush(Mix(20,.27),Mix(24,.09),45);brush.Freeze();
        return (Mix(255,.55).ToString(),brush);
    }
    void PickCardColor(object sender,RoutedEventArgs e){
        if(web||pickedClip==null)return;
        tintClip=pickedClip;
        TintTitle.Text="Цвет карточки";RandomTint.Visibility=Visibility.Visible;
        if(!ParseTint(tintClip.Tint??"",out var c)){
            uint n=0;foreach(char ch in tintClip.Id)n=unchecked(n*31+ch);
            ParseTint(cardPalette[n%cardPalette.Length],out c);
        }
        FromColor(c);TintPanel.Visibility=Visibility.Visible;PaintSample(true);Fade(TintPanel);Hex.Focus();Hex.SelectAll();
    }
    void RollTint(object sender,RoutedEventArgs e){
        if(tintClip==null)return;
        string pick;do{pick=cardPalette[Random.Shared.Next(cardPalette.Length)];}while(pick==Hex.Text);
        ParseTint(pick,out var c);FromColor(c);PaintSample(true);
    }
    void PickColor(object s,RoutedEventArgs e){
        tintClip=null;TintTitle.Text="Цвет акцента";RandomTint.Visibility=Visibility.Collapsed;
        TintPanel.Visibility=Visibility.Visible;
        FromColor(accentColor);
        PaintSample(true);Fade(TintPanel);Hex.Focus();Hex.SelectAll();
    }
    void FromColor(Color c){
        double r=c.R/255d,g=c.G/255d,b=c.B/255d;
        light=Math.Max(r,Math.Max(g,b));
        double d=light-Math.Min(r,Math.Min(g,b));
        sat=light==0?0:d/light;
        if(d>0)hue=((light==r?(g-b)/d:light==g?2+(b-r)/d:4+(r-g)/d)+6)%6/6;
    }
    Color AsColor(double s,double v){
        byte Ch(int k){
            double a=(k+hue*6)%6;
            return (byte)Math.Round(255*v*(1-s*Math.Clamp(Math.Min(a,4-a),0,1)));
        }
        return Color.FromRgb(Ch(5),Ch(3),Ch(1));
    }
    void PaintSample(bool update){
        Color c=AsColor(sat,light);var baseColor=new SolidColorBrush(AsColor(1,1));
        Spectrum.Background=HueDot.Fill=baseColor;SampleTint.Background=new SolidColorBrush(c);
        Canvas.SetLeft(TintDot,501*sat-9);Canvas.SetTop(TintDot,192*(1-light)-9);Canvas.SetLeft(HueDot,501*hue-10);
        TintError.Text="Формат HEX   #RRGGBB";
        if(update){tintBusy=true;Hex.Text=$"#{c.R:X2}{c.G:X2}{c.B:X2}";tintBusy=false;}
    }
    void TintDown(object s,System.Windows.Input.MouseButtonEventArgs e){((UIElement)s).CaptureMouse();TintMove(s,e);}
    void TintMove(object s,System.Windows.Input.MouseEventArgs e){
        var field=(FrameworkElement)s;
        if(!field.IsMouseCaptured)return;
        var pos=e.GetPosition(field);
        double x=Math.Clamp(pos.X/field.ActualWidth,0,1);
        if(field==HueStrip)hue=x;else{sat=x;light=1-Math.Clamp(pos.Y/field.ActualHeight,0,1);}
        PaintSample(true);
    }
    void TintUp(object s,System.Windows.Input.MouseButtonEventArgs e)=>((UIElement)s).ReleaseMouseCapture();
    void Swatch(object s,RoutedEventArgs e){FromColor(((SolidColorBrush)((Button)s).Background).Color);PaintSample(true);}
    void CancelTint(object s,RoutedEventArgs e){TintPanel.Visibility=Visibility.Collapsed;if(tintClip!=null){tintClip=null;ListenClip.Focus();}else AccentChoice.Focus();}
    void AcceptTint(object s,RoutedEventArgs e){
        if(!ParseTint(Hex.Text,out var c)){TintError.Text="Нужен цвет в формате #RRGGBB";return;}
        if(tintClip!=null){
            tintClip.Tint=$"#{c.R:X2}{c.G:X2}{c.B:X2}";
            CancelTint(null,null);RenderPads();SavePrefs();return;
        }
        ex5.Accent=$"#{c.R:X2}{c.G:X2}{c.B:X2}";
        PaintLook();SavePrefs();CancelTint(null,null);
    }
    void DefaultLook(object s,RoutedEventArgs e){
        ex5.Theme=0;ex5.Accent=null;Alpha.Value=100;Glow.IsChecked=true;ex5.Visual=0;
        prefs.TypefaceIndex=0;ApplyTypeface();SetVoiceTitle(VoiceName.Text);
        PaintLook();DrawWave();SavePrefs();
    }
    void PaintLook(){
        int i=Math.Clamp(ex5.Theme,0,4);
        SelectVisual();
        var skins=new[]{Skin0,Skin1,Skin2,Skin3,Skin4};
        for(int j=0;j<skins.Length;j++)skins[j].BorderBrush=Paint(i==j?"#CFBBFF":"#3A3947");
        AccentChoice.BorderBrush=Paint(ex5.Accent??"#3A3947");
        var accent=ex5.Accent??new[]{"#7952ED","#754AEC","#068A77","#3776C3","#BD3961"}[i];
        Brush color=Paint(accent);
        Background=ShellSurface.Background=Paint(new[]{"#101014","#000000","#071818","#0E192C","#200F19"}[i]);
        var a=((SolidColorBrush)color).Color;
        var wash=new RadialGradientBrush(a,Color.FromArgb(0,a.R,a.G,a.B));
        Halo.Fill=wash;Halo.BeginAnimation(OpacityProperty,null);Halo.Opacity=0;
        if(Glow.IsChecked==true)Halo.BeginAnimation(OpacityProperty,new DoubleAnimation(.045,.16,TimeSpan.FromSeconds(4)){RepeatBehavior=RepeatBehavior.Forever,AutoReverse=true});
        Color Shade(double weight)=>Color.FromRgb((byte)(a.R*weight),(byte)(a.G*weight),(byte)(a.B*weight));
        Color Light(double weight)=>Color.FromRgb((byte)(a.R+(255-a.R)*weight),(byte)(a.G+(255-a.G)*weight),(byte)(a.B+(255-a.B)*weight));
        accentColor=a;
        Hero.Background=new LinearGradientBrush(Color.FromRgb((byte)(20+a.R*.28),(byte)(14+a.G*.29),(byte)(25+a.B*.27)),Color.FromRgb(19,17,41),18);
        static double Linear(byte value){
            double s=value/255d;
            return s<=.04045?s/12.92:Math.Pow((s+.055)/1.055,2.4);
        }
        double luma=.2126*Linear(a.R)+.7152*Linear(a.G)+.0722*Linear(a.B);
        bool darkInk=luma>.19;
        var face=new LinearGradientBrush(Light(darkInk ? .23 : Math.Min(.13,Math.Max(0,.19-luma))),Shade(darkInk?Math.Max(.87,1.12-luma*.64):.84),20);
        face.GradientStops.Add(new GradientStop(a,.48));
        face.Freeze();
        Resources["AccentFace"]=face;
        Resources["AccentInk"]=darkInk?Brushes.Black:Brushes.White;
        // Tinted, dark surfaces keep a light label legible even for pastel accents.
        Color Tint(byte neutral,double weight)=>Color.FromRgb(
            (byte)(neutral+(a.R-neutral)*weight),(byte)(neutral+(a.G-neutral)*weight),
            (byte)(neutral+6+(a.B-neutral-6)*weight));
        var selected=new LinearGradientBrush(Tint(32,.39),Tint(22,.26),26);
        selected.Freeze();
        Resources["SelectedFace"]=selected;
        Resources["SelectedEdge"]=new SolidColorBrush(Tint(91,.52));
        Resources["SoftFace"]=new SolidColorBrush(Tint(25,.19));
        Resources["SoftEdge"]=new SolidColorBrush(Tint(64,.32));
        Resources["ScrollInk"]=new SolidColorBrush(Tint(155,.45));
        Resources["ScrollHover"]=new SolidColorBrush(Tint(215,.38));
        Resources["SoftInk"]=new SolidColorBrush(Tint(240,.19));
        Opacity=Alpha.Value/100;
    }
    void SelectVisual(){
        var choices=new[]{Viz0,Viz1,Viz2};
        for(int i=0;i<3;i++)choices[i].BorderBrush=Paint(i==ex5.Visual?"#BA9CFF":"#35353E");
    }
    void Viz(object s,RoutedEventArgs e){ex5.Visual=TagInt(s);SelectVisual();Go(0);DrawWave();}
    static string PickPhoto(){
        var dlg=new OpenFileDialog{Filter="Изображения|*.png;*.jpg;*.jpeg;*.bmp"};
        return dlg.ShowDialog()==true?dlg.FileName:null;
    }
    readonly Dictionary<string,(DateTime Stamp,BitmapImage Image)> covers=new(StringComparer.OrdinalIgnoreCase);
    ImageSource Photo(string file){
        try{
            if(string.IsNullOrWhiteSpace(file)||!File.Exists(file))return null;
            var stamp=File.GetLastWriteTimeUtc(file);
            if(covers.TryGetValue(file,out var cached)&&cached.Stamp==stamp)return cached.Image;
            var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;
            b.CreateOptions=BitmapCreateOptions.IgnoreImageCache;b.DecodePixelWidth=240;b.UriSource=new Uri(file);
            b.EndInit();b.Freeze();
            if(covers.Count>=16)covers.Remove(covers.Keys.First());
            if(b.PixelHeight<=600)covers[file]=(stamp,b);
            return b;
        }catch{return null;}
    }
    void VoiceCover(object s,RoutedEventArgs e){
        if(active==null){Status.Text="Сначала выбери сохранённый голос.";return;}
        if(PickPhoto() is string file){ex5.Photos[active.Title]=file;RenderCards();SavePrefs();Go(0);MineClick(null,null);}
    }
    void ApplyCover(StackPanel panel,Profile p){
        if(ex5.Photos.TryGetValue(p.Title,out var file)&&Photo(file) is ImageSource pic){
            panel.Children.RemoveAt(0);panel.Children.Insert(0,new Border{Width=78,Height=60,Margin=new Thickness(0,0,0,6),CornerRadius=new CornerRadius(11),Background=new ImageBrush(pic){Stretch=Stretch.UniformToFill}});
        }
    }
    void Backup(object s,RoutedEventArgs e){
        var dlg=new SaveFileDialog{Filter="Vox Studio (*.json)|*.json",FileName="Vox-backup.json"};
        if(dlg.ShowDialog(this)==true)try{SavePrefs();if(savedOK){File.Copy(path,dlg.FileName,true);Status.Text="Копия настроек сохранена.";}}catch(Exception err){Status.Text=err.Message;}
    }
}
