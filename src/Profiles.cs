using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
public partial class VoxWindow {
    public class Profile {
        public int Resonance {get;set;}
        public bool Clicks {get;set;}
        public bool Tails {get;set;}
        public int HiddenBands {get;set;}
        public double[] Mix {get;set;}
        public bool? Adaptive {get;set;}
        public int Second {get;set;}=1;
        public double Ratio {get;set;}
        public bool Early {get;set;}
        public string Title {get;set;}
        public int Icon {get;set;}
        public int Voice {get;set;}
        public double[] Values {get;set;}
        public bool[] Flags {get;set;}
    }
    Profile active;
    bool savedOK,dry,restoring;
    int picked,offset;
    Slider[] detail;
    CheckBox[] flags;
    FrameworkElement[] pages;
    Button[] navigation;
    static double Db(double v)=>Math.Pow(10,v/20);
    void RefreshAudio(){
        if(changingVoice||restoring)return;
        Quality.Text=(NoiseAI.IsChecked==true||Gate.IsChecked==true||LowCut.IsChecked==true||Agc.IsChecked==true)?"Очистка":"48 кГц";
        if(quickSound?.PreviewSink!=null)quickSound.State=Read() with {Dry=false};
        if(probe!=null)probe.State=Read() with {Dry=false};
        if(audio!=null){
            audio.State=Read();
            Live.Text=audio.Muted?"Жду клавишу":dry?"Без эффектов":"В эфире";
        }
        UpdateTray();
    }
    void SetupPanels(){
        pages=new FrameworkElement[]{Page0,null,null,Page3,Page4,Page5,Page6,Page7,Page8};
        navigation=new Button[]{null,null,null,Nav3,Nav4,Nav5,Nav6,Nav7,Nav8};
        detail=new[]{Tune0,Tune1,Tune2,Tune3,Tune4,Tune5,Tune6};
        flags=new[]{LowCut,Gate,Agc,Limit};
        var labels=new[]{Read0,Read1,Read2,Read3,Read4,Read5,Read6};
        for(int i=0;i<detail.Length;i++){
            var item=detail[i];var label=labels[i];
            item.ValueChanged+=(_,_)=>{label.Text=item.Value.ToString("0")+item.Tag;RefreshAudio();};
        }
        foreach(var item in flags){
            item.Checked+=(_,_)=>RefreshAudio();
            item.Unchecked+=(_,_)=>RefreshAudio();
        }
        SetupShell();
    }
    void RestoreExtras(){
        CloseTray.IsChecked=prefs.CloseTray; StartHidden.IsChecked=prefs.StartHidden;
        Animate.IsChecked=prefs.Animate;Chimes.IsChecked=prefs.Chimes;
        if(prefs.Hotkeys?.Length!=3)prefs.Hotkeys=new[]{0x60056,0,0};
        prefs.Library=(prefs.Library??new List<Profile>()).Where(Valid).ToList();
        if(prefs.Save&&Valid(prefs.Last)){
            RestoreSound(prefs.Last);
            active=prefs.Library.FirstOrDefault(p=>p.Title==prefs.Selected);
            if(active!=null){NameActive();MineClick(null,null);}
        }
        RefreshAudio();
    }
    void EnableCleanup(){
        Gate.IsChecked=Agc.IsChecked=LowCut.IsChecked=Limit.IsChecked=true;
        Tune0.Value=-46; Tune1.Value=28; Tune2.Value=0;
    }
    void ResetDetail(object sender,RoutedEventArgs e){
        Tune3.Value=76; Tune4.Value=260; Tune5.Value=Tune6.Value=0; Limit.IsChecked=false;
    }
    void PageClick(object sender,RoutedEventArgs e)=>OpenPage(int.Parse((string)((Button)sender).Tag));
    void OpenPage(int n){
        extraCapture=null;BindLabels();
        CancelBind();
        Sheet.Width=n==0?626:890;
        SheetTitle.Text=n==0?"Редактор пресета":"Настройки";
        SettingsList.Visibility=SettingsRule.Visibility=n==0?Visibility.Collapsed:Visibility.Visible;
        for(int i=0;i<pages.Length;i++){
            if(pages[i]==null)continue;
            pages[i].Visibility=i==n?Visibility.Visible:Visibility.Collapsed;
            if(i>=3)SelectTab(navigation[i],i==n);
        }
        if(n==8){ShowHistory(false);ReleaseNotice.Visibility=Visibility.Collapsed;RefreshDelay();}
        if(n==6)CheckCall(null,null);
        Hint.Text=n==3?bindIssue:"";
        if(n==0){TitleBox.Text=active?.Title??"Мой голос";MarkIcon(active?.Icon??0);}
        Fade(pages[n]);ScheduleLabels();
    }
    void SavePanel(object sender,RoutedEventArgs e){
        if(Streaming){ShowOptions(this,null);OpenPage(7);Hint.Text="Выключи режим стримера для редактирования личных пресетов.";return;}
        if(Options.Visibility!=Visibility.Visible)ShowOptions(null,null);
        else OpenPage(0);
        TitleBox.Focus();TitleBox.SelectAll();
    }
    void MarkIcon(int id){
        picked=id;
        for(int i=0;i<24;i++)((Button)Icons.Children[i]).BorderBrush=Paint(i==id?"#C1A5FF":"Transparent");
    }
    void Pick(object sender,RoutedEventArgs e)=>MarkIcon(int.Parse((string)((Button)sender).Tag));
    Profile Capture(string name,int icon)=>new Profile{Title=name,Resonance=resonance,Clicks=clickFilter,Tails=roomTails,Mix=CaptureMix(),HiddenBands=hiddenBands,Adaptive=six.Smart,Second=BlendVoice.SelectedIndex,Ratio=BlendRatio.Value,Early=EarlyDrive.IsChecked==true,Icon=icon,Voice=voice,
        Values=sliders.Concat(detail).Select(s=>s.Value).ToArray(),Flags=flags.Select(c=>c.IsChecked==true).ToArray()};
    bool Valid(Profile p)=>p!=null&&!string.IsNullOrWhiteSpace(p.Title)&&p.Title.Length<=24&&!p.Title.Any(char.IsControl)
        &&p.Icon>=0&&p.Icon<24&&p.Voice>=0&&p.Voice<names.Length&&p.Values?.Length==12&&p.Flags?.Length==4
        &&sliders.Concat(detail).Select((s,i)=>p.Values[i]>=s.Minimum&&p.Values[i]<=s.Maximum).All(v=>v);
    void RestoreSound(Profile p){
        restoring=true;try{
            resonance=Math.Clamp(p.Resonance,-100,100);clickFilter=p.Clicks;roomTails=p.Tails;
            SelectVoice(p.Voice);RestoreMix(p.Mix,p.HiddenBands);
            BlendVoice.SelectedIndex=Math.Clamp(p.Second,0,names.Length-1);
            BlendRatio.Value=Math.Clamp(p.Ratio,0,100);EarlyDrive.IsChecked=p.Early;UpdateBlend();
            int i=0;foreach(var s in sliders.Concat(detail))s.Value=p.Values[i++];
            for(i=0;i<flags.Length;i++)flags[i].IsChecked=p.Flags[i];
            if(p.Adaptive is bool smart){AutoFloor.IsChecked=six.Smart=smart;SyncAudioOptions();}
        }finally{restoring=false;}
        RefreshAudio();
    }
    void NameActive(){
        SetVoiceTitle(PublicName(active));
        foreach(var m in marks)m.Visibility=Visibility.Collapsed;
        ChangedVoice();offset=Math.Max(0,prefs.Library.IndexOf(active)/6);
    }
    void Apply(Profile p){RestoreSound(p);active=p;NameActive();MineClick(null,null);}
    void FactoryClick(object sender,RoutedEventArgs e){
        Gallery.Visibility=Browse.Visibility=Visibility.Visible;Mine.Visibility=Visibility.Collapsed;
        SelectTab(FactoryTab,true);SelectTab(MineTab,false);Fade(Cards);
    }
    void MineClick(object sender,RoutedEventArgs e){
        Gallery.Visibility=Browse.Visibility=Visibility.Collapsed;Mine.Visibility=Visibility.Visible;
        SelectTab(FactoryTab,false);SelectTab(MineTab,true);RenderCards();
    }
    void Prev(object sender,RoutedEventArgs e){offset--;RenderCards();}
    void Next(object sender,RoutedEventArgs e){offset++;RenderCards();}
    void RenderCards(){
        var list=prefs.Library;
        int count=Math.Max(1,(list.Count+5)/6);
        offset=Math.Clamp(offset,0,count-1);
        Empty.Visibility=list.Count==0?Visibility.Visible:Visibility.Collapsed;
        CountText.Text=count>1?$"Страница {offset+1} из {count}":"";
        SavedCards.Children.Clear();
        foreach(var p in list.Skip(offset*6).Take(6)){
            var logo=(Button)Icons.Children[p.Icon];
            var path=(System.Windows.Shapes.Path)((Canvas)((Viewbox)logo.Content).Child).Children[0];
            var copy=new System.Windows.Shapes.Path{Data=path.Data,Stroke=path.Stroke,StrokeThickness=1.8,
                StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
            var tile=new Canvas{Width=24,Height=24};tile.Children.Add(copy);
            var panel=new StackPanel();
            panel.Children.Add(new Viewbox{Width=46,Height=46,Child=tile,Margin=new Thickness(0,0,0,10)});
            panel.Children.Add(new TextBlock{Text=PublicName(p),FontSize=14.5,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center,MaxWidth=150,TextTrimming=TextTrimming.CharacterEllipsis});
            var button=new Button{Style=(Style)FindResource("VoxButton"),Content=panel,Background=logo.Background,Margin=new Thickness(5),
                Padding=new Thickness(0),ToolTip=PublicName(p),BorderBrush=p==active?Paint("#BD9EFF"):Brushes.Transparent,BorderThickness=new Thickness(2)};
            button.Tag=p;EnableSwap(button,SavedCards,SwapUsers);FavoriteVoice(button,"s"+p.Title);if(!Streaming)ApplyCover(panel,p);button.MouseEnter+=HoverSound;button.Click+=(_,_)=>Apply(p);SavedCards.Children.Add(button);
        }
        Fade(SavedCards);
    }
    void Put(Profile p){
        if(!Valid(p)){Hint.Text="Укажи имя до 24 символов.";return;}
        int index=prefs.Library.FindIndex(q=>string.Equals(q.Title,p.Title,StringComparison.OrdinalIgnoreCase));
        if(index>=0){
            if(!Confirm("Заменить пресет?",p.Title,"Текущие настройки заменят сохранённые.","Заменить"))return;
            p.Title=prefs.Library[index].Title; // Keep hotkey, game and artwork identifiers stable.
            prefs.Library[index]=p;
        }else prefs.Library.Add(p);
        Apply(p);SavePrefs();
        if(savedOK){ShowOptions(null,null);Status.Text="Сохранено в «Мои голоса» • "+p.Title;}
    }
    void SavePreset(object sender,RoutedEventArgs e)=>Put(Capture(TitleBox.Text.Trim(),picked));
    void RemovePreset(object sender,RoutedEventArgs e){
        if(active==null){Hint.Text="Сначала выбери сохранённый голос на главном экране.";return;}
        if(!Confirm("Удалить пресет?",active.Title,"Пресет исчезнет из списка «Мои голоса».","Удалить"))return;
        comm.VoiceOrder.Remove("s"+active.Title);six.Favorites.Remove("s"+active.Title);RemoveBinding("s"+active.Title);ex5.Photos.Remove(active.Title);ForgetGame(null,null);prefs.Library.Remove(active);SelectVoice(0);RenderCards();OpenPage(0);SavePrefs();
    }
    void ExportProfile(object sender,RoutedEventArgs e){
        var p=Capture(TitleBox.Text.Trim(),picked);
        if(!Valid(p)){Hint.Text="Укажи имя голоса.";return;}
        var dlg=new SaveFileDialog{Filter="Vox (*.json)|*.json",FileName="Vox-profile.json"};
        if(dlg.ShowDialog(this)==true)try{
            File.WriteAllText(dlg.FileName,JsonSerializer.Serialize(p,new JsonSerializerOptions{WriteIndented=true}));
            Hint.Text="Текущие параметры экспортированы.";
        }catch(Exception ex){Hint.Text=ex.Message;}
    }
    void ImportProfile(object sender,RoutedEventArgs e){
        var dlg=new OpenFileDialog{Filter="Vox (*.json)|*.json"};
        if(dlg.ShowDialog(this)==true)try{
            if(new FileInfo(dlg.FileName).Length>65536)throw new InvalidDataException();
            var p=JsonSerializer.Deserialize<Profile>(File.ReadAllText(dlg.FileName));
            if(!Valid(p))throw new InvalidDataException();
            Put(p);
        }catch(Exception){Hint.Text="Не удалось прочитать пресет Vox. Проверь формат файла.";}
    }
}
