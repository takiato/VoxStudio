using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Diagnostics;

public partial class VoxWindow {
    Recipe[] recipes;
    int catalogFilter;
    int recipeIndex;
    Recipe[] ParseRecipes(Stream stream)=>JsonSerializer.Deserialize<Recipe[]>(stream)
        .Where(x=>x!=null&&x.Voice>=0&&x.Voice<names.Length&&x.Icon>=0&&x.Icon<24&&
            x.Name?.Length is >0 and <=24&&!x.Name.Any(char.IsControl)&&x.Values?.Length==5&&
            x.Values.Select((v,i)=>v>=sliders[i].Minimum&&v<=sliders[i].Maximum).All(v=>v)).Take(100).ToArray();
    async void LoadCommunity(){
        HubInfo.Text="Проверяем каталог Vox Studio…";
        try{
            using var stream=new MemoryStream(await http.GetByteArrayAsync("https://raw.githubusercontent.com/takiato/VoxStudio/main/catalog.json"));
            var filtered=ParseRecipes(stream);
            if(filtered.Length==0)throw new InvalidDataException();
            recipes=filtered;
            if(Hub.IsVisible&&hubIndex==8){HubPage(8);HubInfo.Text="Каталог обновлён.";}
        }catch{HubInfo.Text="Нет связи с GitHub. Доступна локальная подборка.";}
    }
    void CommunityEditor(){
        if(recipes==null){
            using var stream=typeof(VoxWindow).Assembly.GetManifestResourceStream("catalog.json");
            recipes=ParseRecipes(stream);
        }
        Studio.Likes??=new();
        var l=leftPane;var r=rightPane;
        Heading(l,"Vox Community");
        Add(l,Row(SelectBox(new[]{"Новые","Избранное","По лайкам"},catalogFilter,i=>{catalogFilter=i;recipeIndex=0;HubPage(8);}),ActionButton("Обновить",LoadCommunity)));
        var choices=recipes.Reverse().Where(x=>catalogFilter!=1||Studio.Likes.Contains(x.Name))
            .OrderByDescending(x=>catalogFilter==2?x.Likes:0).ToArray();
        recipeIndex=Math.Clamp(recipeIndex,0,Math.Max(0,choices.Length-1));
        var pane=new StackPanel();
        int first=Math.Max(0,recipeIndex/5*5);
        for(int i=first;i<Math.Min(first+5,choices.Length);i++){
            int at=i;var entry=choices[i];
            var button=ActionButton((Studio.Likes.Contains(entry.Name)?"♥  ":"")+entry.Name,()=>{recipeIndex=at;HubPage(8);},i==recipeIndex?"AccentButton":"SoftButton");
            Add(pane,button);
        }
        if(choices.Length==0)Add(pane,Caption("Отметь пресет сердцем, чтобы сохранить его здесь."));
        Add(l,pane);
        if(choices.Length>5){
            var nav=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            Button Arrow(bool forward){
                var b=ActionButton("",()=>{recipeIndex=first+(forward?5:-5);HubPage(8);});
                b.Width=b.Height=36;b.Padding=new Thickness(0);
                b.IsEnabled=forward?first+5<choices.Length:first>0;
                b.Content=new System.Windows.Shapes.Path{
                    Data=System.Windows.Media.Geometry.Parse(forward?"M1 1 L7 7 L1 13":"M7 1 L1 7 L7 13"),
                    Stroke=Paint("#E2D6FF"),StrokeThickness=2,
                    StrokeLineJoin=System.Windows.Media.PenLineJoin.Round,
                    StrokeStartLineCap=System.Windows.Media.PenLineCap.Round,StrokeEndLineCap=System.Windows.Media.PenLineCap.Round
                };
                b.ToolTip=forward?"Дальше":"Назад";return b;
            }
            var counter=Caption($"{first/5+1} / {(choices.Length+4)/5}",15,"#E6DFFF");
            counter.TextAlignment=TextAlignment.Center;counter.Width=80;
            nav.Children.Add(Arrow(false));nav.Children.Add(counter);nav.Children.Add(Arrow(true));Add(l,nav,12);
        }
        Add(l,ActionButton("Предложить свой пресет",SuggestRecipe));
        Heading(r,"Карточка голоса");
        if(choices.Length==0){Add(r,Caption("Выбери другую подборку."));return;}
        var x=choices[recipeIndex];
        var art=new Viewbox{Width=68,Height=68,Child=WheelArt(new Slot(x.Name,"v"+x.Voice,null,x.Voice),0)};
        Add(r,art);Add(r,Caption(x.Name,20,"#E5D9FF"));
        Add(r,Caption(Tr(names[x.Voice])+"   ·   "+x.Values[0]+" st    ·    "+x.Values[4]+" %"));
        Add(r,Row(ActionButton(Studio.Likes.Contains(x.Name)?"♥  В избранном":"♡  В избранное",()=>{
            if(!Studio.Likes.Remove(x.Name))Studio.Likes.Add(x.Name);SavePrefs();HubPage(8);
        }),ActionButton("Прослушать",()=>PreviewRecipe(x))));
        Add(r,ActionButton("Добавить в мои голоса",()=>{
            if(Streaming)return;
            var p=Capture(x.Name,x.Icon);p.Voice=x.Voice;p.Ratio=0;
            for(int j=0;j<5;j++)p.Values[j]=x.Values[j];
            if(!Valid(p))return;
            if(prefs.Library.Any(v=>string.Equals(v.Title,x.Name,StringComparison.OrdinalIgnoreCase))){HubInfo.Text="Такое имя уже есть в библиотеке.";return;}
            prefs.Library.Add(p);SavePrefs();if(savedOK)HubInfo.Text="Голос добавлен в библиотеку.";
        },"AccentButton"));
        if(x.Issue>0)Add(r,ActionButton("♥  GitHub   ·   "+x.Likes,()=>OpenCommunity("issues/"+x.Issue)));
        Add(r,Caption("Прослушивание использует тест из микшера. Запись остаётся на компьютере. Сердце сохраняет пресет локально."));
        HubInfo.Text="Подборка с модерацией. Реакции для опубликованных заявок обновляются вместе с каталогом.";
    }
    void OpenCommunity(string suffix){
        try{Process.Start(new ProcessStartInfo("https://github.com/takiato/VoxStudio/"+suffix){UseShellExecute=true});}
        catch{HubInfo.Text="Не удалось открыть GitHub.";}
    }
    void SuggestRecipe(){
        if(Streaming||Sharing)return;
        if(!Confirm("Предложить пресет?", "GitHub Issues","Браузер откроет черновик с номером голоса и пятью ползунками. Придумай название и отправь заявку сам. Записи и настройки микрофона не передаются.","Открыть"))return;
        var recipe=new Recipe("Voice",voice,active?.Icon??0,sliders.Select(s=>(int)s.Value).ToArray());
        OpenCommunity("issues/new?title=Vox+Community&body="+Uri.EscapeDataString(JsonSerializer.Serialize(recipe)));
    }
    async void PreviewRecipe(Recipe recipe){
        if(before?.Length is not >0){HubInfo.Text="Сначала запиши тест в микшере.";return;}
        if(rendering||LocalOff||testing||audio!=null){HubInfo.Text="Для сравнения останови передачу и включи звук в наушниках.";return;}
        var v=recipe.Values;var state=Read() with{Pitch=v[0],Robot=v[1]/100d,Echo=v[2]/100d,Drive=v[3]/10d,Gain=v[4]/100d,Dry=false,
            T=CurrentTone() with{Mode=recipe.Voice,Alternate=null,Blend=0}};
        rendering=true;var sample=before;
        try{
            var output=await Task.Run(()=>Sound.Simulate(sample,state));
            if(!quitSix&&Hub.IsVisible&&hubIndex==8&&sample==before&&!LocalOff&&audio==null){
                Silence(null,null);Listen(FloatStream(output),.5f);
            }
        }catch{HubInfo.Text="Не удалось воспроизвести тест.";}
        finally{rendering=false;}
    }
}
