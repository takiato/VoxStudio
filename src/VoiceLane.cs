using System.Windows;
using System.Linq;

sealed record Layer(int Mode,double Pitch,double Robot,double Echo,double Drive,double Gain);
sealed class VoiceLane {
    readonly float[] history=new float[4096],delay=new float[38400];
    const int primeFrames=240; // 5 ms at 48 kHz
    int head,echoHead,mode=-1,priming;
    double phase,carrier,low,high,step,robot,robotStep,drive,norm,echo,scale;
    Settings configured; Layer configuredLayer;
    public void Idle(){mode=-1;configured=null;configuredLayer=null;}
    public void Prepare(Settings s,Layer extra){
        if(s.Dry){Idle();return;}
        if(ReferenceEquals(s,configured)&&ReferenceEquals(extra,configuredLayer))return;
        configured=s;configuredLayer=extra;
        int next=extra?.Mode??s.T.Mode;
        if(mode!=next){
            Array.Clear(history);Array.Clear(delay);Array.Clear(layer);
            priming=primeFrames;
            phase=carrier=low=high=sine=mid=sub=held=0;tick=head=echoHead=0;mode=next;
        }
        step=(1-Math.Pow(2,(extra?.Pitch??s.Pitch)/12))/2400;
        robot=extra?.Robot??s.Robot;
        robotStep=Math.Tau*s.Hertz/48000;
        drive=extra?.Drive??s.Drive;
        norm=drive>0?Math.Tanh(drive):1;
        echo=extra?.Echo??s.Echo;
        scale=extra?.Gain??1;
    }
    public double Render(double x,Settings s){
        low+=.0233*(x-low);high+=.345*(x-high);
        double writeGain=1-priming/(double)primeFrames;
        x=Character(x,writeGain)+s.Bass*low+s.Air*(x-high);
        if(drive>0&&s.T.Early)x=Math.Tanh(drive*x)/norm;
        // A newly selected effect starts mid-wave. Taper only writes to cold
        // delay lines so their first non-zero sample cannot reappear as a click.
        history[head]=(float)(x*writeGain);
        if(step!=0){
            phase+=step;phase-=Math.Floor(phase);
            double w=.5-.5*Math.Cos(Math.Tau*phase);
            x=Tap(phase)*w+Tap(phase<.5?phase+.5:phase-.5)*(1-w);
        }
        head=(head+1)&4095;
        if(robot>0){
            x*=1-robot+robot*Math.Sin(carrier);
            carrier+=robotStep;if(carrier>=Math.Tau)carrier-=Math.Tau;
        }
        if(drive>0&&!s.T.Early)x=Math.Tanh(drive*x)/norm;
        if(echo>0){
            int read=echoHead-s.Delay;
            x+=echo*delay[read<0?read+delay.Length:read];
        }
        delay[echoHead]=(float)Math.Clamp(x*.65*writeGain,-1,1);
        if(priming>0)priming--;
        if(++echoHead==delay.Length)echoHead=0;
        return x*scale;
    }
    double Tap(double p){
        double pos=head+4096-2-2400*p;
        int i=(int)pos;
        return history[i&4095]*(1-(pos-i))+history[(i+1)&4095]*(pos-i);
    }
    double sine,mid,sub,held;
    long tick;
    readonly float[] layer=new float[4096];
    double Character(double x,double writeGain){
        if(mode<6)return x;
        mid+=.32*(x-mid);sub+=.06*(x-sub);tick++;
        if(mode==6)return Math.Tanh(1.6*(x+.5*sub));
        if(mode==7)return Math.Tanh(4*(mid-sub))*.63;
        if(mode==14)return (mid-sub)*1.55;
        sine+=.00013;if(sine>=1)sine-=1;double w=Math.Sin(Math.Tau*sine);
        layer[tick&4095]=(float)(x*writeGain);
        double copy=layer[(tick-1300-(int)(w*85))&4095];
        switch(mode){


            case 8:return x*.75+copy*.35;
            case 9:return x*.77+copy*.43;
            case 10:return x*.78+copy*.28;
            case 11:return mid*.9+copy*.22;
            case 12:return x*(.66+.3*w)+copy*.5;
            case 13:return Math.Tanh(1.7*x+copy*.95);

            case 15:if(tick%9==0)held=Math.Round(x*80)/80;return tick%17700<2150?copy:held;
            case 16:return Math.Tanh(2.4*(mid-.88*sub))*.76+.22*copy;
            case 17:return Math.Tanh(3.1*(mid-.65*sub))*.71;
            case 18:return Math.Tanh(1.9*x+1.4*sub+.7*copy);
            case 19:return 1.45*(mid-.83*sub)+.24*(x-mid);
            case 20:return (sub*1.35+mid*.24+copy*.25)*(.83+.17*w);
            case 21:return .73*Math.Tanh(5.1*(mid-sub))+.08*x;
            case 22:return x+.42*sub-.35*copy;
            case 23:return .78*x+.34*copy+.17*layer[(tick-2261)&4095];
            case 24:return Math.Tanh(1.8*mid+.5*sub)*(.71+.29*w);
            case 25:return (x*.56+mid*.52)*(.86+.14*w);
            case 26:return 1.18*mid+.57*sub;
            case 27:return .74*x+.41*copy-.18*sub;
            case 28:return Math.Tanh(1.85*(x-.56*sub+.4*copy));
            case 29:return .64*x+.41*copy+.38*layer[(tick-2370+(int)(w*162))&4095];
            case 30:return Math.Tanh(mid+sub*1.5+.31*x);
            case 31:return 1.07*x-.29*sub+.14*copy;
            case 32:return (.75*x+.4*copy)*(.78+.22*w);
            case 33:return .71*mid+.38*copy-.28*layer[(tick-3420)&4095];
            case 34:return Math.Tanh(2.8*(mid-.87*sub))*.75;
            case 35:return 1.14*x-.53*mid+.21*copy+.17*layer[(tick-320)&4095];
            default:return x;
        }
    }


}
public partial class VoxWindow {
    void SetupBlend(){
        BlendVoice.ItemsSource=names;
        BlendVoice.SelectedIndex=1;
        BlendRatio.ValueChanged+=(_,_)=>UpdateBlend();
        BlendVoice.SelectionChanged+=(_,_)=>UpdateBlend();
        EarlyDrive.Click+=(_,_)=>UpdateBlend();
        UpdateBlend();
    }
    Layer BlendLayer(){
        int i=BlendVoice.SelectedIndex;
        if(i<0||i>=presets.Length||BlendRatio.Value<=0)return null;
        var data=presets[i];
        return new Layer(i,data[0],data[1]/100d,data[2]/100d,data[3]/10d,data[4]/100d);
    }
    void UpdateBlend(){
        BlendRatioText.Text=BlendRatio.Value+" %";
        DriveChain.Text=EarlyDrive.IsChecked==true?"Перегруз → Тон → Робот → Эхо":"Тон → Робот → Перегруз → Эхо";
        if(!restoring)RefreshAudio();
    }
    void GoVoice6(object s,RoutedEventArgs e)=>Go(0);
    void ClearBlend(object s,RoutedEventArgs e){BlendRatio.Value=0;EarlyDrive.IsChecked=false;UpdateBlend();}
}
