using System.Text;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;

namespace Orfen;

public partial class LaboratoryPanel : System.Windows.Controls.UserControl
{
    LaboratoryAgent? agent;LaboratoryWorkspace? workspace;int observedOperationCount;bool synchronizingModes;
    public string ModelTitle { get; set; }="Не загружена";
    public event Action<bool>? ToolsModeChanged;
    public event Action<bool>? FullAccessChanged;
    public event Action<string,bool>? ContextSelectionChanged;
    public event Action<string>? WorkspacePathChanged;
    public event Action<bool>? WorkspaceRestrictionChanged;

    public event Action<AgentExecutionOptions>? ExecutionOptionsChanged;
    public event Action<AgentModuleSettings>? ModulesChanged;
    void ExecutionOptions_Click(object sender,RoutedEventArgs e)
    {
        if(agent==null)return;
        var dialog=new AgentExecutionWindow(agent.ExecutionOptions){Owner=Window.GetWindow(this)};
        if(dialog.ShowDialog()==true){agent.ExecutionOptions=dialog.Options;ExecutionOptionsChanged?.Invoke(dialog.Options);}
    }
    void RefreshEnvironment_Click(object sender,RoutedEventArgs e)
    {
        LaboratoryEnvironmentPassport.Invalidate();
        LaboratoryDiagnostics.Log("Environment passport cache invalidated by user.");
    }
    public LaboratoryPanel()
    {
        InitializeComponent();
        ApplyLanguage();
    }
    void FitHeader(object? sender,SizeChangedEventArgs? e)
    {

    }
    internal void AttachContextSettingsButton(System.Windows.Controls.Panel host)
    {
        if(ContextSettingsButton.Parent is System.Windows.Controls.Panel parent)parent.Children.Remove(ContextSettingsButton);
        ContextSettingsButton.Style=(Style)FindResource("QuietButton");
        ContextSettingsButton.Width=double.NaN;
        ContextSettingsButton.MinWidth=0;
        ContextSettingsButton.Height=UiLayout.CompactButtonHeight;
        ContextSettingsButton.Margin=new Thickness(8,0,0,0);
        ContextSettingsButton.Padding=new Thickness(8,0,8,0);
        host.Children.Add(ContextSettingsButton);
    }
    void ContextSettings_Click(object sender,RoutedEventArgs e)
    {
        var dialog=new ContextSettingsWindow(ContextInspector.Enabled,agent?.Modules){Owner=Window.GetWindow(this)};
        WindowPlacementSettings.AttachAuxiliary(dialog,"context-settings");
        if(dialog.ShowDialog()!=true)return;
        ContextInspector.Enabled=dialog.InspectorEnabled;
        if(agent!=null){agent.Modules=dialog.Modules;ModulesChanged?.Invoke(dialog.Modules);}
        ContextSelectionChanged?.Invoke("ModularFullHistory",ContextInspector.Enabled);
        var args=new RoutedEventArgs();
        switch(dialog.SelectedAction)
        {
            case "clear":ClearInspector_Click(this,args);break;
            case "limits":ExecutionOptions_Click(this,args);break;
            case "environment":RefreshEnvironment_Click(this,args);break;
        }
    }
    void OpenContextFolder_Click(object sender,RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(ContextInspector.DirectoryPath);
            Process.Start(new ProcessStartInfo("explorer.exe"){UseShellExecute=true,ArgumentList={ContextInspector.DirectoryPath}});
        }
        catch(Exception error){OrfenDialog.Show(Window.GetWindow(this),"Контекст","Не удалось открыть папку",error.Message,OrfenDialogKind.Error);}
    }
    void ClearInspector_Click(object sender,RoutedEventArgs e)
    {
        if(!OrfenDialog.Confirm(Window.GetWindow(this),"Context Inspector","Очистить снимки?","Сохранённые запросы и ответы будут удалены.","Очистить","Отмена"))return;
        try{ContextInspector.Clear();}catch(Exception error){OrfenDialog.Show(Window.GetWindow(this),"Context Inspector","Не удалось очистить снимки",error.Message,OrfenDialogKind.Error);}
    }
    public void ApplyLanguage()
    {
        MonitoringButton.Content=AppText.Pick("Мониторинг","Monitoring");
        ContextModeLabel.Text=AppText.Pick("Контекст","Context");
        ContextSettingsButton.Content=AppText.Pick("Настройки контекста","Context settings");
        OpenContextFolderButton.Content=AppText.Pick("Запросы и ответы","Requests and responses");
        OpenContextFolderButton.ToolTip=AppText.Pick("Открыть архив запросов и ответов модели","Open the model request and response archive");
        DevelopmentTitle.Text=AppText.Pick("Разработка","Development");
        AgentModeCaption.Text=AppText.Pick("Модульный агент · Full History","Modular agent · Full History");
        WorkspaceLabel.Text=AppText.Pick("Рабочая папка","Workspace folder");
        ChooseWorkspaceButton.Content=AppText.Pick("Обзор…","Browse…");
        RestrictWorkspaceCheckBox.Content=AppText.Pick("Ограничить рабочей папкой","Restrict to workspace");
        FitHeader(null,null);LocalizeFeed();
        ToolsModeToggle.Content=AppText.Pick("Режим разработки","Dev mode");
        FullAccessToggle.Content=AppText.Pick("Полный доступ","Full access");
        OpenProjectFolderButton.ToolTip=AppText.Pick("Открыть рабочую папку проекта разработки","Open development workspace folder");
        System.Windows.Automation.AutomationProperties.SetName(OpenProjectFolderButton,AppText.Pick("Открыть папку","Open folder"));
        ClearHistoryButton.Content=AppText.Pick("Очистить журнал","Clear log");
        ClearHistoryButton.ToolTip=AppText.Pick("Очищает отображаемый журнал действий. Сохранённые данные не удаляются.","Clears the displayed action log. Saved data is not deleted");
        CopyMenuButton.Content=AppText.Pick("⧉  Копировать  ▾","⧉  Copy  ▾");
        CopySelectedMenuItem.Header=AppText.Pick("Копировать выбранное действие","Copy selected action");
        CopyLatestMenuItem.Header=AppText.Pick("Копировать действия последнего запроса","Copy latest request actions");
        CopyLogMenuItem.Header=AppText.Pick("Копировать весь журнал","Copy entire log");
        CopyReportMenuItem.Header=AppText.Pick("Копировать полный отчёт","Copy full report");
        JournalTitleText.Text=AppText.Pick("Действия модели","Model actions");
        DetailsTitleText.Text=AppText.Pick("Содержание действия","Action details");
        if(JournalList.SelectedItem is LaboratoryOperation selected)OperationDetails.Text=FormatOperation(selected);
        else OperationDetails.Text=AppText.Pick("Выберите действие в журнале, чтобы увидеть команду, параметры, результат и изменения.","Select an action in the log to inspect its command, parameters, result, and changes.");
    }
    public void Initialize(LaboratoryAgent laboratoryAgent)
    {
        if(agent!=null)return;agent=laboratoryAgent;
        agent.MetricsChanged+=metrics=>Dispatcher.BeginInvoke(new Action(()=>UpdateMetrics(metrics)));
        workspace=agent.Workspace;JournalList.ItemsSource=rawRows;workspace.Changed+=WorkspaceChanged;observedOperationCount=workspace.Operations.Count;
        synchronizingModes=true;ToolsModeToggle.IsChecked=agent.Enabled;FullAccessToggle.IsChecked=agent.FullAccessEnabled;WorkspacePathBox.Text=workspace.RootPath;RestrictWorkspaceCheckBox.IsChecked=workspace.RestrictToWorkspace;synchronizingModes=false;Refresh(true);
    }
    void UpdateMetrics(TaskMetrics m)
    {
        ShowMetrics(m);if(!slim)ShowLiveText(m);
    }
    void ShowLiveText(TaskMetrics m)
    {
        string input=m.LastInput?.ToString("N0")??"—",speed=m.DecodeSpeed?.ToString("F1")??"—";
        LiveMetricsText.Text=$"{AppText.Pick("Шаг","Step")} {m.CurrentStep} · {input}/{m.Window:N0} · {speed} tok/s";
    }
    void Monitoring_Click(object sender,RoutedEventArgs e)
    {
        var window=new MonitoringWindow(agent?.LastMetrics,()=>agent?.LastMetrics){Owner=Window.GetWindow(this)};
        window.Show();
    }
    public void ApplyStartupContext(string? mode,bool inspector)=>ContextInspector.Enabled=inspector;
    public string CurrentContextMode=>"ModularFullHistory";
    public double JournalSplitRatio
    {
        get
        {
            double total=JournalRow.ActualHeight+DetailsRow.ActualHeight;
            return total>0?Math.Clamp(JournalRow.ActualHeight/total,0.2,0.8):0.57;
        }
        set
        {
            double ratio=double.IsFinite(value)?Math.Clamp(value,0.2,0.8):0.57;
            JournalRow.Height=new GridLength(ratio,GridUnitType.Star);
            DetailsRow.Height=new GridLength(1-ratio,GridUnitType.Star);
        }
    }
    public void SetToolsActive(bool active)
    {
        TaskTitle.Foreground=OrfenPalette.Get(active?"TextBrushFFFFFF":"TextBrush8C8C8C");
        if(currentMetrics==null)IdlePhase();DevelopmentTitle.Foreground=(Brush)new BrushConverter().ConvertFromString(active?"#FFE27A":"#8C8C8C")!;
    }
    void ToolsModeToggle_Changed(object sender,RoutedEventArgs e){if(synchronizingModes)return;SetToolsActive(ToolsModeToggle.IsChecked==true);ToolsModeChanged?.Invoke(ToolsModeToggle.IsChecked==true);}
    void FullAccessToggle_Changed(object sender,RoutedEventArgs e){if(synchronizingModes)return;FullAccessChanged?.Invoke(FullAccessToggle.IsChecked==true);}
    void RestrictionChanged(object sender,RoutedEventArgs e){if(synchronizingModes)return;WorkspaceRestrictionChanged?.Invoke(RestrictWorkspaceCheckBox.IsChecked==true);}
    void ChooseWorkspace_Click(object sender,RoutedEventArgs e)
    {
        var dialog=new Microsoft.Win32.OpenFolderDialog{Title=AppText.Pick("Выберите папку разработки","Choose development workspace")};
        if(dialog.ShowDialog(Window.GetWindow(this))==true){WorkspacePathBox.Text=dialog.FolderName;WorkspacePathChanged?.Invoke(dialog.FolderName);}
    }
    void WorkspaceChanged(object? sender,EventArgs e)=>Dispatcher.Invoke(()=>{var count=workspace?.Operations.Count??0;var appended=count>observedOperationCount;observedOperationCount=count;Refresh(appended);});
    void UpdateHistoryWarning(){var warning=workspace?.HistoryWarning;HistoryWarningText.Text=warning??string.Empty;HistoryWarningBorder.Visibility=string.IsNullOrWhiteSpace(warning)?Visibility.Collapsed:Visibility.Visible;}
    void CopyMenu_Click(object sender,RoutedEventArgs e){if(CopyMenuButton.ContextMenu is not { } menu)return;menu.PlacementTarget=CopyMenuButton;menu.IsOpen=true;}
    void OpenProjectFolder_Click(object sender,RoutedEventArgs e)
    {
        if(workspace==null)return;
        try{Process.Start(new ProcessStartInfo("explorer.exe",$"\"{workspace.RootPath}\""){UseShellExecute=true});}
        catch(Exception error){LaboratoryDiagnostics.Log($"laboratory project folder open failed: {error}");}
    }
    void ClearDisplayedHistory_Click(object sender,RoutedEventArgs e)
    {
        if(workspace==null)return;
        if(!OrfenDialog.Confirm(Window.GetWindow(this),AppText.Pick("Журнал разработки","Development log"),
            AppText.Pick("Очистить журнал?","Clear log?"),
            AppText.Pick("Отображаемые события будут убраны из текущего журнала. Сохранённая история и файлы проекта останутся.","Displayed events will be removed from the current log. Saved history and project files will be kept."),
            AppText.Pick("Очистить","Clear"),AppText.Pick("Отмена","Cancel")))return;
        workspace.ClearDisplayedOperations();
        JournalList.SelectedItem=null;
        OperationDetails.Text=AppText.Pick("Список очищен только в текущем окне. Сохранённая история и файлы проекта не удалены.","List cleared in this window only. Saved history and project files are kept.");
    }
    void Refresh(bool followLatest=false)
    {
        if(workspace==null)return;UpdateHistoryWarning();SyncRows();UpdateFeed();if(Raw.IsVisible&&followLatest&&workspace.Operations.Count>0){var latest=workspace.Operations[^1];JournalList.SelectedItem=latest;JournalList.ScrollIntoView(latest);}
    }
    void JournalList_SelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(JournalList.SelectedItem is not LaboratoryOperation operation)return;OperationDetails.Text=FormatOperation(operation);
    }
    static string FormatOperation(LaboratoryOperation operation)
    {
        var actor=(operation.Actor=="Модель"||operation.Actor=="Model")?AppText.DefaultModelLabel:operation.Actor;
        var text=new StringBuilder()
            .AppendLine($"#{operation.Sequence} | {operation.Time:dd.MM.yyyy HH:mm:ss}")
            .AppendLine($"Diagnostic stage: {operation.DiagnosticStage??"tool operation"}; agent step: {operation.AgentStep}; turn: {(operation.TurnId==Guid.Empty?"n/a":operation.TurnId)}")
            .AppendLine($"{AppText.Pick("Исполнитель","Actor")}: {actor}")
            .AppendLine($"{AppText.Pick("Модель","Model")}: {operation.ModelName}")
            .AppendLine($"{AppText.Pick("Статус","Status")}: {operation.Status}")
            .AppendLine($"{AppText.Pick("Итог","Outcome")}: {operation.Outcome??"—"}; {AppText.Pick("изменение состояния","state change")}: {(operation.StateChanged is null?AppText.Pick("не установлено","unknown"):operation.StateChanged.Value?AppText.Pick("да","yes"):AppText.Pick("нет","no"))}")
            .AppendLine($"{AppText.Pick("Инструмент","Tool")}: {operation.Tool}")
            .AppendLine($"{AppText.Pick("Цель","Target")}: {operation.Target}")
            .AppendLine($"CorrelationId: {operation.CorrelationId}")
            .AppendLine().AppendLine(AppText.Pick("Параметры:","Parameters:")).AppendLine(operation.Parameters)
            .AppendLine().AppendLine(AppText.Pick("Результат:","Result:")).AppendLine(operation.Result);
        if(operation.ExitCode is not null)text.AppendLine().AppendLine($"Exit code: {operation.ExitCode}");
        if(operation.ToolCallIndex is not null)text.AppendLine($"Tool call: {operation.ToolCallIndex}; id: {operation.ToolCallId??"n/a"}; calls in response: {operation.ToolCallCount?.ToString()??"n/a"}");
        if(operation.FinishReason is not null)text.AppendLine($"Finish reason: {operation.FinishReason}");
        if(operation.MaxTokens is not null)text.AppendLine($"Generation max tokens: {operation.MaxTokens}; prompt tokens: {operation.PromptTokens?.ToString()??"unavailable"}; completion tokens: {operation.CompletionTokens?.ToString()??"unavailable"}");
        if(operation.DurationMilliseconds is not null)text.AppendLine($"Duration: {operation.DurationMilliseconds} ms ({operation.MetricAvailability??"measured"})");
        if(operation.ExecutionDurationMilliseconds is not null)text.AppendLine($"Child process duration: {operation.ExecutionDurationMilliseconds} ms");
        if(operation.ValidationStatus is not null)text.AppendLine($"Validation: {operation.ValidationStatus}");
        if(operation.PermissionStatus is not null)text.AppendLine($"Permission: {operation.PermissionStatus}");
        if(operation.FailurePhase is not null)text.AppendLine($"Failure phase: {operation.FailurePhase}");
        if(operation.ErrorKind is not null)text.AppendLine($"Error kind: {operation.ErrorKind}");
        if(operation.ResolvedPath is not null)text.AppendLine($"{AppText.Pick("Разрешённый путь","Resolved path")}: {operation.ResolvedPath}");
        if(operation.WorkingDirectory is not null)text.AppendLine($"Working directory: {operation.WorkingDirectory}");
        if(operation.StandardOutputReference is not null)text.AppendLine($"STDOUT file: {operation.StandardOutputReference}");
        if(operation.StandardErrorReference is not null)text.AppendLine($"STDERR file: {operation.StandardErrorReference}");
        if(operation.DiagnosticDetail is not null)text.AppendLine().AppendLine("Diagnostic detail:").AppendLine(operation.DiagnosticDetail);
        if(operation.ResultSentToModel is not null)text.AppendLine().AppendLine($"Result sent to model{(operation.ResultTruncatedBeforeModel==true?" (truncated)":"")}:").AppendLine(operation.ResultSentToModel);
        if(operation.Before!=null)text.AppendLine().AppendLine(AppText.Pick("До:","Before:")).AppendLine(operation.Before);
        if(operation.After!=null)text.AppendLine().AppendLine(AppText.Pick("После:","After:")).AppendLine(operation.After);
        return text.ToString();
    }
    void CopySelectedOperation_Click(object sender,RoutedEventArgs e){if(JournalList.SelectedItem is LaboratoryOperation operation)Copy(FormatOperation(operation));}
    void CopyLatestRequest_Click(object sender,RoutedEventArgs e){if(workspace!=null)Copy(string.Join(Environment.NewLine+Environment.NewLine,workspace.LatestRequestOperations().Select(FormatOperation)));}
    void CopyLog_Click(object sender,RoutedEventArgs e){if(workspace!=null)Copy(string.Join(Environment.NewLine,workspace.Operations.Select(FormatOperation)));}
    void CopyReport_Click(object sender,RoutedEventArgs e)
    {
        if(workspace==null)return;var report=$"# {AppText.Pick("Orfen — отчёт разработки","Orfen — development report")}\n\n{AppText.Pick("Проект","Project")}: {workspace.ProjectName}\n{AppText.Pick("Модель","Model")}: {ModelTitle}\n{AppText.Pick("Операций","Operations")}: {workspace.Operations.Count}\n\n## {AppText.Pick("Журнал действий","Action log")}\n\n{string.Join("\n\n---\n\n",workspace.Operations.Select(FormatOperation))}";Copy(report);
    }
    static void Copy(string text){if(!string.IsNullOrWhiteSpace(text))System.Windows.Clipboard.SetText(text);}
}
