using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using QRCoder;

public partial class VoxWindow {
    PhoneServer phone;
    static bool PrivateLan(IPAddress ip){
        var b=ip.GetAddressBytes();
        return b.Length==4&&(b[0]==10||b[0]==192&&b[1]==168||b[0]==172&&b[1]>=16&&b[1]<=31);
    }
    static (IPAddress ip,IPAddress mask)[] Lan(){
        try{
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n=>n.OperationalStatus==OperationalStatus.Up&&n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet)
                .SelectMany(n=>n.GetIPProperties().UnicastAddresses)
                .Where(a=>a.Address.AddressFamily==AddressFamily.InterNetwork&&PrivateLan(a.Address)&&a.PrefixLength>=8)
                .Select(a=>(a.Address,a.IPv4Mask)).ToArray();
        }catch(NetworkInformationException){return Array.Empty<(IPAddress,IPAddress)>();}
    }
    static ImageSource PhoneQr(string value){
        using var gen=new QRCodeGenerator();
        using var data=gen.CreateQrCode(value,QRCodeGenerator.ECCLevel.M);
        using var png=new PngByteQRCode(data);
        using var stream=new MemoryStream(png.GetGraphic(6));
        var image=new BitmapImage();
        image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;image.EndInit();image.Freeze();
        return image;
    }
    bool phoneStarting;
    async void StartPhone(IPAddress ip,IPAddress mask){
        if(phoneStarting||phone!=null||Sharing||Streaming)return;
        phoneStarting=true;HubInfo.Text="Подключение…";
        try{
            var assets=await RemoteArtwork();
            if(!Hub.IsVisible||hubIndex!=6||Streaming||Sharing||quitSix)return;
            var server=phone=new PhoneServer(ip,mask,assets,PhoneCommand);
            await System.Threading.Tasks.Task.Run(server.Start);
            if(phone!=server)return;
            if(!Hub.IsVisible||hubIndex!=6||Sharing||Streaming){DisconnectPhone();return;}
            phoneStarting=false;HubPage(6);
        }catch(Exception){
            DisconnectPhone();HubInfo.Text="Не удалось открыть пульт. Проверь сеть и попробуй снова.";
        }finally{phoneStarting=false;}
    }
    void DisconnectPhone(){
        PhoneLight.Visibility=Visibility.Collapsed;
        var old=phone;phone=null;remoteSlots.Clear();
        if(old!=null)_=old.DisposeAsync();
        if(!quitSix&&Hub.IsVisible&&hubIndex==6)HubPage(6);
    }
    void PhoneTick(){
        if(phone!=null&&(phone.Expired||Streaming||Sharing||!phone.Connected&&(!Hub.IsVisible||hubIndex!=6)))DisconnectPhone();
    }
    object PhoneCommand(PhoneServer server,string ip,string command){
        if(server!=phone||quitSix||Sharing||Streaming)return null;
        if(command=="pair"){
            if(Hub.IsVisible&&hubIndex==6)HubPage(6);
            return new{waiting=true};
        }
        bool busy=testing||confirming||bindingClip!=null||Guide.IsVisible||Options.IsVisible||liveRing!=null||TintPanel.IsVisible||extraCapture!=null;
        var live=audio;
        if(command=="stop")Silence(this,null);
        else if(command=="mute"&&live!=null)live.PhoneMute=true;
        else if(!busy){
            if(command=="resume"&&live!=null)live.PhoneMute=false;
            if(command=="pause")PauseTrack(null,null);
            if(command=="fx"&&live!=null&&!quiet){dry=!dry;RefreshAudio();}
            if(!quiet&&command.StartsWith("use-")&&remoteSlots.TryGetValue(command[4..],out var item)){
                if(item.Track!=null&&clips.Contains(item.Track))TriggerClip(item.Track);
                else if(item.Track==null)SwitchVoice(item.Voice);
            }
        }
        string activeId=null;
        foreach(var entry in remoteSlots){
            if(entry.Value.Voice==VoiceId){activeId=entry.Key;break;}
        }
        var state=new{activeId,voice=active==null?Tr(VoiceName.Text):VoiceName.Text,live=live!=null,muted=live?.PhoneMute==true,
            dry,paused=live?.Playing?.Paused==true||preview?.PlaybackState==NAudio.Wave.PlaybackState.Paused,
            track=playingClip?.Name??"",busy,english=prefs.English};
        if(command!="library")return new{state};
        remoteSlots.Clear();
        object[] Items(bool pads)=>SlotList(pads).Take(500).Select(s=>{
            string key=Guid.NewGuid().ToString("N");remoteSlots[key]=s;
            return (object)new{id=key,name=pads||s.User!=null?s.Name:Tr(s.Name),art=s.Art>=0?"v"+s.Art:s.User!=null?"p"+s.User.Icon:null,color=s.Track==null?null:"#"+CardColors(s.Track).ink[^6..]};
        }).ToArray();
        var voices=Items(false);var pads=Items(true);
        var selected=remoteSlots.FirstOrDefault(e=>e.Value.Voice==VoiceId).Key;
        return new{state=state with{activeId=selected},voices,pads};
    }
    readonly Dictionary<string,Slot> remoteSlots=new();
    void PhoneEditor(){
        var l=leftPane;var r=rightPane;
        Heading(l,"Пульт на телефоне");
        Add(l,Caption("Выбирай голос и запускай звуки из браузера, не сворачивая игру. Приложение на телефон не требуется."),16);
        var rows=new[]{("01","Подключи оба устройства к одной домашней сети Wi-Fi."),("02","Включи пульт и отсканируй QR-код камерой телефона."),("03","Сверь код на обоих экранах и подтверди доступ на ПК.")};
        foreach(var row in rows){
            var line=new DockPanel();
            var number=new Border{Child=Caption(row.Item1,15,"#D2BCFF"),Background=Paint("#403059"),CornerRadius=new CornerRadius(12),Padding=new Thickness(10,8,10,8),Margin=new Thickness(0,0,12,0)};
            line.Children.Add(number);line.Children.Add(Caption(row.Item2,15,"#F6F2FE"));Add(l,line,14);
        }
        Add(l,Caption("Используй только доверенную сеть. Локальный HTTP без шифрования. Если Windows запросит доступ, разреши только частные сети."),12);
        Add(l,Caption("Телефон видит названия голосов и звуков. Аудио остаётся на ПК. Запустить передачу можно только на компьютере.",14,"#BCABEA"));
        if(audio?.PhoneMute==true)Add(l,ActionButton("Вернуть голос",()=>{if(audio!=null)audio.PhoneMute=false;HubPage(6);}));
        bool online=phone?.Connected==true;
        Heading(r,online?"Телефон подключён":phone==null?"Подключение":"Сопряжение");
        if(phone==null||phoneStarting){
            var choices=verification?new[]{(ip:IPAddress.Parse("192.0.2.10"),mask:IPAddress.Parse("255.255.255.0"))}:Lan();int index=0;
            Add(r,new Border{CornerRadius=new CornerRadius(18),Background=Paint("#31264E"),Height=119,Child=new System.Windows.Shapes.Path{
                Data=Geometry.Parse("M 10 2 H 34 Q 39 2 39 7 V 63 Q 39 68 34 68 H 10 Q 5 68 5 63 V 7 Q 5 2 10 2 M18 61 H26 M15 31 V37 M22 23 V45 M29 29 V39"),
                Stroke=Paint("#C7AEFF"),StrokeThickness=3,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}},16);
            Add(r,Caption("Сетевой адрес компьютера"));
            if(choices.Length!=0)Add(r,SelectBox(choices.Select(x=>x.ip.ToString()).ToArray(),0,i=>index=i));
            else Add(r,Caption("Нет подходящей сети. Подключи Wi-Fi или Ethernet."));
            var start=ActionButton("Показать QR-код",()=>{if(choices.Length>0)StartPhone(choices[index].ip,choices[index].mask);},"AccentButton");
            start.IsEnabled=(verification||choices.Length>0)&&!Streaming&&!Sharing&&!phoneStarting;
            Add(r,Row(start,ActionButton("Обновить",()=>HubPage(6))));
            Add(r,Caption(Sharing||Streaming?"Для подключения выключи демонстрацию и режим стримера.":"QR-код действует 2 минуты. Сеанс завершится через 4 часа или при выходе из Vox."));
        }else{
            if(phone.Pending==null){
                var image=new Image{Source=PhoneQr(phone.Link),Width=234,Height=234};
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.NearestNeighbor);
                Add(r,image);Add(r,Caption("Не показывай QR-код другим людям."));
            }else{
                Add(r,Caption(phone.Pending,17,"#BCA3FF"));
                if(!online){
                    Add(r,Caption("Код на экране телефона"));
                    Add(r,Caption(phone.Ticket[..6],32,"#E3D3FF"));
                    Add(r,ActionButton("Разрешить управление",()=>{phone?.Approve();PhoneLight.Visibility=phone?.Connected==true?Visibility.Visible:Visibility.Collapsed;HubPage(6);},"AccentButton"));
                }else Add(r,Caption("Управление активно. Можно закрыть игровую студию. Чтобы отозвать доступ, нажми «Отключить»."));
            }
            Add(r,ActionButton(online?"Отключить":"Отмена",DisconnectPhone,"StopButton"));
        }
        HubInfo.Text="Один телефон за сеанс. Демонстрация экрана и режим стримера отключают пульт.";
    }
}
