using System.Windows;
using System.Windows.Controls;
using System.Collections.ObjectModel;
using static Orfen.AppText;

namespace Orfen;

public partial class LaboratoryPanel
{
    // A worker can report a permission decision. Only the dispatcher mutates bound collections.
    readonly ObservableCollection<LaboratoryOperation> rawRows=[];
    void SyncRows()
    {
        if(workspace==null)return;
        var source=workspace.Operations;
        if(rawRows.Count>source.Count||rawRows.Count>0&&rawRows[^1]!=source[rawRows.Count-1])
        {
            rawRows.Clear();hiddenTask=currentMetrics?.TaskId;currentMetrics=null;LiveMetricsText.Text="";IdlePhase();
        }
        while(rawRows.Count<source.Count)rawRows.Add(source[rawRows.Count]);
    }
    TaskMetrics? currentMetrics;
    readonly ObservableCollection<OperationRow> flow=[],files=[],issues=[];
    readonly Dictionary<string,int> fileIndex=new(StringComparer.OrdinalIgnoreCase);
    Guid request;
    int seen;
    LaboratoryOperation? previous;
    bool slim;
    Guid? hiddenTask;
    Guid namedTask;
    string taskName="";
    internal void BeginTask(string title,Guid id)
    {
        namedTask=id;taskName=title;
        if(Raw.Visibility==Visibility.Visible)ToggleEvents(this,new RoutedEventArgs());
        Views.SelectedIndex=0;
        TaskTitle.Text=title;
        Phase.Text=Pick("Подготовка","Preparing");
    }
    internal sealed record OperationRow(LaboratoryOperation Op,int Calls=1)
    {
        public bool Problem=>Op.PermissionStatus=="DeniedByUser"||Op.IsError||Op.Status is "Denied" or "Interrupted" or "Failed" or "Cancelled" or "TestsFailed"||Op.ResultTruncatedBeforeModel==true;
        public bool File=>Op.Tool is "read_file" or "write_file" or "apply_patch" or "edit_file" or "delete_file" or "move_file" or "file_info" or "append_file" or "create_file" or "replace_text";
        public string Ink=>Problem?"#D4B868":Op.StateChanged==true?"#70A383":"#C5A2D8";
        public string Outcome=>Op.Status switch
        {
            _ when Op.PermissionStatus=="DeniedByUser"=>Pick("Запуск отклонён","Launch declined"),
            "Denied"=>Pick("Отказано","Denied"),
            "Interrupted"=>Pick("Итог неизвестен","Outcome unknown"),
            "Cancelled" or "Canceled"=>Pick("Отменено","Cancelled"),
            "TestsFailed"=>Pick("Проверки не прошли","Tests failed"),
            _ when Op.PermissionStatus=="DeniedByUser"||Op.IsError||Op.Status=="Failed"=>Pick("Ошибка","Error"),
            _ when Op.StateChanged==true=>Pick("Изменено","Changed"),
            _ when Op.Status!="Succeeded"=>Op.Status,
            _ when Op.Tool=="read_file"=>Pick("Прочитан файл","File read"),
            _ when Op.Tool=="list_files"=>Pick("Просмотрена папка","Folder listed"),
            _ when Op.Tool=="find_files"=>Pick("Поиск файлов завершён","Search finished"),
            _ when Op.StateChanged==false=>Pick("Без изменений","No changes"),
            _ when File=>Pick("Изменение не подтверждено","Change unconfirmed"),
            _=>Pick("Выполнено","Executed")
        };
        public string Heading=>Outcome+" · "+(string.IsNullOrEmpty(Op.Target)?Op.Tool:Op.Target);
        public string Subtitle=>Op.Tool+" · "+Pick("Шаг ","Step ")+Op.AgentStep+(Calls>1?" × "+Calls:"")+
            (Op.ResultTruncatedBeforeModel==true?Pick(" · Модель получила часть"," · Partial delivery"):"");
        public string Elapsed=>(Op.ExecutionDurationMilliseconds??Op.DurationMilliseconds) is long ms?$"{ms/1000d:F2} s":"—";
        public string Preview=>$"{Op.Time:HH:mm:ss} · {Op.PermissionStatus??"—"} · {Pick("Код выхода","Exit code")} {Op.ExitCode?.ToString()??"—"}\n"+
            (Op.Result.Length>380?Op.Result[..380]+"…":Op.Result);
        public Visibility CompareVisibility=>Op.Before==null&&Op.After==null?Visibility.Hidden:Visibility.Visible;
        public string Compare=>Pick("До и после","Compare");
        public string Event=>Pick("Событие","Event");
        public string CopyText=>Pick("Копировать","Copy");
    }
    void LocalizeFeed()
    {
        Events.Content=Pick("События","Events");
        Back.Content=Pick("←  Назад","←  Back");
        FlowTab.Header=Pick("Ход","Activity");
        FilesTab.Header=Pick("Файлы","Files");
        IssuesTab.Header=Pick("Проблемы","Issues");
        Feed.ItemsSource??=flow;
        Feed.Items.Refresh();
        if(currentMetrics==null)IdlePhase();else ShowMetrics(currentMetrics);
    }
    bool modelLoaded;
    internal void SetModelLoaded(bool loaded)
    {
        modelLoaded=loaded;
        if(currentMetrics?.Status!="running")IdlePhase();
    }
    void IdlePhase()
    {
        TaskTitle.Text=Pick("ЗАДАЧА","TASK");
        Phase.Text=modelLoaded?Pick("Жду задание","Waiting for task"):Pick("Модель не загружена","Model not loaded");
        Phase.ToolTip=null;
        Clock.Text="—";
        Phase.Foreground=OrfenPalette.Get(modelLoaded&&ToolsModeToggle.IsChecked==true?"DevelopmentHighlightBrush":"TextBrush8C8C8C");
    }
    bool taskRunning;
    internal void SetBusy(bool busy,bool task)
    {
        taskRunning=task;
        CleanModeToggle.IsEnabled=!busy;
        ToolsModeToggle.IsEnabled=!busy&&!cleanModeActive;
        FullAccessToggle.IsEnabled=RestrictWorkspaceCheckBox.IsEnabled=
            ChooseWorkspaceButton.IsEnabled=!busy;
    }
    internal void SetCompact(bool value)
    {
        slim=value;
        WorkspaceHeader.Visibility=WorkspaceFooter.Visibility=SummaryTop.Visibility=value?Visibility.Collapsed:Visibility.Visible;
        SummaryTitleRow.Height=value?new GridLength(0):new GridLength(20);
        UpdateTaskSummaryLayout();
        DetailsBorder.Padding=value?new Thickness(6,1,6,1):new Thickness(8,6,8,6);
        JournalBorder.Padding=value?new Thickness(4):new Thickness(8);
        LiveMetricsText.TextTrimming=TextTrimming.CharacterEllipsis;
        if(currentMetrics!=null)ClockTickCore(currentMetrics);
        if(!value&&currentMetrics!=null)ShowLiveText(currentMetrics);
    }
    void TaskSummarySizeChanged(object sender,SizeChangedEventArgs e)
    {
        if(e.WidthChanged)UpdateTaskSummaryLayout();
    }
    void UpdateTaskSummaryLayout()
    {
        if(SummaryActions==null)return;
        bool stacked=DetailsBorder.ActualWidth>0&&DetailsBorder.ActualWidth<480;
        Grid.SetRow(SummaryActions,stacked?2:1);
        Grid.SetColumn(SummaryActions,stacked?0:1);
        Grid.SetColumnSpan(SummaryActions,stacked?2:1);
        DetailsBorder.Height=slim?(stacked?92:58):(stacked?118:84);
    }
    void FooterChanged(object sender,SizeChangedEventArgs e)
    {
        AgentModeCaptionFrame.Visibility=e.NewSize.Width>=600?Visibility.Visible:Visibility.Collapsed;
    }
    void ClockTickCore(TaskMetrics m)
    {
        var time=m.Status=="running"?DateTimeOffset.Now-m.Start:TimeSpan.FromMilliseconds(m.DurationMs);
        Clock.Text=$"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
        if(slim)LiveMetricsText.Text=Clock.Text+" · "+Pick("Шаг ","Step ")+m.CurrentStep;
    }
    internal void ClockTick()
    {
        if(agent?.LastMetrics is {} last&&last.TaskId!=hiddenTask&&last!=currentMetrics)UpdateMetrics(last);
        if(currentMetrics!=null)ClockTickCore(currentMetrics);
    }
    void ShowMetrics(TaskMetrics m)
    {
        currentMetrics=m;
        TaskTitle.Text=(m.TaskId==namedTask?taskName:Pick("Задача","Task"))+$" · {m.Start.ToLocalTime():HH:mm:ss} · {m.Model}";
        TaskTitle.ToolTip=TaskTitle.Text;
        Phase.Text=m.Status switch{
            "running"=>Pick("Выполняется","Running"),
            "cancelled"=>Pick("Остановлено","Cancelled"),
            "completed" when issues.Count>0=>Pick("Завершено с замечаниями","Finished with issues"),
            "completed"=>Pick("Цикл завершён","Cycle finished"),
            "time-limit"=>Pick("Лимит времени","Timed out"),
            _=>Pick("Ошибка","Error")};
        Phase.ToolTip=Phase.Text;
        Phase.Foreground=OrfenPalette.Get(m.Status=="running"?"DevelopmentHighlightBrush":m.Status=="completed"?"TextBrushA8DFC0":"TextBrushFF9AA3");
        ClockTickCore(m);
        UpdateFeed();
    }
    internal void SetPhase(string text)
    {
        if(taskRunning&&currentMetrics?.Status=="running"){Phase.Text=text;Phase.ToolTip=text;}
    }
    void ViewChanged(object sender,SelectionChangedEventArgs e)
    {
        if(Feed!=null&&e.OriginalSource==Views)Feed.ItemsSource=Views.SelectedIndex switch{1=>files,2=>issues,_=>flow};
    }
    void UpdateFeed()
    {
        if(workspace==null)return;
        var ops=rawRows;
        var key=currentMetrics?.TaskId??ops.LastOrDefault()?.RequestId??Guid.Empty;
        if(request!=key||seen>ops.Count||seen>0&&ops[seen-1]!=previous)
        {
            flow.Clear();files.Clear();issues.Clear();fileIndex.Clear();seen=0;request=key;
        }
        while(seen<ops.Count)
        {
            var op=previous=ops[seen++];
            if(op.RequestId!=key)continue;
            var row=new OperationRow(op);
            if(op.DiagnosticStage=="tool_permission"&&op.PermissionStatus=="DeniedByUser")continue;
            if(row.Problem)issues.Add(row);
            if(op.DiagnosticStage is not ("tool_execution_result" or null)&&!row.Problem)continue;
            flow.Add(row);
            if(row.File&&op.DiagnosticStage is ("tool_execution_result" or null)&&!string.IsNullOrWhiteSpace(op.Target))
            {
                var path=string.IsNullOrEmpty(op.ResolvedPath)?op.Target:op.ResolvedPath;
                if(fileIndex.TryGetValue(path,out var at))files[at]=new(op,files[at].Calls+1);
                else {fileIndex[path]=files.Count;files.Add(row);}
            }
        }
        if(currentMetrics==null&&ops.Count>0)TaskTitle.Text=Pick("Архив","Archive")+$" · {ops[^1].Time:g}";
        IssuesTab.Header=Pick("Проблемы","Issues")+(issues.Count>0?" "+(issues.Count>99?"99+":issues.Count.ToString()):"");
        FilesTab.Header=Pick("Файлы","Files")+(files.Count>0?" "+(files.Count>99?"99+":files.Count.ToString()):"");
        if(Feed.SelectedIndex<0&&Feed.Items.Count>0&&Feed.IsVisible)Feed.ScrollIntoView(Feed.Items[^1]);
    }
    internal void CloseEvents(){if(Raw.Visibility==Visibility.Visible)ToggleEvents(this,new RoutedEventArgs());}
    void ToggleEvents(object sender,RoutedEventArgs e)
    {
        bool open=Raw.Visibility!=Visibility.Visible;
        Raw.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        WorkspaceHeader.IsEnabled=WorkspaceFooter.IsEnabled=JournalBorder.IsEnabled=DetailsBorder.IsEnabled=!open;
        if(open)
        {
            if(JournalList.SelectedItem==null)JournalList.SelectedItem=workspace?.Operations.LastOrDefault();
            if(JournalList.SelectedItem!=null)JournalList.ScrollIntoView(JournalList.SelectedItem);
            Back.Focus();
        }
        else Events.Focus();
    }
    bool detailOnly;
    void RawKey(object sender,System.Windows.Input.KeyEventArgs e)
    {
        if(e.Key==System.Windows.Input.Key.Escape){ToggleEvents(sender,e);e.Handled=true;}
    }
    void FitRaw(object sender,SizeChangedEventArgs e)=>ArrangeRaw();
    void SwapRaw(object sender,RoutedEventArgs e){detailOnly=!detailOnly;ArrangeRaw();}
    void ArrangeRaw()
    {
        if(RawSwitch==null)return;
        bool shortView=Raw.ActualHeight<380;
        RawSwitch.Visibility=shortView?Visibility.Visible:Visibility.Collapsed;
        RawSwitch.Content=detailOnly?Pick("Список","List"):Pick("Детали","Details");
        RawGrip.Visibility=shortView?Visibility.Collapsed:Visibility.Visible;
        RawDetails.Visibility=!shortView||detailOnly?Visibility.Visible:Visibility.Collapsed;
        RawJournal.Visibility=!shortView||!detailOnly?Visibility.Visible:Visibility.Collapsed;
        JournalRow.MinHeight=shortView?0:152;DetailsRow.MinHeight=shortView?0:136;
        Grid.SetRow(RawDetails,shortView?1:3);
        Grid.SetRowSpan(RawDetails,shortView?3:1);
        Grid.SetRowSpan(RawJournal,shortView?3:1);
    }
    void InspectEvent(object sender,RoutedEventArgs e)
    {
        if(((FrameworkElement)sender).DataContext is not OperationRow row)return;
        detailOnly=true;ArrangeRaw();JournalList.SelectedItem=row.Op;
        ToggleEvents(sender,e);
    }
    void CopyEvent(object sender,RoutedEventArgs e)
    {
        if(((FrameworkElement)sender).DataContext is OperationRow row)Copy(FormatOperation(row.Op));
    }
    void CompareEvent(object sender,RoutedEventArgs e)
    {
        if(((FrameworkElement)sender).DataContext is not OperationRow row)return;
        var tabs=new System.Windows.Controls.TabControl{Style=(Style)FindResource("OrfenTabControlStyle")};
        foreach(var pair in new[]{(Pick("До","Before"),row.Op.Before),(Pick("После","After"),row.Op.After)})
            tabs.Items.Add(new TabItem{Width=128,Header=pair.Item1,Style=(Style)FindResource("OrfenTabItemStyle"),Content=new System.Windows.Controls.TextBox{
                Text=pair.Item2??"—",IsReadOnly=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto}});
        var window=new Window{Owner=Window.GetWindow(this),Title=row.Compare,Width=850,Height=600,Content=tabs,Background=OrfenPalette.Get("PanelBrush")};
        OrfenAuxiliaryTheme.Apply(window,true);window.ShowDialog();
    }
}
