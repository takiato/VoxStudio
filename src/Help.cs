using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
public partial class VoxWindow{
    int rowIndex,priorScreen,priorRow,priorMixer;
    bool priorMine;
    readonly Dictionary<Button,Brush> cardPaints=new();
    void Earlier(object sender,RoutedEventArgs e)=>ShowRow(rowIndex-1,true);
    void LaterRow(object sender,RoutedEventArgs e)=>ShowRow(rowIndex+1,true);
    void ScrollVoices(object sender,MouseWheelEventArgs e){
        if(e.Delta!=0)ShowRow(rowIndex-Math.Sign(e.Delta),true);
        e.Handled=true;
    }
    void ShowRow(int row,bool animate){
        rowIndex=Math.Clamp(row,0,VoiceDots.Children.Count-1);
        double dest=-139.5*rowIndex;
        double start=((TranslateTransform)Cards.RenderTransform).Y;
        var tr=new TranslateTransform(0,dest);
        Cards.RenderTransform=tr;
        if(animate&&Math.Abs(start-dest)>.1)tr.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(start,dest,TimeSpan.FromMilliseconds(275)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
        for(int i=0;i<VoiceDots.Children.Count;i++){var dot=(Border)VoiceDots.Children[i];dot.Width=i==rowIndex?15:6;dot.Background=Paint(i==rowIndex?"#BC9FFF":"#4A435F");}
        UpRow.IsEnabled=rowIndex>0;DownRow.IsEnabled=rowIndex<VoiceDots.Children.Count-1;
        for(int i=0;i<names.Length;i++)((Button)Cards.Children[i]).IsTabStop=i/4>=rowIndex&&i/4<=rowIndex+1;
    }

    record Walk(int Page,FrameworkElement Target,string Header,string Description,string Tip);
    Walk[] steps;
    void ShowTour(){
        starting=false;
        if(!ex5.Toured)GuideAgain(null,null);else NotifyDriver();
    }
    void GuideAgain(object s,RoutedEventArgs e){
        if(Options.Visibility==Visibility.Visible)ShowOptions(null,null);
        EndQuickSound();
        steps=new[]{
            new Walk(0,Mic,"Добро пожаловать в Vox Studio","Выбери физический микрофон. Подключи наушники и оставь их устройством вывода Windows.","Нажми «Проверка звука», чтобы записать три секунды и послушать результат только у себя."),
            new Walk(0,Toggle,"Как запустить передачу","Эта кнопка включает и останавливает передачу. Если нет VB-CABLE, после подсказок появится предложение скачать драйвер.","В игре, чате или программе записи выбери CABLE Output как микрофон. Для вывода оставь наушники."),
            new Walk(0,VoiceLibrary,"Все 36 голосов рядом","Крути колёсико над карточками или нажимай стрелки. Клик по голосу сразу меняет эффект.","Перетаскивай карточки и разделы слева, чтобы поменять их местами."),
            new Walk(0,EffectsPanel,"Настрой звучание","Начни с высоты тона и громкости. Добавляй эхо и перегруз понемногу. Сброс возвращает исходное звучание пресета.","Открой «Тонкую настройку» справа, чтобы показать эхо и перегруз."),
            new Walk(0,SaveVoiceTop,"Сохрани свой голос","Нажми «+ Сохранить», выбери имя и иконку. Здесь же доступны импорт и экспорт пресета.","Сохранённые карточки появятся во вкладке «Мои голоса»."),
            new Walk(2,EqPlot,"Микшер и проверка","Перетаскивай точки эквалайзера. Для калибровки останови передачу, помолчи четыре секунды и говори шесть секунд.","При показе экрана включи «Демонстрация экрана» в микшере. Vox отключит прослушивание."),
            new Walk(1,WebButton,"Найди музыку и звуки","Открой интернет-каталог и введи запрос, например piano. Выбор результата не включает звук. Нажми «Прослушать», чтобы проверить его.","Начальная громкость интернет-прослушивания — 20%. Для своих файлов используй «Добавить файл»."),
            new Walk(1,Transport,"Пауза и остановка","Пауза запоминает позицию. Стоп отменяет запуск звука и останавливает саундпад. Микрофон продолжает работать.","«Бинд» на карточке назначает клавишу. При передаче звук пойдёт в звонок."),
            new Walk(5,Side5,"Круговые меню","Открой «Настройки → Горячие клавиши» и назначь сочетания для голосов и звуков. Зажми клавиши, наведи на сектор и отпусти.","Перетаскивай сектора в «Пульте». Колёсико листает страницы. Центр отменяет выбор."),
            new Walk(3,HoldBind,"Управление в игре","Здесь задаётся клавиша удержания эффекта. В «Студии» можно привязать пресет к игре и включить мини-панель.","Чтобы передавать речь только при удержании, открой «Настройки → Игра и стрим»."),
            new Walk(4,AccentChoice,"Сделай Vox своим","Выбери тему, настрой оттенок на палитре или введи HEX-код. Для своего пресета можно установить картинку.","Настройки автозапуска и трея находятся в разделе «Приложение». Запусти подсказки снова кнопкой «?».")
        };
        priorMixer=mixerMode;priorScreen=screenId;priorMine=Mine.Visibility==Visibility.Visible;priorRow=rowIndex;
        FactoryClick(null,null);ShowRow(0,false);
        step=0;Guide.Visibility=Visibility.Visible;
        DriverNotice.Visibility=Visibility.Collapsed;
        extraCapture=null;ShowStep();NextStep.Focus();
    }
    void ShowStep(){
        var part=steps[step];
        Go(part.Page,true);if(part.Page==2)MixView(0);if(part.Page==5)SetDesk(0);
        WalkProgress.Children.Clear();
        for(int i=0;i<steps.Length;i++)WalkProgress.Children.Add(new Border{Width=i==step?19:6,Height=6,CornerRadius=new CornerRadius(3),Margin=new Thickness(0,0,5,0),Background=Paint(i<=step?"#BA97FF":"#504A65")});
        GuideTitle.Text=part.Header;GuideText.Text=part.Description;Tip.Text=part.Tip;
        BackStep.IsEnabled=step>0;NextStep.Content=step==steps.Length-1?"Начать":"Далее  →";
        ShellSurface.UpdateLayout();
        var target=part.Target;
        var p=target.TranslatePoint(new Point(0,0),ShellSurface);
        double x=Math.Max(6,p.X-8),y=Math.Max(6,p.Y-8);
        double w=Math.Min(1142-x,target.ActualWidth+16),h=Math.Min(718-y,target.ActualHeight+16);
        var hole=new Rect(x,y,w,h);
        Dimmer.Data=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(new Rect(0,0,1148,724)),new RectangleGeometry(hole,16,16));
        SpotRing.Width=w;SpotRing.Height=h;SpotRing.Margin=new Thickness(x,y,0,0);
        Coach.Margin=new Thickness(0);Coach.Measure(new Size(1148,724));
        double ht=Coach.DesiredSize.Height;
        double left=Math.Clamp(x+w*.5-218,25,688),top;
        if(y>=ht+38)top=y-ht-18;
        else if(y+h+ht+38<=724)top=y+h+18;
        else {left=x>460?x-454:x+w+18;top=Math.Clamp(y+h*.5-ht*.5,20,704-ht);}
        Coach.Margin=new Thickness(Math.Clamp(left,20,693),top,0,0);
        Fade(Coach);Fade(SpotRing);
        PlayGuideNarration();
    }
    void GuideNext(object s,RoutedEventArgs e){if(++step==steps.Length)FinishGuide(null,null);else ShowStep();}
    void GuideBack(object s,RoutedEventArgs e){step=Math.Max(0,step-1);ShowStep();}
    void FinishGuide(object s,RoutedEventArgs e){
        StopGuideNarration();
        Guide.Visibility=Visibility.Collapsed;ex5.Toured=true;
        ShowRow(priorRow,false);if(priorMine)MineClick(null,null);
        MixView(priorMixer);Go(priorScreen);SavePrefs();NotifyDriver();
    }
}
