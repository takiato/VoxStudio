using System.Windows;
public partial class VoxWindow {
    bool restoreMonitoring,wasGuarded;
    bool Sharing=>ShareMode.IsChecked==true;
    static bool SystemInput(string name){
        if(string.IsNullOrWhiteSpace(name))return false;
        string n=name.ToLowerInvariant().Replace(" ","").Replace("-","");
        return n.Contains("stereomix")||n.Contains("стереомикш")||n.Contains("whatuhear")||
               n.Contains("whatyouhear")||n.Contains("loopback")||n.Contains("waveoutmix")||n.Contains("стереомикс")||n.Contains("мониторвыхода")||n.Contains("stereomischer");
    }
    bool BlockPreview(){
        if(!Sharing)return false;
        Status.Text="Прослушивание отключено в режиме демонстрации экрана.";
        return true;
    }
    void SetSharing(){
        bool guard=Guarded;
        if(guard&&!wasGuarded)restoreMonitoring=MonitorVoice.IsChecked==true;
        wasGuarded=guard;
        MonitorVoice.IsEnabled=!guard;
        MonitorVoice.ToolTip=guard?"Отключено в настройках Discord и связи":null;
        MonitorVoice.IsChecked=!guard&&restoreMonitoring;
        UpdateComparison();ListenClip.IsEnabled=!Sharing&&pickedClip!=null;
        if(Sharing){
            CancelAudition();
            uiOutput?.Dispose();uiOutput=null;
        }
        if(audio!=null){audio.Headset=null;audio.Monitor=false;}
        headset?.Dispose();headset=null;headQueue.ClearBuffer();
        if(guard&&SystemInput(Mic.SelectedItem as string)){
            Stop();if(testing)Mic.IsEnabled=false;Mic.SelectedIndex=-1;before=after=null;CancelAudition();UpdateComparison();
            Status.Text="Системный вход отключён. Выбери физический микрофон.";return;
        }
        if(!Sharing&&audio!=null){
            audio.Headset=headQueue;
            audio.Monitor=MonitorVoice.IsChecked==true;
            if(audio.Monitor||audio.Playing!=null)EnsureHeadphones();
        }
        Status.Text=Sharing?"Местное воспроизведение отключено.":guard?"Защита от эха включена.":"Прослушивание голоса снова доступно.";
    }
}
