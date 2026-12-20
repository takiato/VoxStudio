using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
public partial class VoxWindow {
    readonly HttpClient http=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(35),MaxResponseContentBufferSize=4000000};
    int searchId;
    void QueryKey(object sender,KeyEventArgs e){if(e.Key==Key.Enter)SearchPads(null,null);}
    async void SearchPads(object s,RoutedEventArgs e){
        CancelAudition();page=0;search=Query.Text.Trim();
        if(!web||search==""){RenderPads();return;}
        if(!Streaming){
            Studio.Searches.Remove(search);Studio.Searches.Insert(0,search);
            if(Studio.Searches.Count>12)Studio.Searches.RemoveRange(12,Studio.Searches.Count-12);
        }
        int token=++searchId;
        PadInfo.Text="Ищем на Wikimedia Commons…";
        try{
            var url="https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&generator=search&gsrnamespace=6&gsrlimit=48&prop=imageinfo&iiprop=url%7Csize%7Cextmetadata&iiextmetadatafilter=LicenseShortName%7CArtist&gsrsearch="+Uri.EscapeDataString(search+" filetype:audio");
            using var doc=JsonDocument.Parse(await http.GetStringAsync(url));
            if(token!=searchId||!web)return;
            online.Clear();
            if(doc.RootElement.TryGetProperty("error",out _))throw new IOException("Каталог отклонил запрос. Попробуй другое название.");
            if(doc.RootElement.TryGetProperty("query",out var q)&&q.TryGetProperty("pages",out var pages))
            foreach(var pageInfo in pages.EnumerateArray()){
                if(!pageInfo.TryGetProperty("imageinfo",out var info)||info.GetArrayLength()==0)continue;
                var data=info[0];
                if(!data.TryGetProperty("url",out var raw)||!Allowed(raw.GetString(),out var u))continue;
                if(data.GetProperty("size").GetInt64()>64000000)continue;
                string label="Лицензия на странице источника";
                if(data.TryGetProperty("extmetadata",out var meta)){
                    if(meta.TryGetProperty("LicenseShortName",out var l))label=l.GetProperty("value").GetString();
                    if(meta.TryGetProperty("Artist",out var artist))label+=" • "+System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(artist.GetProperty("value").GetString()??"","<[^>]*>","",System.Text.RegularExpressions.RegexOptions.None,TimeSpan.FromMilliseconds(150)));
                }
                string title=pageInfo.GetProperty("title").GetString();
                online.Add(new Clip{Volume=20,Name=title.Replace("File:",""),Url=u.AbsoluteUri,Source="https://commons.wikimedia.org/?curid="+pageInfo.GetProperty("pageid").GetInt64(),License=label,Music=search.Contains("music",StringComparison.OrdinalIgnoreCase)});
            }
            RenderPads();if(online.Count==0)PadEmpty.Text="Нет подходящих файлов. Попробуй запрос на английском.";
        }catch(Exception ex){PadInfo.Text="Не удалось выполнить поиск";Status.Text=ex.Message;}
    }
    static bool Allowed(string url,out Uri u)=>Uri.TryCreate(url,UriKind.Absolute,out u)&&u.Scheme=="https"&&u.IsDefaultPort&&u.Host=="upload.wikimedia.org"&&u.AbsolutePath.StartsWith("/wikipedia/commons/")&&Path.GetExtension(u.AbsolutePath).ToLowerInvariant() is ".ogg" or ".oga" or ".mp3" or ".wav";
    readonly SemaphoreSlim fetching=new(1,1);
    async Task Fetch(Clip c,CancellationToken cancellation=default){
        await fetching.WaitAsync(cancellation);
        try{
            if(File.Exists(c.FileName))return;
            if(!Allowed(c.Url,out var uri))throw new InvalidDataException();
            var folder=Path.Combine(Path.GetDirectoryName(path),"Sounds");
            Directory.CreateDirectory(folder);
            string dest=Path.Combine(folder,Guid.NewGuid().ToString("N")+Path.GetExtension(uri.AbsolutePath));
            Status.Text="Загрузка • "+c.Name;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);timeout.CancelAfter(TimeSpan.FromSeconds(75));
            using var res=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            res.EnsureSuccessStatusCode();
            if(res.Content.Headers.ContentLength>64000000)throw new IOException("Файл больше 64 МБ.");
            using var input=await res.Content.ReadAsStreamAsync(timeout.Token);
            try{
                using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)){
                    var bytes=new byte[65536];int n;
                    while((n=await input.ReadAsync(bytes,timeout.Token))>0){
                        if(output.Length+n>64000000)throw new IOException("Файл больше 64 МБ.");
                        await output.WriteAsync(bytes.AsMemory(0,n),timeout.Token);
                    }
                }
                c.FileName=dest;
            }catch{if(File.Exists(dest))File.Delete(dest);throw;}
        }finally{fetching.Release();}
    }
    void OpenSource(object s,RoutedEventArgs e){
        if(pickedClip?.Source?.StartsWith("https://commons.wikimedia.org/?curid=")==true)
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(pickedClip.Source){UseShellExecute=true});}catch{Status.Text=pickedClip.Source;}
    }
}