using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;

public partial class VoxWindow {
    int hiddenBands;
    readonly List<(double[] values,int hidden)> eqHistory=new();
    TextBox gainEditor;
    int editingBand=-1;
    Point dragOrigin;
    bool dragMoved;
    bool HiddenBand(int i)=>(hiddenBands&(1<<i))!=0;
    void RememberEq(){
        if(eqHistory.Count==32)eqHistory.RemoveAt(0);
        eqHistory.Add(((double[])eq.Clone(),hiddenBands));
    }
    void UndoEq(){
        CancelGain();
        if(eqHistory.Count==0)return;
        var old=eqHistory[^1];eqHistory.RemoveAt(eqHistory.Count-1);
        old.values.CopyTo(eq,0);hiddenBands=old.hidden;DrawEq();RefreshAudio();
    }
    void ChangeBand(int i,double value,bool remove=false){
        if(!double.IsFinite(value)||value is <-12 or >12)return;
        if(remove)value=0;
        if(eq[i]==value&&HiddenBand(i)==remove)return;
        RememberEq();
        if(remove)hiddenBands|=1<<i;else hiddenBands&=~(1<<i);
        eq[i]=value;DrawEq();RefreshAudio();
    }
    static bool ParseGain(string input,out double value){
        var text=input.Trim().Replace(',','.').Replace('−','-');
        return double.TryParse(text,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,out value)&&double.IsFinite(value)&&value is >=-12 and <=12;
    }
    void CancelGain(){
        var box=gainEditor;gainEditor=null;editingBand=-1;
        if(box!=null)EqPlot.Children.Remove(box);
        BandInfo.Text="±12 dB";
    }
    void FinishGain(bool apply){
        int i=editingBand;
        if(i<0)return;
        if(apply){
            if(!ParseGain(gainEditor.Text,out double v)){
                gainEditor.BorderBrush=Paint("#FF7798");BandInfo.Text="−12 … +12 dB";gainEditor.SelectAll();return;
            }
            ChangeBand(i,v);
        }
        CancelGain();gainLabels[i].Focus();
    }
    void EditGain(int i){
        CancelGain();
        editingBand=i;
        var box=gainEditor=new TextBox{Width=56,Height=25,FontSize=13,
            Background=Paint("#1C192A"),Foreground=Brushes.White,CaretBrush=Brushes.White,
            BorderBrush=(Brush)Resources["ScrollHover"],TextAlignment=TextAlignment.Center,
            VerticalContentAlignment=VerticalAlignment.Center,Text=eq[i].ToString(CultureInfo.InvariantCulture)};
        AutomationProperties.SetName(box,freqNames[i]+" Hz, dB");
        Canvas.SetLeft(box,Math.Min(512,57*i));Canvas.SetTop(box,0);
        EqPlot.Children.Add(box);
        box.PreviewKeyDown+=(_,e)=>{
            if(e.Key is Key.Enter or Key.Escape){e.Handled=true;FinishGain(e.Key==Key.Enter);}
        };
        box.LostKeyboardFocus+=(_,_)=>{if(box==gainEditor)CancelGain();};
        box.Focus();box.SelectAll();
    }
    void WireBand(int i,TextBlock label,TextBlock axis){
        label.Focusable=true;label.Background=axis.Background=Brushes.Transparent;
        label.GotKeyboardFocus+=(_,_)=>label.SetResourceReference(TextBlock.BackgroundProperty,"SelectedFace");
        label.LostKeyboardFocus+=(_,_)=>label.Background=Brushes.Transparent;
        label.KeyDown+=(_,e)=>{
            if(e.Key==Key.Delete)ChangeBand(i,0,true);
            else if(e.Key is Key.Enter or Key.Space){if(HiddenBand(i))ChangeBand(i,0);else EditGain(i);}
            else if(e.Key is Key.Up or Key.Down)ChangeBand(i,Math.Clamp(eq[i]+(e.Key==Key.Up?1:-1),-12,12));
            else if(e.Key==Key.Z&&Keyboard.Modifiers==ModifierKeys.Control)UndoEq();
            else return;
            e.Handled=true;
        };
        axis.MouseLeftButtonDown+=(_,e)=>{
            e.Handled=true;label.Focus();if(HiddenBand(i))ChangeBand(i,0);
        };
        label.MouseLeftButtonDown+=(_,e)=>{
            e.Handled=true;label.Focus();
            if(HiddenBand(i))ChangeBand(i,0);else if(e.ClickCount==2)EditGain(i);
        };
    }
    void BandMenu(object sender,MouseButtonEventArgs e){
        if(gainEditor!=null)return;
        int i=BandAt(e);gainLabels[i].Focus();e.Handled=true;
        var menu=new ContextMenu();
        void AddAction(string ru,string en,Action action,bool enabled=true){
            var item=new MenuItem{Header=prefs.English?en:ru,IsEnabled=enabled};
            item.Click+=(_,_)=>Dispatcher.InvokeAsync(action);menu.Items.Add(item);
        }
        AddAction("Ввести значение…","Enter gain…",()=>EditGain(i));
        if(HiddenBand(i))AddAction("Вернуть точку","Restore point",()=>ChangeBand(i,0));
        else AddAction("Убрать точку","Remove point",()=>ChangeBand(i,0,true));
        AddAction("Отменить изменение","Undo change",UndoEq,eqHistory.Count>0);
        menu.PlacementTarget=gainLabels[i];menu.IsOpen=true;
    }
    int BandAt(MouseEventArgs e)=>Math.Clamp((int)Math.Round((e.GetPosition(EqPlot).X-28)/57),0,9);
    void FlatEq(object s,RoutedEventArgs e){
        CancelGain();RememberEq();hiddenBands=0;Array.Clear(eq);DrawEq();RefreshAudio();
    }
    void SetEq(object s,MouseButtonEventArgs e){
        if(gainEditor!=null)return;
        int i=BandAt(e);gainLabels[i].Focus();
        if(e.ClickCount==2){EditGain(i);return;}
        if(HiddenBand(i))return;
        drag=i;dragOrigin=e.GetPosition(EqPlot);dragMoved=false;
        EqPlot.CaptureMouse();
        if(Math.Abs(dragOrigin.Y-(100-eq[i]*6))>8)DragEq(s,e);
    }
    void DragEq(object s,MouseEventArgs e){
        if(drag<0||e.LeftButton!=MouseButtonState.Pressed)return;
        double y=e.GetPosition(EqPlot).Y;
        if(!dragMoved&&Math.Abs(y-(100-eq[drag]*6))<=8&&Math.Abs(y-dragOrigin.Y)<2)return;
        double v=Math.Clamp(Math.Round((100-y)/6),-12,12);
        if(eq[drag]==v)return;
        if(!dragMoved){RememberEq();dragMoved=true;}
        eq[drag]=v;DrawEq();RefreshAudio();
    }
    void ReleaseEq(object s,MouseButtonEventArgs e){
        if(drag<0)return;
        drag=-1;EqPlot.ReleaseMouseCapture();BandInfo.Text="±12 dB";
    }
}
