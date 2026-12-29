using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using Orfen;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if(args.Length==2 && args[0]=="--stage21-render"){Stage21Render.Run(args[1]);return;}
        // Optional isolated preview host for screenshots of the production monitoring window.
        if(System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory,"monitoring-preview.enabled")))
        {
            Check(OrfenData.IsPortable,"isolated profile required");
            var previewApp=new App{ShutdownMode=ShutdownMode.OnMainWindowClose};previewApp.InitializeComponent();
            previewApp.Resources["OrfenFont"]=new System.Windows.Media.FontFamily("Segoe UI");
            var previewType=typeof(LaboratoryAgent).Assembly.GetType("Orfen.MonitoringWindow",true)!;
            var window=(Window)Activator.CreateInstance(previewType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,
                null,new object?[]{null,null},null)!;
            window.ShowInTaskbar=true;
            window.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            string marker=System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"monitoring-preview.enabled"));
            if(int.TryParse(marker,out int tab)&&tab>=0&&tab<8)
                window.Loaded+=(_,_)=>Descendants(window).OfType<TabControl>().First().SelectedIndex=tab;
            previewApp.Run(window);
            return;
        }
        if(args.Length==1 && args[0].StartsWith("--comment-"))
        {
            Check(OrfenData.IsPortable,"isolated profile required");
            var prefs=AppPreferences.Load();
            if(args[0]=="--comment-save")
            {
                Check(prefs.AgentModules.CommentActions,"fresh profile");
                prefs.AgentModules.CommentActions=false;
                prefs.Save();
            }
            else Check(!prefs.AgentModules.CommentActions,"restart persistence");
            Console.WriteLine("PASS "+args[0]);
            return;
        }
        var app=new App{ShutdownMode=ShutdownMode.OnExplicitShutdown};app.InitializeComponent();
        app.Resources["OrfenFont"]=new System.Windows.Media.FontFamily("Segoe UI");
        var palette=new ResourceDictionary{Source=new Uri("/Orfen;component/Themes/Palette.xaml",UriKind.Relative)};
        foreach(var key in palette.Keys)
            Check(palette[key] is System.Windows.Media.SolidColorBrush,"palette brush "+key);
        foreach(var key in new[]{"PanelBrush","SurfaceBrush","InputBrush","BorderBrush","MutedBrush","SuccessBrush","AccentBrush","AuxiliaryBackground","DialogInfo","GraphLine"})
            Check(app.FindResource(key) is System.Windows.Media.SolidColorBrush,"application palette "+key);
        foreach(var (key,color) in new[]{
            ("NeutralActiveBrush","#FFFFFFFF"),("NeutralHeadingBrush","#FFE0E0E0"),("NeutralTextBrush","#FFC8C8C8"),
            ("NeutralSecondaryBrush","#FFA0A0A0"),("NeutralDisabledBrush","#FF666666"),("NeutralLinkBrush","#FFC8C8C8"),
            ("NeutralFocusBrush","#FF62626A"),("ModelApiTextBrush","#FFA9D4E5"),("ModelLocalTextBrush","#FFC5A2D8"),
            ("ChatUserSenderBrush","#FFB7D987"),
            ("StatusSuccessBrush","#FF70A383"),("StatusWarningBrush","#FFD4B868"),("StatusErrorBrush","#FFD08A90"),
            ("DevelopmentHighlightBrush","#FFD4B868"),("DevelopmentWorkspaceAccent","#FF507A60"),
            ("DevelopmentAccessAccent","#FFA64E56"),("DevelopmentModeOutline","#FF68513E"),
            ("MonitoringCpuBrush","#FF789DBB"),("MonitoringRamBrush","#FF6BA39A"),
            ("MonitoringContextBrush","#FF9982C2"),("MonitoringSpeedBrush","#FF89AA80"),
            ("MonitoringLatencyBrush","#FFBCA174"),("MonitoringKvReuseBrush","#FFB08FA1"),
            ("ChartSystemBrush","#FFC5A2D8"),("ChartModelBrush","#FF7AB6D2"),("ChartSuccessBrush","#FF70A383")})
            Check(app.FindResource(key) is System.Windows.Media.SolidColorBrush brush&&brush.Color.ToString()==color,"semantic brush "+key+"="+color);
        Check(app.FindResource("DevelopmentModeActiveFill") is System.Windows.Media.SolidColorBrush activeFill&&
            activeFill.Color.ToString()=="#FFD4B868"&&Math.Abs(activeFill.Opacity-0.1)<0.0001,"development active fill color and opacity");
        Check(((System.Windows.Media.SolidColorBrush)app.FindResource("AccentBrush")).Color.ToString()=="#FFFFFFFF","legacy general accent is neutral");
        static double Luminance(Color color)
        {
            static double Linear(byte value){double c=value/255d;return c<=0.04045?c/12.92:Math.Pow((c+0.055)/1.055,2.4);}
            return 0.2126*Linear(color.R)+0.7152*Linear(color.G)+0.0722*Linear(color.B);
        }
        double Contrast(Color a,Color b){double x=Luminance(a),y=Luminance(b);return (Math.Max(x,y)+0.05)/(Math.Min(x,y)+0.05);}
        var contrastSurfaces=new[]{"SurfaceBrush","InputBrush","ModelMessageBackground"};
        foreach(var foreground in new[]{"NeutralActiveBrush","NeutralHeadingBrush","NeutralTextBrush","NeutralSecondaryBrush","ModelApiTextBrush","ModelLocalTextBrush","ChatUserSenderBrush","StatusSuccessBrush","StatusWarningBrush","StatusErrorBrush","MonitoringCpuBrush","MonitoringRamBrush","MonitoringContextBrush","MonitoringSpeedBrush","MonitoringLatencyBrush","MonitoringKvReuseBrush"})
            foreach(var surface in contrastSurfaces)
                Check(Contrast(((System.Windows.Media.SolidColorBrush)app.FindResource(foreground)).Color,
                    ((System.Windows.Media.SolidColorBrush)app.FindResource(surface)).Color)>=4.5,$"COLOR-03 contrast {foreground} on {surface}");
        var ordinaryToggle=new System.Windows.Controls.Primitives.ToggleButton{Style=(Style)app.FindResource("PillModeToggleStyle"),Content="History"};
        ordinaryToggle.ApplyTemplate();ordinaryToggle.UpdateLayout();
        Check(ordinaryToggle.Template.FindName("HistoryDot",ordinaryToggle) is System.Windows.Shapes.Ellipse offDot&&
            offDot.Fill.ToString()=="#FF666666"&&ordinaryToggle.Foreground.ToString()=="#FFA0A0A0","ordinary toggle OFF colors");
        ordinaryToggle.IsChecked=true;ordinaryToggle.UpdateLayout();
        Check(ordinaryToggle.Template.FindName("HistoryDot",ordinaryToggle) is System.Windows.Shapes.Ellipse onDot&&
            onDot.Fill.ToString()=="#FFFFFFFF"&&ordinaryToggle.Foreground.ToString()=="#FFFFFFFF","ordinary toggle ON colors");
        var developmentToggle=new System.Windows.Controls.Primitives.ToggleButton{Style=(Style)app.FindResource("DevelopmentModeControlStyle"),Content="Dev mode"};
        developmentToggle.ApplyTemplate();developmentToggle.IsChecked=true;developmentToggle.UpdateLayout();
        var developmentDotProbe=developmentToggle.Template.FindName("Dot",developmentToggle) as System.Windows.Shapes.Ellipse;
        var developmentFillProbe=developmentToggle.Background as System.Windows.Media.SolidColorBrush;
        Check(developmentDotProbe!=null&&developmentDotProbe.Fill.ToString()=="#FFD4B868"&&developmentToggle.BorderBrush.ToString()=="#FF68513E"&&
            developmentToggle.Background is System.Windows.Media.SolidColorBrush developmentFill&&Math.Abs(developmentFill.Opacity-0.1)<0.0001,
            "development mode active color, outline and fill");
        var workspaceToggle=new System.Windows.Controls.Primitives.ToggleButton{Style=(Style)app.FindResource("DevelopmentWorkspaceControlStyle"),Content="Workspace"};
        workspaceToggle.ApplyTemplate();workspaceToggle.IsChecked=true;workspaceToggle.UpdateLayout();
        Check(workspaceToggle.Template.FindName("Dot",workspaceToggle) is System.Windows.Shapes.Ellipse workspaceDot&&
            workspaceDot.Fill.ToString()=="#FF507A60","workspace restriction active indicator");
        var fullAccessToggle=new System.Windows.Controls.Primitives.ToggleButton{Style=(Style)app.FindResource("DevelopmentFullAccessControlStyle"),Content="Full access"};
        fullAccessToggle.ApplyTemplate();fullAccessToggle.IsChecked=true;fullAccessToggle.UpdateLayout();
        Check(fullAccessToggle.Template.FindName("Dot",fullAccessToggle) is System.Windows.Shapes.Ellipse accessDot&&
            accessDot.Fill.ToString()=="#FFA64E56","full access danger indicator");
        fullAccessToggle.IsEnabled=false;fullAccessToggle.UpdateLayout();
        Check(fullAccessToggle.Template.FindName("Dot",fullAccessToggle) is System.Windows.Shapes.Ellipse disabledAccessDot&&
            disabledAccessDot.Fill.ToString()=="#FF666666","disabled access indicator remains distinct from enabled danger state");
        var colorProbePanel=new LaboratoryPanel();
        var developmentTitle=(TextBlock)colorProbePanel.FindName("DevelopmentTitle");
        Check(ForegroundOf(developmentTitle)=="#FFD4B868","development section title accent");
        colorProbePanel.SetToolsActive(false);
        Check(ForegroundOf(developmentTitle)=="#FFD4B868","development section title remains accented when tools are off");
        var monitoringType=typeof(MainWindow).Assembly.GetType("Orfen.MonitoringWindow",true)!;
        var monitoring=Activator.CreateInstance(monitoringType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,
            null,new object?[]{null,null},null)!;
        object MonitoringField(string name)=>monitoringType.GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(monitoring)!;
        static string ForegroundOf(TextBlock text)=>((System.Windows.Media.SolidColorBrush)text.Foreground).Color.ToString();
        var performanceGroup=(StackPanel)MonitoringField("perf");
        var performanceHeadlines=(Grid)performanceGroup.Children[0];
        var speedHeadline=(StackPanel)performanceHeadlines.Children[0];
        var speedValueLine=(Grid)speedHeadline.Children[1];
        var speedValue=(TextBlock)speedValueLine.Children[0];
        Check(ForegroundOf((TextBlock)speedHeadline.Children[0])=="#FFC8C8C8"&&
            ((System.Windows.Documents.Run)speedValue.Inlines.First()).Foreground.ToString()=="#FFA0A0A0"&&
            ((System.Windows.Documents.Run)speedValue.Inlines.Last()).Foreground.ToString()=="#FFBEBEBE",
            "monitoring labels, missing metrics and units are neutral");
        speedHeadline.GetType().GetMethod("Set",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(speedHeadline,new object[]{new MetricReading("42.5","tok/s")});
        Check(((System.Windows.Documents.Run)speedValue.Inlines.First()).Foreground.ToString()=="#FF89AA80","measured generation speed uses category color");
        speedHeadline.GetType().GetMethod("Set",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(speedHeadline,new object[]{new MetricReading("—")});
        var contextHeadline=(StackPanel)MonitoringField("contextHeadline");
        var contextLine=(Grid)contextHeadline.Children[1];
        var contextFill=(ProgressBar)MonitoringField("contextFill");
        Check(ForegroundOf((TextBlock)contextHeadline.Children[0])=="#FFC8C8C8"&&
            ((System.Windows.Documents.Run)((TextBlock)contextLine.Children[0]).Inlines.First()).Foreground.ToString()=="#FFA0A0A0"&&
            contextFill.Foreground.ToString()=="#FF666666",
            "missing context measurement remains neutral");
        var measurementType=typeof(MainWindow).Assembly.GetType("Orfen.Measurement",true)!;
        var measuredContext=measurementType.GetMethod("Reported",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,new object?[]{70d})!;
        contextFill.GetType().GetMethod("Set",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(contextFill,new[]{measuredContext});
        Check(contextFill.Foreground.ToString()=="#FF9982C2","measured context fill uses context category color");
        var overviewProgress=(ProgressBar)MonitoringField("overviewProgress");
        Check(overviewProgress.Foreground.ToString()=="#FF666666","missing overview fill is neutral");
        var reuse=(Grid)MonitoringField("overviewReuse");
        reuse.GetType().GetMethod("Set",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(reuse,new object[]{new MetricReading("52.0","%")});
        Check(ForegroundOf((TextBlock)reuse.Children[0])=="#FFC8C8C8"&&ForegroundOf((TextBlock)reuse.Children[1])=="#FFB08FA1",
            "KV reuse label neutral and measured primary value colored");
        var cpuChart=MonitoringField("cpu");
        monitoringType.GetMethod("Render",BindingFlags.Instance|BindingFlags.NonPublic,null,Type.EmptyTypes,null)!.Invoke(monitoring,null);
        var chartSeries=(Array)cpuChart.GetType().GetField("series",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(cpuChart)!;
        var seriesColors=chartSeries.Cast<object>().Select(x=>(string)x.GetType().GetProperty("Color")!.GetValue(x)!).ToArray();
        Check(seriesColors.SequenceEqual(new[]{"ChartSystemBrush","ChartModelBrush","ChartSuccessBrush"}),
            "System, Model and Orfen chart series remain visually distinct");
        foreach(var key in new[]{"OrfenTextBoxStyle","OrfenComboBoxStyle","OrfenComboBoxItemStyle"})
            Check(app.FindResource(key) is Style,"input resource "+key);
        foreach(var key in new[]{"OrfenOptionCheckStyle","OrfenCheckBoxStyle","OrfenRadioButtonStyle","OrfenStatusDotStyle"})
            Check(app.FindResource(key) is Style,"toggle resource "+key);
        var check=new CheckBox{Style=(Style)app.FindResource("OrfenCheckBoxStyle"),Content="Test"};
        check.ApplyTemplate();check.IsChecked=true;
        var checkboxMark=check.Template.FindName("Mark",check) as TextBlock;
        Check(checkboxMark is not null && checkboxMark.Text=="✓" && check.IsChecked==true,"checkbox mark glyph and checked state");
        check.IsEnabled=false;Check(!check.IsEnabled,"checkbox disabled");
        var radio=new RadioButton{Style=(Style)app.FindResource("OrfenRadioButtonStyle")};
        radio.ApplyTemplate();radio.IsChecked=true;
        Check(radio.Template.FindName("Mark",radio) is System.Windows.Shapes.Ellipse && radio.IsChecked==true,"radio mark");
        Console.WriteLine("PASS check, radio and passive indicator resources");
        var input=new TextBox{Style=(Style)app.FindResource("OrfenTextBoxStyle"),Text="Привет\nмир",AcceptsReturn=true};
        input.ApplyTemplate();
        Check(input.Text=="Привет\nмир" && input.AcceptsReturn,"multiline input");
        input.IsReadOnly=true; input.IsEnabled=false;
        Check(input.IsReadOnly && !input.IsEnabled,"input states");
        var binding=input.SetBinding(TextBox.TextProperty,new System.Windows.Data.Binding{Mode=System.Windows.Data.BindingMode.OneWay,Source="test"});
        Validation.MarkInvalid(binding,new ValidationError(new System.Windows.Controls.ExceptionValidationRule(),binding,"error",null));
        Check(Validation.GetHasError(input),"input validation");
        var combo=new ComboBox{Style=(Style)app.FindResource("OrfenComboBoxStyle")};
        combo.Items.Add("Первый");combo.Items.Add("Второй");combo.SelectedIndex=1;combo.ApplyTemplate();
        Check((string)combo.SelectedItem=="Второй" && combo.Height==32,"combo selection and height");
        Check(combo.Template.FindName("PART_Popup",combo) is System.Windows.Controls.Primitives.Popup,"combo popup");
        combo.IsEnabled=false; Check(!combo.IsEnabled,"combo disabled");
        Console.WriteLine("PASS input resources, text, validation, selection and disabled states");
        foreach(var key in new[]{"OrfenTabControlStyle","OrfenTabItemStyle","OrfenListStyle","OrfenListItemStyle","OrfenMenuStyle","OrfenMenuItemStyle","OrfenMenuSeparatorStyle"})
            Check(app.FindResource(key) is Style,"navigation resource "+key);
        var tabs=new TabControl{Style=(Style)app.FindResource("OrfenTabControlStyle")};
        tabs.Items.Add(new TabItem{Header="One",Content="first",Style=(Style)app.FindResource("OrfenTabItemStyle")});
        tabs.Items.Add(new TabItem{Header="Two",Content="second",Style=(Style)app.FindResource("OrfenTabItemStyle")});
        tabs.SelectedIndex=1;tabs.ApplyTemplate();Check((string)tabs.SelectedContent=="second","tab selection");
        var list=new ListBox{Style=(Style)app.FindResource("OrfenListStyle"),ItemContainerStyle=(Style)app.FindResource("OrfenListItemStyle")};
        list.Items.Add("one");list.Items.Add("two");list.SelectedIndex=1;Check((string)list.SelectedItem=="two","list selection");
        var menu=new ContextMenu{Style=(Style)app.FindResource("OrfenMenuStyle")};
        var item=new MenuItem{Header="test",IsCheckable=true,IsChecked=true,Style=(Style)app.FindResource("OrfenMenuItemStyle")};
        item.Items.Add(new MenuItem{Header="child"});menu.Items.Add(item);menu.ApplyTemplate();item.ApplyTemplate();
        Check(item.IsChecked && item.HasItems && item.Template.FindName("PART_Popup",item) is System.Windows.Controls.Primitives.Popup,"menu state and submenu");
        Console.WriteLine("PASS navigation resources, tab/list selection and menu templates");
        foreach(var key in new[]{"OrfenProgressStyle","OrfenScrollBarStyle","OrfenScrollViewerStyle","OrfenGraphSurfaceStyle","OrfenGraphLineStyle","OrfenGraphCaptionStyle"})
            Check(app.FindResource(key) is Style,"quantity resource "+key);
        foreach(double value in new[]{0d,0.5,1d})
        {
            var progress=new ProgressBar{Minimum=0,Maximum=1,Value=value,Style=(Style)app.FindResource("OrfenProgressStyle")};
            progress.ApplyTemplate();progress.Measure(new Size(200,20));progress.Arrange(new Rect(0,0,200,20));progress.UpdateLayout();
            Check(progress.Value==value && progress.Template.FindName("PART_Indicator",progress) is Border indicator,"progress range");
            var fill=(Border)progress.Template.FindName("PART_Indicator",progress);
            Check(Math.Abs(fill.Width-200*value)<1,"progress fill width "+value+" "+fill.Width);
        }
        var scroller=new ScrollViewer{Style=(Style)app.FindResource("OrfenScrollViewerStyle"),Content=new Border{Width=500,Height=500},HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        scroller.ApplyTemplate();scroller.Measure(new Size(100,100));scroller.Arrange(new Rect(0,0,100,100));scroller.UpdateLayout();
        Check(scroller.ScrollableHeight>0 && scroller.ScrollableWidth>0,"scroll extents");
        Check(scroller.Template.FindName("PART_VerticalScrollBar",scroller) is System.Windows.Controls.Primitives.ScrollBar vertical && vertical.Width==9,"scroll bar width");
        Console.WriteLine("PASS quantity resources, progress ranges and scroll extents");
        var sourceProgress=new ProgressBar{Value=25};
        var boundProgress=new ProgressBar();
        boundProgress.SetBinding(ProgressBar.ValueProperty,new System.Windows.Data.Binding("Value"){Source=sourceProgress,Mode=System.Windows.Data.BindingMode.OneWay});
        sourceProgress.Value=75;
        Check(boundProgress.Value==75,"progress binding");
        if(OrfenData.IsPortable)
        {
            var window=new MonitoringWindow(null);
            typeof(MonitoringWindow).GetMethod("Render",BindingFlags.Instance|BindingFlags.NonPublic,null,Type.EmptyTypes,null)!.Invoke(window,null);
            Check(MonitoringNumbers.Read((double?)null).Value=="—","missing metrics are not zero");
            window.Close();
            Console.WriteLine("PASS missing monitoring metrics and progress binding");
        }
        var auxiliary=new Window{Content=new System.Windows.Controls.TextBlock{Text="test"}};
        OrfenAuxiliaryTheme.Apply(auxiliary,false);
        Check(auxiliary.Background.ToString()=="#FF17171E","auxiliary palette without main window");
        auxiliary.Close();
        Console.WriteLine("PASS application palette and standalone auxiliary window");
        var language=typeof(LaboratoryAgent).Assembly.GetType("Orfen.AppText")!.GetProperty("Language")!;
        foreach(var key in new[]{"OrfenWindowTitleStyle","OrfenAuxTitleStyle","OrfenSectionTitleStyle","OrfenCaptionStyle","OrfenWindowFrameStyle","OrfenTitleBarStyle","OrfenDialogFooterStyle","OrfenChromeButtonStyle","OrfenCloseButtonStyle","OrfenOptionCheckStyle"})
            Check(app.FindResource(key) is Style,"window resource "+key);
        if(OrfenData.IsPortable)
        {
            foreach(var locale in new[]{"ru","en"})
            {
                language.SetValue(null,locale);
                var owner=new Window{Width=300,Height=200,Left=-10000,Top=-10000,ShowInTaskbar=false};
                owner.Show();
                Exception? failure=null;
                bool observed=false;
                owner.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{
                    Window? dialog=null;
                    try
                    {
                        dialog=Application.Current.Windows.Cast<Window>().FirstOrDefault(w=>w.Owner==owner && w.IsVisible);
                        Check(dialog!=null,"modal dialog visible");
                        Check(System.Windows.Interop.ComponentDispatcher.IsThreadModal && dialog!.Owner==owner,"modal ownership");
                        observed=true;
                        var source=PresentationSource.FromVisual(dialog!);
                        var key=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,source!,0,System.Windows.Input.Key.Escape)
                            {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
                        dialog!.RaiseEvent(key);
                    }
                    catch(Exception e){failure=e;}
                    finally{if(dialog?.IsVisible==true)dialog.Close();}
                }));
                bool result=OrfenDialog.Confirm(owner,"Очень длинный заголовок / Long title "+new string('x',80),"Confirm","Test");
                owner.Close();
                Check(failure==null && observed && !result,"modal Escape "+locale+" "+failure);
            }
            Console.WriteLine("PASS window resources, modal ownership and Escape");
        }
        if(args.Contains("--chat-scroll"))
        {
            Check(OrfenData.IsPortable,"isolated profile required");
            app.Resources["ChatFont"]=app.Resources["OrfenFont"];
            var main=new MainWindow{WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,ShowInTaskbar=false};
            try
            {
                main.Show();
                void Layout()=>main.Dispatcher.Invoke(()=>main.UpdateLayout(),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Layout();
                var box=(System.Windows.Controls.RichTextBox)main.FindName("ConversationBox");
                var viewer=(ScrollViewer)box.Template.FindName("PART_ContentHost",box);
                var add=typeof(MainWindow).GetMethod("AddMessage",BindingFlags.Instance|BindingFlags.NonPublic)!;
                void Append(int n)=>add.Invoke(main,new object?[]{"Model",string.Join("\n",Enumerable.Repeat("Long response line",n)),"#B58BDD",false,null});
                Append(100);Layout();Layout();
                Check(viewer.ScrollableHeight>100,"chat scroll extent");
                Check(viewer.ScrollableHeight-viewer.VerticalOffset<=24,"follow bottom");
                box.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,120)
                    {RoutedEvent=System.Windows.Input.Mouse.PreviewMouseWheelEvent});
                viewer.ScrollToVerticalOffset(0);Layout();Layout();
                var jump=(Button)main.FindName("ChatJumpToEnd");
                Check(jump.Visibility==Visibility.Visible,"jump visible while reading");
                Append(20);Layout();Layout();
                Check(viewer.VerticalOffset<=1,"preserve reading position");
                jump.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Layout();Layout();
                Check(viewer.ScrollableHeight-viewer.VerticalOffset<=24&&jump.Visibility==Visibility.Collapsed,"jump resumes follow");
                Append(20);Layout();Layout();
                Check(viewer.ScrollableHeight-viewer.VerticalOffset<=24,"follow after jump");
                Console.WriteLine("PASS adaptive chat scrolling, reading position and jump");
            }
            finally{main.Close();app.Shutdown();}
            return;
        }
        if(args.Contains("--main-layout"))
        {
            Check(OrfenData.IsPortable,"isolated profile required");
            app.Resources["ChatFont"]=app.Resources["OrfenFont"];
            var main=new MainWindow();
            var root=(FrameworkElement)main.Content;
            main.Content=null;
            var history=(System.Windows.Controls.Primitives.ToggleButton)main.FindName("HistoryCheck");
            foreach(var locale in new[]{"ru","en"})
            foreach(double dpi in new[]{1d,1.25,1.5,2})
            {
                language.SetValue(null,locale);
                typeof(MainWindow).GetMethod("ApplyLanguage",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,null);
                System.Windows.Media.VisualTreeHelper.SetRootDpi(root,new DpiScale(dpi,dpi));
                foreach(var sz in new[]{new Size(880,520),new Size(1920/dpi,1080/dpi)})
                {
                    root.Measure(sz);root.Arrange(new Rect(sz));root.UpdateLayout();
                    foreach(bool on in new[]{false,true})
                    {
                        history.IsChecked=on;
                        history.ApplyTemplate();
                        var dot=(System.Windows.Shapes.Ellipse)history.Template.FindName("HistoryDot",history);
                        Check(dot.Fill.ToString()=="#FF70A383"&&dot.Width==9,"history indicator");
                    }
                }
            }
            Console.WriteLine("PASS main window layout and history state");
            return;
        }
        foreach(var lang in new[]{"en","ru"})
        foreach(double scale in new[]{1d,1.25,1.5,2})
        foreach(double width in new[]{308d,360,540,800})
        {
            language.SetValue(null,lang);
            var panel=new LaboratoryPanel();
            var action=(Button)panel.FindName("OpenProjectFolderButton");
            action.ApplyTemplate();
            Check(ReferenceEquals(action.Template,app.FindResource("OrfenButtonTemplate")),"shared laboratory button template");
            System.Windows.Media.VisualTreeHelper.SetRootDpi(panel,new DpiScale(scale,scale));
            var size=new Size(width,Math.Max(450,900/scale));
            panel.Measure(size);panel.Arrange(new Rect(size));panel.UpdateLayout();
            Rect Bounds(string name)
            {
                var item=(FrameworkElement)panel.FindName(name);
                return new Rect(item.TranslatePoint(new Point(),panel),item.RenderSize);
            }
            var title=Bounds("DevelopmentTitle");var toggle=Bounds("RestrictWorkspaceCheckBox");
            Check(!title.IntersectsWith(toggle)&&toggle.Right<=width+1&&title.Width>0,"header layout "+lang+scale+" "+width+" "+title+" "+toggle);
        }
        Console.WriteLine("PASS 32 development panel DPI and language layouts");
        ControlPanelView Panel(ThinkingSupport support=ThinkingSupport.Supported,bool inspect=true,bool local=true,ContextPanelInfo? contextInfo=null,
            IReadOnlyList<InteractionParticipantPanelInfo>? interactionParticipants=null,CpuCalibrationPanelActions? calibrationActions=null,ModelProfile? profile=null) =>
            new(local,true,true,false,new ModelPanelInfo("test",local?"GGUF":"OpenAI API","unknown","unknown","unknown",
                "connected","test.gguf","llama","n/a","unknown","unknown","unknown","unknown","unknown"),
                new AgentModuleSettings(),inspect,new ResponseProcessingPreferences(),profile??new ModelProfile(),
                support,null,contextInfo??new ContextPanelInfo("unknown","unknown","Auto","test",true,"history","",""),
                new AgentExecutionOptions(),()=>{},interactionParticipants:interactionParticipants,cpuCalibrationActions:calibrationActions);
        foreach(var locale in new[]{"en","ru"})
        foreach(double scale in new[]{1d,1.25,1.5,2})
        {
            language.SetValue(null,locale);
            var settings=Panel();
            var surface=(FrameworkElement)settings;
            System.Windows.Media.VisualTreeHelper.SetRootDpi(surface,new DpiScale(scale,scale));
            foreach(var width in new[]{760d,960})
            {
                var size=new Size(width,Math.Min(1000,1000/scale));
                surface.Measure(size);surface.Arrange(new Rect(size));surface.UpdateLayout();
                Check(Descendants(surface).OfType<TabControl>().Single().Items.Count>=9,"settings tabs");
            }
        }
        Console.WriteLine("PASS 16 control panel layouts");
        foreach(var locale in new[]{"ru","en"})
        {
            language.SetValue(null,locale);
            var kvPanel=Panel();
            var kvPicker=(ComboBox)typeof(ControlPanelView).GetField("kvCacheMode",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(kvPanel)!;
            var kvHint=Descendants(kvPanel).OfType<TextBlock>().Any(x=>x.Text==AppText.Pick(
                "Q8 экономит память KV-кэша; влияние на скорость и качество зависит от модели. Перезагрузка очищает KV-кэш, история чата сохраняется.",
                "Q8 saves KV cache memory; speed and quality impact depends on the model. Reload clears the KV cache while chat history is retained."));
            Check(kvPicker.Items.Count==2&&
                ((ComboBoxItem)kvPicker.Items[0]).Content?.ToString()==AppText.Pick("Стандартный (F16)","Standard (F16)")&&
                ((ComboBoxItem)kvPicker.Items[1]).Content?.ToString()==AppText.Pick("Экономичный (Q8, экспериментальный)","Memory-saving (Q8, experimental)")&&kvHint,
                "localized KV cache presets and explanation");
            kvPicker.SelectedIndex=1;
            Check(kvPanel.PrepareAction("save")&&kvPanel.LoadProfile?.KvCacheTypeK=="q8_0"&&
                kvPanel.LoadProfile?.KvCacheTypeV=="q8_0"&&kvPanel.LoadChanged,"Q8 preset persists as a load-setting change");
            kvPicker.SelectedIndex=0;
            Check(kvPanel.PrepareAction("save")&&kvPanel.LoadProfile?.KvCacheTypeK=="f16"&&
                kvPanel.LoadProfile?.KvCacheTypeV=="f16"&&!kvPanel.LoadChanged,"standard preset restores F16/F16");
            kvPanel.ConfirmClose();
        }
        Console.WriteLine("PASS RU/EN KV cache profile control");
        {
            var current = new CpuThreadConfiguration(0, 0);
            var recommended = new CpuThreadConfiguration(4, 6);
            var fingerprint = new CpuCalibrationFingerprint("cpu", 16, "model", "Q4_K_M", "runtime", "build", 32768, 2048, 512, "auto");
            CpuCalibrationSample Sample(double prefill, double decode) => new(512, 32, null, null, 1000, 800,
                prefill, decode, 500, 3000, 75, 4L * 1024 * 1024 * 1024, 8L * 1024 * 1024 * 1024);
            CpuCalibrationMeasurement Measurement(CpuThreadConfiguration configuration, CpuCalibrationCandidateAxis axis,
                double prefill, double decode) => new(configuration, axis, [Sample(prefill, decode), Sample(prefill, decode)],
                DateTimeOffset.UtcNow, 2000, true);
            CpuCalibrationStoredRecord Record(CpuCalibrationStatus status, bool improvement = false) => new(1,
                "synthetic", DateTimeOffset.UtcNow, fingerprint, current,
                improvement ? [Measurement(current, CpuCalibrationCandidateAxis.Current, 100, 20),
                    Measurement(recommended, CpuCalibrationCandidateAxis.Threads, 105, 25)] :
                    [Measurement(current, CpuCalibrationCandidateAxis.Current, 100, 20)],
                improvement ? recommended : status == CpuCalibrationStatus.Completed ? current : null,
                status, "synthetic UI state", false);
            CpuCalibrationRunOutcome Outcome(CpuCalibrationStatus status, bool improvement = false, bool restored = true) =>
                new(Record(status, improvement), new(restored, restored ? null : "SyntheticRecoveryFailure"));

            foreach (var locale in new[] { "ru", "en" })
            {
                language.SetValue(null, locale);
                var acceptedNotice = "";
                bool busySeen = false, idleSeen = false;
                var successful = Outcome(CpuCalibrationStatus.Completed, improvement: true);
                var actions = new CpuCalibrationPanelActions("synthetic.gguf",
                    (profile, budget, progress, token) =>
                    {
                        Check(budget == TimeSpan.FromMinutes(30), "selected calibration maximum was not passed to the runner");
                        progress.Report(new(CpuCalibrationPhase.Measuring, 2, recommended));
                        return Task.FromResult(successful);
                    },
                    _ => null,
                    notice => { acceptedNotice = notice; return true; },
                    busy => { if (busy) busySeen = true; else idleSeen = true; });
                var calibrationPanel = Panel(calibrationActions: actions);
                var calibrationHost = new Window { Content = calibrationPanel, Width = 760, Height = 720,
                    Left = -12000, Top = -12000, ShowInTaskbar = false };
                calibrationHost.Show();
                var calibrationFields = (Dictionary<string, TextBox>)typeof(ControlPanelView).GetField("loadFields", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(calibrationPanel)!;
                var budgetBox = (ComboBox)typeof(ControlPanelView).GetField("cpuCalibrationBudget", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(calibrationPanel)!;
                var start = (Button)typeof(ControlPanelView).GetField("cpuCalibrationStart", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(calibrationPanel)!;
                var cancel = (Button)typeof(ControlPanelView).GetField("cpuCalibrationCancel", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(calibrationPanel)!;
                var use = (Button)typeof(ControlPanelView).GetField("cpuCalibrationUse", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(calibrationPanel)!;
                var keep = (Button)typeof(ControlPanelView).GetField("cpuCalibrationKeep", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(calibrationPanel)!;
                var repeat = (Button)typeof(ControlPanelView).GetField("cpuCalibrationRepeat", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(calibrationPanel)!;
                var status = (TextBlock)typeof(ControlPanelView).GetField("cpuCalibrationStatus", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(calibrationPanel)!;
                var resultHost = (StackPanel)typeof(ControlPanelView).GetField("cpuCalibrationResultHost", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(calibrationPanel)!;
                Check(budgetBox.SelectedItem is ComboBoxItem { Tag: 10 } && resultHost.Visibility == Visibility.Collapsed,
                    "calibration defaults to ten minutes and hides the empty result table");
                Check(start.Visibility == Visibility.Visible && cancel.Visibility == Visibility.Collapsed,
                    "calibration idle controls");
                budgetBox.SelectedItem = budgetBox.Items.OfType<ComboBoxItem>().Single(x => Equals(x.Tag, 30));
                start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                calibrationPanel.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                calibrationPanel.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Check((acceptedNotice.Contains("локально", StringComparison.OrdinalIgnoreCase) || acceptedNotice.Contains("locally", StringComparison.OrdinalIgnoreCase)) &&
                    (acceptedNotice.Contains("KV-кэш", StringComparison.OrdinalIgnoreCase) || acceptedNotice.Contains("KV cache", StringComparison.OrdinalIgnoreCase)) &&
                    (acceptedNotice.Contains("история диалога", StringComparison.OrdinalIgnoreCase) || acceptedNotice.Contains("chat history", StringComparison.OrdinalIgnoreCase)),
                    "confirmation must explain local execution, KV loss, and unchanged history: " + acceptedNotice);
                Check(busySeen && idleSeen && !calibrationPanel.CpuCalibrationRunning,
                    "successful fake calibration must enter and leave the main-operation busy state");
                Check(status.Text.Contains(AppText.Pick("значимое улучшение", "significant improvement"), StringComparison.OrdinalIgnoreCase) &&
                    resultHost.Visibility == Visibility.Visible && use.Visibility == Visibility.Visible &&
                    keep.Visibility == Visibility.Visible && repeat.Visibility == Visibility.Visible,
                    "successful calibration shows status, compact metrics, and available actions");
                Check(resultHost.Children.OfType<Grid>().SelectMany(x => x.Children.OfType<TextBlock>()).Any(x => x.Text.Contains("tok/s", StringComparison.Ordinal)) &&
                    resultHost.Children.OfType<Grid>().SelectMany(x => x.Children.OfType<TextBlock>()).Any(x => x.Text.Contains("GiB", StringComparison.Ordinal)),
                    "result comparison includes context/decode speeds and RAM");
                Check(calibrationFields["threads"].Text == "0" && calibrationFields["prompt"].Text == "0" && calibrationPanel.LoadProfile?.Threads == 0,
                    "recommendation must not be applied or persisted automatically");
                use.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(calibrationFields["threads"].Text == "4" && calibrationFields["prompt"].Text == "6" && calibrationPanel.LoadProfile?.Threads == 4 &&
                    calibrationPanel.LoadProfile.PromptThreads == 6 && calibrationPanel.ProfileChanged,
                    "Use recommendation should edit only Threads and PromptThreads in the profile draft");
                Check(calibrationPanel.PrepareAction("save") && calibrationPanel.LoadProfile?.Threads == 4,
                    "recommendation should remain compatible with the existing Apply preparation");
                calibrationHost.Width = 960; calibrationHost.UpdateLayout(); calibrationPanel.UpdateLayout();
                Check(Descendants(calibrationPanel).OfType<FrameworkElement>().Where(x => x.IsVisible)
                    .All(x => double.IsFinite(x.ActualWidth) && double.IsFinite(x.ActualHeight)),
                    "calibration panel remains laid out at a wider window size");
                calibrationHost.Close();
            }

            var cancellationActions = new CpuCalibrationPanelActions("synthetic.gguf",
                async (_, _, progress, token) =>
                {
                    progress.Report(new(CpuCalibrationPhase.Measuring, 1, current));
                    try { await Task.Delay(TimeSpan.FromSeconds(30), token); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { return Outcome(CpuCalibrationStatus.Cancelled); }
                    return Outcome(CpuCalibrationStatus.Completed);
                },
                _ => null, _ => true, _ => { });
            var cancellationPanel = Panel(calibrationActions: cancellationActions);
            var cancellationHost = new Window { Content = cancellationPanel, Width = 760, Height = 680,
                Left = -12000, Top = -12000, ShowInTaskbar = false };
            cancellationHost.Show();
            var cancelStart = (Button)typeof(ControlPanelView).GetField("cpuCalibrationStart", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cancellationPanel)!;
            var cancelButton = (Button)typeof(ControlPanelView).GetField("cpuCalibrationCancel", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cancellationPanel)!;
            cancelStart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(cancellationPanel.Dispatcher, () => cancellationPanel.CpuCalibrationRunning, "fake calibration did not enter running state");
            Check(cancelButton.Visibility == Visibility.Visible && !cancelStart.IsEnabled,
                "running calibration exposes Cancel and disables a second start");
            cancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var stoppingStatus = (TextBlock)typeof(ControlPanelView).GetField("cpuCalibrationStatus", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cancellationPanel)!;
            Check(stoppingStatus.Text.Contains(AppText.Pick("Остановка калибровки", "Stopping calibration"), StringComparison.OrdinalIgnoreCase),
                "cancellation request remains visible until runtime restoration begins");
            PumpUntil(cancellationPanel.Dispatcher, () => !cancellationPanel.CpuCalibrationRunning, "cancelled calibration did not finish restoration");
            var cancelledStatus = (TextBlock)typeof(ControlPanelView).GetField("cpuCalibrationStatus", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cancellationPanel)!;
            Check(cancelledStatus.Text.Contains(AppText.Pick("отменена", "cancelled"), StringComparison.OrdinalIgnoreCase),
                "cancellation produces a cancelled result after the runner returns");
            cancellationHost.Close();

            foreach (var (calibrationStatus, expectedText, stale) in new[]
            {
                (CpuCalibrationStatus.Completed, AppText.Pick("значимого улучшения не обнаружено", "no significant improvement"), false),
                (CpuCalibrationStatus.Partial, AppText.Pick("частичный результат", "partial result"), false),
                (CpuCalibrationStatus.Cancelled, AppText.Pick("отменена", "cancelled"), false),
                (CpuCalibrationStatus.Failed, AppText.Pick("ошибка", "failed"), false),
                (CpuCalibrationStatus.RecoveryFailed, AppText.Pick("не удалось восстановить", "could not be restored"), false)
            })
            {
                var stateActions = new CpuCalibrationPanelActions("synthetic.gguf",
                    (_, _, _, _) => Task.FromResult(Outcome(calibrationStatus, restored: calibrationStatus != CpuCalibrationStatus.RecoveryFailed)),
                    _ => null, _ => true, _ => { });
                var statePanel = Panel(calibrationActions: stateActions);
                var stateHost = new Window { Content = statePanel, Width = 760, Height = 680, Left = -12000, Top = -12000, ShowInTaskbar = false };
                stateHost.Show();
                ((Button)typeof(ControlPanelView).GetField("cpuCalibrationStart", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(statePanel)!)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                statePanel.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                statePanel.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                var stateText = (TextBlock)typeof(ControlPanelView).GetField("cpuCalibrationStatus", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(statePanel)!;
                Check(stateText.Text.Contains(expectedText, StringComparison.OrdinalIgnoreCase), "calibration status mapping: " + calibrationStatus + " / " + stateText.Text);
                stateHost.Close();
            }

            var thrownActions = new CpuCalibrationPanelActions("synthetic.gguf",
                (_, _, _, _) => Task.FromException<CpuCalibrationRunOutcome>(new InvalidOperationException("synthetic setup failure")),
                _ => null, _ => true, _ => { });
            var thrownPanel = Panel(calibrationActions: thrownActions);
            var thrownHost = new Window { Content = thrownPanel, Width = 760, Height = 680, Left = -12000, Top = -12000, ShowInTaskbar = false };
            thrownHost.Show();
            ((Button)typeof(ControlPanelView).GetField("cpuCalibrationStart", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(thrownPanel)!)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(thrownPanel.Dispatcher, () => !thrownPanel.CpuCalibrationRunning, "failed setup did not leave the running state");
            var thrownStatus = (TextBlock)typeof(ControlPanelView).GetField("cpuCalibrationStatus", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(thrownPanel)!;
            Check(thrownStatus.Text.Contains(AppText.Pick("ошибка", "failed"), StringComparison.OrdinalIgnoreCase) &&
                !thrownStatus.Text.Contains(AppText.Pick("не удалось восстановить", "could not be restored"), StringComparison.OrdinalIgnoreCase),
                "setup exceptions must be shown as failures, not false runtime-recovery failures");
            thrownHost.Close();

            var staleRecord = Record(CpuCalibrationStatus.Completed, improvement: true);
            var staleActions = new CpuCalibrationPanelActions("synthetic.gguf", (_, _, _, _) => Task.FromResult(Outcome(CpuCalibrationStatus.Completed, true)),
                _ => new(staleRecord, CpuCalibrationFreshness.Outdated, false), _ => true, _ => { });
            var stalePanel = Panel(calibrationActions: staleActions);
            var staleHost = new Window { Content = stalePanel, Width = 760, Height = 680, Left = -12000, Top = -12000, ShowInTaskbar = false };
            staleHost.Show();
            var staleStatus = (TextBlock)typeof(ControlPanelView).GetField("cpuCalibrationStatus", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(stalePanel)!;
            var staleUse = (Button)typeof(ControlPanelView).GetField("cpuCalibrationUse", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(stalePanel)!;
            Check(staleStatus.Text.Contains(AppText.Pick("устарел", "outdated"), StringComparison.OrdinalIgnoreCase) && staleUse.Visibility == Visibility.Collapsed,
                "stale prior result is labelled and cannot be applied");
            staleHost.Close();
            Console.WriteLine("PASS CPU calibration synthetic UI states, confirmation, cancellation, recommendation draft and responsive layout RU/EN");
        }
        foreach(var locale in new[]{"ru","en"})
        {
            language.SetValue(null,locale);
            var settings=Panel();var host=new Window{Content=settings,Width=960,Height=720,Left=-12000,Top=-12000,ShowInTaskbar=false};host.Show();
            var tabControl=Descendants(settings).OfType<TabControl>().Single();tabControl.SelectedIndex=3;settings.UpdateLayout();
            var contextList=Descendants(settings).OfType<System.Windows.Controls.ListBox>().First(x=>x.Items.OfType<ListBoxItem>().Any(i=>(string?)i.Tag=="global"));
            Check(contextList.Items.OfType<ListBoxItem>().Count(i=>i.Tag is string)==13,"context component count");
            var global=(TextBox)typeof(ControlPanelView).GetField("globalInstructionsBox",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(settings)!;
            var chat=(TextBox)typeof(ControlPanelView).GetField("chatInstructionsBox",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(settings)!;
            global.Text="common edited";contextList.SelectedItem=contextList.Items.OfType<ListBoxItem>().Single(i=>(string?)i.Tag=="chat");chat.Text="chat edited";
            var interactionTab=tabControl.Items.OfType<TabItem>().Single(x=>x.Tag?.ToString()=="Взаимодействие");
            tabControl.SelectedItem=interactionTab;settings.UpdateLayout();
            var interactionList=Descendants(settings).OfType<System.Windows.Controls.ListBox>().Single(x=>x.Items.OfType<ListBoxItem>().Any(i=>(string?)i.Tag=="hybrid"));
            Check(interactionList.Items.OfType<ListBoxItem>().Select(i=>i.Tag?.ToString()).SequenceEqual(new[]{"hybrid","handoff"}),"interaction instruction list");
            Check(!contextList.Items.OfType<ListBoxItem>().Any(i=>i.Tag is string key&&key is "hybrid" or "handoff"),"interaction instructions remained duplicated in Context");
            interactionList.SelectedItem=interactionList.Items.OfType<ListBoxItem>().Single(i=>(string?)i.Tag=="hybrid");settings.UpdateLayout();
            var edit=Descendants(settings).OfType<TextBox>().Single(x=>x.IsVisible&&!x.IsReadOnly&&x.AcceptsReturn);edit.Text="custom hybrid";
            interactionList.SelectedItem=interactionList.Items.OfType<ListBoxItem>().Single(i=>(string?)i.Tag=="handoff");
            interactionList.SelectedItem=interactionList.Items.OfType<ListBoxItem>().Single(i=>(string?)i.Tag=="hybrid");settings.UpdateLayout();
            Check(edit.Text=="custom hybrid"&&settings.InstructionTemplates["hybrid"]=="custom hybrid","template draft lost");
            var buttons=Descendants(settings).OfType<Button>().Where(b=>b.IsVisible).ToArray();
            buttons.Single(b=>Equals(b.Content,locale=="ru"?"Очистить":"Clear")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(settings.InstructionTemplates.TryGetValue("hybrid",out var empty)&&empty=="","clear did not preserve empty override");
            buttons.Single(b=>Equals(b.Content,locale=="ru"?"По умолчанию":"Default")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!settings.InstructionTemplates.ContainsKey("hybrid")&&edit.Text==EditableInstructions.Factory("hybrid"),"factory reset");
            tabControl.SelectedIndex=3;contextList.SelectedItem=contextList.Items.OfType<ListBoxItem>().Single(i=>(string?)i.Tag=="environment");settings.UpdateLayout();
            Check(settings.GlobalInstructions=="common edited"&&settings.ChatInstructions=="chat edited","context edits retained");
            Check(Descendants(settings).OfType<TextBox>().Any(x=>x.IsReadOnly&&x.IsVisible),"context viewer read-only");
            int confirmations=0;settings.ConfirmDiscardInstructions=()=>{confirmations++;return false;};
            Check(!settings.ConfirmClose()&&confirmations==1,"unsaved close not blocked");settings.ConfirmDiscardInstructions=()=>true;
            Check(settings.ConfirmClose(),"discard confirmation failed");host.Close();
        }
        Console.WriteLine("PASS context and interaction instruction selection/editing RU/EN");
        {
            var sourceParticipants=new InteractionParticipantPanelInfo[]{
                new("api", "gpt-test", "gpt-test", "gpt-test", null, ModelSourceKind.OpenAiApi, "gpt-test", true, true, true, true, 1),
                new("local", "coder-test", "coder-test", "coder-test", null, ModelSourceKind.LocalGguf, "coder-test", true, false, false, true, 2)
            };
            var settings=Panel(interactionParticipants:sourceParticipants);
            var host=new Window{Content=settings,Width=960,Height=720,Left=-12000,Top=-12000,ShowInTaskbar=false};host.Show();
            var interactionTab=settings.Tabs.Items.OfType<TabItem>().Single(x=>x.Tag?.ToString()=="Взаимодействие");
            settings.Tabs.SelectedItem=interactionTab;settings.UpdateLayout();
            var participantsPanel=(StackPanel)typeof(ControlPanelView).GetField("interactionParticipantsPanel",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(settings)!;
            Check(participantsPanel.Children.OfType<Grid>().Count()==3,"interaction roster should show a header and each configured participant");
            string[] Names()=>participantsPanel.Children.OfType<Grid>().Skip(1).Select(row=>row.Children.OfType<TextBlock>().ElementAt(1).Text).ToArray();
            Check(Names().SequenceEqual(new[]{"gpt-test","coder-test"}),"interaction roster initial order");
            settings.UpdateInteractionParticipants(new InteractionParticipantPanelInfo[]{
                sourceParticipants[1] with {Order=1,IsActive=true,Connected=true},
                sourceParticipants[0] with {Order=2,IsActive=false,Connected=false}
            });
            Check(Names().SequenceEqual(new[]{"coder-test","gpt-test"})&&
                participantsPanel.Children.OfType<Grid>().Skip(1).First().Children.OfType<TextBlock>().ElementAt(4).Text==AppText.Pick("Участвует","Included")&&
                participantsPanel.Children.OfType<Grid>().Skip(2).First().Children.OfType<TextBlock>().ElementAt(4).Text==AppText.Pick("Выключено","Off"),
                "interaction roster should refresh order, connection, and participation from live state");
            Check(!settings.HasUnsavedChanges,
                "read-only participant updates must not create a participant draft or dirty settings");
            host.Close();
        }
        Console.WriteLine("PASS live participant roster is generic, read-only, and independent from settings drafts");
        {
            var settings=Panel();var host=new Window{Content=settings,Width=960,Height=720,Left=-12000,Top=-12000,ShowInTaskbar=false};host.Show();
            settings.Dispatcher.BeginInvoke(new Action(()=>{
                Descendants(settings).OfType<TabControl>().Single().SelectedIndex=4;settings.UpdateLayout();
                var contextList=Descendants(settings).OfType<System.Windows.Controls.ListBox>().First(x=>x.Items.OfType<ListBoxItem>().Any(i=>(string?)i.Tag=="hybrid"));
                contextList.SelectedItem=contextList.Items.OfType<ListBoxItem>().Single(i=>(string?)i.Tag=="hybrid");settings.UpdateLayout();
                Descendants(settings).OfType<TextBox>().Single(x=>x.IsVisible&&!x.IsReadOnly&&x.AcceptsReturn).Text="applied template";
                Check(settings.PrepareAction("save"),"settings validation rejected draft");
            }),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            settings.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Check(settings.RequestedEditor=="save"&&settings.InstructionTemplates["hybrid"]=="applied template","apply did not commit draft");host.Close();
        }
        language.SetValue(null,"ru");
        foreach(var support in new[]{ThinkingSupport.Unknown,ThinkingSupport.Unsupported,ThinkingSupport.Supported})
        {
            var settings=Panel(support);
            var flags=BindingFlags.NonPublic|BindingFlags.Instance;
            var toggle=(CheckBox)typeof(ControlPanelView).GetField("thinkingBox",flags)!.GetValue(settings)!;
            Check(toggle.IsEnabled==(support==ThinkingSupport.Supported),"reasoning availability");
            if(toggle.IsEnabled){toggle.IsChecked=true;Check(toggle.IsChecked==true,"reasoning selection");}
        }
        var modelSettings=Panel();
        var fields=(Dictionary<string,TextBox>)typeof(ControlPanelView).GetField("loadFields",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(modelSettings)!;
        Check(fields["maximum"].Text=="0"&&fields["reserve"].Text=="2"&&fields["safety"].Text=="5"&&fields["additional"].Text=="1","RAM policy");
        Check(!fields["context"].IsEnabled&&fields["maximum"].IsEnabled&&
            fields["context"].Foreground.ToString()==OrfenPalette.Get("TextBrush707070").ToString(),"Auto disables manual context and enables its memory policy");
        var contextMode=(ComboBox)typeof(ControlPanelView).GetField("contextMode",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(modelSettings)!;
        contextMode.SelectedIndex=1;
        Check(fields["context"].IsEnabled&&!fields["maximum"].IsEnabled&&
            fields["context"].Foreground.ToString()==OrfenPalette.Get("MonitoringContextBrush").ToString(),"Manual enables only the manual context field and disables Auto budget controls");
        contextMode.SelectedIndex=0;
        Check(!fields["context"].IsEnabled&&fields["maximum"].IsEnabled&&
            fields["context"].Foreground.ToString()==OrfenPalette.Get("TextBrush707070").ToString(),"switching back to Auto disables manual context and re-enables its budget controls");
        var modePanel=Panel(profile:new ModelProfile{AutomaticContext=false,ContextSize=8192});
        var modeFields=(Dictionary<string,TextBox>)typeof(ControlPanelView).GetField("loadFields",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(modePanel)!;
        var modePicker=(ComboBox)typeof(ControlPanelView).GetField("contextMode",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(modePanel)!;
        modePicker.SelectedIndex=0;modeFields["context"].Text="inactive manual value";
        Check(modePanel.PrepareAction("save")&&modePanel.LoadProfile?.AutomaticContext==true&&modePanel.LoadProfile.ContextSize==8192,
            "Auto save ignores even invalid text in the disabled Manual context field and preserves its last value");
        modePicker.SelectedIndex=1;modeFields["context"].Text="12288";
        Check(modePanel.PrepareAction("save")&&modePanel.LoadProfile?.AutomaticContext==false&&modePanel.LoadProfile.ContextSize==12288,
            "Manual save applies the explicit context value");
        modePicker.SelectedIndex=0;
        bool savedAuto=modePanel.PrepareAction("save");
        Check(savedAuto&&modePanel.LoadProfile?.AutomaticContext==true&&modePanel.LoadProfile.ContextSize==12288,
            $"Switching back to Auto retains the latest Manual context without using it (saved={savedAuto}, mode={modePanel.LoadProfile?.AutomaticContext}, context={modePanel.LoadProfile?.ContextSize}, text={modeFields["context"].Text})");
        modePicker.SelectedIndex=1;
        Check(modeFields["context"].IsEnabled&&modeFields["context"].Text=="12288"&&
            modePanel.PrepareAction("save")&&modePanel.LoadProfile?.AutomaticContext==false&&modePanel.LoadProfile.ContextSize==12288,
            "Switching back to Manual restores the latest saved Manual context");
        Check(fields["threads"].Foreground.ToString()==OrfenPalette.Get("MonitoringCpuBrush").ToString()&&
            fields["prompt"].Foreground.ToString()==OrfenPalette.Get("MonitoringCpuBrush").ToString()&&
            fields["maximum"].Foreground.ToString()==OrfenPalette.Get("MonitoringRamBrush").ToString()&&
            fields["reserve"].Foreground.ToString()==OrfenPalette.Get("MonitoringRamBrush").ToString(),"settings value category accents");
        var historyLimit=(TextBox)typeof(ControlPanelView).GetField("historyLimitBox",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(modelSettings)!;
        Check(historyLimit.Foreground.ToString()==OrfenPalette.Get("MonitoringContextBrush").ToString(),"history token limit accent");
        Check(Descendants(modelSettings).OfType<TextBlock>().Any(x=>x.Text=="test"&&
            x.Foreground.ToString()==OrfenPalette.Get("ModelLocalTextBrush").ToString()),"local model name accent in settings");
        var apiSettings=Panel(local:false);
        Check(Descendants(apiSettings).OfType<TextBlock>().Any(x=>x.Text=="test"&&
            x.Foreground.ToString()==OrfenPalette.Get("ModelApiTextBrush").ToString()),"API model name accent in settings");
        Check(Descendants(modelSettings).OfType<TextBlock>().Any(x=>x.Text=="Context Inspector"&&
            x.Foreground.ToString()==OrfenPalette.Get("MonitoringContextBrush").ToString()),"Context Inspector heading accent");
        var numericContext=Panel(contextInfo:new ContextPanelInfo("8192","4096","Auto","test",true,"history","",""));
        Check(Descendants(numericContext).OfType<TextBlock>().Any(x=>x.Text=="8192"&&
            x.Foreground.ToString()==OrfenPalette.Get("MonitoringContextBrush").ToString())&&
            Descendants(numericContext).OfType<TextBlock>().Any(x=>x.Text=="4096"&&
            x.Foreground.ToString()==OrfenPalette.Get("MonitoringContextBrush").ToString()),"numeric context inspector values accent");
        var historyToggle=(CheckBox)typeof(ControlPanelView).GetField("fullHistoryCheck",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(modelSettings)!;
        historyToggle.IsChecked=true;
        Check(!historyLimit.IsEnabled&&historyLimit.Foreground.ToString()==OrfenPalette.Get("TextBrush707070").ToString(),"disabled history limit returns to neutral foreground");
        historyToggle.IsChecked=false;
        var agentApi=(TextBox)typeof(ControlPanelView).GetField("apiWorkLimitBox",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(modelSettings)!;
        var agentGguf=(TextBox)typeof(ControlPanelView).GetField("ggufWorkLimitBox",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(modelSettings)!;
        Check(agentApi.Foreground.ToString()==OrfenPalette.Get("MonitoringContextBrush").ToString()&&
            agentGguf.Foreground.ToString()==OrfenPalette.Get("MonitoringContextBrush").ToString(),"API/GGUF working context limit accents");
        Check(modelSettings.InspectorEnabled&&modelSettings.Modules.CommentActions,"settings defaults");
        Console.WriteLine("PASS control panel settings and reasoning availability");
        var resetSettings=Panel();var resetHost=new Window{Content=resetSettings,Width=960,Height=720,Left=-12000,Top=-12000,ShowInTaskbar=false};resetHost.Show();
        var generationTab=resetSettings.Tabs.Items.OfType<TabItem>().Single(x=>x.Tag?.ToString()=="Генерация");
        resetSettings.Tabs.SelectedItem=generationTab;resetSettings.UpdateLayout();
        var generationFields=(Dictionary<string,TextBox>)typeof(ControlPanelView).GetField("generationFields",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(resetSettings)!;
        foreach(var (key,value) in new Dictionary<string,string>{{"temperature","1.2"},{"topP","0.4"},{"topK","8"},{"minP","0.3"},{"repeat","1.5"},{"frequency","0.7"},{"presence","0.8"},{"max","1234"},{"seed","17"},{"stop","STOP"}})generationFields[key].Text=value;
        var factoryModel=ModelProfile.FactoryDefaults();
        var thinkingBox=(CheckBox)typeof(ControlPanelView).GetField("thinkingBox",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(resetSettings)!;
        thinkingBox.IsChecked=true;
        Descendants(resetSettings).OfType<Button>().Single(x=>x.IsVisible&&Equals(x.Content,"По умолчанию")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(generationFields["temperature"].Text==factoryModel.Temperature.ToString(System.Globalization.CultureInfo.InvariantCulture)&&
            generationFields["topP"].Text==factoryModel.TopP.ToString(System.Globalization.CultureInfo.InvariantCulture)&&generationFields["topK"].Text==factoryModel.TopK.ToString()&&
            generationFields["max"].Text=="Auto"&&generationFields["stop"].Text==""&&thinkingBox.IsChecked==false,
            "model generation Defaults action did not restore factory fields, including Thinking OFF");
        Check(resetSettings.PrepareAction("save"),"factory generation defaults were rejected by Apply");
        var resetDraft=resetSettings.LoadProfile??throw new Exception("factory profile missing after Apply preparation");
        Check(resetDraft.Temperature==factoryModel.Temperature&&resetDraft.TopP==factoryModel.TopP&&resetDraft.Seed==factoryModel.Seed&&resetDraft.ThinkingEnabled==false,
            "factory generation defaults did not prepare for Apply");
        var profileStore=ModelProfileStore.Load();profileStore.Set("synthetic-reset-profile.gguf",resetDraft);
        var restoredDefaults=ModelProfileStore.Load().Get("synthetic-reset-profile.gguf");
        Check(restoredDefaults.Temperature==factoryModel.Temperature&&restoredDefaults.TopP==factoryModel.TopP&&restoredDefaults.MaxTokens==factoryModel.MaxTokens,
            "factory generation defaults did not survive profile reload");
        profileStore.Reset("synthetic-reset-profile.gguf");
        Check(ModelProfileStore.Load().Get("synthetic-reset-profile.gguf").MemoryPolicy==factoryModel.MemoryPolicy,"profile reset did not persist factory RAM/context defaults");
        resetHost.Close();Console.WriteLine("PASS generation defaults, isolated profile persistence and reset");
        if(OrfenData.IsPortable)
        {
            var main=new MainWindow{WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,ShowInTaskbar=false};
            try
            {
                main.Show();main.UpdateLayout();
                string originalChatLanguage=AppText.Language;
                try
                {
                    AppText.Language="ru";
                    var messageId=Guid.NewGuid();
                    var measurement=new ModelResponseMeasurement{MessageId=messageId,ModelKey="openai:gpt-example",InputTokens=147,OutputTokens=39,ReasoningTokens=27};
                    var current=(ChatSession)typeof(MainWindow).GetField("currentChat",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                    current.Measurements.Add(measurement);
                    var addMessage=typeof(MainWindow).GetMethod("AddMessage",BindingFlags.NonPublic|BindingFlags.Instance)!;
                    var modelBody=(ChatMessageBody)addMessage.Invoke(main,new object?[]{AppText.ModelSender+" · gpt-example","synthetic model answer","#A9D4E5",false,
                        ChatStatisticsFormatter.FormatMessage(measurement),messageId,measurement.ModelKey})!;
                    var userBody=(ChatMessageBody)addMessage.Invoke(main,new object?[]{AppText.UserSender,"synthetic user message","#B7D987",true,null,null,null})!;
                    var cards=(Dictionary<ChatMessageBody,Border>)typeof(MainWindow).GetField("cardForBody",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                    TextBlock Header(ChatMessageBody body)=>(TextBlock)((Grid)((Grid)cards[body].Child).Children[0]).Children.OfType<TextBlock>().Single();
                    Check(Header(modelBody).Text=="gpt-example"&&Header(modelBody).Foreground.ToString()==OrfenPalette.Get("ModelApiTextBrush").ToString(),
                        "chat model header keeps only the model name and API color");
                    Check(Header(userBody).Text=="Вы"&&Header(userBody).Foreground.ToString()==OrfenPalette.Get("ChatUserSenderBrush").ToString(),
                        "chat user header omits colon and keeps user color");
                    var messageStats=(TextBlock)modelBody.Tag;
                    Check(messageStats.Text=="API · Вход 147 · Выход 39 · Рассуждение 27"&&
                        messageStats.ToolTip is string details&&details.Contains("Токены рассуждения (в составе выхода)"),
                        "compact message statistics retain full explanatory tooltip");
                }
                finally{AppText.Language=originalChatLanguage;}
                foreach(var pickerName in new[]{"ModelSelectionPanel","OpenAiModelBox"})
                {
                    var picker=(ComboBox)main.FindName(pickerName);
                    var hover=picker.Template.Triggers.OfType<Trigger>().Single(x=>x.Property==UIElement.IsMouseOverProperty);
                    var background=hover.Setters.OfType<Setter>().Single(x=>x.Property==Control.BackgroundProperty).Value as System.Windows.Media.SolidColorBrush;
                    Check(background?.ToString()==OrfenPalette.Get("SurfaceBrush24242E").ToString()&&
                        !hover.Setters.OfType<Setter>().Any(x=>x.Property==Control.BorderBrushProperty),
                        "model picker hover lightening preserves dynamic source border: "+pickerName);
                }
                var addSyntheticMessage=typeof(MainWindow).GetMethod("AddMessage",BindingFlags.Instance|BindingFlags.NonPublic)!;
                var syntheticStats=string.Join(" · ",Enumerable.Repeat("API · вход 123456 · выход 789012 токенов",8));
                var syntheticBody=(ChatMessageBody)addSyntheticMessage.Invoke(main,new object?[]{"Model","synthetic response","#C5A2D8",false,syntheticStats,null,null})!;
                var tokenInfo=(TextBlock)syntheticBody.Tag;
                main.UpdateLayout();
                Check(tokenInfo.TextWrapping==TextWrapping.Wrap&&tokenInfo.HorizontalAlignment==HorizontalAlignment.Stretch&&
                    tokenInfo.ActualWidth>0&&tokenInfo.ActualHeight>UiTypography.Hint*1.4,
                    "long message statistics wrap inside the flexible footer column");
                var statisticsFooter=tokenInfo.Parent as Grid;
                var messageCopy=statisticsFooter?.Children.OfType<Button>().SingleOrDefault();
                Check(statisticsFooter!=null&&messageCopy!=null&&Grid.GetColumn(tokenInfo)==0&&Grid.GetColumn(messageCopy)==1&&
                    statisticsFooter.ColumnDefinitions[0].Width.IsStar&&statisticsFooter.ColumnDefinitions[1].Width.IsAuto,
                    "message statistics and Copy action remain in separate footer columns");
                var setActivity=typeof(MainWindow).GetMethod("SetActivityStatus",BindingFlags.Instance|BindingFlags.NonPublic)!;
                var activityDot=(System.Windows.Shapes.Ellipse)main.FindName("ActivityStatusDot");
                var activityBorder=(Border)main.FindName("ActivityStatusBorder");
                var activityText=(TextBlock)main.FindName("ActivityStatus");
                var originalLanguage=AppText.Language;
                foreach(var activityLanguage in new[]{"ru","en"})
                {
                    AppText.Language=activityLanguage;
                    void Status(string label,string dot,string background="SurfaceBrush24242E",string border="BorderBrush4D4B59",string ink="NeutralHeadingBrush")
                    {
                        setActivity.Invoke(main,new object[]{label});
                        Check(activityDot.Fill.ToString()==OrfenPalette.Get(dot).ToString()&&
                            activityBorder.Background.ToString()==OrfenPalette.Get(background).ToString()&&
                            activityBorder.BorderBrush.ToString()==OrfenPalette.Get(border).ToString()&&
                            activityText.Foreground.ToString()==OrfenPalette.Get(ink).ToString(),"activity status color: "+label);
                    }
                    Status(AppText.StatusNoModel,"NeutralDisabledBrush","SurfaceBrush1E1E26","BorderBrush383643","NeutralSecondaryBrush");
                    Status(AppText.StatusWaitingTask,"NeutralSecondaryBrush");
                    Status(AppText.StatusPlanning,"DevelopmentHighlightBrush");
                    Status(AppText.StatusReasoning,"NeutralActiveBrush");
                    Status(AppText.StatusGenerating,"AgentGenerationPhaseBrush");
                    Status(AppText.Pick("Разработка: чтение файла","Dev: reading file"),"DevelopmentHighlightBrush");
                    Status(AppText.Pick("Предупреждение: тест","Warning: test"),"StatusWarningBrush","StatusWarningSurfaceBrush","StatusWarningBorderBrush","StatusWarningBrush");
                    Status(AppText.Pick("Ошибка: тест","Error: test"),"StatusErrorBrush","StatusErrorSurfaceBrush","StatusErrorBorderBrush","StatusErrorBrush");
                    Status(AppText.Pick("Неизвестный статус","Unknown status"),"NeutralDisabledBrush","SurfaceBrush1E1E26","BorderBrush383643","NeutralSecondaryBrush");
                }
                AppText.Language=originalLanguage;
                setActivity.Invoke(main,new object[]{AppText.StatusNoModel});
                var activeChat=(ChatSession)typeof(MainWindow).GetField("currentChat",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                activeChat.Messages.Add(new ChatMessage("user","synthetic human body"));
                activeChat.Messages.Add(new ChatMessage("assistant","synthetic API body"){ModelKey="openai:test-model",ModelName="Test API"});
                activeChat.Messages.Add(new ChatMessage("assistant","synthetic local body"){ModelKey="C:\\Models\\test.gguf",ModelName="Test GGUF"});
                activeChat.Messages.Add(new ChatMessage("assistant","synthetic unknown author body"){ModelKey="legacy-provider:unknown",ModelName="Unknown legacy"});
                var laboratory=(LaboratoryAgent)typeof(MainWindow).GetField("laboratory",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                var memorySession=new TaskMemorySession(laboratory.ArchiveRoot??Path.Combine(OrfenData.ProfileRoot,"Laboratory","ModularAgent"),
                    activeChat.Id,new ReflectivePlan{Modules=new MemoryModuleOptions()});
                using(var createTask=System.Text.Json.JsonDocument.Parse("""{"action":"create","title":"Settings memory smoke"}"""))
                    Check(!memorySession.Manage(createTask.RootElement,true,true).StartsWith("ERROR:",StringComparison.Ordinal),"could not create isolated memory UI fixture");
                using(var addMemory=System.Text.Json.JsonDocument.Parse("""{"section":"Project","id":"smoke","text":"initial memory"}"""))
                    Check(!memorySession.Write(addMemory.RootElement).StartsWith("ERROR:",StringComparison.Ordinal),"could not seed isolated memory UI fixture");
                var prompt=(TextBox)main.FindName("PromptBox");prompt.Text="draft text survives settings";
                var chatArea=(Border)main.FindName("ChatAreaBorder");var previousContent=chatArea.Child;
                typeof(MainWindow).GetMethod("ModelSettings_Click",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,new object[]{main.FindName("ModelSettingsButton"),new RoutedEventArgs()});
                main.UpdateLayout();
                var settingsContent=(Grid)chatArea.Child;
                var categories=Descendants(settingsContent).OfType<TabControl>().First();
                Check(categories.Items.Count==3,"embedded settings category count");
                Check(((TabItem)categories.Items[0]).Header?.ToString()==AppText.Pick("Общие настройки","General settings"),"general settings tab localization");
                Check(((TabItem)categories.Items[1]).Header?.ToString()=="Local GGUF"&&((TabItem)categories.Items[2]).Header?.ToString()=="OpenAI API","model settings tabs");
                Check(((Grid)main.FindName("ComposerAreaGrid")).Visibility==Visibility.Collapsed,"composer should be replaced while settings are open");
                var settingsScroller=Descendants(settingsContent).OfType<ScrollViewer>().FirstOrDefault(x=>x.ScrollableHeight>0);
                Check(settingsScroller!=null,"embedded settings should expose a vertically scrollable page");
                Check(ReferenceEquals(MainWindow.FindSettingsWheelTarget(settingsScroller!.Content as DependencyObject,-120),settingsScroller),"wheel routing should target the scrollable settings page");
                var localPanel=(ControlPanelView)typeof(MainWindow).GetField("localSettingsPanel",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                var preferences=(AppPreferences)typeof(MainWindow).GetField("appPreferences",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                preferences.Participants=[
                    new ModelParticipantSettings{ParticipantId=ModelParticipantCatalog.ApiParticipantId,SourceKind=ModelSourceKind.OpenAiApi,ModelReference="synthetic-api",IsActive=true},
                    new ModelParticipantSettings{ParticipantId=ModelParticipantCatalog.LocalParticipantId,SourceKind=ModelSourceKind.LocalGguf,ModelReference="synthetic-coder.gguf",IsActive=true}
                ];
                typeof(MainWindow).GetMethod("RefreshRecipients",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,null);
                typeof(MainWindow).GetMethod("UpdateModelOrderUi",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,null);
                categories.SelectedIndex=0;main.UpdateLayout();
                var generalSections=Descendants((TabItem)categories.Items[0]).OfType<TabControl>().First();
                var interactionSettingsTab=generalSections.Items.OfType<TabItem>().Single(x=>x.Tag?.ToString()=="Взаимодействие");
                generalSections.SelectedItem=interactionSettingsTab;main.UpdateLayout();
                var interactionRoster=(StackPanel)typeof(ControlPanelView).GetField("interactionParticipantsPanel",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(localPanel)!;
                string[] ParticipantRows()=>interactionRoster.Children.OfType<Grid>().Skip(1).Select(row=>row.Children.OfType<TextBlock>().ElementAt(1).Text).ToArray();
                Check(interactionRoster.Children.OfType<Grid>().Count()==3&&ParticipantRows()[0]=="synthetic-api"&&ParticipantRows()[1]=="synthetic-coder",
                    "embedded interaction tab should show the canonical participant order");
                var apiDown=(Button)main.FindName("ApiDownButton");
                typeof(MainWindow).GetMethod("ModelOrderDown_Click",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,new object[]{apiDown,new RoutedEventArgs()});
                Check(ParticipantRows()[0]=="synthetic-coder"&&ParticipantRows()[1]=="synthetic-api","roster should follow main model ordering while settings are open");
                var apiParticipation=(System.Windows.Controls.Primitives.ToggleButton)main.FindName("ApiParticipation");apiParticipation.IsChecked=false;
                typeof(MainWindow).GetMethod("Participation_Click",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,new object[]{apiParticipation,new RoutedEventArgs()});
                Check(ParticipantRows()[0]=="synthetic-coder"&&
                    interactionRoster.Children.OfType<Grid>().Skip(2).First().Children.OfType<TextBlock>().ElementAt(4).Text==AppText.Pick("Выключено","Off"),
                    "roster should follow main participation controls while settings are open");
                var memorySettingsTab=generalSections.Items.OfType<TabItem>().Single(x=>x.Tag?.ToString()=="Память");
                generalSections.SelectedItem=memorySettingsTab;main.UpdateLayout();
                var memoryList=(ListBox)typeof(ControlPanelView).GetField("memoryComponentList",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(localPanel)!;
                Check(memoryList.Items.Count==7&&memoryList.BorderThickness==new Thickness(0),"memory component list should expose all five memory and archive entries in the context style");
                var groupHeaders=memoryList.Items.OfType<ListBoxItem>().Where(x=>x.Tag==null).ToArray();
                Check(groupHeaders.Length==2&&groupHeaders.All(x=>x.Foreground.ToString()==OrfenPalette.Get("TextBrushC8C8C8").ToString()),
                    "memory group headings should have readable contrast without changing list geometry");
                memoryList.SelectedItem=memoryList.Items.OfType<ListBoxItem>().Single(x=>x.Tag?.ToString()=="history");main.UpdateLayout();
                var historyView=Descendants((DependencyObject)memorySettingsTab.Content).OfType<System.Windows.Controls.RichTextBox>().Single();
                var historyParagraphs=historyView.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().ToArray();
                string ParagraphText(System.Windows.Documents.Paragraph p)=>string.Concat(p.Inlines.OfType<System.Windows.Documents.Run>().Select(r=>r.Text));
                var humanBody=Array.FindIndex(historyParagraphs,p=>ParagraphText(p)=="synthetic human body");
                var apiBody=Array.FindIndex(historyParagraphs,p=>ParagraphText(p)=="synthetic API body");
                var localBody=Array.FindIndex(historyParagraphs,p=>ParagraphText(p)=="synthetic local body");
                var unknownBody=Array.FindIndex(historyParagraphs,p=>ParagraphText(p)=="synthetic unknown author body");
                Check(humanBody>0&&apiBody>0&&localBody>0&&unknownBody>0,"history viewer should retain author and body paragraphs for each message");
                Check(historyParagraphs[humanBody-1].Inlines.OfType<System.Windows.Documents.Run>().Single().Foreground.ToString()==OrfenPalette.Get("ChatUserSenderBrush").ToString()&&
                    historyParagraphs[apiBody-1].Inlines.OfType<System.Windows.Documents.Run>().Single().Foreground.ToString()==OrfenPalette.Get("ModelApiTextBrush").ToString()&&
                    historyParagraphs[localBody-1].Inlines.OfType<System.Windows.Documents.Run>().Single().Foreground.ToString()==OrfenPalette.Get("ModelLocalTextBrush").ToString()&&
                    historyParagraphs[unknownBody-1].Inlines.OfType<System.Windows.Documents.Run>().Single().Foreground.ToString()==OrfenPalette.Get("NeutralTextBrush").ToString(),
                    "history should color only known human/API/GGUF author labels and keep unknown attribution neutral");
                Check(new[]{humanBody,apiBody,localBody,unknownBody}.All(i=>historyParagraphs[i].Inlines.OfType<System.Windows.Documents.Run>().Single().Foreground.ToString()==OrfenPalette.Get("NeutralTextBrush").ToString()),
                    "message bodies must keep the neutral chat text color");
                var experimentalTab=generalSections.Items.OfType<TabItem>().Single(x=>x.Tag?.ToString()=="Экспериментальные");
                generalSections.SelectedItem=experimentalTab;main.UpdateLayout();
                var experimentalList=(ListBox)typeof(ControlPanelView).GetField("experimentalComponentList",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(localPanel)!;
                Check(experimentalList.Items.Count==5&&experimentalList.BorderThickness==new Thickness(0),
                    "experimental settings should expose all five existing mechanisms in borderless navigation");
                foreach(var experimentalItem in experimentalList.Items.OfType<ListBoxItem>())
                {
                    experimentalList.SelectedItem=experimentalItem;main.UpdateLayout();
                    Check(experimentalItem.Tag is string key&&Descendants((DependencyObject)experimentalTab.Content).OfType<CheckBox>().Any(x=>x.IsVisible),
                        "experimental component should retain its setting control: "+experimentalItem.Tag);
                }
                var experimentalPageText=string.Join("\n",Descendants((DependencyObject)experimentalTab.Content).OfType<TextBlock>().Select(x=>x.Text));
                Check(experimentalPageText.Contains("Context Inspector",StringComparison.Ordinal)&&
                    experimentalPageText.Contains(AppText.Pick("Интервал групп вызовов","Interval in tool groups"),StringComparison.Ordinal),
                    "Context Inspector and memory analysis controls should remain available");
                generalSections.SelectedItem=memorySettingsTab;main.UpdateLayout();
                var memoryTabContent=(DependencyObject)memorySettingsTab.Content;
                Check(!Descendants(memoryTabContent).OfType<System.Windows.Controls.Primitives.ToggleButton>().Any(x=>x.Content?.ToString()==AppText.Pick("Чистый режим","Clean Mode")),
                    "Clean Mode should be moved out of the Memory tab");
                memoryList.SelectedItem=memoryList.Items.OfType<ListBoxItem>().Single(x=>x.Tag?.ToString()=="working");main.UpdateLayout();
                var workingMemory=(TextBox)typeof(ControlPanelView).GetField("workingMemoryBox",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(localPanel)!;
                Check(!workingMemory.IsReadOnly&&workingMemory.Text.Contains("initial memory",StringComparison.Ordinal),"active task memory should be editable in the working-memory component");
                workingMemory.Text=workingMemory.Text.Replace("initial memory","edited from UI",StringComparison.Ordinal);
                Check(localPanel.HasUnsavedChanges,"working-memory edits should participate in the existing unsaved-changes guard");
                categories.SelectedIndex=1;main.UpdateLayout();
                var localSections=(TabControl)((TabItem)categories.Items[1]).Content;
                localSections.SelectedIndex=3;main.UpdateLayout();
                var componentList=(ListBox)typeof(ControlPanelView).GetField("contextComponentList",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(localPanel)!;
                Check(componentList.Height>=500&&componentList.BorderThickness==new Thickness(0),"context component list should have a borderless rounded full-height surface");
                var componentListScroll=VisualDescendants(componentList).OfType<ScrollViewer>().Single();
                Check(componentList.Items.Count>=13&&componentListScroll.ScrollableHeight<=0.5,
                    "all context component entries should fit in the visible list");
                var statusHost=(Border)main.FindName("ContextSettingsHost");
                var budget=(TextBlock)main.FindName("Budget");
                var stats=(StackPanel)main.FindName("ComposerLeftPanel");
                var apiSummary=stats.Children.OfType<TextBlock>().FirstOrDefault();
                budget.Text=new string('9',300);budget.Visibility=Visibility.Visible;
                if(apiSummary!=null){apiSummary.Text=new string('8',300);apiSummary.Visibility=Visibility.Visible;}
                main.Width=860;main.UpdateLayout();
                Check(budget.TextTrimming==TextTrimming.CharacterEllipsis&&statusHost.ClipToBounds&&budget.ActualWidth<=statusHost.ActualWidth&&stats.ActualWidth<=statusHost.ActualWidth,
                    $"bottom context and API statistics should stay clipped inside their responsive host for large values (host={statusHost.ActualWidth:F1}, budget={budget.ActualWidth:F1}, stats={stats.ActualWidth:F1}, trim={budget.TextTrimming}, clip={statusHost.ClipToBounds})");
                main.Width=1200;main.UpdateLayout();
                Check(budget.ActualWidth<=statusHost.ActualWidth&&stats.ActualWidth<=statusHost.ActualWidth,
                    "bottom status layout should remain within bounds when the window is resized");
                budget.Visibility=Visibility.Collapsed;
                var editor=(TextBox)typeof(ControlPanelView).GetField("globalInstructionsBox",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(localPanel)!;
                editor.Text="embedded apply check";
                categories.SelectedIndex=2;main.UpdateLayout();
                var apply=Descendants(settingsContent).OfType<Button>().Single(x=>x.Content?.ToString()==AppText.Pick("Применить","Apply"));
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));main.UpdateLayout();
                var store=(ChatStore)typeof(MainWindow).GetField("chatStore",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                Check(store.SystemInstructions=="embedded apply check","embedded apply did not save settings");
                Check(preferences.Participants.Select(x=>x.ParticipantId).SequenceEqual(new[]{ModelParticipantCatalog.LocalParticipantId,ModelParticipantCatalog.ApiParticipantId})&&
                    !preferences.Participants.Single(x=>x.ParticipantId==ModelParticipantCatalog.ApiParticipantId).IsActive,
                    "Apply restored a stale participant roster or order from the settings draft");
                typeof(MainWindow).GetMethod("ModelSettings_Click",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,new object[]{main.FindName("ModelSettingsButton"),new RoutedEventArgs()});main.UpdateLayout();
                typeof(MainWindow).GetMethod("ModelOrderUp_Click",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,new object[]{main.FindName("ApiUpButton"),new RoutedEventArgs()});
                Check(preferences.Participants[0].ParticipantId==ModelParticipantCatalog.ApiParticipantId,"live order change before closing settings");
                var closeSettings=Descendants((DependencyObject)chatArea.Child).OfType<Button>().Single(x=>x.Content?.ToString()==AppText.Pick("Закрыть","Close"));
                closeSettings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));main.UpdateLayout();
                Check(preferences.Participants[0].ParticipantId==ModelParticipantCatalog.ApiParticipantId,
                    "closing settings without applying an instruction draft restored a stale participant order");
                var savedMemory=new TaskMemorySession(laboratory.ArchiveRoot??Path.Combine(OrfenData.ProfileRoot,"Laboratory","ModularAgent"),
                    activeChat.Id,new ReflectivePlan{Modules=new MemoryModuleOptions()});
                Check(savedMemory.ActiveDocument!.Contains("edited from UI",StringComparison.Ordinal),"Apply did not persist edited working memory through the task archive");
                Check(!localPanel.HasUnsavedChanges,"Apply should clear the working-memory unsaved state");
                Check(prompt.Text=="draft text survives settings","prompt was lost while applying settings");
                Check(ReferenceEquals(chatArea.Child,previousContent)&&((Grid)main.FindName("ComposerAreaGrid")).Visibility==Visibility.Visible,"Apply should return to chat from any settings category");
                Check(prompt.Text=="draft text survives settings","prompt was lost when applying settings");
                Console.WriteLine("PASS context and memory component lists, working-memory apply and persistence, chat and prompt preservation");
                var developmentPanel=(LaboratoryPanel)main.FindName("EmbeddedLaboratory");
                ((Button)developmentPanel.FindName("MonitoringButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));main.UpdateLayout();
                var monitor=(MonitoringWindow)typeof(MainWindow).GetField("monitoringView",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                var monitorTimer=(System.Windows.Threading.DispatcherTimer)typeof(MonitoringWindow).GetField("timer",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(monitor)!;
                Check(monitorTimer.IsEnabled&&typeof(MainWindow).GetField("mainAreaMode",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!.ToString()=="Monitoring","embedded monitoring should update while displayed");
                Check(!Descendants((Grid)chatArea.Child).OfType<Button>().Any(x=>x.Content?.ToString()=="×"),"embedded monitoring should not expose auxiliary window chrome");
                var monitorPanel=(UIElement)typeof(MainWindow).GetField("monitoringContent",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                Check(monitorPanel is Border {ClipToBounds:true,Child:Grid {Margin:var hostedMargin}}&&hostedMargin==new Thickness(0),"embedded monitoring should use the available chat area without modal-window insets");
                Check(monitorPanel is Border monitorSurface&&Equals(monitorSurface.Background,OrfenPalette.Get("AuxiliaryBackground")),"embedded monitoring should preserve its auxiliary dark surface");
                Check(Descendants(monitorPanel).OfType<ScrollViewer>().Any(x=>x.Margin==new Thickness(0)),"embedded monitoring tab scrollers should use the available panel area");
                var monitorScroll=Descendants(monitorPanel).OfType<ScrollViewer>().First();var originalMonitorContent=monitorScroll.Content;
                try
                {
                    monitorScroll.Content=new Border{Height=2400};main.UpdateLayout();
                    Check(ReferenceEquals(MainWindow.FindEmbeddedWheelTarget(monitorScroll.Content as DependencyObject,-120),monitorScroll),"embedded monitoring should route wheel input to its scrollable content");
                }
                finally{monitorScroll.Content=originalMonitorContent;main.UpdateLayout();}
                var monitorTabs=(TabControl)typeof(MonitoringWindow).GetField("tabs",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(monitor)!;
                for(int index=0;index<monitorTabs.Items.Count;index++){monitorTabs.SelectedIndex=index;main.UpdateLayout();}
                var diagnosticTabs=(TabControl)typeof(MonitoringWindow).GetField("diagnosticTabs",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(monitor)!;
                for(int index=0;index<diagnosticTabs.Items.Count;index++){diagnosticTabs.SelectedIndex=index;main.UpdateLayout();}
                typeof(MonitoringWindow).GetMethod("Mode",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(monitor,new object[]{true});main.UpdateLayout();
                Check(typeof(MonitoringWindow).GetField("archive",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(monitor) is true&&
                    ((StackPanel)typeof(MonitoringWindow).GetField("filters",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(monitor)!).Visibility==Visibility.Visible,
                    "embedded monitoring archive should display its existing filters");
                typeof(MonitoringWindow).GetMethod("Mode",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(monitor,new object[]{false});main.UpdateLayout();
                ((Button)developmentPanel.FindName("LogsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));main.UpdateLayout();
                var logs=(ApplicationLogWindow)typeof(MainWindow).GetField("logsView",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
                var logTimer=(System.Windows.Threading.DispatcherTimer)typeof(ApplicationLogWindow).GetField("timer",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(logs)!;
                Check(!monitorTimer.IsEnabled&&logTimer.IsEnabled&&typeof(MainWindow).GetField("mainAreaMode",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!.ToString()=="Logs","embedded logs should replace monitoring and update live");
                var closePanel=Descendants((Grid)chatArea.Child).OfType<Button>().Single(x=>x.Content?.ToString()==AppText.Pick("Закрыть","Close"));
                closePanel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));main.UpdateLayout();
                Check(typeof(MainWindow).GetField("mainAreaMode",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!.ToString()=="Chat"&&ReferenceEquals(chatArea.Child,previousContent)&&prompt.Text=="draft text survives settings","embedded panel close should restore chat and prompt");
                Console.WriteLine("PASS embedded monitoring and logs lifecycle, switching and close");

                var openSettingsMethod=typeof(MainWindow).GetMethod("ModelSettings_Click",BindingFlags.NonPublic|BindingFlags.Instance)!;
                var closeSettingsMethod=typeof(MainWindow).GetMethod("CloseSettingsView",BindingFlags.NonPublic|BindingFlags.Instance)!;
                var setBusyMethod=typeof(MainWindow).GetMethod("SetCpuCalibrationUiBusy",BindingFlags.NonPublic|BindingFlags.Instance)!;
                var settingsVisibleField=typeof(MainWindow).GetField("settingsVisible",BindingFlags.NonPublic|BindingFlags.Instance)!;
                var localSettingsField=typeof(MainWindow).GetField("localSettingsPanel",BindingFlags.NonPublic|BindingFlags.Instance)!;
                var cpuCancelOutcome=new CpuCalibrationRunOutcome(
                    new CpuCalibrationStoredRecord(1,"ui-close",DateTimeOffset.UtcNow,
                        new CpuCalibrationFingerprint("cpu",16,"model","Q4_K_M","runtime","build",32768,2048,512,"auto"),
                        new CpuThreadConfiguration(0,0),[],null,CpuCalibrationStatus.Cancelled,"closed by test",false),new(true));
                CpuCalibrationPanelActions CloseActions() => new("synthetic.gguf",
                    async (_,_,progress,token)=>
                    {
                        progress.Report(new(CpuCalibrationPhase.Measuring,0,new CpuThreadConfiguration(0,0)));
                        try{await Task.Delay(TimeSpan.FromSeconds(30),token);}
                        catch(OperationCanceledException) when(token.IsCancellationRequested){return cpuCancelOutcome;}
                        return cpuCancelOutcome;
                    },_=>null,_=>true,busy=>setBusyMethod.Invoke(main,new object[]{busy}));

                openSettingsMethod.Invoke(main,new object[]{main.FindName("ModelSettingsButton"),new RoutedEventArgs()});
                var closingPanel=Panel(calibrationActions:CloseActions());
                var closingHost=new Window{Content=closingPanel,Width=760,Height=680,Left=-12000,Top=-12000,ShowInTaskbar=false};closingHost.Show();
                localSettingsField.SetValue(main,closingPanel);
                ((Button)typeof(ControlPanelView).GetField("cpuCalibrationStart",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(closingPanel)!)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpUntil(main.Dispatcher,()=>closingPanel.CpuCalibrationRunning,"settings-close fake did not start");
                Check(!((Button)main.FindName("ModelSettingsButton")).IsEnabled&&
                    !((System.Windows.Controls.Primitives.ToggleButton)developmentPanel.FindName("RestrictWorkspaceCheckBox")).IsEnabled&&
                    !((System.Windows.Controls.Primitives.ToggleButton)developmentPanel.FindName("ToolsModeToggle")).IsEnabled,
                    "calibration locks settings, workspace, and development mode operations");
                openSettingsMethod.Invoke(main,new object[]{main.FindName("ModelSettingsButton"),new RoutedEventArgs()});
                Check((bool)settingsVisibleField.GetValue(main)!,"main settings command must not race with a running calibration");
                closeSettingsMethod.Invoke(main,null);
                PumpUntil(main.Dispatcher,()=>!(bool)settingsVisibleField.GetValue(main)!,"closing settings did not cancel and wait for runtime restoration");
                Check(!closingPanel.CpuCalibrationRunning,"settings close must wait until calibration and restoration complete");
                closingHost.Close();

                openSettingsMethod.Invoke(main,new object[]{main.FindName("ModelSettingsButton"),new RoutedEventArgs()});
                var appClosingPanel=Panel(calibrationActions:CloseActions());
                var appClosingHost=new Window{Content=appClosingPanel,Width=760,Height=680,Left=-12000,Top=-12000,ShowInTaskbar=false};appClosingHost.Show();
                localSettingsField.SetValue(main,appClosingPanel);
                ((Button)typeof(ControlPanelView).GetField("cpuCalibrationStart",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(appClosingPanel)!)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpUntil(main.Dispatcher,()=>appClosingPanel.CpuCalibrationRunning,"application-close fake did not start");
                main.Close();
                PumpUntil(main.Dispatcher,()=>!main.IsVisible,"application close did not cancel calibration before closing");
                appClosingHost.Close();
                Console.WriteLine("PASS calibration cancellation on settings/application close and conflict locking");
            }
            finally{main.Close();}
        }
        foreach(var locale in new[]{"ru","en"})
        {
            language.SetValue(null,locale);
            var panel=new LaboratoryPanel();
            panel.ApplyLanguage();
            var archive=(Button)panel.FindName("OpenContextFolderButton");
            var monitor=(Button)panel.FindName("MonitoringButton");
            var logs=(Button)panel.FindName("LogsButton");
            var clear=(Button)panel.FindName("ClearHistoryButton");
            Check(archive.IsEnabled && archive.Content?.ToString()==(locale=="ru"?"Запросы и ответы":"Requests and responses"),"direct archive access");
            Check(logs.Content?.ToString()==(locale=="ru"?"Логи":"Logs")&&
                ReferenceEquals(logs.Style,monitor.Style)&&ReferenceEquals(logs.Foreground,monitor.Foreground),"logs button localization and style");
            Check(clear.ToolTip?.ToString()==(locale=="ru"?"Скрывает текущие записи журнала, в том числе после перезапуска. Архив операций сохраняется.":"Hides current log entries across restarts. The operation archive is retained."),"clear log tooltip");
        }
        app.Shutdown();
    }
    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach(var descendant in Descendants(child))yield return descendant;
        }
    }
    static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
    {
        int count=VisualTreeHelper.GetChildrenCount(root);
        for(int i=0;i<count;i++)
        {
            var child=VisualTreeHelper.GetChild(root,i);yield return child;
            foreach(var descendant in VisualDescendants(child))yield return descendant;
        }
    }
    static void PumpUntil(System.Windows.Threading.Dispatcher dispatcher,Func<bool> condition,string failure)
    {
        var deadline=DateTime.UtcNow.AddSeconds(5);
        var frame=new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.DispatcherTimer? timer=null;
        timer=new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(10),
            System.Windows.Threading.DispatcherPriority.Background,(_,_)=>
            {
                if(condition()||DateTime.UtcNow>=deadline)
                {
                    timer!.Stop();frame.Continue=false;
                }
            },dispatcher);
        timer.Start();System.Windows.Threading.Dispatcher.PushFrame(frame);timer.Stop();
        Check(condition(),failure);
    }
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
}

