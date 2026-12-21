using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using System.Threading.Tasks;

public partial class VoxWindow {
    readonly double[] eq=new double[10];
    int drag=-1;
    bool testing;
    float[] before,after;
    Tone CurrentTone()=>new((double[])eq.Clone(),Comp.Value/100,DeEss.Value/100,Room.Value/100,NoiseAI.IsChecked==true,voice,BlendLayer(),BlendRatio.Value/100,EarlyDrive.IsChecked==true,resonance,clickFilter,roomTails);
    double[] CaptureMix()=>eq.Concat(new[]{Comp.Value,DeEss.Value,Room.Value,NoiseAI.IsChecked==true?1d:0d}).ToArray();
    void RestoreMix(double[] v,int hidden=0){
        CancelGain();eqHistory.Clear();hiddenBands=hidden&1023;
        if(v?.Length!=14)v=new double[14];
        for(int i=0;i<10;i++)eq[i]=HiddenBand(i)||!double.IsFinite(v[i])?0:Math.Clamp(v[i],-12,12);
        Comp.Value=v[10];DeEss.Value=v[11];Room.Value=v[12];NoiseAI.IsChecked=v[13]>0;
        DrawEq();RefreshAudio();
    }
    void SetupMixer(){
        Mix.PreviewKeyDown+=(_,e)=>{
            if(EqPane.IsVisible&&gainEditor==null&&e.Key==Key.Z&&Keyboard.Modifiers==ModifierKeys.Control){
                UndoEq();e.Handled=true;
            }
        };
        foreach(var slider in new[]{Comp,DeEss,Room})slider.ValueChanged+=(_,_)=>RefreshAudio();
        NoiseAI.Click+=(_,_)=>RefreshAudio();
        MonitorVoice.Click+=(_,_)=>{
            if(MonitorVoice.IsChecked==true){
                EnsureHeadphones();
                if(headset==null)MonitorVoice.IsChecked=false;
                else if(audio==null)Status.Text="Прослушивание начнётся при включении передачи.";
            }
            if(audio!=null)audio.Monitor=MonitorVoice.IsChecked==true;
        };
        DrawEq();
    }
    int mixerMode;
    void MixerTab(object sender,RoutedEventArgs args)=>MixView(TagInt(sender));
    void MixView(int mode){
        mixerMode=mode;
        var panels=new[]{EqPane,Page1,Page2};
        var tabs=new[]{MixTab0,MixTab1,MixTab2};
        for(int i=0;i<3;i++){
            panels[i].Visibility=mode==i?Visibility.Visible:Visibility.Collapsed;
            SelectTab(tabs[i],mode==i);
        }
        DefaultFx.Visibility=mode==2?Visibility.Visible:Visibility.Collapsed;ResetEq.Visibility=mode==0?Visibility.Visible:Visibility.Collapsed;
        Fade(panels[mode]);
    }
    readonly string[] freqNames={"31","62","125","250","500","1k","2k","4k","8k","16k"};
    readonly Ellipse[] handles=new Ellipse[10];
    readonly TextBlock[] gainLabels=new TextBlock[10];
    readonly System.Windows.Shapes.Path curveLine=new(),area=new();
    void DrawEq(){
        var c=EqPlot.Children;
        if(handles[0]==null){
            EqPlot.Cursor=Cursors.Hand;EqPlot.MouseRightButtonUp+=BandMenu;
            EqPlot.LostMouseCapture+=(_,_)=>drag=-1;
            area.Fill=new LinearGradientBrush(Color.FromArgb(126,146,102,255),Color.FromArgb(0,65,36,158),90);
            curveLine.Stroke=new LinearGradientBrush(Color.FromRgb(85,225,209),Color.FromRgb(192,138,255),0);
            curveLine.StrokeThickness=3;
            c.Add(area);c.Add(curveLine);
            for(int i=0;i<10;i++){
                double x=28+i*57;
                c.Add(new Line{X1=x,X2=x,Y1=25,Y2=175,Stroke=Paint("#293342"),StrokeDashArray=new DoubleCollection{2,4}});
                var dot=handles[i]=new Ellipse{Width=14,Height=14,Stroke=Brushes.White,StrokeThickness=2,Fill=Paint(i<4?"#47B4C3":"#8962EE")};
                Canvas.SetLeft(dot,x-7);c.Add(dot);
                var text=new TextBlock{Text=freqNames[i],FontSize=13,Width=52,TextAlignment=TextAlignment.Center,Foreground=Paint("#B5AFCF")};
                Canvas.SetTop(text,181);Canvas.SetLeft(text,x-26);c.Add(text);
                var value=gainLabels[i]=new TextBlock{FontSize=13,Width=50,TextAlignment=TextAlignment.Center,Foreground=Paint("#CEBBFF")};
                Canvas.SetTop(value,3);Canvas.SetLeft(value,x-25);c.Add(value);WireBand(i,value,text);
            }
        }
        var wave=new PathFigure{StartPoint=new Point(3,100-eq[0]*6),IsClosed=false};
        for(int i=0;i<10;i++){
            double x=28+57*i,y=100-6*eq[i];
            if(i==0)wave.Segments.Add(new LineSegment(new Point(x,y),true));
            else wave.Segments.Add(new BezierSegment(new Point(x-29,100-eq[i-1]*6),new Point(x-28,y),new Point(x,y),true));
            Canvas.SetTop(handles[i],y-7);
            handles[i].Visibility=HiddenBand(i)?Visibility.Hidden:Visibility.Visible;
            gainLabels[i].Text=HiddenBand(i)?"+":eq[i].ToString("+0.##;-0.##;0");
            gainLabels[i].ToolTip=HiddenBand(i)?(prefs.English?"Restore point":"Вернуть точку"):eq[i].ToString()+" dB";
            System.Windows.Automation.AutomationProperties.SetName(gainLabels[i],freqNames[i]+" Hz, "+gainLabels[i].ToolTip);
        }
        wave.Segments.Add(new LineSegment(new Point(565,100-6*eq[9]),true));
        curveLine.Data=new PathGeometry(new[]{wave});
        var foot=wave.Clone();
        foot.Segments.Add(new LineSegment(new Point(565,176),false));
        foot.Segments.Add(new LineSegment(new Point(3,176),false));
        foot.IsClosed=true;area.Data=new PathGeometry(new[]{foot});
        BandInfo.Text=drag<0?"±12 dB":freqNames[drag]+" Гц     "+gainLabels[drag].Text+" dB";
    }
    int meterFrame;
    Sound lastMeter;
    readonly double[] inHistory=new double[76],outHistory=new double[76];
    void Meters(){
        if((++meterFrame&1)!=0)return;
        Sound src=probe??audio;
        if(src==null&&lastMeter==null)return;
        if(src!=lastMeter){Array.Clear(inHistory);Array.Clear(outHistory);lastMeter=src;}
        NoSignal.Visibility=src==null?Visibility.Visible:Visibility.Collapsed;
        void Series(double[] samples,double peak,Polyline line,Border bar,TextBlock db){
            double value=20*Math.Log10(Math.Max(peak,.0001));
            double strength=Math.Clamp(1+value/60,0,1);
            db.Text=value<=-60?"−∞ dB":value.ToString("0.0")+" dB";
            bar.Width=Math.Max(0,((FrameworkElement)bar.Parent).ActualWidth*strength);
            Array.Copy(samples,1,samples,0,75);samples[75]=strength;
            var points=new PointCollection(76);
            for(int i=0;i<76;i++)points.Add(new Point(4*i,75-72*samples[i]));
            line.Points=points;
        }
        Series(inHistory,src?.InPeak??0,HistoryIn,Level0,Db0);
        Series(outHistory,src?.Peak??0,HistoryOut,Level1,Db1);
    }
    void TestMic(object s,RoutedEventArgs e)=>Measure(false);
    void Calibrate(object s,RoutedEventArgs e)=>Measure(true);
    Sound probe;
    // Use 20 ms windows to reduce the impact of clicks and pauses during calibration.
    static double TypicalLevel(List<float> samples,int start,int end,double fraction){
        const int window=960;
        end=Math.Min(end,samples.Count);
        var levels=new List<double>();
        for(int pos=start;pos+window<=end;pos+=window){
            double sum=0;
            for(int i=pos;i<pos+window;i++)sum+=samples[i]*samples[i];
            levels.Add(Math.Sqrt(sum/window));
        }
        if(levels.Count<25)throw new InvalidOperationException("Недостаточно звука для калибровки.");
        levels.Sort();return levels[(int)((levels.Count-1)*fraction)];
    }
    async void Measure(bool calibrate){
        if(testing||quickRun!=null||audio!=null||Mic.SelectedIndex<0){Status.Text="Останови передачу и выбери микрофон.";return;}
        if(Guarded&&SystemInput(Mic.SelectedItem as string)){Status.Text="Для теста выбери физический микрофон.";return;}
        EndQuickSound();testing=true;UpdateComparison();Mic.IsEnabled=false;Toggle.IsEnabled=false;
        try{
            Silence(null,null);
            probe=new Sound{State=Read() with {Dry=false}};
            string failure=null;
            if(NAudio.Wave.WaveInEvent.GetCapabilities(ids[Mic.SelectedIndex]).ProductName!=Mic.SelectedItem as string)throw new InvalidOperationException("Обнови список микрофонов.");
            probe.Start(ids[Mic.SelectedIndex],-1,m=>failure=m);
            int length=10;
            for(int i=0;i<length;i++){
                Status.Text=(calibrate?(i<4?"Тишина":"Говори обычным голосом"):"Тест микрофона")+"   •   "+(length-i)+" с";
                await Task.Delay(1000);
                if(Guarded&&(Mic.SelectedIndex<0||SystemInput(Mic.SelectedItem as string)))throw new InvalidOperationException("Вход отключён защитой от эха.");
                if(failure!=null)throw new InvalidOperationException(failure);
            }
            var ready=probe;probe=null;ready.Dispose();
            if(ready.TestIn.Count<48000*(length-1))throw new InvalidOperationException("Не хватает сигнала для теста.");
            if(ready.NoModel)NoiseAI.IsChecked=false;
            if(calibrate){
                double noise=TypicalLevel(ready.TestIn,9600,177600,.70);
                double speech=TypicalLevel(ready.TestIn,211200,480000,.75);
                if(speech<Math.Max(.0004,noise*1.6)){Status.Text="Речь не отличается от фона. Повтори калибровку.";return;}
                NoiseAI.IsChecked=noise>.003&&!ready.NoModel;clickFilter=noise>.002;roomTails=noise>.006;
                EnableCleanup();Tune1.Value=noise>.006?34:noise>.001?27:18;AutoFloor.IsChecked=six.Smart=true;MixView(1);
                Tune0.Value=Math.Clamp(Math.Round(20*Math.Log10(Math.Min(speech*.38,Math.Max(.0001,noise)*2.2))),-65,-25);
                Tune2.Value=Math.Clamp(Math.Round(20*Math.Log10(.09/speech)),-12,12);
                Comp.Value=speech>.12?36:24;SyncAudioOptions();RefreshAudio();SavePrefs();if(!savedOK)return;
                Status.Text=$"Готово • порог {Tune0.Value} dB, усиление {Tune2.Value} dB";
            }else{
                before=ready.TestIn.ToArray();after=ready.TestOut.ToArray();Status.Text=ready.NoModel?"Тест завершён без RNNoise. Библиотека недоступна.":Sharing?"Для сравнения выключи режим демонстрации.":"Запись готова • сравни «До» и «После».";
            }
        }catch(Exception err){Status.Text=err.Message;}
        finally{probe?.Dispose();probe=null;testing=false;UpdateComparison();Toggle.IsEnabled=true;Mic.IsEnabled=true;}
    }
    void UpdateComparison(){
        CompareBefore.IsEnabled=CompareAfter.IsEnabled=before!=null&&after!=null&&!testing&&!LocalOff;
    }
    void Compare(object s,RoutedEventArgs e){
        var buffer=TagInt(s)==0?before:after;
        if(buffer==null||testing){Status.Text="Сначала запиши тест микрофона.";return;}
        try{Listen(FloatStream(buffer),.75f);}catch(Exception err){StopPreview();Status.Text=err.Message;}
    }
}


