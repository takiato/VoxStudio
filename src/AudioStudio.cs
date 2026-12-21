using NAudio.Wave;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Buffers.Binary;

sealed partial class Sound {
    public static float[] Simulate(float[] input,Settings state){
        using var sim=new Sound{local=true,State=state};
        var bytes=new byte[960];
        for(int p=0;p+480<=input.Length;p+=480){
            for(int i=0;i<480;i++)BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(2*i),(short)(Math.Clamp(input[p+i],-1,1)*32767));
            sim.ProcessLocked(new WaveInEventArgs(bytes,960));
        }
        return sim.TestOut.ToArray();
    }
}

public partial class VoxWindow {
    int resonance;
    bool clickFilter,roomTails,rendering;
    long rouletteAt;
    int rouletteTime=15;
    bool roulette;
    async void CompareCurrent(){
        if(before==null||before.Length==0){HubInfo.Text="Сначала запиши тест в микшере.";return;}
        if(rendering||LocalOff||testing||audio!=null){HubInfo.Text="Для сравнения останови передачу и включи звук в наушниках.";return;}
        rendering=true;
        var sample=before;var cfg=Read() with{Dry=false};
        HubInfo.Text="Применяем голос к тестовой записи…";
        try{
            var output=await Task.Run(()=>Sound.Simulate(sample,cfg));
            if(!quitSix&&Hub.IsVisible&&hubIndex==4&&sample==before&&!LocalOff&&audio==null){
                Silence(null,null);Listen(FloatStream(output),.7f);
                HubInfo.Text="Тестовая запись · "+VoiceName.Text;
            }
        }catch(Exception e){Status.Text=e.Message;}
        finally{rendering=false;}
    }
    void SoundEditor(){
        var l=leftPane;var r=rightPane;
        Heading(l,"Обработка речи");
        void Pick(int id,string title,bool transient,bool tails){
            clickFilter=transient;roomTails=tails;resonance=0;
            MicScene(new Button{Tag=id.ToString(),Content=title},null);HubPage(4);
        }
        Add(l,Row(ActionButton("Игровой",()=>Pick(1,"Игровой",true,false)),ActionButton("Студийный",()=>Pick(3,"Студийный",false,false))));
        Add(l,Row(ActionButton("Общение",()=>Pick(2,"Общение",false,false)),ActionButton("Шумное помещение",()=>Pick(4,"Шумное помещение",true,true))));
        RangeRow(l,"Сдвиг резонансов голоса",-100,100,resonance,i=>{resonance=i;RefreshAudio();});
        ToggleRow(l,"Ослаблять резкие щелчки клавиш",clickFilter,b=>{clickFilter=b;RefreshAudio();});
        ToggleRow(l,"Сокращать отзвук в паузах",roomTails,b=>{roomTails=b;RefreshAudio();});
        Add(l,Row(ActionButton("Чёткая речь",()=>{
            RememberEq();hiddenBands&=~0xCC;eq[2]=-2;eq[3]=-1;eq[6]=2;eq[7]=3;DeEss.Value=32;Comp.Value=28;DrawEq();RefreshAudio();
            HubInfo.Text="Подняты частоты 2 и 4 кГц, смягчены свистящие звуки.";
        }),ActionButton("Калибровка",()=>{CloseHub(null,null);Go(2);Measure(true);})));
        Add(l,Caption("Для сравнения запиши фразу один раз. Меняй голос и слушай ту же запись с новой обработкой."));
        Add(l,Row(ActionButton("Записать тест",()=>{CloseHub(null,null);Go(2);Measure(false);}),ActionButton("Прослушать",CompareCurrent,"AccentButton")));
        Heading(r,"Аудиодвижок");
        Add(r,SelectBox(modes,Studio.Mode,i=>{Studio.Mode=i;Saver.IsChecked=i==0;Studio.Cushion=0;HubInfo.Text="Новый режим применится после перезапуска передачи."; }));
        ToggleRow(r,"WASAPI для вывода в VB-CABLE",Studio.Wasapi,b=>Studio.Wasapi=b);
        ToggleRow(r,"Увеличивать буфер после сбоев",Studio.BufferAssist,b=>{Studio.BufferAssist=b;Studio.Cushion=0;});
        Add(r,Caption("Изменения вступят в силу при следующем запуске передачи. Если WASAPI недоступен при инициализации, Vox попробует WaveOut."));
        Heading(r,"Время обработки");
        statsText=Caption("",15,"#AEEDDF");Add(r,statsText);
        UpdateStats();
        Add(r,ActionButton("Сбросить запас буфера",()=>{Studio.Cushion=0;UpdateStats();}));
        HubInfo.Text="Обработка действует только на микрофон. Настройки музыки и общей громкости находятся в разделе «Саундпад».";
    }
    void UpdateStats(){
        if(statsText==null)return;
        var a=audio;
        statsText.Text=(a==null?"Передача выключена":$"{a.Backend}   ·   блок {a.FrameMs} мс   ·   буфер ≈ {a.BufferMs} мс\nСреднее {a.BlockCost:0.00} мс   ·   пик {a.MaxBlock:0.00} мс\nОпоздания {a.LateBlocks}   ·   переполнения {a.Overruns}")+
            $"\nЗапас на следующий запуск   +{Studio.Cushion} мс";
    }
    void StudioTick(){
        if(SwitchGame.IsChecked!=true&&gamePrior!=null&&!quiet&&scenePrior==null){ExitGame();previousProgram="";}
        if(Hub.IsVisible)UpdateStats();
        if(roulette&&Environment.TickCount64>=rouletteAt&&!quiet&&scenePrior==null&&!Guide.IsVisible&&!Options.IsVisible&&!testing&&liveRing==null){
            rouletteAt=Environment.TickCount64+rouletteTime*1000;WheelAction("@random");
        }
    }
    void VoiceExplorer(){
        var l=leftPane;var r=rightPane;
        Heading(l,"Библиотека голосов");
        Add(l,Caption("Поиск по названию"));
        var query=InputBox("","Введи название голоса");Add(l,InputFrame(query));
        int filterIndex=0;
        var results=new StackPanel();
        void Fill(){
            results.Children.Clear();
            var items=SlotList(false).Where(s=>(s.Name.Contains(query.Text.Trim(),StringComparison.OrdinalIgnoreCase)||Tr(s.Name).Contains(query.Text.Trim(),StringComparison.OrdinalIgnoreCase))&&
                (filterIndex==2?Studio.Hidden.Contains(s.Voice):!Studio.Hidden.Contains(s.Voice)&&(filterIndex==0||six.Favorites.Contains(s.Voice)))).ToArray();
            if(items.Length==0)Add(results,Caption("Нет подходящих голосов."));
            foreach(var slot in items){
                var id=slot.Voice;bool hidden=Studio.Hidden.Contains(id);
                var tile=ActionButton(slot.Name,()=>SwitchVoice(id));tile.ToolTip=slot.Name;
                var star=ActionButton(six.Favorites.Contains(id)?"★":"☆",()=>{PinVoice(id);Fill();});star.Width=42;star.ToolTip="Избранное";
                var hide=ActionButton(hidden?"Вернуть":"Скрыть",()=>{if(hidden)Studio.Hidden.Remove(id);else Studio.Hidden.Add(id);Fill();SavePrefs();});
                hide.Width=90;hide.Margin=new Thickness(5,0,0,0);star.Margin=new Thickness(5,0,0,0);
                var dock=new DockPanel();DockPanel.SetDock(hide,Dock.Right);DockPanel.SetDock(star,Dock.Right);
                dock.Children.Add(hide);dock.Children.Add(star);dock.Children.Add(tile);Add(results,dock,5);
            }
        }
        query.TextChanged+=(_,_)=>Fill();
        Add(l,SelectBox(new[]{"Все голоса","Избранное","Скрытые"},0,i=>{filterIndex=i;Fill();}));
        Add(l,new ScrollViewer{Content=results,Height=242,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden});Fill();
        Heading(r,"Случайный голос");
        Add(r,Caption("Выбор из открытых голосов. Чтобы остановить смену, выключи рулетку. При выходе из Vox она сбрасывается."));
        RangeRow(r,"Интервал",5,120,rouletteTime,i=>{rouletteTime=i;rouletteAt=Environment.TickCount64+i*1000;}," с");
        ToggleRow(r,"Менять голос по таймеру",roulette,x=>{roulette=x;rouletteAt=Environment.TickCount64+rouletteTime*1000;});
        Add(r,ActionButton("Выбрать случайный голос",()=>WheelAction("@random"),"AccentButton"));
        Heading(r,"Подборки");
        Add(r,Caption("Пресеты устанавливаются в «Мои голоса». Перед сохранением можно изменить название и иконку."));
        Add(r,Row(ActionButton("Открыть каталог",BrowsePresets),ActionButton("Сохранить текущий",()=>{CloseHub(null,null);SavePanel(null,null);})));
        HubInfo.Text="Скрытые голоса не участвуют в рулетке и стандартном круге. Сочетания и личные круги сохраняются.";
    }
}
