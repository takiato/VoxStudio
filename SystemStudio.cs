using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Text.Json;
using Microsoft.Win32;

public partial class VoxWindow {
    void ApplyScale(int scale){
        Studio.Scale=Math.Clamp(scale,75,125);
        var area=SystemParameters.WorkArea;
        double width=Math.Min(1148*Studio.Scale/100d,Math.Min(area.Width*.95,area.Height*.94*1148/724));
        MaxWidth=MaxHeight=double.PositiveInfinity;MinWidth=MinHeight=0;
        Width=width;Height=width*724/1148;MinWidth=MaxWidth=Width;MinHeight=MaxHeight=Height;
        if(IsVisible){Left=area.Left+(area.Width-Width)/2;Top=area.Top+(area.Height-Height)/2;}
    }
    void LogIssue(string category){
        if(Studio?.Log!=true||verification)return;
        try{
            string folder=Path.GetDirectoryName(path);Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,"events.log");
            if(File.Exists(file)&&new FileInfo(file).Length>128000)File.Move(file,file+".1",true);
            File.AppendAllText(file,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+category+Environment.NewLine);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void SystemEditor(){
        var l=leftPane;var r=rightPane;
        Heading(l,"Окно и звук");
        var scales=new[]{75,90,100,110,125};
        Add(l,Caption("Масштаб интерфейса · в пределах экрана"));
        Add(l,SelectBox(scales.Select(v=>v==75?"Компактный · 75 %":v+" %").ToArray(),Array.IndexOf(scales,Studio.Scale),i=>ApplyScale(scales[i])));
        ToggleRow(l,"Звуки интерфейса",Chimes.IsChecked==true,b=>Chimes.IsChecked=b);
        ToggleRow(l,"Заглушить Vox в наушниках",MuteLocal.IsChecked==true,b=>{MuteLocal.IsChecked=b;SetSharing();});
        Add(l,Caption("Эти переключатели не изменяют звук в эфире. При демонстрации экрана локальный звук отключён."));
        ToggleRow(l,"Журнал сбоев в папке Vox · без записи звука",Studio.Log,b=>Studio.Log=b);
        Heading(l,"Перенос на другой компьютер");
        Add(l,ActionButton("Экспортировать архив ZIP",ExportArchive,"AccentButton"));
        Add(l,Caption("Включает настройки, сочетания, пресеты, аудиофайлы и обложки. Архив может содержать личные записи и пути к файлам. Храни его у себя."));
        Heading(r,"Обновления");
        Add(r,Caption("7.0.0   ·   Смешанные круги, игровой профиль, цвет карточек, плейлисты и раздельная обработка звука."));
        Add(r,Caption("6.2.1   ·   Горячие клавиши и управление в игре.\n6.2.0   ·   Проверка новых выпусков и обновление при выходе."));
        Add(r,Row(ActionButton("История версий",()=>OpenReleases(null,null)),ActionButton("Отложить на сутки",()=>{
            Studio.Postpone=DateTime.UtcNow.AddDays(1);prepared=null;SavePrefs();
            HubInfo.Text="Автоустановка отложена до "+Studio.Postpone.ToLocalTime().ToString("dd.MM в HH:mm");
        })));
        Heading(r,"Последние запросы");
        if(Studio.Searches.Count==0||Streaming)Add(r,Caption("Нет доступной истории."));
        else{
            int index=0;
            Add(r,SelectBox(Studio.Searches.ToArray(),0,i=>index=i));
            Add(r,Row(ActionButton("Найти снова",()=>{
                string q=Studio.Searches[index];CloseHub(null,null);Go(1);WebView(null,null);Query.Text=q;SearchPads(null,null);
            }),ActionButton("Очистить историю",()=>{Studio.Searches.Clear();SavePrefs();HubPage(5);})));
        }
        Add(r,ActionButton("Открыть диагностику",()=>{CloseHub(null,null);deskIndex=4;Go(5);}));
        HubInfo.Text="Перед установкой обновления Vox сохранит копию настроек.";
    }
    bool exporting;
    async void ExportArchive(){
        if(exporting)return;
        var dialog=new SaveFileDialog{FileName="VoxStudio-"+DateTime.Now.ToString("yyyy-MM-dd")+".zip",Filter="ZIP|*.zip"};
        if(dialog.ShowDialog(this)!=true)return;
        SavePrefs();if(!savedOK)return;
        string file=dialog.FileName,tmp=file+"."+Guid.NewGuid().ToString("N")+".part";
        exporting=true;
        HubInfo.Text="Сохраняем настройки и медиафайлы…";
        try{
            var json=JsonSerializer.Serialize(prefs);
            int missing=await Task.Run(()=>{
                var copy=JsonSerializer.Deserialize<Preferences>(json);
                using var zip=ZipFile.Open(tmp,ZipArchiveMode.Create);
                var seen=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                int skipped=0;
                string Include(string source,string folder){
                    if(string.IsNullOrEmpty(source))return source;
                    if(seen.TryGetValue(source,out string existing))return existing;
                    if(!File.Exists(source)){skipped++;return source;}
                    var name=folder+"/"+seen.Count+"-"+Path.GetFileName(source);
                    zip.CreateEntryFromFile(source,"VoxStudio/"+name,CompressionLevel.Fastest);
                    seen.Add(source,name);return name;
                }
                foreach(var c in copy.Ex.Clips){
                    c.FileName=Include(c.FileName,"Sounds");c.Cover=Include(c.Cover,"Covers");
                }
                foreach(var key in copy.Ex.Photos.Keys.ToArray())copy.Ex.Photos[key]=Include(copy.Ex.Photos[key],"Covers");
                using(var writer=new StreamWriter(zip.CreateEntry("VoxStudio/settings.json").Open()))writer.Write(JsonSerializer.Serialize(copy));
                using(var writer=new StreamWriter(zip.CreateEntry("README.txt").Open()))writer.Write("Закрой Vox через трей. Сохрани свою папку %LOCALAPPDATA%\\VoxStudio. Скопируй папку VoxStudio из архива в %LOCALAPPDATA% и запусти Vox. Файлов не найдено при экспорте: "+skipped);
                return skipped;
            });
            File.Move(tmp,file,true);Status.Text=HubInfo.Text="Архив сохранён. Не найдено файлов: "+missing;
        }catch(Exception err){Status.Text=err.Message;}
        finally{exporting=false;try{File.Delete(tmp);}catch(IOException){}}
    }
    void ResolveArchive(){
        var dir=Path.GetDirectoryName(path);
        string Media(string s){
            if(s==null||!(s.StartsWith("Sounds/")||s.StartsWith("Covers/"))||s.Contains("..")||s.Contains(':')||s.Contains('\\'))return s;
            return Path.Combine(dir,s);
        }
        foreach(var c in ex5.Clips){c.FileName=Media(c.FileName);c.Cover=Media(c.Cover);}
        foreach(var key in ex5.Photos.Keys.ToArray())ex5.Photos[key]=Media(ex5.Photos[key]);
    }
    public sealed record Recipe(string Name,int Voice,int Icon,int[] Values);
    async void BrowsePresets(){
        HubInfo.Text="Проверяем каталог Vox Studio…";
        try{
            if(!ReleaseInfo.Configured)throw new IOException("Каталог доступен в официальной версии.");
            var uri="https://raw.githubusercontent.com/"+ReleaseInfo.Repo+"/main/catalog.json";
            var recipes=JsonSerializer.Deserialize<Recipe[]>(await http.GetStringAsync(uri));
            if(!Hub.IsVisible||hubIndex!=3)return;
            var valid=recipes.Where(x=>x!=null&&x.Voice>=0&&x.Voice<names.Length&&x.Icon>=0&&x.Icon<24&&
                x.Name?.Length is >0 and <=24&&!x.Name.Any(char.IsControl)&&x.Values?.Length==5&&
                x.Values.Select((v,i)=>v>=sliders[i].Minimum&&v<=sliders[i].Maximum).All(v=>v)).Take(50).ToArray();
            if(valid.Length==0)throw new IOException("В каталоге нет подходящих пресетов.");
            rightPane.Children.Clear();Heading(rightPane,"Каталог Vox Studio");
            Add(rightPane,Caption("Бесплатные настройки на основе встроенных голосов. Обработка микрофона сохранится."));
            var list=new StackPanel();
            foreach(var recipe in valid){
                var item=ActionButton(recipe.Name+"   ·   "+names[recipe.Voice],()=>{
                    if(Streaming){HubInfo.Text="Сначала выключи режим стримера.";return;}
                    CloseHub(null,null);SelectVoice(recipe.Voice);
                    for(int i=0;i<5;i++)sliders[i].Value=recipe.Values[i];
                    SavePanel(null,null);TitleBox.Text=recipe.Name;MarkIcon(recipe.Icon);
                });
                Add(list,item);
            }
            Add(rightPane,new ScrollViewer{Content=list,Height=265,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden});
            Add(rightPane,ActionButton("Назад",()=>HubPage(3)));
            HubInfo.Text="Выбери рецепт, затем проверь название и нажми «Сохранить».";
        }catch(Exception){HubInfo.Text="Не удалось загрузить каталог. Проверь подключение и повтори позже.";}
    }
}
