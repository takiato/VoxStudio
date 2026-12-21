using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
public partial class VoxWindow {
    public class Extras{
        public bool Seeded{get;set;}
        public bool Toured{get;set;}
        public bool GuideVoice{get;set;}
        public List<Clip> Clips{get;set;}=new();
        public Dictionary<string,int> Keys{get;set;}=new();
        public Dictionary<string,string> Games{get;set;}=new();
        public Dictionary<string,string> Photos{get;set;}=new();
        public int Visual{get;set;}
        public int Theme{get;set;}
        public string Accent{get;set;}
        public int Alpha{get;set;}=100;
        public bool Glow{get;set;}=true;
        public bool Popups{get;set;}=true;
        public bool Auto{get;set;}
        public bool Game{get;set;}
        public bool Eco{get;set;}
        public Workspace Workspace {get;set;}
        public Communication Call{get;set;}=new();
        public bool Share{get;set;}
        public StudioOptions Studio{get;set;}=new();
    }
    Extras ex5=>prefs.Ex;
    int screenId,step;
    long endMessage,endNotice;
    bool alerted,starting=true;
    readonly DispatcherTimer slow=new(){Interval=TimeSpan.FromMilliseconds(950)};
    static void SelectTab(Button tab,bool selected)=>
        System.Windows.Controls.Primitives.Selector.SetIsSelected(tab,selected);
    static int TagInt(object sender)=>int.Parse(((FrameworkElement)sender).Tag.ToString());
    void InitFive(){
        prefs.Ex??=new();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("VoxStudio/7.2.0 (Windows desktop audio search; Wikimedia Commons)");
        ShareMode.IsChecked=ex5.Share;
        InitSix();InitCall();InitPads();SetupMixer();
        foreach(Button card in Cards.Children)card.MouseEnter+=HoverSound;
        InitializePalette();
        Saver.Click+=(_,_)=>Status.Text="Размер буфера изменится при следующем включении передачи.";
        Alpha.Value=ex5.Alpha;Glow.IsChecked=ex5.Glow;Popups.IsChecked=ex5.Popups;
        AutoConnect.IsChecked=ex5.Auto;SwitchGame.IsChecked=ex5.Game;Saver.IsChecked=ex5.Eco;
        Alpha.ValueChanged+=(_,_)=>Opacity=Alpha.Value/100;
        Glow.Click+=(_,_)=>PaintLook();
        PaintLook();InitHub();SetupDrop();
        AddHandler(Slider.ValueChangedEvent,new RoutedPropertyChangedEventHandler<double>(SliderTick),true);
        AddHandler(Mouse.LostMouseCaptureEvent,new MouseEventHandler((_,e)=>{
            if(pendingSlider!=null&&!pendingSlider.IsMouseCaptureWithin)EndSliderGesture();
        }),true);
        AddHandler(Keyboard.KeyUpEvent,new KeyEventHandler((_,e)=>{
            if(SliderKey(e.Key)&&pendingSlider?.IsKeyboardFocusWithin==true)EndSliderGesture();
        }),true);
        Deactivated+=(_,_)=>pendingSlider=null;
        Chimes.Unchecked+=(_,_)=>{pendingSlider=null;uiOutput?.Dispose();uiOutput=null;};
        MuteLocal.Click+=(_,_)=>{SetSharing();SavePrefs();};
        AddHandler(Button.ClickEvent,new RoutedEventHandler((_,e)=>{if(e.OriginalSource is not System.Windows.Controls.Primitives.RepeatButton)ClickTone(false);}),true);
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty,typeof(TextBlock)).AddValueChanged(Status,(_,_)=>{
            if((!Streaming||IsVisible&&screenId==2&&testing)&&!string.IsNullOrEmpty(Status.Text)){
                Bubble.Visibility=Visibility.Visible;Fade(Bubble);endMessage=Environment.TickCount64+3700;
            }
        });
        slow.Tick+=(_,_)=>BackgroundTasks();slow.Start();
    }
    void StoreFive(){
        ex5.Alpha=(int)Alpha.Value;ex5.Glow=Glow.IsChecked==true;ex5.Auto=AutoConnect.IsChecked==true;
        ex5.Game=SwitchGame.IsChecked==true;ex5.Popups=Popups.IsChecked==true;ex5.Eco=Saver.IsChecked==true;ex5.Share=Sharing;
    }
    void EndFive(){
        discordPresence.End();EndQuickSound();
        EndSix();finder?.Close();DisconnectPhone();
        probe?.Dispose();probe=null;
        slow.Stop();previewRequest++;StopPreview();headset?.Dispose();http.Dispose();
        if(mini!=null)mini.Close();flash?.Close();uiOutput?.Dispose();
    }
    void Pulse(){
        long now=Environment.TickCount64;
        if(IsVisible&&!Hub.IsVisible&&!Guide.IsVisible&&!Options.IsVisible&&!TintPanel.IsVisible&&WindowState!=WindowState.Minimized){
            if(screenId==0&&Animate.IsChecked==true)DrawWave();
            if(screenId==2)Meters();
        }
        if(now>endMessage&&Bubble.Visibility==Visibility.Visible){Bubble.Visibility=Visibility.Collapsed;Status.Text="";}
        if(now>endNotice&&flash?.IsVisible==true)flash.Hide();
        HoldTick();ReleaseSounds();
        UpdateSignal(now);
        PulseCallExtras();
        if((guideVoiceRequest!=null||guideVoiceOutput!=null)&&!CanNarrateGuide())StopGuideNarration();
    }
    void Navigate(object s,RoutedEventArgs e)=>Go(TagInt(s));
    void Go(int n,bool tutorial=false){
        if(!tutorial&&(Options.IsVisible||Guide.IsVisible||TintPanel.IsVisible))return;
        if(screenId==1&&n!=1&&web)CancelAudition();extraCapture=null;screenId=n;DriverNotice.Visibility=Visibility.Collapsed;
        if(n!=5)analysisRun?.Cancel();
        var screens=new FrameworkElement[]{Hero,Board,Mix,ControlRoom,Appearance,QuickDesk};
        var sides=new[]{Side0,Side1,Side2,Side3,Side4,Side5};
        for(int i=0;i<screens.Length;i++){
            screens[i].Visibility=n==i?Visibility.Visible:Visibility.Collapsed;
            SelectTab(sides[i],n==i);
        }
        Deck.Visibility=Hero.Visibility;if(n==5)SetDesk(deskIndex);
        ScheduleLabels();
        if(tutorial){screens[n].RenderTransform=Transform.Identity;return;}
        var move=new TranslateTransform();
        screens[n].RenderTransform=move;
        move.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(11,0,TimeSpan.FromMilliseconds(250)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
        Fade(screens[n]);BindLabels();
    }
    void NotifyDriver(){
        if(cable>=0&&hasReturn){DriverNotice.Visibility=Visibility.Collapsed;alerted=false;return;}
        if(Streaming||starting||!scanned||alerted||Guide.Visibility==Visibility.Visible)return;
        alerted=true;DriverNotice.Visibility=Visibility.Visible;Fade(DriverNotice);
    }
    void Later(object s,RoutedEventArgs e)=>DriverNotice.Visibility=Visibility.Collapsed;
    void GetCable(object s,RoutedEventArgs e){Later(null,null);OpenDriver(null,null);}
}
