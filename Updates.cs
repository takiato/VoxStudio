using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

public partial class VoxWindow {
    readonly DispatcherTimer releaseTimer=new();
    CancellationTokenSource updateOperation;
    ReleaseInfo available,prepared;
    static ReleaseInfo onExit;
    bool endingSession,updateClosed,canInstall,installNow;
    string announced;

    void InitUpdates(){
        VersionLabel.Text="Vox Studio "+ReleaseInfo.Current.ToString(3);
        bool connected=ReleaseInfo.Configured;
        try{canInstall=connected&&ReleaseInfo.Installed;}catch{canInstall=false;}
        UpdateAlerts.IsEnabled=FindRelease.IsEnabled=ReleaseLink.IsEnabled=connected;
        UpdateAlerts.IsChecked=connected&&prefs.CheckReleases;
        AutoInstall.IsEnabled=canInstall;
        AutoInstall.IsChecked=canInstall&&prefs.CheckReleases&&prefs.InstallOnExit;
        UpdateState.Text=connected?"Проверка ещё не выполнялась":"Локальная сборка";
        UpdateDetail.Text=!connected?"Канал GitHub подключается при сборке официального релиза.":
            canInstall?"Канал стабильных версий GitHub.":"Для автоустановки запусти Vox из установленной версии.";
        releaseTimer.Tick+=(_,_)=>{
            releaseTimer.Interval=TimeSpan.FromHours(6);
            if(UpdateAlerts.IsChecked==true)CheckRelease(false);
        };
        if(UpdateAlerts.IsChecked==true){
            releaseTimer.Interval=TimeSpan.FromSeconds(20);releaseTimer.Start();
        }
        if(canInstall)_=Task.Run(CleanOldUpdates);
    }
    static void CleanOldUpdates(){
        try{
            if(!Directory.Exists(ReleaseInfo.Cache))return;
            foreach(var file in Directory.EnumerateFiles(ReleaseInfo.Cache,"Vox-*")){
                var name=Path.GetFileName(file);
                if(!System.Text.RegularExpressions.Regex.IsMatch(name,@"^Vox-[0-9]+\.[0-9]+\.[0-9]+-[a-fA-F0-9]{12}\.exe(\.[a-f0-9]{32}\.part)?$"))continue;
                if(File.GetLastWriteTimeUtc(file)<DateTime.UtcNow.AddDays(-7))File.Delete(file);
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void UpdateOption(object sender,RoutedEventArgs e){
        if(sender==AutoInstall&&AutoInstall.IsChecked==true)UpdateAlerts.IsChecked=true;
        if(UpdateAlerts.IsChecked!=true)AutoInstall.IsChecked=false;
        prefs.CheckReleases=UpdateAlerts.IsChecked==true;
        prefs.InstallOnExit=AutoInstall.IsChecked==true;
        SavePrefs();
        if(!prefs.InstallOnExit)prepared=null;
        if(!savedOK){AutoInstall.IsChecked=false;prepared=null;return;}
        releaseTimer.Stop();
        if(!prefs.CheckReleases){
            updateOperation?.Cancel();
            UpdateState.Text="Уведомления отключены";
            UpdateDetail.Text="Обновления можно проверить вручную.";return;
        }
        if(sender==AutoInstall&&!prefs.InstallOnExit){
            updateOperation?.Cancel();
            UpdateDetail.Text="Автоустановка отключена.";
        }
        releaseTimer.Interval=TimeSpan.FromHours(6);releaseTimer.Start();
        if(sender==UpdateAlerts||prefs.InstallOnExit)CheckRelease(false);
    }
    void OpenReleases(object s,RoutedEventArgs e){
        if(!ReleaseInfo.Configured)return;
        try{Process.Start(new ProcessStartInfo(ReleaseInfo.WebPage){UseShellExecute=true});}
        catch{Hint.Text="Открой "+ReleaseInfo.WebPage;}
    }
    void ManualCheck(object s,RoutedEventArgs e)=>CheckRelease(true);
    void InstallClick(object s,RoutedEventArgs e){
        if(available==null||updateOperation!=null)return;
        if(!canInstall||!available.Immutable){OpenReleases(s,e);return;}
        if(audio!=null||testing||renew){Hint.Text="Сначала останови передачу или заверши тест микрофона.";return;}
        if(Confirm("Установить обновление?","Vox Studio "+available.Number.ToString(3),
            "Vox закроется после загрузки. Когда установка закончится, открой приложение снова.","Установить"))CheckRelease(true,true);
    }
    void Announce(ReleaseInfo release){
        string version=release.Number.ToString(3);
        if(Streaming||announced==version||UpdateAlerts.IsChecked!=true)return;
        announced=version;
        string message="Доступна версия "+version+". Открой «Настройки → Обновления».";
        if(IsVisible)Status.Text=message;
        else try{tray?.ShowBalloonTip(6000,"Vox Studio",message,System.Windows.Forms.ToolTipIcon.Info);}catch{}
    }
    async void CheckRelease(bool manual,bool install=false){
        if(updateClosed||!ReleaseInfo.Configured||updateOperation!=null)return;
        using var op=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        updateOperation=op;FindRelease.IsEnabled=InstallRelease.IsEnabled=false;
        UpdateState.Text="Проверяем GitHub…";UpdateDetail.Text="Ищем стабильную версию для Windows.";
        Hint.Text="";
        try{
            var latest=await ReleaseInfo.Latest(op.Token);
            op.Token.ThrowIfCancellationRequested();
            if(install&&latest!=available){
                install=false;Hint.Text="Список версий изменился. Проверь новую версию перед установкой.";
            }
            available=latest;
            if(prepared!=latest)prepared=null;
            if(latest==null){
                UpdateState.Text="Установлена последняя версия";
                UpdateDetail.Text="Проверено "+DateTime.Now.ToString("dd.MM.yyyy в HH:mm");return;
            }
            UpdateState.Text="Доступна версия "+latest.Number.ToString(3);
            if(!manual&&Studio.Postpone<=DateTime.UtcNow)Announce(latest);
            if(!canInstall||!latest.Immutable){
                InstallRelease.Content="Открыть релиз";
                UpdateDetail.Text=!canInstall?"Скачай установщик со страницы релизов.":"GitHub не защитил релиз от изменений. Автоустановка недоступна.";
                return;
            }
            InstallRelease.Content="Установить";
            if(!install&&Studio.Postpone>DateTime.UtcNow){UpdateDetail.Text="Отложено до "+Studio.Postpone.ToLocalTime().ToString("dd.MM в HH:mm");return;}
            if(!install&&AutoInstall.IsChecked!=true){
                UpdateDetail.Text="Размер загрузки — "+(latest.Size/1048576d).ToString("0.0")+" МБ.";return;
            }
            UpdateDetail.Text="Начинаем загрузку…";
            op.CancelAfter(TimeSpan.FromMinutes(12));
            var progress=new Progress<int>(n=>{
                if(updateOperation==op&&!op.IsCancellationRequested)UpdateDetail.Text="Загрузка установщика • "+n+" %";
            });
            await Task.Run(()=>latest.Download(op.Token,progress),op.Token);
            op.Token.ThrowIfCancellationRequested();
            prepared=latest;
            UpdateState.Text="Версия "+latest.Number.ToString(3)+" готова";
            UpdateDetail.Text=AutoInstall.IsChecked==true?"Установка начнётся при полном выходе из Vox.":"Проверка файла пройдена. Нажми «Установить».";
            if(install){
                if(audio!=null||testing||renew){Hint.Text="Установка отложена до окончания передачи.";return;}
                SavePrefs();if(!savedOK)return;
                installNow=exit=true;Close();
            }
        }catch(Exception err){
            if(updateClosed||op.IsCancellationRequested&&UpdateAlerts.IsChecked!=true&&!manual)return;
            LogIssue("update-error");UpdateState.Text="Обновление не установлено";
            UpdateDetail.Text=err is InvalidDataException?"Проверка выпуска или файла не пройдена. Установка отменена.":
                err is HttpRequestException h&&h.StatusCode==System.Net.HttpStatusCode.NotFound?"Стабильный релиз пока недоступен.":
                err is UnauthorizedAccessException or IOException?"Проверь свободное место и доступ к папке обновлений.":
                "Не удалось связаться с GitHub. Попробуй позже.";
        }finally{
            updateOperation=null;
            if(!updateClosed){FindRelease.IsEnabled=true;InstallRelease.IsEnabled=available!=null;}
        }
    }
    void EndUpdates(){
        updateClosed=true;releaseTimer.Stop();updateOperation?.Cancel();
        if(!endingSession&&(installNow||Studio.Postpone<=DateTime.UtcNow)&&prepared!=null&&canInstall&&(installNow||AutoInstall.IsChecked==true)){
            try{
                SavePrefs();if(!savedOK)return;
                string dir=Path.Combine(Path.GetDirectoryName(path),"Backups");
                Directory.CreateDirectory(dir);
                File.Copy(path,Path.Combine(dir,"before-"+prepared.Number.ToString(3)+".json"),true);
                onExit=prepared;
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    static void RunUpdateAfterExit(){
        if(onExit==null)return;
        try{
            if(!ReleaseInfo.Installed)return;
            using var file=new FileStream(onExit.FilePath,FileMode.Open,FileAccess.Read,FileShare.Read);
            onExit.Verify(file);
            using var installer=Process.Start(new ProcessStartInfo(onExit.FilePath){
                UseShellExecute=false,WorkingDirectory=ReleaseInfo.Cache,
                Arguments="/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCLOSEAPPLICATIONS /NORESTARTAPPLICATIONS /SP-"
            });
        }catch{MessageBox.Show("Не удалось запустить проверенный установщик. Повтори проверку в Vox.","Vox Studio");}
    }
}
