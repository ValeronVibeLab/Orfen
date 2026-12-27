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
            rawRows.Clear();hiddenTask=currentMetrics?.TaskId;currentMetrics=null;IdlePhase();
        }
        while(rawRows.Count<source.Count)rawRows.Add(source[rawRows.Count]);
    }
    TaskMetrics? currentMetrics;
    readonly ObservableCollection<OperationRow> flow=[],files=[],issues=[];
    readonly Dictionary<string,int> fileIndex=new(StringComparer.OrdinalIgnoreCase);
    Guid request;
    Guid? currentTaskGroupId;
    int seen;
    LaboratoryOperation? previous;
    bool slim;
    Guid? hiddenTask;
    Guid currentChatId;
    string taskName="";
    bool taskTitleFromRequest;
    string modelName="";
    string? modelSource,modelPath,nextModelSource,nextModelPath;
    ModelActivityPhase? activePhase;
    string phaseStatus="";
    string phaseBrushKey="NeutralSecondaryBrush";
    long currentStep;

    static string SourceBrushKey(string? source)=>source switch
    {
        ModelSourceKind.OpenAiApi=>"ModelApiTextBrush",
        ModelSourceKind.LocalGguf=>"ModelLocalTextBrush",
        _=>"NeutralTextBrush"
    };
    static string SourceFallback(string? source)=>source switch
    {
        ModelSourceKind.OpenAiApi=>"API",
        ModelSourceKind.LocalGguf=>"GGUF",
        _=>AppText.Pick("Модель","Model")
    };
    void ResetTurn(bool clearModel)
    {
        if(currentMetrics!=null)hiddenTask=currentMetrics.TaskId;
        else if(agent?.LastMetrics is {} last)hiddenTask=last.TaskId;
        currentMetrics=null;currentStep=0;
        Clock.Text="—";
        nextModelSource=nextModelPath=null;
        if(clearModel){modelName="";modelSource=modelPath=null;}
        TaskModel.Text=string.IsNullOrEmpty(modelName)?"—":modelName;
        TaskModel.Foreground=OrfenPalette.Get(SourceBrushKey(modelSource));
        RenderRunInfo();
    }
    void RenderTaskTitle()
    {
        string original=string.IsNullOrWhiteSpace(taskName)?Pick("Задача","Task"):taskName;
        TaskTitle.Text=string.Join(" ",original.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        TaskTitle.ToolTip=original;
    }
    void RenderRunInfo()
    {
        if(nextModelSource!=null)
        {
            string name=string.IsNullOrWhiteSpace(nextModelPath)?SourceFallback(nextModelSource):ModelIdentity.FromPath(nextModelPath).Name;
            NextPrefixText.Text=Pick("Далее →","Next →");
            NextPrefixText.Visibility=Visibility.Visible;
            NextModelText.Text=name;
            NextModelText.Foreground=OrfenPalette.Get(SourceBrushKey(nextModelSource));
            NextModelText.ToolTip=name;
            NextModelText.Visibility=Visibility.Visible;
            StepText.Visibility=Visibility.Collapsed;
        }
        else
        {
            NextPrefixText.Visibility=NextModelText.Visibility=Visibility.Collapsed;
            StepText.Text=Pick("Шаг ","Step ")+(currentStep>0?currentStep.ToString():"—");
            StepText.ToolTip=Pick("Текущий шаг агента","Current agent step");
            StepText.Visibility=Visibility.Visible;
        }
    }
    void RenderPhase()
    {
        Phase.Text=activePhase is ModelActivityPhase phase?ModelActivityPresentation.Label(phase):AppText.TranslateStatus(phaseStatus);
        Phase.Foreground=OrfenPalette.Get(phaseBrushKey);
        Phase.ToolTip=Phase.Text;
    }
    void RenderSummary()
    {
        RenderTaskTitle();
        TaskModel.Text=string.IsNullOrWhiteSpace(modelName)?"—":modelName;
        TaskModel.Foreground=OrfenPalette.Get(SourceBrushKey(modelSource));
        TaskModel.ToolTip=string.IsNullOrEmpty(modelName)?null:modelName;
        Clock.ToolTip=Pick("Продолжительность текущего хода модели","Duration of the current model turn");
        RenderPhase();
        RenderRunInfo();
    }
    internal void BeginTask(string title,Guid id)
    {
        taskName=title;
        currentTaskGroupId=id;
        ClearFeedScope(id,true);
        taskTitleFromRequest=true;
        ResetTurn(true);
        activePhase=null;phaseStatus=Pick("Подготовка","Preparing");phaseBrushKey="DevelopmentHighlightBrush";
        if(Raw.Visibility==Visibility.Visible)ToggleEvents(this,new RoutedEventArgs());
        Views.SelectedIndex=0;
        RenderSummary();
    }
    internal void SetCurrentChatTitle(string title,Guid chatId,bool force=false)
    {
        if(currentMetrics?.Status=="running")return;
        bool changedChat=currentChatId!=chatId;
        currentChatId=chatId;
        if(changedChat){taskTitleFromRequest=false;taskName=title;}
        else if(force||!taskTitleFromRequest){taskTitleFromRequest=false;taskName=title;}
        if(changedChat)
        {
            currentTaskGroupId=null;
            ClearFeedScope(null,false);
            ResetTurn(true);activePhase=null;
            phaseStatus=modelLoaded?Pick("Жду задание","Waiting for task"):Pick("Модель не загружена","Model not loaded");
            phaseBrushKey=modelLoaded?"NeutralSecondaryBrush":"NeutralDisabledBrush";
        }
        RenderSummary();
    }
    internal void SetModelActivity(string source,string path,ModelActivityPhase phase,string dotBrushKey,string? queuedSource=null,string? queuedPath=null)
    {
        var identity=string.IsNullOrWhiteSpace(path)?(Key:"",Name:SourceFallback(source),Size:(string?)null,Quantization:(string?)null):ModelIdentity.FromPath(path);
        bool newTurn=currentMetrics?.Status!="running"&&(phase==ModelActivityPhase.PreparingContext||
            !string.Equals(modelSource,source,StringComparison.Ordinal)||!string.Equals(modelPath,path,StringComparison.Ordinal));
        if(newTurn)ResetTurn(false);
        modelSource=source;modelPath=path;modelName=identity.Name;
        nextModelSource=queuedSource;nextModelPath=queuedPath;
        activePhase=phase;phaseStatus="";phaseBrushKey=dotBrushKey;
        RenderSummary();
    }
    internal sealed record OperationRow(LaboratoryOperation Op,int Calls=1)
    {
        public string Attribution=>string.IsNullOrWhiteSpace(Op.ModelSource)||string.IsNullOrWhiteSpace(Op.ModelName)?"":Op.ModelName;
        public System.Windows.Media.Brush AttributionBrush=>OrfenPalette.Get(SourceBrushKey(Op.ModelSource));
        public Visibility AttributionVisibility=>string.IsNullOrWhiteSpace(Attribution)?Visibility.Collapsed:Visibility.Visible;
        public string AttributionToolTip=>$"{Attribution}\n{SourceFallback(Op.ModelSource)} · {Pick("Участник","Participant")}: {Op.ParticipantId??"—"}\nModelKey: {Op.ModelKey??"—"}";
        public bool Problem=>Op.PermissionStatus=="DeniedByUser"||Op.IsError||Op.Status is "Denied" or "Interrupted" or "Failed" or "Cancelled" or "TestsFailed"||Op.ResultTruncatedBeforeModel==true;
        public bool File=>Op.Tool is "read_file" or "write_file" or "apply_patch" or "edit_file" or "delete_file" or "move_file" or "file_info" or "append_file" or "create_file" or "replace_text";
        public System.Windows.Media.Brush Ink=>Op.IsError||(Op.Status is "Failed" or "TestsFailed" or "Interrupted")?OrfenPalette.Get("StatusErrorBrush"):
            Op.Status=="Denied"||Op.PermissionStatus=="DeniedByUser"||Op.ResultTruncatedBeforeModel==true?OrfenPalette.Get("StatusWarningBrush"):
            (Op.Status is "Succeeded" or "Completed")?OrfenPalette.Get("StatusSuccessBrush"):OrfenPalette.Get("NeutralTextBrush");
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
        if(currentMetrics==null&&activePhase==null&&string.IsNullOrEmpty(phaseStatus))IdlePhase();else RenderSummary();
    }
    bool modelLoaded;
    internal void SetModelLoaded(bool loaded)
    {
        modelLoaded=loaded;
        if(currentMetrics?.Status!="running")IdlePhase();
    }
    void IdlePhase()
    {
        ResetTurn(true);activePhase=null;
        phaseStatus=modelLoaded?Pick("Жду задание","Waiting for task"):Pick("Модель не загружена","Model not loaded");
        phaseBrushKey=modelLoaded?"NeutralSecondaryBrush":"NeutralDisabledBrush";
        RenderSummary();
    }
    bool taskRunning;
    internal void SetBusy(bool busy,bool task)
    {
        taskRunning=task;
        ToolsModeToggle.IsEnabled=!busy&&!cleanModeActive;
        FullAccessToggle.IsEnabled=RestrictWorkspaceCheckBox.IsEnabled=
            ChooseWorkspaceButton.IsEnabled=!busy;
    }
    internal void SetCompact(bool value)
    {
        slim=value;
        WorkspaceHeader.Visibility=WorkspaceFooter.Visibility=SummaryTop.Visibility=value?Visibility.Collapsed:Visibility.Visible;
        UpdateTaskSummaryLayout();
        DetailsBorder.Padding=value?new Thickness(6,1,6,1):new Thickness(8,6,8,6);
        JournalBorder.Padding=value?new Thickness(4):new Thickness(8);
        if(currentMetrics!=null)ClockTickCore(currentMetrics);
    }
    void UpdateTaskSummaryLayout()
    {
        SummaryTitleRow.Height=slim?new GridLength(0):GridLength.Auto;
        DetailsBorder.Height=double.NaN;
    }
    void FooterChanged(object sender,SizeChangedEventArgs e)
    {
        AgentModeCaptionFrame.Visibility=e.NewSize.Width>=600?Visibility.Visible:Visibility.Collapsed;
    }
    void ClockTickCore(TaskMetrics m)
    {
        var time=m.Status=="running"?DateTimeOffset.Now-m.Start:TimeSpan.FromMilliseconds(m.DurationMs);
        Clock.Text=$"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
    }
    internal void ClockTick()
    {
        if(agent?.LastMetrics is {} last&&last.TaskId!=hiddenTask&&last!=currentMetrics)UpdateMetrics(last);
        if(currentMetrics!=null)ClockTickCore(currentMetrics);
    }
    void ShowMetrics(TaskMetrics m)
    {
        if(m.TaskGroupId.HasValue)currentTaskGroupId=m.TaskGroupId;
        currentMetrics=m;
        currentStep=m.CurrentStep;
        if(string.IsNullOrWhiteSpace(modelName)||!string.Equals(modelName,m.Model,StringComparison.Ordinal))
        {modelName=m.Model;modelSource=null;modelPath=null;}
        if(m.Status!="running")
        {
            activePhase=null;
            phaseStatus=m.Status switch{
                "cancelled"=>Pick("Остановлено","Cancelled"),
                "completed" when issues.Count>0=>Pick("Завершено с замечаниями","Finished with issues"),
                "completed"=>Pick("Цикл завершён","Cycle finished"),
                "time-limit"=>Pick("Лимит времени","Timed out"),
                _=>Pick("Ошибка","Error")};
            phaseBrushKey=m.Status switch{"completed" when issues.Count==0=>"StatusSuccessBrush","completed"=>"StatusWarningBrush","cancelled"=>"NeutralSecondaryBrush","time-limit"=>"StatusWarningBrush",_=>"StatusErrorBrush"};
        }
        else if(activePhase==null)
        {phaseStatus=Pick("Выполняется","Running");phaseBrushKey="NeutralHeadingBrush";}
        ClockTickCore(m);
        RenderSummary();
        UpdateFeed();
    }
    internal void SetPhase(string text,string dotBrushKey)
    {
        if(taskRunning){activePhase=null;phaseStatus=text;phaseBrushKey=dotBrushKey;RenderPhase();}
        else if(nextModelSource!=null){nextModelSource=nextModelPath=null;RenderRunInfo();}
    }
    void ViewChanged(object sender,SelectionChangedEventArgs e)
    {
        if(Feed!=null&&e.OriginalSource==Views)Feed.ItemsSource=Views.SelectedIndex switch{1=>files,2=>issues,_=>flow};
    }
    void UpdateFeed()
    {
        if(workspace==null)return;
        var ops=rawRows;
        var group=currentTaskGroupId??currentMetrics?.TaskGroupId??ops.LastOrDefault()?.TaskGroupId;
        var key=group??currentMetrics?.TaskId??ops.LastOrDefault()?.RequestId??Guid.Empty;
        if(request!=key||seen>ops.Count||seen>0&&ops[seen-1]!=previous)
        {
            flow.Clear();files.Clear();issues.Clear();fileIndex.Clear();seen=0;request=key;
        }
        while(seen<ops.Count)
        {
            var op=previous=ops[seen++];
            if(group.HasValue?op.TaskGroupId!=group:op.RequestId!=key)continue;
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
        IssuesTab.Header=Pick("Проблемы","Issues")+(issues.Count>0?" "+(issues.Count>99?"99+":issues.Count.ToString()):"");
        FilesTab.Header=Pick("Файлы","Files")+(files.Count>0?" "+(files.Count>99?"99+":files.Count.ToString()):"");
        if(Feed.SelectedIndex<0&&Feed.Items.Count>0&&Feed.IsVisible)Feed.ScrollIntoView(Feed.Items[^1]);
    }
    void ClearFeedScope(Guid? taskId,bool startAtCurrentEnd)
    {
        flow.Clear();files.Clear();issues.Clear();fileIndex.Clear();request=taskId??Guid.Empty;
        seen=startAtCurrentEnd?rawRows.Count:0;
        previous=seen>0?rawRows[seen-1]:null;
        IssuesTab.Header=Pick("Проблемы","Issues");FilesTab.Header=Pick("Файлы","Files");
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
