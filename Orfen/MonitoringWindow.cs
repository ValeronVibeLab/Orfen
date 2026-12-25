using RadioButton=System.Windows.Controls.RadioButton;
using System.Collections.ObjectModel;
using DataGrid=System.Windows.Controls.DataGrid;
using ProgressBar=System.Windows.Controls.ProgressBar;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SaveFileDialog=Microsoft.Win32.SaveFileDialog;
using Button=System.Windows.Controls.Button;
using TextBox=System.Windows.Controls.TextBox;
using TextBlock=System.Windows.Controls.TextBlock;
using ComboBox=System.Windows.Controls.ComboBox;
using CheckBox=System.Windows.Controls.CheckBox;
using TabControl=System.Windows.Controls.TabControl;
using Point=System.Windows.Point;
using Brush=System.Windows.Media.Brush;
using Application=System.Windows.Application;
using Pen=System.Windows.Media.Pen;

namespace Orfen;

internal sealed class MonitoringWindow : Window
{
    static string L(string ru,string en)=>AppText.Pick(ru,en);
    static string F(double? n,string unit="")=>MonitoringNumbers.Read(n,unit,unit=="tok/s"?2:1).Display;
    static string Q(Measurement m,string unit)=>MonitoringNumbers.Read(m,unit,unit is "tok/s" or "%"?2:1).Display;
    static string N(object? n)=>n switch{null=>"—",int v=>MonitoringNumbers.Number(v,0),long v=>MonitoringNumbers.Number(v,0),double v=>MonitoringNumbers.Number(v),"—"=>"—",_=>n.ToString()??"—"};
    static Brush B(string key)=>(Brush)Application.Current.FindResource(key);
    static Style S(string key)=>(Style)Application.Current.FindResource(key);
    static TextBlock Label(string s,bool strong=false)=>new(){Text=s,FontSize=strong?UiTypography.SectionTitle:UiTypography.Label,
        FontWeight=strong?UiTypography.Emphasis:FontWeights.Normal,Foreground=B("TextBrushC8C8C8"),VerticalAlignment=VerticalAlignment.Center};
    Button Action(string s,Action click)
    {
        var b=new Button{Content=s,Style=(Style)Resources["MonitoringActionStyle"],Height=UiLayout.ButtonHeight,Padding=UiLayout.ButtonPadding,Margin=UiLayout.HorizontalActionGap};
        b.Click+=(_,_)=>click();return b;
    }
    static StackPanel Stack()=>new(){Orientation=System.Windows.Controls.Orientation.Vertical};
    readonly List<ScrollViewer> contentScrollers=[];
    Grid? monitoringRoot,diagnosticLayout;
    ScrollViewer Scroll(UIElement child)
    {
        var viewer=new ScrollViewer{Content=child,Style=S("OrfenScrollViewerStyle"),
            Margin=UiLayout.AuxiliarySectionTopSpacing,VerticalScrollBarVisibility=ScrollBarVisibility.Visible,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        contentScrollers.Add(viewer);return viewer;
    }
    static Grid Pair()
    {
        var g=new Grid();g.ColumnDefinitions.Add(new ColumnDefinition());g.ColumnDefinitions.Add(new ColumnDefinition());return g;
    }
    static void Place(Grid g,UIElement e,int col)
    {
        Grid.SetColumn(e,col);
        if(e is Border card)card.Margin=col==0
            ?new Thickness(0,0,UiLayout.AuxiliarySectionGap/2,UiLayout.AuxiliarySectionGap)
            :new Thickness(UiLayout.AuxiliarySectionGap/2,0,0,UiLayout.AuxiliarySectionGap);
        g.Children.Add(e);
    }
    Border Card(string title,UIElement body,TextBlock? heading=null)
    {
        var p=Stack();var titleBlock=heading??Label(title,true);titleBlock.TextWrapping=TextWrapping.Wrap;titleBlock.ToolTip=title;p.Children.Add(titleBlock);p.Children.Add(new Border{Height=UiLayout.SectionGap});p.Children.Add(body);
        if(body is MonitorChart chart && chart.ShowSummary)p.Children.Add(chart.SummaryTable);
        return new Border{Style=(Style)Resources["MonitoringCard"],Child=p};
    }
    sealed class Fields
    {
        readonly Grid grid=new();
        readonly List<TextBlock> values=[];
        internal UIElement Element=>grid;
        internal Fields(params string[] labels)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            foreach(var name in labels)
            {
                int row=values.Count;grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                var label=Label(name);label.Margin=new Thickness(0,2,8,2);Grid.SetRow(label,row);grid.Children.Add(label);
                var value=Label("—");value.HorizontalAlignment=System.Windows.HorizontalAlignment.Right;value.FontWeight=UiTypography.Emphasis;
                value.Margin=new Thickness(0,2,0,2);Grid.SetRow(value,row);Grid.SetColumn(value,1);grid.Children.Add(value);values.Add(value);
            }
        }
        internal void Set(params string[] data){for(int i=0;i<values.Count;i++)if(values[i].Text!=data[i])values[i].Text=data[i];}
    }
    readonly TabControl tabs=new(){Style=S("OrfenTabControlStyle")};
    readonly TabControl diagnosticTabs=new(){Style=S("OrfenTabControlStyle")};
    readonly ComboBox chats=new(),tasks=new(),requests=new();
    readonly StackPanel filters=Stack();
    readonly TextBlock archiveNotice=Label(L("Архивных записей пока нет","No archive records yet"));
    readonly TextBlock identity=Label(""),footer=Label("");
    readonly RadioButton liveButton,archiveButton;
    readonly Button export;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly MetricGroup perf,resources,session,performanceExtra,timeDistribution;
    readonly MetricHeadline overviewContext;
    readonly MetricRow overviewReuse,overviewReuseExcluding;
    readonly MetricProgress overviewProgress;
    readonly TextBlock overviewFill,sessionHeading=Label("",true);
    readonly MetricHeadline contextHeadline;
    readonly MetricProgress contextFill;
    readonly TextBlock contextFillText;
    readonly MetricGroup tokenStats,kvStats;
    readonly TextBlock compositionNotice=Label("");
    readonly List<(TextBlock Count,MetricProgress Bar)> compositionRows=[];
    readonly MonitorChart cpu=new(),ram=new(),cpuDetail=new(),ramDetail=new(),speed=new(),latency=new();
    readonly StackPanel composition=Stack();
    readonly DataGrid history=ContextTable(),reqTable=DiagnosticTable("requests"),toolTable=DiagnosticTable("tools"),eventTable=DiagnosticTable("events");
    readonly ContentControl detailMetricsHost=new();
    readonly MetricGroup requestMetrics,toolMetrics,eventMetrics;
    readonly Dictionary<DataGrid,TextBlock> diagnosticEmpty=[];
    bool updatingDiagnostics;
    readonly TextBox details=new(){IsReadOnly=true,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,MinHeight=60,MaxHeight=120,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=B("ModelMessageBackground"),Foreground=B("TextBrushC8C8C8"),BorderThickness=new Thickness(0),Padding=new Thickness(8)};
    readonly CheckBox snapshots=new(){Content=L("Включить полные запросы и ответы","Include full requests and responses")};
    Button? raw;
    bool archive, binding;
    bool hostedUpdates;
    IReadOnlyList<MonitoringArchiveItem> archiveItems=[];
    MonitoringArchiveItem? selected;
    MonitoringView? live;
    DateTimeOffset updated;
    sealed record Choice(Guid Id,string Name){public override string ToString()=>Name;}
    public MonitoringWindow(TaskMetrics? unused,Func<TaskMetrics?>? current=null)
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/Orfen;component/MonitoringStyles.xaml",UriKind.Relative)});
        perf=new MetricGroup(Resources,[(L("Скорость генерации","Generation speed"),null),( "TTFT",null)],
            [L("Обработка входа","Prefill"),L("Длительность запроса","Request duration")]);
        resources=new MetricGroup(Resources,[(L("RAM занято / всего","RAM used / total"),null)],
            [L("CPU системы","System CPU"),L("Память модели (WS)","Model working set"),L("Доступная RAM","Available RAM")]);
        performanceExtra=new MetricGroup(Resources,[],[
            L("Модель · рабочий набор","Model working set"),L("Модель · Private Bytes","Model private bytes"),
            L("Orfen · рабочий набор","Orfen working set"),L("Orfen · Private Bytes","Orfen private bytes"),L("Доступная RAM","Available RAM")]);
        timeDistribution=new MetricGroup(Resources,[],["Prefill","Decode",L("Выполнение инструментов","Tool execution")]);
        contextHeadline=new MetricHeadline(Resources,L("Вход / контекстное окно","Input / context window"),null);
        contextFill=new MetricProgress(Resources);
        contextFillText=new TextBlock{Style=(Style)Resources["MonitoringMetricCaption"]};
        tokenStats=new MetricGroup(Resources,[],[L("Входные токены","Input tokens"),L("Выходные токены","Output tokens"),
            L("Бюджет генерации","Generation budget"),L("Повторно использовано","Cached tokens"),L("Обработано","Processed tokens"),
            L("Источник окна","Window source"),L("Лимит истории","History limit"),L("Токены истории","History tokens"),
            L("Исключено сообщений","Excluded messages"),L("Причина остановки","Stop reason"),
            L("Запись кеша","Cache writes"),L("Обычный вход","Ordinary input")]);
        kvStats=new MetricGroup(Resources,[(L("KV reuse · последний запрос","KV reuse · last request"),null)],
            [L("Без первого запроса задачи","Task excluding first request")]);
        overviewContext=new MetricHeadline(Resources,L("Вход / окно","Input / window"),null);
        overviewReuse=new MetricRow(Resources,L("KV reuse · последний запрос","KV reuse · last request"));
        overviewReuseExcluding=new MetricRow(Resources,L("KV reuse · задача без первого","KV reuse · task excluding first"));
        overviewProgress=new MetricProgress(Resources);
        overviewFill=new TextBlock{Style=(Style)Resources["MonitoringMetricCaption"]};
        session=new MetricGroup(Resources,[],[L("Запросы","Requests"),L("Входные токены","Input tokens"),
            L("Выходные токены","Output tokens"),L("Операции инструментов","Tool operations")]);
        perf.SetCategoryColors(["MonitoringSpeedBrush","MonitoringLatencyBrush"],[null,null]);
        resources.SetCategoryColors(["MonitoringRamBrush"],["MonitoringCpuBrush",null,null]);
        kvStats.SetCategoryColors(["MonitoringKvReuseBrush"],[null]);
        overviewProgress.SetCategoryColor(B("MonitoringContextBrush"));
        contextFill.SetCategoryColor(B("MonitoringContextBrush"));
        overviewReuse.SetCategoryColor(B("MonitoringKvReuseBrush"));
        // Labels and secondary numbers stay neutral; only the selected primary values and fills use category colors.
        requestMetrics=new MetricGroup(Resources,[],[L("Тип","Type"),L("Статус","Status"),L("Время","Timestamp"),
            L("Длительность","Duration"),"TTFT","Prefill","Decode","Input","Output","Cached","Processed"]);
        toolMetrics=new MetricGroup(Resources,[],[L("Инструмент","Tool"),L("Объект","Target"),L("Статус","Status"),
            L("Время","Timestamp"),L("Выполнение","Execution"),L("Доставка","Delivery"),L("Диспетчеризация","Dispatch"),
            L("Подтверждение","Approval"),L("Исходный результат · символы","Original · characters"),
            L("Передано · символы","Delivered · characters"),L("Частичный","Partial"),L("Повтор","Repeated")]);
        eventMetrics=new MetricGroup(Resources,[],[L("Время","Time"),L("Категория","Category"),L("Статус","Status"),L("Длительность","Duration")]);
        diagnosticTabs.Background=B("ModelMessageBackground");
        details.Style=(Style)Resources["MonitoringDetailText"];
        foreach(var table in new[]{reqTable,toolTable,eventTable})
        {
            table.Style=(Style)Resources["MonitoringDiagnosticTable"];
            foreach(DataGridTextColumn column in table.Columns)
            {
                string path=((System.Windows.Data.Binding)column.Binding).Path.Path;
                var style=(Style)Resources[path is nameof(DiagnosticRow.Number) or nameof(DiagnosticRow.Duration) or
                    nameof(DiagnosticRow.Input) or nameof(DiagnosticRow.Output) or nameof(DiagnosticRow.Time)
                    ?"OrfenTableNumericTextStyle":"OrfenTableTextStyle"];
                if(path==nameof(DiagnosticRow.Status))
                {
                    var statusStyle=new Style(typeof(TextBlock),style);
                    statusStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty,new System.Windows.Data.Binding(nameof(DiagnosticRow.Status))
                        {Converter=new DiagnosticStatusBrush()}));
                    style=statusStyle;
                }
                column.ElementStyle=style;
            }
        }
        history.Style=(Style)Resources["MonitoringStaticTable"];
        foreach(DataGridTextColumn column in history.Columns)column.ElementStyle=(Style)Resources["OrfenTableNumericTextStyle"];
        Title=L("Мониторинг","Monitoring");Width=UiLayout.MonitoringWindowWidth;Height=UiLayout.MonitoringWindowHeight;
        MinWidth=UiLayout.MonitoringMinWidth;MinHeight=UiLayout.MonitoringMinHeight;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=monitoringRoot=new Grid{Margin=UiLayout.AuxiliaryContentPadding};Content=root;
        foreach(var height in new[]{GridLength.Auto,GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto})
            root.RowDefinitions.Add(new RowDefinition{Height=height});
        void Region(UIElement element,int index){Grid.SetRow(element,index);root.Children.Add(element);}
        var bottom=new Border{Margin=UiLayout.AuxiliarySectionTopSpacing,Height=UiLayout.ToggleHeight,Child=footer};
        Region(bottom,4);
        var row=new Grid{Margin=UiLayout.SectionGapMargin};
        row.ColumnDefinitions.Add(new ColumnDefinition());row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        RadioButton ModeAction(string title,bool isArchive)
        {
            var button=new RadioButton{Content=title,GroupName="MonitoringMode",Style=(Style)Resources["MonitoringModeStyle"],
                Margin=UiLayout.HorizontalActionGap,IsChecked=!isArchive};
            button.Click+=(_,_)=>Mode(isArchive);return button;
        }
        liveButton=ModeAction(L("Текущие","Live"),false);archiveButton=ModeAction(L("Архив","Archive"),true);
        var actions=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal};
        actions.Children.Add(liveButton);actions.Children.Add(archiveButton);row.Children.Add(actions);
        export=Action(L("Экспорт","Export"),Export);export.Margin=new Thickness(0);
        var refresh=Action(L("Обновить","Refresh"),()=>Refresh());
        var right=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal};
        right.Children.Add(refresh);right.Children.Add(export);Grid.SetColumn(right,1);row.Children.Add(right);
        Region(row,0);
        identity.TextTrimming=TextTrimming.CharacterEllipsis;identity.Height=UiLayout.ButtonHeight;
        identity.ToolTip=new System.Windows.Data.Binding("Text"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.Self)};
        identity.Margin=UiLayout.SectionGapMargin;Region(identity,1);
        var filterRow=new Grid();
        foreach(double weight in new[]{1.0,2.0,1.4})
            filterRow.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(weight,GridUnitType.Star)});
        foreach(var (box,i) in new[]{chats,tasks,requests}.Select((x,i)=>(x,i)))
        {
            box.Style=S("OrfenComboBoxStyle");box.ItemContainerStyle=S("OrfenComboBoxItemStyle");
            box.ItemTemplate=(DataTemplate)Resources["MonitoringArchiveChoiceTemplate"];
            box.ToolTip=new System.Windows.Data.Binding("SelectedItem.Name"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.Self)};
            box.Margin=i==2?new Thickness(0):UiLayout.HorizontalActionGap;Place(filterRow,box,i);
        }
        filters.Children.Add(filterRow);filters.Children.Add(archiveNotice);filters.Margin=UiLayout.AuxiliarySectionSpacing;
        Region(filters,2);filters.Visibility=Visibility.Collapsed;
        chats.SelectionChanged+=(_,_)=>{if(!binding)BindTasks();};
        tasks.SelectionChanged+=(_,_)=>{if(!binding)BindRequests();};
        requests.SelectionChanged+=(_,_)=>{if(!binding)Render();};
        Region(tabs,3);
        void Tab(TabControl target,string title,UIElement content)=>target.Items.Add(new TabItem{Header=title,Content=content,Style=(Style)Resources[target==tabs?"MonitoringTabStyle":"MonitoringCompactTabStyle"]});
        // Overview headings already identify scope, so unused caption slots can be omitted.
        static void CompactHeadline(MetricHeadline headline)
        {
            if(headline.Children[2] is TextBlock caption&&string.IsNullOrEmpty(caption.Text))
                caption.Visibility=Visibility.Collapsed;
        }
        foreach(var group in new[]{perf,resources})
            foreach(var headline in group.Children.OfType<Grid>().SelectMany(g=>g.Children.OfType<MetricHeadline>()))
                CompactHeadline(headline);
        CompactHeadline(overviewContext);
        void OverviewPlace(Grid grid,UIElement body,int col)
        {
            Place(grid,body,col);
            if(body is Border card)
            {
                double gap=UiLayout.SectionGap/2;
                card.Margin=col==0?new Thickness(0,0,gap,UiLayout.SectionGap):
                    new Thickness(gap,0,0,UiLayout.SectionGap);
            }
        }
        var overview=Stack();
        var a=Pair();OverviewPlace(a,Card(L("Производительность · последний запрос","Performance · last request"),perf),0);
        OverviewPlace(a,Card(L("Ресурсы","Resources"),resources),1);overview.Children.Add(a);
        var contextBody=Stack();contextBody.Children.Add(overviewContext);
        var fillLine=new DockPanel{Height=UiLayout.CompactButtonHeight};
        DockPanel.SetDock(overviewFill,Dock.Right);fillLine.Children.Add(overviewFill);
        fillLine.Children.Add(overviewProgress);contextBody.Children.Add(fillLine);
        contextBody.Children.Add(overviewReuse);contextBody.Children.Add(overviewReuseExcluding);
        var b=Pair();OverviewPlace(b,Card(L("Контекст","Context"),contextBody),0);
        OverviewPlace(b,Card("",session,sessionHeading),1);overview.Children.Add(b);
        var graphs=Pair();OverviewPlace(graphs,Card(L("История CPU","CPU History"),cpu),0);
        OverviewPlace(graphs,Card(L("История RAM","RAM History"),ram),1);overview.Children.Add(graphs);
        Tab(tabs,L("Обзор","Overview"),Scroll(overview));
        var performance=Stack();
        void ChartRow(string l,MonitorChart x,string r,MonitorChart y)
        {var g=Pair();Place(g,Card(l,x),0);Place(g,Card(r,y),1);performance.Children.Add(g);}
        foreach(var chart in new[]{cpuDetail,ramDetail,speed,latency})chart.ShowSummary=true;
        ChartRow("CPU",cpuDetail,"RAM",ramDetail);
        ChartRow(L("Скорость","Speed"),speed,L("Задержка","Latency"),latency);
        var timingRow=Pair();
        Place(timingRow,Card(L("Время · последняя задача","Time · last task"),timeDistribution),0);
        Place(timingRow,Card(L("Дополнительные ресурсы","Additional resources"),performanceExtra),1);
        performance.Children.Add(timingRow);
        Tab(tabs,L("Производительность","Performance"),Scroll(performance));
        var cp=Stack();var fillBody=Stack();fillBody.Children.Add(contextHeadline);
        var contextFillLine=new DockPanel{Height=UiLayout.CompactButtonHeight};
        DockPanel.SetDock(contextFillText,Dock.Right);contextFillLine.Children.Add(contextFillText);
        contextFillLine.Children.Add(contextFill);fillBody.Children.Add(contextFillLine);
        cp.Children.Add(Card(L("Заполнение · последнее измерение входа","Fill · last input measurement"),fillBody));
        var stats=Pair();
        Place(stats,Card(L("Статистика токенов · последний запрос","Token statistics · last request"),tokenStats),0);
        Place(stats,Card("KV reuse",kvStats),1);cp.Children.Add(stats);
        BuildCompositionRows();
        cp.Children.Add(Card(L("Состав контекста · символы JSON","Context composition · JSON characters"),composition));
        cp.Children.Add(Card(L("История запросов","Request history"),DiagnosticContent(history)));Tab(tabs,L("Контекст","Context"),Scroll(cp));
        Tab(diagnosticTabs,L("Запросы","Requests"),DiagnosticContent(reqTable));Tab(diagnosticTabs,L("Инструменты","Tools"),DiagnosticContent(toolTable));Tab(diagnosticTabs,L("События","Events"),DiagnosticContent(eventTable));
        foreach(var table in new[]{reqTable,toolTable,eventTable})table.SelectionChanged+=(_,_)=>{if(!updatingDiagnostics)Detail();};
        diagnosticTabs.SelectionChanged+=(_,e)=>{if(e.Source==diagnosticTabs&&!updatingDiagnostics)Detail();};
        var diag=diagnosticLayout=new Grid{Margin=UiLayout.AuxiliarySectionTopSpacing};
        diag.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star),MinHeight=130});
        diag.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        Border DiagnosticSurface(UIElement content)=>new(){Style=(Style)Resources["MonitoringCard"],Margin=new Thickness(0),Child=content};
        var diagnosticSurface=DiagnosticSurface(diagnosticTabs);
        Grid.SetRow(diagnosticSurface,0);diag.Children.Add(diagnosticSurface);
        var detailArea=Stack();detailArea.Margin=UiLayout.SectionTopMargin;
        var detailScroll=new ScrollViewer{Content=detailMetricsHost,MaxHeight=160,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Style=S("OrfenScrollViewerStyle")};
        detailArea.Children.Add(detailScroll);detailArea.Children.Add(details);
        var da=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,Margin=UiLayout.SectionTopMargin};
        snapshots.Style=(Style)Resources["MonitoringOptionsStyle"];snapshots.VerticalAlignment=VerticalAlignment.Center;
        raw=Action(L("Запрос и ответ","Request and response"),OpenRaw);da.Children.Add(raw);da.Children.Add(snapshots);
        detailArea.Children.Add(da);
        var detailSurface=DiagnosticSurface(detailArea);Grid.SetRow(detailSurface,1);diag.Children.Add(detailSurface);
        Tab(tabs,L("Диагностика","Diagnostics"),diag);
        snapshots.ToolTip=L("Экспорт может содержать конфиденциальные данные","Export may contain sensitive data");
        OrfenAuxiliaryTheme.Apply(this,true);
        if(Content is Border frame)frame.BorderThickness=new Thickness(0);
        timer.Tick+=(_,_)=>{if(!archive)Render();};
        Loaded+=(_,_)=>{WindowPlacementSettings.FitWindowToMonitor(this,1,1);StartHostedUpdates();};Closed+=(_,_)=>StopHostedUpdates();
    }
    internal UIElement DetachHostedContent()
    {
        var body=OrfenAuxiliaryTheme.DetachHostedBody(this);
        // The modal layout used an outer inset plus another margin on each tab
        // scroller. In the chat host those margins compound with the chat inset.
        if(monitoringRoot!=null)monitoringRoot.Margin=new Thickness(0);
        foreach(var viewer in contentScrollers)viewer.Margin=new Thickness(0);
        if(diagnosticLayout!=null)diagnosticLayout.Margin=new Thickness(0);
        var hosted=new Border{Background=Background,ClipToBounds=true,Child=body};
        System.Windows.Documents.TextElement.SetForeground(hosted,Foreground);
        if(FontFamily!=null)System.Windows.Documents.TextElement.SetFontFamily(hosted,FontFamily);
        hosted.Resources.MergedDictionaries.Add(Resources);
        return hosted;
    }
    internal void StartHostedUpdates(){hostedUpdates=true;Refresh();timer.Start();}
    internal void StopHostedUpdates(){hostedUpdates=false;timer.Stop();}
    Window DialogOwner=>Window.GetWindow(tabs)??this;
    sealed record ContextRow(string Number,string Input,string Cached,string Processed,string Output,string Reuse);
    static DataGrid ContextTable()
    {
        var grid=new DataGrid{IsReadOnly=true,AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,
            CanUserReorderColumns=false,CanUserResizeColumns=false,CanUserSortColumns=false,MinHeight=130};
        void Column(string title,string path,double width)=>grid.Columns.Add(new DataGridTextColumn
            {Header=title,Binding=new System.Windows.Data.Binding(path),Width=new DataGridLength(width,DataGridLengthUnitType.Star)});
        Column("#",nameof(ContextRow.Number),.55);Column("Input",nameof(ContextRow.Input),1);
        Column("Cached",nameof(ContextRow.Cached),1);Column("Processed",nameof(ContextRow.Processed),1.2);
        Column("Output",nameof(ContextRow.Output),1);Column("KV reuse",nameof(ContextRow.Reuse),1.1);
        return grid;
    }
    void BuildCompositionRows()
    {
        composition.Children.Add(compositionNotice);
        foreach(string name in new[]{L("Система","System"),L("Схемы инструментов","Tool schemas"),L("Пользователь","User"),
            L("Ассистент","Assistant"),L("Вызовы","Calls"),L("Результаты","Results"),L("Память","Memory")})
        {
            var line=new DockPanel{Height=UiLayout.CompactButtonHeight};
            var label=Label(name);label.Width=160;label.TextTrimming=TextTrimming.CharacterEllipsis;label.ToolTip=name;
            line.Children.Add(label);
            var count=Label("—");count.Width=UiLayout.MetricValueWidth;count.TextAlignment=TextAlignment.Right;
            count.Foreground=B("NeutralSecondaryBrush");
            DockPanel.SetDock(count,Dock.Right);line.Children.Add(count);
            var bar=new MetricProgress(Resources){VerticalAlignment=VerticalAlignment.Center,Foreground=B("MonitoringContextBrush")};
            line.Children.Add(bar);composition.Children.Add(line);compositionRows.Add((count,bar));
        }
    }
    void SetComposition(ContextComposition? comp)
    {
        compositionNotice.Visibility=comp==null?Visibility.Visible:Visibility.Collapsed;
        compositionNotice.Text=L("Состав контекста недоступен","Context composition unavailable");
        int[]? parts=comp==null?null:[comp.SystemChars,comp.ToolSchemaChars,comp.UserChars,comp.AssistantChars,
            comp.CallChars,comp.ResultChars,comp.MemoryChars];
        double max=parts==null?1:Math.Max(1,parts.Max());
        for(int i=0;i<compositionRows.Count;i++)
        {
            var (count,bar)=compositionRows[i];
            var line=(UIElement)System.Windows.Media.VisualTreeHelper.GetParent(count);
            line.Visibility=parts==null?Visibility.Collapsed:Visibility.Visible;
            if(parts==null)continue;
            count.Text=MonitoringNumbers.Number(parts[i],0);
            bar.Value=100.0*parts[i]/max;
            bar.ToolTip=L("Символы JSON","JSON characters")+": "+count.Text;
        }
    }
    static void ContextRows(DataGrid grid,IEnumerable<ContextRow> source)
    {
        var a=source.ToArray();
        if(grid.ItemsSource is not ObservableCollection<ContextRow> old)
        {grid.ItemsSource=new ObservableCollection<ContextRow>(a);return;}
        for(int i=0;i<Math.Min(old.Count,a.Length);i++)if(old[i]!=a[i])old[i]=a[i];
        while(old.Count>a.Length)old.RemoveAt(old.Count-1);
        for(int i=old.Count;i<a.Length;i++)old.Add(a[i]);
    }
    sealed record DiagnosticRow(string Key,object Source)
    {
        public string Number {get;init;}="—";
        public string Type {get;init;}="—";
        public string Status {get;init;}="—";
        public string Duration {get;init;}="—";
        public string Input {get;init;}="—";
        public string Output {get;init;}="—";
        public string Tool {get;init;}="—";
        public string Target {get;init;}="—";
        public string Time {get;init;}="—";
        public string Category {get;init;}="—";
        public string Event {get;init;}="—";
    }
    sealed class DiagnosticStatusBrush : System.Windows.Data.IValueConverter
    {
        public object Convert(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture)
        {
            string key=(value as string) switch
            {
                "OK" or "Success" or "Succeeded" or "Completed"=>"StatusSuccessBrush",
                "Error" or "Ошибка" or "Failed" or "TestsFailed" or "InvalidArguments"=>"StatusErrorBrush",
                "Blocked" or "Denied" or "NotFound" or "Warning"=>"StatusWarningBrush",
                _=>"TextBrushC8C8C8"
            };
            return B(key);
        }
        public object ConvertBack(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture)
            =>System.Windows.Data.Binding.DoNothing;
    }
    static DataGrid DiagnosticTable(string kind)
    {
        var grid=new DataGrid{IsReadOnly=true,AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,
            CanUserReorderColumns=false,CanUserResizeColumns=false,CanUserSortColumns=false,
            SelectionMode=DataGridSelectionMode.Single,MinHeight=130};
        void Column(string title,string path,double width)=>grid.Columns.Add(new DataGridTextColumn
        {Header=title,Binding=new System.Windows.Data.Binding(path),Width=new DataGridLength(width,DataGridLengthUnitType.Star)});
        if(kind=="requests")
        {
            Column("#",nameof(DiagnosticRow.Number),.55);Column("Type",nameof(DiagnosticRow.Type),1.5);
            Column("Status",nameof(DiagnosticRow.Status),1.1);Column("Duration",nameof(DiagnosticRow.Duration),1.1);
            Column("Input",nameof(DiagnosticRow.Input),1);Column("Output",nameof(DiagnosticRow.Output),1);
        }
        else if(kind=="tools")
        {
            Column("#",nameof(DiagnosticRow.Number),.55);Column("Tool",nameof(DiagnosticRow.Tool),1.4);
            Column("Target",nameof(DiagnosticRow.Target),2.5);Column("Status",nameof(DiagnosticRow.Status),1.1);
            Column("Duration",nameof(DiagnosticRow.Duration),1.1);
        }
        else
        {
            Column("Time",nameof(DiagnosticRow.Time),1);Column("Category",nameof(DiagnosticRow.Category),1.3);
            Column("Status",nameof(DiagnosticRow.Status),1);Column("Event",nameof(DiagnosticRow.Event),2.6);
            Column("Duration",nameof(DiagnosticRow.Duration),1.1);
        }
        return grid;
    }
    UIElement DiagnosticContent(DataGrid table)
    {
        var grid=new Grid();grid.Children.Add(table);
        var empty=Label(L("Записей пока нет","No records yet"));
        empty.HorizontalAlignment=System.Windows.HorizontalAlignment.Center;
        empty.VerticalAlignment=VerticalAlignment.Center;empty.IsHitTestVisible=false;
        grid.Children.Add(empty);diagnosticEmpty[table]=empty;return grid;
    }
    void DiagnosticRows(DataGrid grid,IEnumerable<DiagnosticRow> rows)
    {
        string? key=(grid.SelectedItem as DiagnosticRow)?.Key;
        var a=rows.ToArray();
        diagnosticEmpty[grid].Visibility=a.Length==0?Visibility.Visible:Visibility.Collapsed;
        if(grid.ItemsSource is not ObservableCollection<DiagnosticRow> old)
        {grid.ItemsSource=new ObservableCollection<DiagnosticRow>(a);return;}
        for(int i=0;i<Math.Min(old.Count,a.Length);i++)if(old[i]!=a[i])old[i]=a[i];
        while(old.Count>a.Length)old.RemoveAt(old.Count-1);
        for(int i=old.Count;i<a.Length;i++)old.Add(a[i]);
        if(key!=null)
        {
            var match=old.FirstOrDefault(r=>r.Key==key);
            if(!ReferenceEquals(grid.SelectedItem,match))grid.SelectedItem=match;
        }
    }
    void Mode(bool value)
    {
        if(archive==value)return;archive=value;filters.Visibility=value?Visibility.Visible:Visibility.Collapsed;

        if(!value){selected=null;Render();}else Refresh();
    }
    async void Refresh()
    {
        if(!archive){Render();return;}
        var dispatcher=Dispatcher;
        try
        {
            var data=await MonitoringData.ArchiveAsync();
            var titles=await Task.Run(ReadChatTitles).ConfigureAwait(false);
            if(dispatcher.HasShutdownStarted||dispatcher.HasShutdownFinished)return;
            await dispatcher.InvokeAsync(() =>
            {
                if(!archive||!hostedUpdates&&!IsLoaded)return;
                var chatId=(chats.SelectedItem as Choice)?.Id;
                var taskId=(tasks.SelectedItem as Choice)?.Id;
                var requestId=(requests.SelectedItem as Choice)?.Id;
                archiveItems=data;binding=true;
                archiveNotice.Visibility=data.Count==0?Visibility.Visible:Visibility.Collapsed;
                chats.ItemsSource=data.Select(x=>x.ChatId).Distinct().Select(id=>new Choice(id,ChatName(id,titles))).ToArray();
                SelectChoice(chats,chatId);binding=false;BindTasks(taskId,requestId);
            });
        }
        catch(Exception e)
        {
            if(dispatcher.HasShutdownStarted||dispatcher.HasShutdownFinished)return;
            if(dispatcher.CheckAccess())identity.Text=e.Message;
            else await dispatcher.InvokeAsync(()=>identity.Text=e.Message);
        }
    }
    static Dictionary<Guid,string> ReadChatTitles()
    {
        var result=new Dictionary<Guid,string>();
        try
        {
            if(!File.Exists(ChatStorage.DataPath))return result;
            using var stream=File.OpenRead(ChatStorage.DataPath);
            using var json=System.Text.Json.JsonDocument.Parse(stream);
            if(!json.RootElement.TryGetProperty("Chats",out var chats)||chats.ValueKind!=System.Text.Json.JsonValueKind.Array)return result;
            foreach(var chat in chats.EnumerateArray())
                if(chat.TryGetProperty("Id",out var id)&&id.TryGetGuid(out var key)&&chat.TryGetProperty("Title",out var title)&&title.ValueKind==System.Text.Json.JsonValueKind.String)
                    result[key]=title.GetString()??"";
        }
        catch(IOException){} catch(UnauthorizedAccessException){} catch(System.Text.Json.JsonException){} catch(InvalidOperationException){}
        return result;
    }
    static string ChatName(Guid id,Dictionary<Guid,string> titles)=>titles.TryGetValue(id,out var title)&&!string.IsNullOrWhiteSpace(title)
        ?(AppText.IsDefaultChatTitle(title)?AppText.DefaultChatTitle:title):id.ToString("N")[..8];
    static void SelectChoice(ComboBox box,Guid? id)
    {
        int index=id.HasValue?box.Items.OfType<Choice>().ToList().FindIndex(c=>c.Id==id.Value):-1;
        box.SelectedIndex=index>=0?index:box.Items.Count>0?0:-1;
    }
    void BindTasks(Guid? taskId=null,Guid? requestId=null)
    {
        binding=true;var id=(chats.SelectedItem as Choice)?.Id;
        tasks.ItemsSource=archiveItems.Where(x=>x.ChatId==id).Select(x=>new Choice(x.TaskId,x.Report.Start.ToLocalTime().ToString("g")+" · "+x.Report.Status)).ToArray();
        SelectChoice(tasks,taskId);binding=false;BindRequests(requestId);
    }
    void BindRequests(Guid? requestId=null)
    {
        binding=true;selected=archiveItems.FirstOrDefault(x=>x.TaskId==(tasks.SelectedItem as Choice)?.Id);
        requests.ItemsSource=new[]{new Choice(Guid.Empty,L("Все запросы","All requests"))}
            .Concat(selected?.Requests.Select((r,i)=>new Choice(r.Metric.Id,$"{i+1}. {r.Metric.Phase}"))??[]).ToArray();
        SelectChoice(requests,requestId);binding=false;Render();
    }
    static string GiB(double? n)=>n.HasValue?F(n/1073741824,"GiB"):"—";
    static string State(MonitoringState s)=>s switch{
        MonitoringState.Unloaded=>L("Модель не загружена","Model not loaded"),MonitoringState.Loading=>L("Загрузка","Loading"),
        MonitoringState.Ready=>L("Ожидание","Ready"),MonitoringState.Generating=>L("Генерация","Generating"),_=>L("Задача агента","Agent task")};
    static string ModelCaption(MonitoringModel? model,MonitoringState state,bool archived)
    {
        if(model==null||(!archived&&state==MonitoringState.Unloaded))
            return archived?L("Модель недоступна","Model unavailable"):State(MonitoringState.Unloaded);
        var parts=new List<string>();
        if(!string.IsNullOrWhiteSpace(model.Name))parts.Add(model.Name);
        if(!string.IsNullOrWhiteSpace(model.Quantization)&&
            !(model.Name??"").Contains(model.Quantization,StringComparison.OrdinalIgnoreCase))parts.Add(model.Quantization);
        if(!string.IsNullOrWhiteSpace(model.Source))parts.Add(model.Source);
        parts.Add(archived?L("Архив","Archive"):State(state));
        return string.Join("  ·  ",parts);
    }
    void Render()
    {
        if(!archive)live=MonitoringData.Live();
        var report=archive?selected?.Report:live?.CurrentOrLastTask;
        var model=archive?selected?.Model:live?.Model;
        var chosen=(requests.SelectedItem as Choice)?.Id;
        var list=archive?(selected?.Requests??[]):(live?.Requests??[]);
        if(archive&&chosen.HasValue&&chosen!=Guid.Empty)list=list.Where(x=>x.Metric.Id==chosen).ToArray();
        var request=list.LastOrDefault()?.Metric;
        var res=archive?report?.Resources.LastOrDefault():live?.Resources;
        var totals=archive?new MonitoringTotals(list.Count,report?.ToolOperationCount??0,report?.FailedOperations??0,report?.CancelledOperations??0,
            report?.RepeatedOperations??0,report?.InputSum,report?.OutputSum):live?.Session??new(0,0,0,0,0,null,null);
        var sec=MonitoringData.Sections(model,live?.State??MonitoringState.Unloaded,res,totals,report,request,archive?null:live?.CurrentOrLastAgentTask);
        identity.Text=ModelCaption(model,sec.Overview.State,archive);
        identity.Foreground=B("NeutralHeadingBrush");
        export.IsEnabled=report!=null;
        perf.Set([MonitoringNumbers.Read(sec.Performance.DecodeTokensPerSecond,"tok/s",2),
                  MonitoringNumbers.Read(sec.Performance.TimeToFirstTokenMs,"ms")],
            MonitoringNumbers.Read(sec.Performance.PrefillTokensPerSecond,"tok/s",2),
            MonitoringNumbers.Read(sec.Performance.RequestDurationMs,"ms"));
        resources.Set([MonitoringNumbers.MemoryRatio(res?.Total-res?.Available,res?.Total)],
            MonitoringNumbers.Read(res?.SystemCpu,"%"),MonitoringNumbers.Memory(res?.ModelWorking),MonitoringNumbers.Memory(res?.Available));
        overviewContext.Set(MonitoringNumbers.Ratio(sec.Context.Input,sec.Context.Window));
        overviewProgress.Set(sec.Context.FillPercent);
        overviewFill.Text=Q(sec.Context.FillPercent,"%");
        overviewFill.Foreground=sec.Context.FillPercent.Value is double overviewPercent&&double.IsFinite(overviewPercent)
            ?B("MonitoringContextBrush"):B("NeutralSecondaryBrush");
        overviewReuse.Set(MonitoringNumbers.Read(sec.Context.CacheReusePercent,"%",2));
        overviewReuseExcluding.Set(MonitoringNumbers.Read(report?.CacheRate(true),"%",2));
        sessionHeading.Text=archive?L("Выбранная задача","Selected task"):L("Сессия модели","Model session");
        session.Set([],new(MonitoringNumbers.Number(archive?report?.Models.Count??0:totals.Requests,0)),new(MonitoringNumbers.Number(totals.InputTokens,0)),new(MonitoringNumbers.Number(totals.OutputTokens,0)),new(MonitoringNumbers.Number(totals.ToolOperations,0)));
        performanceExtra.Set([],MonitoringNumbers.Memory(res?.ModelWorking),MonitoringNumbers.Memory(res?.ModelPrivate),
            MonitoringNumbers.Memory(res?.AppWorking),MonitoringNumbers.Memory(res?.AppPrivate),MonitoringNumbers.Memory(res?.Available));
        double? toolMs=report==null?null:report.Tools.Count==0?(report.ToolOperationCount==0?0:null):report.Tools.Sum(t=>t.ExecutionMs);
        timeDistribution.Set([],MonitoringNumbers.Read(report?.PrefillMs,"ms"),MonitoringNumbers.Read(report?.DecodeMs,"ms"),
            MonitoringNumbers.Read(toolMs,"ms",estimated:report!=null&&(report.Dropped>0||report.Tools.Any(t=>!t.ExecutionExact))));
        var measured=list.LastOrDefault(r=>(r.Metric.Timing?.Input!=null||r.Metric.PreparedInput!=null)&&r.Metric.Window>0);
        double? displayedInput=measured?.Metric.Timing?.Input??(double?)measured?.Metric.PreparedInput?.Count;
        bool estimatedInput=measured?.Metric.Timing?.Input==null&&measured?.Metric.PreparedInput?.Source.StartsWith("estimated",StringComparison.Ordinal)==true;
        contextHeadline.Set(new((estimatedInput?"≈ ":"")+MonitoringNumbers.Number(displayedInput,0)+" / "+MonitoringNumbers.Number(measured?.Metric.Window,0)));
        contextFill.Set(measured?.ContextFillPercent??Measurement.Reported(null));
        contextFillText.Text=Q(measured?.ContextFillPercent??Measurement.Reported(null),"%");
        contextFillText.Foreground=measured?.ContextFillPercent.Value is double contextPercent&&double.IsFinite(contextPercent)
            ?B("MonitoringContextBrush"):B("NeutralSecondaryBrush");
        var budget=report?.Status is "context-limit" or "generation-limit"?report.Budget:request?.Budget;
        string source=budget?.WindowSource switch
        {
            "gguf_auto"=>L("GGUF · авто","GGUF · auto"),"gguf_manual"=>L("GGUF · вручную","GGUF · manual"),
            "gguf_fallback"=>L("GGUF · заданный размер","GGUF · configured size"),
            "openai_catalog"=>L("Каталог OpenAI","OpenAI catalog"),"orfen_estimate"=>L("Оценка Orfen","Orfen estimate"),_=>"—"
        };
        string stopReason=budget?.StopReason switch
        {
            "context-limit"=>L("Контекст исчерпан","Context exhausted"),
            "generation-limit"=>L("Лимит генерации","Generation limit"),_=>"—"
        };
        var inputReading=sec.Context.Input is { } actual?new MetricReading(MonitoringNumbers.Number(actual,0)):
            MonitoringNumbers.Read(request?.PreparedInput?.Count,"",0,estimated:request?.PreparedInput?.Source.StartsWith("estimated",StringComparison.Ordinal)==true);
        tokenStats.Set([],inputReading,new(MonitoringNumbers.Number(sec.Performance.OutputTokens,0)),
            new(MonitoringNumbers.Number(budget?.GenerationBudget??request?.MaxTokens,0)),new(MonitoringNumbers.Number(sec.Context.Cached,0)),
            new(MonitoringNumbers.Number(sec.Context.Processed,0)),new(source),
            new(MonitoringNumbers.Number(budget?.HistoryLimit,0)),new(MonitoringNumbers.Number(budget?.IncludedHistoryTokens,0)),
            new(MonitoringNumbers.Number(budget?.ExcludedMessages,0)),new(stopReason),
            new(MonitoringNumbers.Number(request?.Timing?.CacheWriteTokens,0)),
            new(MonitoringNumbers.Number(request?.Timing?.OrdinaryInputTokens,0)));
        kvStats.Set([MonitoringNumbers.Read(sec.Context.CacheReusePercent,"%",2)],MonitoringNumbers.Read(report?.CacheRate(true),"%",2));
        SetComposition(sec.Context.Composition);
        var allRequests=archive?(selected?.Requests??[]):(live?.Requests??[]);
        var numbers=allRequests.Select((r,i)=>(r.Metric.Id,Number:i+1)).ToDictionary(x=>x.Id,x=>x.Number);
        ContextRows(history,list.Select(r=>
        {
            var c=MonitoringData.Sections(null,MonitoringState.Unloaded,null,totals,null,r.Metric,null).Context;
            return new ContextRow(MonitoringNumbers.Number(numbers[r.Metric.Id],0),N(c.Input),N(c.Cached),N(c.Processed),
                N(r.Metric.Timing?.Output),Q(c.CacheReusePercent,"%"));
        }));
        diagnosticEmpty[history].Visibility=list.Count==0?Visibility.Visible:Visibility.Collapsed;
        var historyPoints=archive?(IReadOnlyList<ResourcePoint>)(report?.Resources??[]):live?.ResourceHistory??[];
        var rr=historyPoints.Select(p=>(p.Time,p)).ToArray();
        MonitorChart.Series Cpu(string name,string color,Func<ResourcePoint,double?> fn)=>new(name,color,rr.Select(z=>(z.Time,fn(z.p))).ToArray());
        var cp=new[]{Cpu(L("Система","System"),MonitorChart.Colors.System,p=>p.SystemCpu),Cpu(L("Модель","Model"),MonitorChart.Colors.Model,p=>p.ModelCpu),Cpu("Orfen",MonitorChart.Colors.Orfen,p=>p.AppCpu)};
        var rp=new[]{Cpu(L("Система","System"),MonitorChart.Colors.System,p=>(p.Total-p.Available)/1073741824.0),Cpu(L("Модель","Model"),MonitorChart.Colors.Model,p=>p.ModelWorking/1073741824.0),Cpu("Orfen",MonitorChart.Colors.Orfen,p=>p.AppWorking/1073741824.0)};
        double? capacity=historyPoints.Where(p=>p.Total>0).Select(p=>p.Total/1073741824.0).Max();
        string? ramNote=capacity.HasValue?null:L("Адаптивная шкала · ёмкость неизвестна","Adaptive scale · capacity unavailable");
        cpu.SetTime("%",100,null,cp);ram.SetTime("GiB",capacity,ramNote,rp);
        cpuDetail.SetTime("%",100,null,cp);ramDetail.SetTime("GiB",capacity,ramNote,rp);
        MonitorChart.Series Req(string name,string color,Func<MonitoringRequest,double?> fn)=>new(name,color,list.Select(r=>(r.Metric.Start,fn(r))).ToArray());
        speed.SetRequests("tok/s",Req("Prefill",MonitorChart.Colors.Speed,r=>r.PrefillTokensPerSecond.Value),Req("Decode",MonitorChart.Colors.Speed,r=>r.DecodeTokensPerSecond.Value));
        latency.SetRequests("ms",Req("TTFT",MonitorChart.Colors.Latency,r=>r.TimeToFirstTokenMs.Value),Req("HTTP",MonitorChart.Colors.Latency,r=>r.Metric.HttpMs));
        composition.Children.Clear();
        if(sec.Context.Composition is {} comp)
        {
            var parts=new[]{(L("Система","System"),comp.SystemChars),(L("Схемы инструментов","Tool schemas"),comp.ToolSchemaChars),
                (L("Пользователь","User"),comp.UserChars),(L("Ассистент","Assistant"),comp.AssistantChars),
                (L("Вызовы","Calls"),comp.CallChars),(L("Результаты","Results"),comp.ResultChars),(L("Память","Memory"),comp.MemoryChars)};
            double max=Math.Max(1,parts.Max(x=>x.Item2));
            foreach(var (name,n) in parts)
            {
                var line=new DockPanel{Margin=new Thickness(0,2,0,2)};
                var label=Label($"{name} · {n:N0}");label.Width=190;line.Children.Add(label);
                line.Children.Add(new ProgressBar{Minimum=0,Maximum=max,Value=n,Height=6,Style=S("OrfenProgressStyle")});composition.Children.Add(line);
            }
        }
        else composition.Children.Add(Label(L("Нет данных","No data")));
        updatingDiagnostics=true;
        try
        {
            var requestNumbers=(archive?(selected?.Requests??[]):(live?.Requests??[])).Select((r,i)=>(r.Metric.Id,Number:i+1))
                .ToDictionary(x=>x.Id,x=>x.Number);
            DiagnosticRows(reqTable,list.Select(r=>new DiagnosticRow(r.Metric.Id.ToString(),r)
            {Number=MonitoringNumbers.Number(requestNumbers[r.Metric.Id],0),Type=r.Metric.Phase,Status=r.Metric.Error==null?"OK":L("Ошибка","Error"),
                Duration=F(r.Metric.HttpMs,"ms"),Input=N(r.Metric.Timing?.Input),Output=N(r.Metric.Timing?.Output)}));
            bool requestScope=archive&&chosen.HasValue&&chosen!=Guid.Empty;
            DiagnosticRows(toolTable,sec.Diagnostics.Tools.Where(_=>!requestScope).Select((t,i)=>new DiagnosticRow(t.Id.ToString(),t)
            {Number=MonitoringNumbers.Number(i+1,0),Tool=t.Name,Target=t.Target,Status=t.Status,
                Duration=MonitoringNumbers.Read(t.ExecutionMs,"ms",2,!t.ExecutionExact).Display}));
            var events=sec.Diagnostics.Phases.Where(_=>!requestScope).Select((p,i)=>new DiagnosticRow("phase:"+i+":"+p.Start.Ticks,p)
            {Time=p.Start.ToLocalTime().ToString("T"),Category=p.Name,Event=p.Name,Duration=F(p.Ms,"ms")})
                .Concat(sec.Diagnostics.Requests.Where(r=>r.Error!=null&&(!requestScope||r.Id==chosen)).Select(r=>new DiagnosticRow("error:"+r.Id,r)
                {Time=r.Start.ToLocalTime().ToString("T"),Category=r.Phase,Status=L("Ошибка","Error"),Event=r.Error??"—",Duration=F(r.HttpMs,"ms")}));
            DiagnosticRows(eventTable,events);
        }
        finally{updatingDiagnostics=false;}
        updated=DateTimeOffset.Now;
        footer.Text=L("Сессия","Session")+": "+(!archive&&live?.SessionStart is {} start?MonitoringNumbers.Duration(TimeSpan.FromSeconds(Math.Max(0,(updated-start).TotalSeconds))):"—")
            +"    ·    "+L("Обновлено","Updated")+": "+updated.ToString("T");
        Detail();
    }
    void Detail()
    {
        if(raw==null||updatingDiagnostics)return;
        var table=diagnosticTabs.SelectedIndex switch{0=>reqTable,1=>toolTable,_=>eventTable};
        var row=table.SelectedItem as DiagnosticRow;
        string stamp(DateTimeOffset t)=>t.ToLocalTime().ToString("G");
        MetricReading number(object? n)=>new(N(n));
        object? metrics=null;
        if(row?.Source is MonitoringRequest r)
        {
            requestMetrics.Set([],new(r.Metric.Phase),new(row.Status),new(stamp(r.Metric.Start)),
                MonitoringNumbers.Read(r.Metric.HttpMs,"ms",2),MonitoringNumbers.Read(r.TimeToFirstTokenMs,"ms",2),
                MonitoringNumbers.Read(r.Metric.Timing?.PrefillMs,"ms",2),MonitoringNumbers.Read(r.Metric.Timing?.DecodeMs,"ms",2),
                number(r.Metric.Timing?.Input),number(r.Metric.Timing?.Output),number(r.Metric.Timing?.Cached),number(r.Metric.Timing?.Processed));
            metrics=requestMetrics;
        }
        else if(row?.Source is ToolMetric t)
        {
            toolMetrics.Set([],new(t.Name),new(t.Target),new(t.Status),new(stamp(t.Start)),
                MonitoringNumbers.Read(t.ExecutionMs,"ms",2,!t.ExecutionExact),MonitoringNumbers.Read(t.DeliveryMs,"ms",2),
                MonitoringNumbers.Read(t.DispatchMs,"ms",2),MonitoringNumbers.Read(t.ApprovalMs,"ms",2),
                number(t.OriginalChars),number(t.DeliveredChars),new(t.Partial.ToString()),new(t.Repeated.ToString()));
            metrics=toolMetrics;
        }
        else if(row?.Source is TimeMetric or ModelMetric)
        {
            eventMetrics.Set([],new(row.Time),new(row.Category),new(row.Status),new(row.Duration));
            metrics=eventMetrics;
        }
        if(detailMetricsHost.Content!=metrics)detailMetricsHost.Content=metrics;
        string text=row?.Source switch
        {
            MonitoringRequest q=>q.Metric.Error??"",
            ToolMetric t=>string.Join(Environment.NewLine,new[]{
                L("Объект","Target")+": "+t.Target,L("Аргументы","Arguments")+": "+(t.Arguments??"—"),
                L("Причина","Reason")+": "+(t.Reason??"—"),
                L("Передано токенов","Delivered tokens")+": "+N(t.DeliveredTokens),
                L("Подготовка","Preparation")+": "+F(t.PreparationMs,"ms")}),
            TimeMetric p=>p.Name,
            ModelMetric m=>m.Error??m.Phase,
            _=>L("Нет выбранной записи","No record selected")
        };
        if(details.Text!=text)details.Text=text;
        raw.IsEnabled=row?.Source is MonitoringRequest q2&&q2.Metric.Snapshot!=null;
        raw.ToolTip=raw.IsEnabled?L("Открыть сохранённый запрос и ответ","Open saved request and response"):
            L("Полные данные для выбранной записи недоступны","Full data is unavailable for this record");
        ToolTipService.SetShowOnDisabled(raw,true);
    }
    void OpenRaw()
    {
        if(reqTable.SelectedItem is not DiagnosticRow {Source:MonitoringRequest request})return;
        var m=request.Metric;
        if(m?.Snapshot==null)return;
        var bodies=new TabControl{Style=S("OrfenTabControlStyle")};
        foreach(var name in new[]{"request.json","response.json"})
        {
            string body;try{body=File.ReadAllText(Path.Combine(m.Snapshot,name));}catch(Exception e){body=e.Message;}
            bodies.Items.Add(new TabItem{Header=name=="request.json"?L("Запрос","Request"):L("Ответ","Response"),Style=(Style)Resources["MonitoringCompactTabStyle"],
                Content=new TextBox{Text=body,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
        }
        var w=new Window{Title=L("Запрос и ответ","Request and response"),Owner=DialogOwner,Width=850,Height=600,Content=bodies,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        OrfenAuxiliaryTheme.Apply(w,true);w.Show();
    }
    void Export()
    {
        var m=archive?selected?.Report:live?.CurrentOrLastTask;if(m==null)return;
        bool include=snapshots.IsChecked==true;
        if(include&&!OrfenDialog.Confirm(this,Title,L("Полные запросы и ответы","Full requests and responses"),
            L("Экспорт может содержать конфиденциальные данные. Продолжить?","Export may contain sensitive data. Continue?")))return;
        var dialog=new SaveFileDialog{Filter="Markdown + JSON|*.md",FileName="Orfen-"+m.TaskId.ToString("N")};
        if(dialog.ShowDialog(DialogOwner)!=true)return;
        try{MonitoringExport.Save(m,dialog.FileName,include);}
        catch(Exception e){OrfenDialog.Show(DialogOwner,Title,L("Ошибка экспорта","Export failed"),e.Message,OrfenDialogKind.Error);}
    }
}
