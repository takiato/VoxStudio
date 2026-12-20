using System.IO;
using System.Linq;
using System.Text.Json;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

public partial class VoxWindow {
    static readonly Dictionary<string,string> English=ReadEnglish();
    static Dictionary<string,string> ReadEnglish(){
        using var file=typeof(VoxWindow).Assembly.GetManifestResourceStream("English.json");
        return JsonSerializer.Deserialize<Dictionary<string,string>>(file);
    }
    static readonly string[] fragments=English.Keys.Where(k=>k.Length>2).OrderByDescending(k=>k.Length).ToArray();
    string Tr(string text){
        if(!prefs.English||string.IsNullOrEmpty(text))return text;
        return Translate(text);
    }
    static string Translate(string text){
        if(string.IsNullOrEmpty(text))return text;
        if(English.TryGetValue(text,out var direct))return direct;
        if(!text.Any(c=>c>='А'&&c<='я'||c=='ё'||c=='Ё'))return text;
        if(text.Contains('\n'))return string.Join("\n",text.Split('\n').Select(Translate));
        if(text.Contains(" из ")&&char.IsDigit(text[^1]))return text.Replace("Страница ","Page ").Replace(" из "," of ");
        if(text.StartsWith("Запоминать последние "))return text.Replace("Запоминать последние ","Keep last ").Replace("секунд голоса","seconds of speech");
        if(text.StartsWith("Версия "))return text.Replace("Версия ","Version ").Replace("готова","ready");
        if(text.StartsWith("CABLE "))return text.Replace("не найден","not found").Replace("найден","ready");
        if(text.Contains("Гц")||text.Contains(" мс")||text.EndsWith(" с"))return text.Replace(" блок "," block ").Replace("буфер","buffer").Replace("Буферы","Buffers").Replace("Среднее","Average").Replace("пик","peak").Replace("Запас на следующий запуск","Extra buffer").Replace(" мс"," ms").Replace(" кГц"," kHz").Replace(" Гц"," Hz").Replace(" с"," s");
        if(text.StartsWith("Опоздания"))return text.Replace("Опоздания","Late blocks").Replace("переполнения","overruns");
        foreach(var k in fragments){
            if(text.StartsWith(k,StringComparison.Ordinal)&&text.Length>k.Length&&
               (char.IsWhiteSpace(text[k.Length])||":.,·•(".Contains(text[k.Length])||char.IsWhiteSpace(k[^1])))
                return English[k]+text[k.Length..];
        }
        return text.Replace(" мс"," ms").Replace(" кГц"," kHz").Replace(" Гц"," Hz").Replace(" пт"," st").Replace(" с."," s.");
    }
    sealed class Original {public string Ru,En;public bool Updating;}
    readonly ConditionalWeakTable<TextBlock,Original> translated=new();
    readonly HashSet<TextBlock> liveLabels=new();
    static readonly DependencyPropertyDescriptor textChanges=DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty,typeof(TextBlock));
    void SetupLanguage(){
        LanguageKey.Content=prefs.English?"EN":"RU";
        ContentRendered+=(_,_)=>SyncLabels();
        AddHandler(Button.ClickEvent,new RoutedEventHandler((_,_)=>ScheduleLabels()),true);
        AddHandler(ComboBox.SelectionChangedEvent,new SelectionChangedEventHandler((_,_)=>ScheduleLabels()),true);
        EventManager.RegisterClassHandler(typeof(FrameworkElement),ToolTipOpeningEvent,new ToolTipEventHandler((s,e)=>{
            if(s is FrameworkElement f&&f.ToolTip is string txt&&txt.Length>0){
                if(prefs.English)f.SetCurrentValue(ToolTipProperty,Translate(txt));
                else if(English.ContainsValue(txt))f.SetCurrentValue(ToolTipProperty,English.First(p=>p.Value==txt).Key);
            }
        }),true);
    }
    bool syncingLabels;
    void ScheduleLabels(){
        if(syncingLabels||!prefs.English||!IsLoaded)return;
        syncingLabels=true;
        Dispatcher.InvokeAsync(()=>{syncingLabels=false;SyncLabels();},System.Windows.Threading.DispatcherPriority.Loaded);
    }
    void SyncLabels(){
        if(!IsLoaded)return;
        foreach(Window w in Application.Current.Windows.Cast<Window>().ToArray()){
            if(!w.IsVisible)continue;
            w.UpdateLayout();
            CheckText(w,b=>{WatchLabel(b,null);Relabel(b,null);});
        }
    }
    void WatchLabel(object sender,RoutedEventArgs e){
        if(sender is not TextBlock b||!liveLabels.Add(b))return;
        b.Unloaded+=ForgetLabel;
        if(prefs.English)textChanges.AddValueChanged(b,Relabel);
        Relabel(b,null);
    }
    void ForgetLabel(object sender,RoutedEventArgs e){
        if(sender is not TextBlock b||!liveLabels.Remove(b))return;
        b.Unloaded-=ForgetLabel;
        if(prefs.English)textChanges.RemoveValueChanged(b,Relabel);
    }
    void Relabel(object sender,EventArgs e){
        var b=(TextBlock)sender;
        if(!prefs.English&&!translated.TryGetValue(b,out _))return;
        if(b.Text==null||b.Text.Length==0)return;
        var item=translated.GetOrCreateValue(b);if(item.Updating)return;
        if(b.Text!=item.En){item.Ru=b.Text;item.En=null;}
        string raw=item.Ru;
        if(raw==null)return;
        bool custom=b.DataContext is Clip or Profile||b==VoiceName&&active!=null||
            (English.ContainsKey(raw)&&(prefs.Library.Any(x=>x.Title==raw)||clips.Any(x=>x.ToneId<0&&x.Name==raw)));
        var target=prefs.English&&!custom?Translate(raw):raw;
        if(target==b.Text)return;
        item.En=target==raw?null:target;
        item.Updating=true;
        try{b.SetCurrentValue(TextBlock.TextProperty,target);}finally{item.Updating=false;}
    }
    void ChangeLanguage(object sender,RoutedEventArgs e){
        prefs.English=!prefs.English;
        LanguageKey.Content=prefs.English?"EN":"RU";
        foreach(var b in liveLabels.ToArray()){
            if(prefs.English)textChanges.AddValueChanged(b,Relabel);
            else textChanges.RemoveValueChanged(b,Relabel);
            Relabel(b,null);
        }
        SyncLabels();UpdateTray();SavePrefs();
    }
}
