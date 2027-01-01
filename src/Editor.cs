using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Bitmap = System.Drawing.Bitmap;

namespace CorePair
{
    // One STA, created only on the first explicit request. Commands are posted
    // asynchronously so loading WPF or opening a font menu never blocks stdin.
    internal sealed class Editor : IDisposable
    {
        private readonly Func<Settings,int,bool> preview;
        private readonly Action cancelPreview;
        private readonly Func<Settings> snapshot;
        private readonly Func<Sample> read;
        private readonly Action<Settings,Settings> save;
        private readonly Queue<Action> waiting = new Queue<Action>();
        private Thread thread;
        private Dispatcher dispatcher;
        private Window window;
        private EditorPanel panel;
        private bool closing;
        private int lastTab;

        public Editor(Func<Settings> snapshot, Func<Sample> read, Action<Settings,Settings> save,Func<Settings,int,bool> preview,Action cancelPreview)
        {
            this.cancelPreview=cancelPreview; this.preview=preview; this.snapshot=snapshot; this.read=read; this.save=save;
        }

        public void Request(int tab, bool light)
        {
            Action action=()=>{
                try { Show(tab,light); }
                catch(Exception ex)
                {
                    Console.Error.WriteLine("Editor: "+ex.GetBaseException().Message);
                    if(window!=null) window.Close();
                }
            };
            lock(waiting)
            {
                if(closing) return;
                if(dispatcher!=null) dispatcher.BeginInvoke(action);
                else
                {
                    waiting.Enqueue(action);
                    if(thread!=null) return;
                    thread=new Thread(Run){Name="CorePair settings", IsBackground=true};
                    thread.SetApartmentState(ApartmentState.STA);
                    thread.Start();
                }
            }
        }

        private void Run()
        {
            lock(waiting)
            {
                if(closing) return;
                dispatcher=Dispatcher.CurrentDispatcher;
                while(waiting.Count>0) dispatcher.BeginInvoke(waiting.Dequeue());
            }
            Dispatcher.Run();
        }

        private void Show(int tab, bool light)
        {
            if(window!=null)
            {
                if(tab>=0) panel.Select(tab);
                if(window.WindowState==WindowState.Minimized) window.WindowState=WindowState.Normal;
                BringForward(window);
                return;
            }
            var bounds=SystemParameters.WorkArea;
            var instance=new Window {
                Title="CorePair  ·  Оформление виджетов",
                Width=Math.Min(844,bounds.Width), Height=Math.Min(810,bounds.Height),
                MinWidth=Math.Min(790,bounds.Width), MinHeight=Math.Min(460,bounds.Height),
                WindowStartupLocation=WindowStartupLocation.CenterScreen, Background=Brushes.White,
                UseLayoutRounding=true
            };
            var content=new EditorPanel(snapshot(),read,tab<0?lastTab:tab,light,current:snapshot,show:preview,cancel:cancelPreview);
            if(bounds.Width<790)
            {
                content.Root.Width=790;
                content.Root.Height=Math.Min(766,Math.Max(460,(bounds.Height-42)*790/Math.Max(1,bounds.Width-18)));
                instance.Content=new Viewbox{Child=content.Root,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly};
            }
            else instance.Content=content.Root;
            content.Accept=()=>{save(content.Original,content.Draft); instance.Close();};
            content.Dismiss=instance.Close;
            instance.PreviewKeyDown+=(sender,e)=>{
                if(e.Key==Key.Escape && !content.AnyPopup)
                {
                    e.Handled=true;
                    instance.Close();
                }
            };
            instance.Closed+=delegate {
                cancelPreview();
                content.Stop();
                lastTab=content.Current;
                window=null;
                panel=null;
            };
            window=instance;
            panel=content;
            instance.Show();
            BringForward(instance);
            content.Start();
        }

        private static void BringForward(Window target)
        {
            // The request may come from another foreground process (dashboard).
            if(!target.Activate())
            {
                target.Topmost=true;
                target.Topmost=false;
                target.Activate();
            }
        }

        public void Dispose()
        {
            lock(waiting)
            {
                closing=true;
                if(dispatcher!=null)
                    dispatcher.BeginInvoke(new Action(()=>{
                        if(window!=null) window.Close();
                        dispatcher.InvokeShutdown();
                    }));
            }
            if(thread!=null) thread.Join(1200);
        }
    }

    internal sealed partial class EditorPanel
    {
        public readonly Grid Root;
        public readonly Settings Original,Draft;
        public Action Accept,Dismiss;
        public int Current {get;private set;}
        private readonly Func<Sample> read;
        private readonly Dictionary<string,ComboBox> inputs=new Dictionary<string,ComboBox>();
        private readonly Button[] tabs=new Button[Devices.Keys.Length];
        private readonly Image[] pictures=new Image[Devices.Keys.Length];
        private readonly TextBlock[] hidden=new TextBlock[Devices.Keys.Length];
        private readonly Func<Settings> current;
        private readonly DispatcherTimer timer=new DispatcherTimer();
        private readonly string[] fonts;
        private bool light,loading;
        private double scale;

        private static SolidColorBrush Brush(string color)
        {
            return (SolidColorBrush)new BrushConverter().ConvertFromString(color);
        }
        private T Find<T>(string name) where T:class { return (T)Root.FindName(name); }
        public bool AnyPopup { get {return inputs.Values.Any(c=>c.IsDropDownOpen) || Find<ComboBox>("GpuChoice").IsDropDownOpen ||
            Find<ComboBox>("SleepMark").IsDropDownOpen ||
            Find<Panel>("BatteryList").Children.OfType<Panel>().SelectMany(p=>p.Children.OfType<ComboBox>()).Any(c=>c.IsDropDownOpen) ||
            Find<Panel>("VolumeCards").Children.OfType<Panel>().SelectMany(p=>p.Children.OfType<ComboBox>()).Any(c=>c.IsDropDownOpen);} }

        public EditorPanel(Settings source, Func<Sample> read, int tab, bool light, double dpi=1.5, Func<Settings> current=null,Func<Settings,int,bool> show=null,Action cancel=null)
        {
            cancelCard=cancel??delegate{};
            Original=source; Draft=source.Copy(); this.read=read; scale=dpi;
            this.current=current ?? (()=>source);
            using(var stream=typeof(EditorPanel).Assembly.GetManifestResourceStream("CorePair.Editor.xaml"))
                Root=(Grid)XamlReader.Load(stream);
            fonts=Fonts.Names();
            for(int i=0;i<Devices.Keys.Length;i++)
            {
                int id=i;
                pictures[i]=new Image {Stretch=Stretch.None,VerticalAlignment=VerticalAlignment.Center};
                pictures[i].ToolTip=Devices.Names[i];
                pictures[i].Cursor=Cursors.Hand;
                pictures[i].MouseLeftButtonDown+=delegate { Select(id); };
                var content=new StackPanel {Orientation=Orientation.Vertical};
                content.Children.Add(new TextBlock{Text=Devices.Titles[i],FontSize=12,TextAlignment=TextAlignment.Center,FontWeight=FontWeights.SemiBold});
                hidden[i]=new TextBlock{Text=i>=4?"скрыты":"скрыт",TextAlignment=TextAlignment.Center,FontSize=10};
                content.Children.Add(hidden[i]);
                var b=new Button{Content=content,ToolTip=Devices.Names[i],Margin=new Thickness(3,0,3,0),Height=39,Padding=new Thickness(1)};
                b.Click+=delegate { Select(id); };
                tabs[i]=b;
            }
            Find<Button>("Earlier").Click+=delegate { Shift(-1); };
            Find<Button>("Later").Click+=delegate { Shift(1); };
            Arrange();
            Add("Left","Fields","Показатели");
            Add("Left","Rows","Расположение");
            Add("Left","Marks","Обозначение");
            Add("Left","Label","Подпись");
            Add("Left","Color","Цвет обозначения");
            Add("Left","IconSize","Размер значка");
            Add("Left","IconGap","От значка до текста");
            Add("Right","Font","Шрифт");
            Add("Right","Weight","Жирность");
            Add("Right","Size","Размер текста");
            Add("Right","Theme","Цвет текста");
            Add("Right","Gap","Между полями");
            Add("Right","RowGap","Между строками");
            var enable=Find<CheckBox>("CardEnabled");
            enable.Click+=delegate{
                Draft.Edit(Current,"HoverEnabled",enable.IsChecked==true?1:0);
                cancelCard();
                Update();
            };
            var delay=Find<ComboBox>("CardDelay");
            inputs.Add("Hover",delay);
            delay.SelectionChanged+=delegate{
                if(loading || delay.SelectedIndex<0) return;
                Draft.Edit(Current,"Hover",Choices("Hover")[delay.SelectedIndex]);
                Update();
            };
            Find<ComboBox>("GpuChoice").SelectionChanged+=delegate{
                var item=Find<ComboBox>("GpuChoice").SelectedItem as GpuOption;
                if(gpuLoading || item==null) return;
                Draft.PickGpu(item.Key);
                cancelCard();
                Update();
            };
            var offlineDevices=Find<CheckBox>("IncludeOffline");
            offlineDevices.IsChecked=Draft.IncludeOffline;
            offlineDevices.Click+=delegate{
                Draft.SetIncludeOffline(offlineDevices.IsChecked==true);
                cancelCard();
                Update();
            };
            var sleep=Find<ComboBox>("SleepMark");
            sleep.ItemsSource=new[]{"Полумесяц","Zz","Только приглушение"};
            sleep.SelectedIndex=(int)Draft.SleepIndicator;
            sleep.SelectionChanged+=delegate{
                if(sleep.SelectedIndex<0) return;
                Draft.SetSleepIndicator((SleepStyle)sleep.SelectedIndex);
                cancelCard();
                Preview();
            };
            Find<Button>("AllVolumes").Click+=delegate{
                Draft.SelectAllVolumes();
                cancelCard();
                Update();
            };
            Find<Button>("Arrays").Click+=async delegate{
                var button=Find<Button>("Arrays");
                var owner=Window.GetWindow(Root);
                button.IsEnabled=false;
                try
                {
                    var volumes=read().Volumes;
                    if(volumes==null || volumes.Length==0)
                    {
                        Find<TextBlock>("Status").Text="Проверяю диски…";
                        volumes=await System.Threading.Tasks.Task.Run(()=>Storage.Read(new Volume[0]));
                    }
                    if(owner==null || !owner.IsVisible || Current!=4) return;
                    if(volumes.Length==0)
                    {
                        Find<TextBlock>("Status").Text="Нет доступных локальных томов.";
                        return;
                    }
                    ArrayDialog.Open(owner,Draft,volumes);
                    Update();
                }
                catch(Exception ex)
                {
                    Find<TextBlock>("Status").Text="Не удалось открыть список дисков.";
                    Console.Error.WriteLine("Volumes editor: "+ex.GetType().Name);
                }
                finally {button.IsEnabled=true;}
            };
            Find<Button>("Card").Click+=delegate{
                if(show==null || !show(Draft,Current))
                    Find<TextBlock>("Status").Text="Для примера нужен видимый виджет на основной панели.";
            };
            Add("Common","WidgetGap","Между виджетами");
            Add("Common","Interval","Обновление");
            Find<Button>("Save").Click+=delegate{
                try { if(Accept!=null) Accept(); }
                catch(Exception ex) {
                    Find<TextBlock>("Status").Text=ex is InvalidOperationException?ex.Message:
                        "Не удалось сохранить изменения. Повторите попытку.";
                    Console.Error.WriteLine("Saving settings: "+ex.Message);
                }
            };
            Find<Button>("Cancel").Click+=delegate{if(Dismiss!=null) Dismiss();};
            Find<Button>("Day").Click+=delegate{Background(true);};
            Find<Button>("Night").Click+=delegate{Background(false);};
            this.light=light;
            Select(tab);
            Background(light);
            timer.Interval=TimeSpan.FromSeconds(1);
            timer.Tick+=delegate{Preview();};
        }

        private void Add(string group,string field,string label)
        {
            var line=new Grid {Height=36,Margin=new Thickness(group=="Common"?14:0,0,0,0)};
            line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(group=="Common"?145:136)});
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.Children.Add(new TextBlock {Text=label,VerticalAlignment=VerticalAlignment.Center});
            var combo=new ComboBox {VerticalAlignment=VerticalAlignment.Center};
            System.Windows.Automation.AutomationProperties.SetName(combo,label);
            inputs.Add(field,combo);
            if(field=="Font") combo.SetBinding(FrameworkElement.ToolTipProperty,new System.Windows.Data.Binding("Text"){Source=combo});
            Grid.SetColumn(combo,1);
            line.Children.Add(combo);
            Find<Panel>(group).Children.Add(line);
            combo.SelectionChanged+=delegate {
                if(loading || combo.SelectedIndex<0) return;
                if(field=="Font")
                {
                    string name=(string)combo.SelectedItem;
                    if(!Fonts.Has(name)) return;
                    Draft.EditFont(Current,name);
                }
                else Draft.Edit(Current,field,Choices(field)[combo.SelectedIndex]);
                Update();
            };
        }
        private static int[] Choices(string field)
        {
            if(field=="Rows") return new[]{1,2};
            if(field=="Fields") return new[]{3,1,2};
            if(field=="IconGap") return Options.Allowed[field];
            return Options.Allowed[field].OrderBy(x=>x).ToArray();
        }
        private string Title(string field,int n)
        {
            switch(field)
            {
                case "Hover": return n+" мс";
                case "Rows": return n==1?"Одна строка":"Две строки";
                case "Label": return Devices.Labels[Current][n];
                case "Fields":
                    if(Current==Devices.Wireless) return n==3?"Процент и шкала":n==1?"Только процент":"Только шкала";
                    if(Current==4) return n==3?"Занято и температура":n==1?"Занято, %":"Температура, °C";
                    if(Current==3) return n==3?"↓ Приём и ↑ отдача":n==1?"↓ Только приём":"↑ Только отдача";
                    string unit=Current==2?"Занято, ГБ":"Температура, °C";
                    return n==3?(Current==2?"Загрузка и объём":"Загрузка и температура"):n==1?"Загрузка, %":unit;
                case "Marks": return Current==4?new[]{"Значок и буква","Подпись","Значок и подпись"}[n]:new[]{"Значок","Подпись","Значок и подпись"}[n];
                case "Color": return new[]{"","Как текст","Голубой","Мятный","Сиреневый","Янтарный","Коралловый","Бирюзовый"}[n];
                case "Theme": return new[]{"По теме панели","Светлый","Тёмный"}[n];
                case "Weight": return n==400?"Обычный · 400":n==600?"Полужирный · 600":"Жирный · 700";
                case "Interval": return (n/1000.0).ToString("0.#",System.Globalization.CultureInfo.GetCultureInfo("ru-RU"))+" с";
                default: return n==99?"Авто":(field=="RowGap" && n>0?"+":"")+n+" пкс";
            }
        }
        public void Select(int tab)
        {
            if(Current!=tab) cancelCard();
            Current=tab;
            loading=true;
            for(int i=0;i<Devices.Keys.Length;i++) Highlight(tabs[i],i==tab);
            foreach(var pair in inputs)
            {
                string key=pair.Key;
                ComboBox input=pair.Value;
                if(key=="Font")
                {
                    string name=Draft.FontName(tab);
                    input.ItemsSource=fonts.Contains(name)?fonts:new[]{name}.Concat(fonts).ToArray();
                    input.SelectedItem=name;
                }
                else
                {
                    var choices=Choices(key);
                    input.ItemsSource=choices.Select(v=>Title(key,v)).ToArray();
                    input.SelectedIndex=Array.IndexOf(choices,Draft.Get(tab,key));
                }
            }
            loading=false;
            Update();
        }
        private static void Highlight(Button b,bool active)
        {
            b.Background=Brush(active?"#E2EEFE":"#FFFFFF");
            b.BorderBrush=Brush(active?"#78A6E5":"#D7E1ED");
            b.Foreground=Brush(active?"#124E9F":"#475C75");
        }
        private void Background(bool day)
        {
            light=day;
            Highlight(Find<Button>("Day"),day); Highlight(Find<Button>("Night"),!day);
            Find<Border>("Canvas").Background=Brush(day?"#FFFFFF":"#172331");
            Preview();
        }
        private void Shift(int step)
        {
            if(!Draft.Move(Current,step)) return;
            Arrange();
            Update();
        }
        private void Arrange()
        {
            Panel strip=Find<Panel>("Strip"), bar=Find<Panel>("Tabs");
            strip.Children.Clear();
            bar.Children.Clear();
            foreach(string k in Draft.Order)
            {
                int i=Devices.Index(k);
                bar.Children.Add(tabs[i]);
                strip.Children.Add(pictures[i]);
            }
        }

        private void Update()
        {
            bool enabled=Draft.Get(Current,"HoverEnabled")==1;
            var card=Find<CheckBox>("CardEnabled");
            card.Content=Current>=4?"Подсветка и карточки при наведении":"Подсветка и карточка при наведении";
            card.IsChecked=enabled;
            inputs["Hover"].IsEnabled=enabled;
            Find<TextBlock>("DelayLabel").Text=Current>=4?"Общая задержка":"Задержка";
            Find<Border>("BatteriesBox").Visibility=Current==Devices.Wireless?Visibility.Visible:Visibility.Collapsed;
            Find<DockPanel>("SleepRow").Visibility=Current==Devices.Wireless?Visibility.Visible:Visibility.Collapsed;
            Find<DockPanel>("VolumeCardsBox").Visibility=Current==4?Visibility.Visible:Visibility.Collapsed;
            Find<Panel>("VolumeCards").IsEnabled=enabled;
            Find<Panel>("VolumeCards").Opacity=enabled?1:.55;
            Find<Border>("GpuBox").Visibility=Current==1?Visibility.Visible:Visibility.Collapsed;
            Find<Border>("VolumesBox").Visibility=Current==4?Visibility.Visible:Visibility.Collapsed;
            Find<Button>("Arrays").Visibility=Current==4?Visibility.Visible:Visibility.Collapsed;
            int at=Array.IndexOf(Draft.Order,Devices.Keys[Current]);
            Find<Button>("Earlier").IsEnabled=at>0 && Draft.OrderHint=="";
            Find<Button>("Later").IsEnabled=at<Devices.Keys.Length-1 && Draft.OrderHint=="";
            int mark=Draft.Get(Current,"Marks");
            inputs["IconSize"].IsEnabled=mark!=1;
            inputs["Label"].IsEnabled=mark!=0;
            bool both=Draft.Get(Current,"Fields")==3;
            inputs["Rows"].IsEnabled=both;
            inputs["RowGap"].IsEnabled=both && Draft.Get(Current,"Rows")==2;
            inputs["Gap"].IsEnabled=both && Draft.Get(Current,"Rows")==1 || mark==2 || Draft.Get(Current,"IconGap")==99;
            string name=Draft.FontName(Current);
            int weight=Draft.Get(Current,"Weight");
            int actual=Fonts.Resolve(name,weight).Weight;
            Find<TextBlock>("Status").Text=!Fonts.Has(name)?"Шрифт недоступен. Используется Segoe UI.":
                weight!=actual?"У этого шрифта нет начертания "+weight+". Используется "+actual+".":
                Draft.OrderHint!=""?Draft.OrderHint:
                !Draft.Order.SequenceEqual(Original.Order) ?
                "Новый порядок на панели применится при сохранении." :
                Current==1 && Original.Adapter!=Draft.Adapter?"Показания выбранной видеокарты появятся после сохранения.":
                Current==Devices.Wireless?"Заряд сообщает BatteryHub. Новые устройства добавляются автоматически.":
                Current==4? (Draft.AllVolumes?"Показаны все тома. Новые добавятся автоматически.":
                    "Показаны выбранные тома. Чтобы скрыть все, выключите «Диски» в BatteryHub.") :
                "Выберите виджет и измените его место кнопками «Влево» и «Вправо».";
            Preview();
        }

        public void Start() { Preview(); timer.Start(); }
        public void Stop() { timer.Stop(); }
        private void Preview()
        {
            var source=PresentationSource.FromVisual(Root);
            if(source!=null && source.CompositionTarget!=null)
                scale=source.CompositionTarget.TransformToDevice.M11;
            Sample data=read();
            var state=current();
            bool shown=state.ForWidget(Devices.Keys[Current])!=Metrics.None;
            if(Current==4)
            {
                if(!shown && data.Volumes==null)
                {
                    if(Root.IsLoaded && !lookup) LoadChoices();
                    data.Volumes=offline;
                }
                ListVolumes(data.Volumes??new Volume[0]);
                ListVolumeCards(Draft.PanelVolumes(data.Volumes));
            }
            if(Current==Devices.Wireless)
            {
                if(data.Batteries==null && !shown && Root.IsLoaded && !loadingBatteries) LoadBatteries();
                if(data.Batteries!=null) cachedBatteries=data.Batteries;
                ListBatteries(data.Batteries??cachedBatteries??new BatteryDevice[0]);
            }
            if(data.Batteries==null) data.Batteries=cachedBatteries;
            if(Current==1) ListGraphics(data.Adapters);
            bool changedGpu=Draft.Adapter!=state.Adapter;
            if(changedGpu) data.GpuLoad=data.GpuTemp=null;
            Find<Button>("Card").IsEnabled=state.Values && shown && !(Current==1 && changedGpu) &&
                (Current!=4 || Draft.PanelVolumes(data.Volumes).Length>0) &&
                (Current!=Devices.Wireless || Draft.PanelDevices(data.Batteries).Length>0);
            for(int i=0;i<Devices.Keys.Length;i++)
            using(Bitmap frame=Renderer.Preview(Draft,data,(int)Math.Round(48*scale),(float)scale,light,Devices.Keys[i]))
            {
                bool off=state.ForWidget(Devices.Keys[i])==Metrics.None;
                hidden[i].Visibility=off?Visibility.Visible:Visibility.Collapsed;
                pictures[i].Opacity=off ? .62 : 1;
                if(frame==null) {pictures[i].Source=null;continue;}
                var rect=new System.Drawing.Rectangle(0,0,frame.Width,frame.Height);
                var bits=frame.LockBits(rect,System.Drawing.Imaging.ImageLockMode.ReadOnly,frame.PixelFormat);
                try
                {
                    var pixels=new byte[bits.Stride*frame.Height];
                    Marshal.Copy(bits.Scan0,pixels,0,pixels.Length);
                    pictures[i].Source=BitmapSource.Create(frame.Width,frame.Height,96*scale,96*scale,
                        PixelFormats.Pbgra32,null,pixels,bits.Stride);
                }
                finally {frame.UnlockBits(bits);}
            }
        }
    }
}
