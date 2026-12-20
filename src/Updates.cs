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
    static bool showAfterUpdate,reopen;
    const string HandoffMutex=@"Local\VoxStudio5-UpdatePending";
    const string SetupMutexName=@"Local\VoxStudio5-Setup";
    static bool MutexExists(string name){
        if(!Mutex.TryOpenExisting(name,out var mutex))return false;
        mutex.Dispose();return true;
    }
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
            announced=null;trayNotified=false;ReleaseNotice.Visibility=Visibility.Collapsed;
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
            "Vox закроется, покажет ход установки и сам откроет новую версию. Не запускай приложение повторно.","Установить"))CheckRelease(true,true);
    }
    void ShowHistory(bool visible){
        Changes.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        UpdatePanel.Visibility=!visible?Visibility.Visible:Visibility.Collapsed;
    }
    void ToggleHistory(object sender,RoutedEventArgs e)=>ShowHistory(Changes.Visibility!=Visibility.Visible);
    void RefreshDelay()=>DelayRelease.Content=Studio.Postpone>DateTime.UtcNow?"Снять отсрочку":"Отложить на сутки";
    void DelayUpdate(object sender,RoutedEventArgs e){
        bool delay=sender!=DelayRelease||Studio.Postpone<=DateTime.UtcNow;
        Studio.Postpone=delay?DateTime.UtcNow.AddDays(1):default;
        if(delay){prepared=null;announced=null;}
        ReleaseNotice.Visibility=Visibility.Collapsed;
        SavePrefs();RefreshDelay();
        if(savedOK)Hint.Text=Status.Text=delay?"Отложено до "+Studio.Postpone.ToLocalTime().ToString("dd.MM в HH:mm"):"Отсрочка снята.";
        if(!delay&&UpdateAlerts.IsChecked==true)CheckRelease(false);
    }
    void OpenUpdatePage(object sender,RoutedEventArgs e){
        if(Streaming||Sharing||Guide.IsVisible||confirming||testing||Hub.IsVisible||TintPanel.IsVisible)return;
        RestoreWindow();ReleaseNotice.Visibility=Visibility.Collapsed;
        if(!Options.IsVisible)ShowOptions(this,null);
        OpenPage(8);
    }
    bool trayNotified;
    void RefreshNotice(){
        if((Streaming||Sharing)&&ReleaseNotice.Visibility==Visibility.Visible)announced=null;
        if(Streaming||Sharing||UpdateAlerts.IsChecked!=true||available==null||Studio.Postpone>DateTime.UtcNow){
            ReleaseNotice.Visibility=Visibility.Collapsed;return;
        }
        if(Guide.IsVisible||Hub.IsVisible||Options.IsVisible||DriverNotice.IsVisible||confirming||testing||TintPanel.IsVisible){
            if(ReleaseNotice.IsVisible)announced=null;
            ReleaseNotice.Visibility=Visibility.Collapsed;
            return;
        }
        Announce(available);
    }
    void Announce(ReleaseInfo release){
        string version=release.Number.ToString(3);
        if(announced==version)return;
        if(!IsVisible||WindowState==WindowState.Minimized){
            if(!trayNotified&&tray?.Visible==true){
                try{tray.ShowBalloonTip(6500,Tr("Новая версия Vox Studio")+" "+version,Tr("Нажми, чтобы открыть обновления."),System.Windows.Forms.ToolTipIcon.Info);trayNotified=true;}catch{}
            }
            return;
        }
        announced=version;NewVersion.Text="Vox Studio "+version;
        ReleaseNotice.Visibility=Visibility.Visible;
        if(Animate.IsChecked==true)Fade(ReleaseNotice);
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
            if(!manual)RefreshNotice();else announced=latest.Number.ToString(3);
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
            if(!install&&Studio.Postpone>DateTime.UtcNow)return;
            prepared=latest;
            UpdateState.Text="Версия "+latest.Number.ToString(3)+" готова";
            UpdateDetail.Text=AutoInstall.IsChecked==true?"Установка начнётся при полном выходе из Vox.":"Проверка файла пройдена. Нажми «Установить».";
            if(install){
                if(audio!=null||testing||renew){Hint.Text="Установка отложена до окончания передачи.";return;}
                if(!BackupBeforeUpdate(latest))return;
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
    bool BackupBeforeUpdate(ReleaseInfo release){
        try{
            SavePrefs();if(!savedOK)return false;
            string dir=Path.Combine(Path.GetDirectoryName(path),"Backups");
            Directory.CreateDirectory(dir);
            File.Copy(path,Path.Combine(dir,"before-"+release.Number.ToString(3)+".json"),true);
            return true;
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            LogIssue("update-backup");
            Hint.Text="Не удалось сохранить резервную копию. Обновление отменено.";
            return false;
        }
    }
    void EndUpdates(){
        updateClosed=true;releaseTimer.Stop();updateOperation?.Cancel();
        if(endingSession||prepared==null||!canInstall)return;
        if(!installNow&&(Studio.Postpone>DateTime.UtcNow||AutoInstall.IsChecked!=true||!BackupBeforeUpdate(prepared)))return;
        onExit=prepared;
        reopen=installNow;
    }
    static ProcessStartInfo InstallerInfo(string setup,string directory,bool restart){
        var info=new ProcessStartInfo(setup){UseShellExecute=false,WorkingDirectory=ReleaseInfo.Cache};
        info.ArgumentList.Add(restart?"/SILENT":"/VERYSILENT");
        if(!restart)info.ArgumentList.Add("/SUPPRESSMSGBOXES");
        foreach(string arg in new[]{"/NORESTART","/NOCLOSEAPPLICATIONS","/NORESTARTAPPLICATIONS","/SP-",
            "/DIR="+directory,"/VOXRESTART="+(restart?"1":"0"),"/LOG="+Path.Combine(ReleaseInfo.Cache,"install.log")})
            info.ArgumentList.Add(arg);
        return info;
    }
    static void RunUpdateAfterExit(){
        try{
            if(!ReleaseInfo.Installed)throw new IOException("Изменился каталог установки.");
            using var file=new FileStream(onExit.FilePath,FileMode.Open,FileAccess.Read,FileShare.Read);
            onExit.Verify(file);
            var info=InstallerInfo(onExit.FilePath,Path.GetDirectoryName(Environment.ProcessPath),reopen);
            using var installer=Process.Start(info)??throw new IOException("Нет процесса установки.");
            // Keep the launch gate until Inno Setup has acquired its own mutex.
            // The installer then waits for this process to release the executable.
            for(int i=0;i<600;i++){
                if(MutexExists(SetupMutexName))return;
                if(installer.WaitForExit(50))throw new IOException("Код установки: "+installer.ExitCode);
            }
        }catch(Exception ex){
            MessageBox.Show("Обновление не запустилось. Текущая версия сохранена.\n"+ex.Message,"Vox Studio");
        }
    }
}
