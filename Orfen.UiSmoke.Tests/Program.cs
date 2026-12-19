using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using Orfen;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if((System.IO.Path.GetFileName(AppContext.BaseDirectory.TrimEnd(System.IO.Path.DirectorySeparatorChar)).StartsWith("Orfen-UI-Buttons-Gallery",StringComparison.Ordinal) && System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory,"buttons-gallery.enabled"))) || args.Length==1 && args[0]=="--buttons-gallery"){ButtonsGallery.Run();return;}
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
        foreach(var key in new[]{"OrfenTextBoxStyle","OrfenComboBoxStyle","OrfenComboBoxItemStyle"})
            Check(app.FindResource(key) is Style,"input resource "+key);
        foreach(var key in new[]{"OrfenOptionCheckStyle","OrfenCheckBoxStyle","OrfenRadioButtonStyle","OrfenStatusDotStyle"})
            Check(app.FindResource(key) is Style,"toggle resource "+key);
        var check=new CheckBox{Style=(Style)app.FindResource("OrfenCheckBoxStyle"),Content="Test"};
        check.ApplyTemplate();check.IsChecked=true;
        Check(check.Template.FindName("Mark",check) is TextBlock && check.IsChecked==true,"checkbox mark");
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
            var assembly=typeof(LaboratoryAgent).Assembly;
            var metricsType=assembly.GetType("Orfen.TaskMetrics",true)!;
            object EmptyList(string name)=>Activator.CreateInstance(typeof(List<>).MakeGenericType(assembly.GetType("Orfen."+name,true)!))!;
            var metrics=Activator.CreateInstance(metricsType,Guid.NewGuid(),Guid.NewGuid(),"test",100,DateTimeOffset.Now,1000d,"test",false,
                EmptyList("ModelMetric"),EmptyList("ToolMetric"),EmptyList("TimeMetric"),EmptyList("ResourcePoint"),0,0L)!;
            var windowType=assembly.GetType("Orfen.MonitoringWindow",true)!;
            var window=(Window)Activator.CreateInstance(windowType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object?[]{metrics,null},null)!;
            windowType.GetMethod("Render",BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{metricsType},null)!.Invoke(window,new[]{metrics});
            var metricTabs=(TabControl)windowType.GetField("tabs",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(window)!;
            var summary=(DockPanel)((TabItem)metricTabs.Items[0]).Content;
            var bars=(StackPanel)summary.Children[0];
            var metricLabels=bars.Children.OfType<ContentControl>().ToArray();
            Check(metricLabels.Length==3 && metricLabels.All(c=>c.Content?.GetType().GetProperty("Value")?.GetValue(c.Content)?.ToString()=="—" && c.ContentTemplate==app.FindResource("OrfenMetricTemplate")) && !bars.Children.OfType<ProgressBar>().Any(),"missing metrics are not zero");
            window.Close();
            Console.WriteLine("PASS missing monitoring metrics and progress binding");
        }
        var auxiliary=new Window{Content=new System.Windows.Controls.TextBlock{Text="test"}};
        typeof(LaboratoryAgent).Assembly.GetType("Orfen.OrfenAuxiliaryTheme")!
            .GetMethod("Apply",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,new object[]{auxiliary,false});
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
                void Append(int n)=>add.Invoke(main,new object[]{"Model",string.Join("\n",Enumerable.Repeat("Long response line",n)),"#B58BDD",false,null});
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
        foreach(var locale in new[]{"en","ru"})
        foreach(double scale in new[]{1d,1.25,1.5,2})
        {
            language.SetValue(null,locale);
            var settings=new ModelSettingsWindow("test.gguf",new ModelProfile(),false);
            var surface=(FrameworkElement)settings.Content;
            settings.Content=null;
            System.Windows.Media.VisualTreeHelper.SetRootDpi(surface,new DpiScale(scale,scale));
            foreach(var width in new[]{440d,900})
            {
                var size=new Size(width,Math.Min(1000,1000/scale));
                surface.Measure(size);surface.Arrange(new Rect(size));surface.UpdateLayout();
                var defaults=(Button)settings.FindName("DefaultsButton");
                var cancel=(Button)settings.FindName("CancelButton");
                Check(defaults.TranslatePoint(new Point(defaults.ActualWidth,0),surface).X<=cancel.TranslatePoint(new Point(),surface).X,"model footer overlap");
            }
            settings.Close();
        }
        Console.WriteLine("PASS 16 model settings footer layouts");
        var type=typeof(LaboratoryAgent).Assembly.GetType("Orfen.ContextSettingsWindow",true)!;
        foreach(var inspect in new[]{true,false})
        {
            var window=(Window)Activator.CreateInstance(type,inspect,new AgentModuleSettings())!;
            var enabled=(bool)type.GetProperty("InspectorEnabled",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
            Check(enabled==inspect,"Inspector initial state");
            Check(window.WindowStyle==WindowStyle.None&&WindowChrome.GetWindowChrome(window)!=null,"Context theme");
            var comment=Descendants(window).OfType<CheckBox>().Single(b=>b.Content?.ToString()=="Комментирование действий");
            Check(comment.IsChecked==true,"comment default");
            comment.IsChecked=false;
            var options=(AgentModuleSettings)type.GetProperty("Modules",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
            Check(!System.Text.Json.JsonSerializer.Deserialize<AgentModuleSettings>(System.Text.Json.JsonSerializer.Serialize(options))!.CommentActions,"comment persistence");
            var labels=Descendants(window).OfType<Button>().Select(b=>b.Content?.ToString()).ToArray();
            Check(!labels.Contains("Открыть запросы и ответы"),"Archive action is available in development panel only");
            Check(labels.Contains("Лимиты агента"),"Agent limits action");
            window.Close();
        }
        var contextWindow=(Window)Activator.CreateInstance(type,false,new AgentModuleSettings())!;
        contextWindow.WindowStartupLocation=WindowStartupLocation.Manual;contextWindow.Left=-10000;contextWindow.Top=-10000;contextWindow.ShowInTaskbar=false;
        Exception? contextFailure=null;
        contextWindow.Dispatcher.BeginInvoke(new Action(()=>{
            try
            {
                var controls=Descendants(contextWindow).OfType<CheckBox>().ToArray();
                controls.Single(c=>c.Content?.ToString()=="Context Inspector").IsChecked=true;
                var periodic=controls.Single(c=>c.Content?.ToString()=="Периодический анализ");
                periodic.IsChecked=true;
                var done=Descendants(contextWindow).OfType<Button>().Single(b=>b.Content?.ToString()=="Готово");
                done.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            catch(Exception e){contextFailure=e;contextWindow.Close();}
        }));
        bool? saved=contextWindow.ShowDialog();
        var savedModules=(AgentModuleSettings)type.GetProperty("Modules",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(contextWindow)!;
        Check(contextFailure==null&&saved==true&&(bool)type.GetProperty("InspectorEnabled",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(contextWindow)!&&savedModules.PeriodicAnalysis,"context settings save");
        Check((string?)type.GetProperty("SelectedAction",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(contextWindow)=="save","context save action");
        Console.WriteLine("PASS context settings save");
        foreach(var locale in new[]{"ru","en"})
        {
            language.SetValue(null,locale);
            var panel=new LaboratoryPanel();
            panel.ApplyLanguage();
            var archive=(Button)panel.FindName("OpenContextFolderButton");
            var clear=(Button)panel.FindName("ClearHistoryButton");
            Check(archive.IsEnabled && archive.Content?.ToString()==(locale=="ru"?"Запросы и ответы":"Requests and responses"),"direct archive access");
            Check(clear.ToolTip?.ToString()==(locale=="ru"?"Очищает отображаемый журнал действий. Сохранённые данные не удаляются.":"Clears the displayed action log. Saved data is not deleted"),"clear log tooltip");
        }
        language.SetValue(null,"ru");
        Console.WriteLine("PASS direct archive access and clear-log localization");
        foreach(var window in new Window[]{new AgentExecutionWindow(new())})
        {
            Check(window.WindowStyle==WindowStyle.None,"Auxiliary window theme: "+window.Title);
            window.Close();
        }
        foreach(var support in new[]{ThinkingSupport.Unknown,ThinkingSupport.Unsupported,ThinkingSupport.Supported})
        {
            var settings=new ModelSettingsWindow("test.gguf",new ModelProfile(),true,null,support)
                {WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000,ShowInTaskbar=false};
            var toggle=(CheckBox)settings.FindName("ThinkingModeBox");
            Check(toggle.IsEnabled==(support==ThinkingSupport.Supported)&&toggle.IsChecked==false,"reasoning availability");
            if(support==ThinkingSupport.Supported)
            {
                Exception? failure=null;
                settings.Dispatcher.BeginInvoke(new Action(()=>{
                    try
                    {
                        toggle.IsChecked=true;
                        ((Button)settings.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    catch(Exception e){failure=e;settings.Close();}
                }));
                settings.ShowDialog();
                Check(failure==null&&settings.Result?.ThinkingEnabled==true&&!settings.RequiresReload,"reasoning save without reload "+failure);
            }
            else settings.Close();
        }
        Console.WriteLine("PASS reasoning availability, profile edit and reload requirement");
        var modelSettings=new ModelSettingsWindow("test.gguf",new ModelProfile{
            AutomaticContext=true,MemoryPolicy=new(){MaximumGiB=0,ReserveGiB=8,SafetyPercent=5,AdditionalGiB=1}},false);
        Check(((TextBox)modelSettings.FindName("MemoryMaximumBox")).Text=="0","Maximum RAM policy");
        Check(((TextBox)modelSettings.FindName("MemoryReserveBox")).Text=="8","RAM reserve policy");
        Check(((TextBox)modelSettings.FindName("MemorySafetyBox")).Text=="5","Safety policy");
        Check(((TextBox)modelSettings.FindName("MemoryAdditionalBox")).Text=="1","Additional reserve policy");
        ((ComboBox)modelSettings.FindName("ContextModeBox")).SelectedIndex=1;
        Check(((Expander)modelSettings.FindName("MemoryPolicyPanel")).Visibility==Visibility.Collapsed,"Manual mode policy visibility");
        modelSettings.Close();
        Console.WriteLine("PASS: current context settings, folder action and agent limits window constructed on STA.");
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
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
}

