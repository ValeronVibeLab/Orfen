using Icon = System.Drawing.Icon;
using System.IO;
using System.Net.Http;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Brush = System.Windows.Media.Brush;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using ContextMenu = System.Windows.Controls.ContextMenu;

namespace Orfen;

public partial class MainWindow : Window
{
    partial void InitializeVoice();
    partial void InitializeVoiceEvents();
    partial void LocalizeVoice();
    partial void CheckVoiceRuntime();
    partial void SetVoiceReady(bool ready);
    partial void UpdateVoiceControls();
    partial void StopVoicePlayback();
    partial void MarkVoiceResponseStopped();
    partial void NotifyVoiceGenerationFinished();
    partial void CloseVoice();
    partial void QueueVoiceSegments(StringBuilder speech);
    partial void CompleteVoiceResponse(StringBuilder speech);
    partial void ConfigureVoicePanel(ControlPanelView panel);
    partial void ApplyVoicePanel(ControlPanelView panel);
    bool VoiceConversation=>false;
    bool VoiceRecording=>false;
    bool PlaybackActive=>false;
    string PostGenerationStatus()=>IdleStatus();
    Task StopVoiceConversationAsync()=>Task.CompletedTask;

    readonly HybridModelEngine server = new(); readonly Forms.NotifyIcon tray; readonly WindowPlacementSettings windowPlacement=WindowPlacementSettings.Load();readonly DispatcherTimer settingsSnapshotTimer=new();WindowState lastNonMinimizedState=WindowState.Normal; readonly ChatStore chatStore=ChatStorage.Load(); readonly ModelProfileStore modelProfiles=ModelProfileStore.Load(); readonly AppPreferences appPreferences=AppPreferences.Load(); readonly Dictionary<string,ContextPlan> contextPlans=new(StringComparer.OrdinalIgnoreCase); readonly LaboratoryWorkspace laboratoryWorkspace=new(); readonly LaboratoryAgent laboratory; ChatSession currentChat=null!; bool loadingChats; bool suppressPreferenceSave=true;
    readonly ModelInteractionPolicy interactionPolicy;
    CancellationTokenSource? gen; string? generationCancellationReason; ChatMessageBody? modelText; bool closing; string? selectedModelPath;
    bool cpuCalibrationUiBusy, calibrationClosePending;
    bool updatingRecipients,participantStateNeedsSave;
    bool sendToBoth=>appPreferences.Participants.Count(x=>x.IsActive)>1;
    bool? powerCloud; bool activityError; Guid? activeActivityRun; string? currentActivitySource,currentActivityPath,currentQueuedSource,currentQueuedPath,currentActivityParticipantId,currentQueuedParticipantId,currentActivityDisplayName,currentQueuedDisplayName;
    string? localLoadedPath;
    bool settingsVisible;
    UIElement? chatContentBeforeSettings;
    MainAreaMode mainAreaMode;
    ControlPanelView? localSettingsPanel,apiSettingsPanel;
    string? settingsLocalProfilePath,settingsApiModel,settingsApiParticipantId;
    ChatSession? settingsChat;
    string? cloudLoadedPath=>CurrentCloudLoadedPath;
    string? loadedModelPath=>IsOpenAiSource()?CurrentCloudLoadedPath:localLoadedPath;
    System.Windows.Controls.Button ActivePowerButton=>IsOpenAiSource()&&apiParticipantRows.TryGetValue(selectedApiParticipantId,out var row)?row.Power:LoadButton; LaboratorySupplementQueue? laboratorySupplements; ChatSession? laboratoryChat; string? laboratoryIterationModelKey,laboratoryIterationModelName;
    public MainWindow(){AppText.Language=appPreferences.Language;InitializeComponent();InitializeChatScrolling();interactionPolicy=new(appPreferences.CleanMode);
        server.LocalFullHistory=appPreferences.LocalFullHistory;
        server.HistoryTokenLimit=Math.Max(1,appPreferences.HistoryTokenLimit);
        server.ApiWorkingContextLimit=Math.Max(1,appPreferences.ApiWorkingContextLimit);
        server.GgufWorkingContextLimit=Math.Max(1,appPreferences.GgufWorkingContextLimit);if(!string.IsNullOrWhiteSpace(appPreferences.DevelopmentWorkspacePath))laboratoryWorkspace.SetRootPath(appPreferences.DevelopmentWorkspacePath);laboratoryWorkspace.RestrictToWorkspace=appPreferences.LaboratoryRestrictToWorkspace;laboratory=new LaboratoryAgent(server,laboratoryWorkspace){InteractionPolicy=interactionPolicy,ExecutionOptions=appPreferences.AgentExecution??new(),Enabled=appPreferences.LaboratoryToolsEnabled,FullAccessEnabled=appPreferences.LaboratoryFullAccessEnabled,ExecutionApprovalAsync=ConfirmLaboratoryExecutionAsync};LlamaServer.PreparationTimeoutSeconds=laboratory.ExecutionOptions.PreparationTimeoutSeconds;
        laboratory.Modules=appPreferences.AgentModules??new();
        laboratory.InstructionTemplates=appPreferences.InstructionTemplates;

        laboratory.IntermediateText+=(iteration,text)=>Dispatcher.Invoke(()=>{
            if(laboratoryChat==null)return;
            var activity=new ChatMessage("activity",text){AgentIteration=iteration,ModelKey=laboratoryIterationModelKey,ModelName=laboratoryIterationModelName};
            laboratoryChat.Messages.Add(activity);
            SaveChats();
            AddActivityMessage(activity);
        });EmbeddedLaboratory.SetCleanModeState(interactionPolicy.CleanMode,false);
        EmbeddedLaboratory.ToolsModeChanged+=LaboratoryToolsModeChanged;EmbeddedLaboratory.FullAccessChanged+=LaboratoryFullAccessChanged;EmbeddedLaboratory.MonitoringRequested+=ShowMonitoringPanel;EmbeddedLaboratory.LogsRequested+=ShowLogsPanel;EmbeddedLaboratory.WorkspacePathChanged+=path=>{try{laboratoryWorkspace.SetRootPath(path);appPreferences.DevelopmentWorkspacePath=path;SavePreferences();}catch(Exception error){LaboratoryDiagnostics.Log($"workspace change failed: {error}");}};EmbeddedLaboratory.WorkspaceRestrictionChanged+=restricted=>{laboratoryWorkspace.RestrictToWorkspace=restricted;appPreferences.LaboratoryRestrictToWorkspace=restricted;SavePreferences();};EmbeddedLaboratory.JournalSplitChanged+=()=>{CaptureInternalLayout();RefreshSettingsSnapshot();};EmbeddedLaboratory.Initialize(laboratory);
        EmbeddedLaboratory.ApplyStartupContext(null,appPreferences.StartupContextInspector);
        RestorePreferences();SetLoadedModel(null);ApplyLanguage();InitializeVoice();WindowPlacementSettings.AttachChromeMaximizeHook(this);windowPlacement.Apply(this);lastNonMinimizedState=windowPlacement.Maximized?WindowState.Maximized:WindowState.Normal;InitializeChats();SetActivityStatus(AppText.StatusNoModel);SetEngineStatus(AppText.EngineNotLoaded);settingsSnapshotTimer.Interval=TimeSpan.FromMilliseconds(400);settingsSnapshotTimer.Tick+=SettingsSnapshotTimer_Tick;SizeChanged+=LayoutChanged;LocationChanged+=(_,_)=>QueueSettingsSnapshotRefresh();Loaded+=(_,_)=>{RestoreInternalLayout();StartStatus();};Loaded+=MainWindow_Loaded;SourceInitialized+=(_,_)=>SetDarkTitleBar();StateChanged+=Window_StateChanged;tray=new Forms.NotifyIcon{Icon=new Icon(Path.Combine(AppContext.BaseDirectory,"Assets","OrfenIcon.ico")),Text=CoreEdition.IsEnabled?"Orfen Core":"Orfen",Visible=true};tray.DoubleClick+=(_,_)=>RestoreFromTray();InitializeVoiceEvents();server.StatusChanged+=(_,s)=>Dispatcher.Invoke(()=>SetEngineStatus(s));RefreshSettingsSnapshot();}
    TextBlock? apiTokenSummary;
    void LanguageToggle_Click(object sender,RoutedEventArgs e)
    {
        appPreferences.Language=AppText.IsEnglish?"ru":"en";
        AppText.Language=appPreferences.Language;
        SavePreferences();
        ApplyLanguage();
    }
    void ApplyLanguage()
    {
        LanguageToggleButton.Content=AppText.IsEnglish?"RU":"EN";
        LanguageToggleButton.ToolTip=AppText.IsEnglish?"Переключить на русский":"Switch to English";

        ModelSettingsButton.ToolTip=AppText.Pick("Настройки","Settings");
        System.Windows.Automation.AutomationProperties.SetName(ModelSettingsButton,ModelSettingsButton.ToolTip.ToString());
        LocalizeVoice();
        foreach(var chat in chatStore.Chats)chat.RefreshDisplayTitle();
        NewChatButton.Content=AppText.Pick("Новый чат","New chat");
        ConfigureChatInstructionMenu();
        var sidebarVisible=ChatSidebar.Visibility==Visibility.Visible;
        ChatSidebarToggle.ToolTip=sidebarVisible?AppText.Pick("Скрыть список чатов","Hide chat list"):AppText.Pick("Показать список чатов","Show chat list");
        UpdateHistoryLabel();
        LocalizeVoice();
        StopButton.Content=AppText.Pick("Остановить ответ","Stop response");
        CopyChatButton.Content=AppText.Pick("⧉  Копировать чат","⧉  Copy chat");
        CopyChatButton.ToolTip=AppText.Pick("Копировать весь чат","Copy entire chat");
        SendButton.Content=(gen!=null&&laboratorySupplements!=null)?AppText.Pick("Дополнить задание","Add note"):AppText.Pick("Отправить","Send");

        RefreshRecipients();
        UpdateModelSourceUi();
        UpdateModelSourceUi();
        var displayPath=ResolveModelExecutionPlan().Targets.FirstOrDefault()?.Path??cloudLoadedPath??localLoadedPath;
        var modelName=displayPath!=null?ModelIdentity.FromPath(displayPath).Name:AppText.DefaultModelLabel;
        laboratory.CurrentModelName=modelName;
        EmbeddedLaboratory.ModelTitle=displayPath!=null?modelName:AppText.NotLoaded;
        EmbeddedLaboratory.ApplyLanguage();
        if(currentChat!=null&&gen==null)RenderCurrentChat();
        if(gen==null&&!VoiceConversation&&!PlaybackActive)SetActivityStatus(IdleStatus());
        else SetActivityStatus(AppText.TranslateStatus(ActivityStatus.Text));
        if(localLoadedPath==null&&cloudLoadedPath==null)SetEngineStatus(AppText.EngineNotLoaded);
        UpdateModelSourceUi();
        LocalizeWorkspace();
        UpdateWorkspace();
    }
    async Task<bool> ConfirmLaboratoryExecutionAsync(LaboratoryExecutionRequest request,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var mode=request.Visible?AppText.Pick("Видимый запуск, потоки не перехватываются.","Visible launch, streams are not captured."):AppText.Pick("Скрытый запуск.","Hidden launch.");
        return await Dispatcher.InvokeAsync(()=>OrfenDialog.Confirm(this,AppText.Pick("Подтверждение запуска","Execution confirmation"),AppText.Pick("Модель запрашивает запуск программы","The model requests to run a program"),AppText.Pick($"Команда:\n{request.DisplayCommand}\n\nРабочий каталог:\n{request.WorkingDirectory}\n\n{mode}\nОграничение времени скрытого запуска: {request.TimeoutSeconds} с\n\nЗапущенный код работает с обычными правами пользователя Windows и не изолирован полноценной песочницей.",$"Command:\n{request.DisplayCommand}\n\nWorking directory:\n{request.WorkingDirectory}\n\n{mode}\nHidden launch timeout: {request.TimeoutSeconds} s\n\nExecuted code runs with standard Windows user permissions and is not fully sandboxed."),AppText.Pick("Запустить","Run"),AppText.Pick("Отмена","Cancel"),OrfenDialogKind.Warning));
    }
    void RestorePreferences()
    {
        ConfigureComposerLayout();ConfigureChatInstructionMenu();ConfigureModelSources();
        laboratory.StatusChanged+=(_,status)=>Dispatcher.Invoke(()=>SetActivityStatus(status));
        HistoryCheck.IsChecked=appPreferences.HistoryEnabled;
        if(!string.IsNullOrWhiteSpace(appPreferences.LastModelPath)&&File.Exists(appPreferences.LastModelPath))
        {selectedModelPath=appPreferences.LastModelPath;ModelSettingsButton.IsEnabled=true;}
        SetVoiceReady(false);suppressPreferenceSave=false;
        if(participantStateNeedsSave){participantStateNeedsSave=false;SavePreferences();}
    }
    string? RuntimeReference(ModelParticipantSettings participant)=>string.Equals(participant.SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase)
        ?server.CloudModelReference(participant.ParticipantId)
        :string.Equals(participant.ParticipantId,ModelParticipantCatalog.LocalParticipantId,StringComparison.OrdinalIgnoreCase)&&server.IsLocalReady?localLoadedPath:null;
    string? SelectedReference(string source)
    {
        if(source==ModelSourceKind.OpenAiApi)
        {
            var model=SelectedOpenAiModel();
            return string.IsNullOrWhiteSpace(model)?server.CloudModelReference(selectedApiParticipantId):"openai:"+model;
        }
        return selectedModelPath??localLoadedPath;
    }
    bool ParticipantReady(string participantId)
    {
        var participant=ModelParticipantCatalog.Find(appPreferences.Participants,participantId);
        if(participant==null)return false;
        string? runtime=RuntimeReference(participant);
        return runtime!=null&&ModelParticipantCatalog.ReferenceMatchesRuntime(participant.SourceKind,participant.ModelReference,runtime);
    }
    void SetParticipantActive(string participantId,bool active)
    {
        int index=appPreferences.Participants.FindIndex(x=>string.Equals(x.ParticipantId,participantId,StringComparison.OrdinalIgnoreCase));
        if(index<0||active&&!ParticipantReady(participantId))return;
        if(appPreferences.Participants[index].IsActive==active)return;
        appPreferences.Participants[index]=appPreferences.Participants[index] with{IsActive=active};
        if(!suppressPreferenceSave)SavePreferences();
    }
    bool RefreshRecipients()
    {
        if(LocalParticipation==null)return false;
        bool changed=false;
        if(localLoadedPath!=null&&!server.IsLocalReady){localLoadedPath=null;changed=true;}
        foreach(var participant in appPreferences.Participants.ToArray())
        {
            if(participant.IsActive&&!ParticipantReady(participant.ParticipantId))
            {
                int index=appPreferences.Participants.FindIndex(x=>string.Equals(x.ParticipantId,participant.ParticipantId,StringComparison.OrdinalIgnoreCase));
                if(index>=0)appPreferences.Participants[index]=participant with{IsActive=false};
                changed=true;
            }
        }
        if(changed)
        {
            if(suppressPreferenceSave)participantStateNeedsSave=true;
            else SavePreferences();
        }
        updatingRecipients=true;
        try
        {
            bool local=ModelParticipantCatalog.Find(appPreferences.Participants,ModelParticipantCatalog.LocalParticipantId)?.IsActive==true;
            LocalParticipation.IsChecked=local;
            bool available=!powerBusy&&gen==null&&!VoiceConversation&&!settingsVisible&&!cpuCalibrationUiBusy&&!server.IsCpuCalibrationActive;
            LocalParticipation.IsEnabled=available&&ParticipantReady(ModelParticipantCatalog.LocalParticipantId);
            UpdateParticipantRows();
            UpdateParticipationStyle();
        }
        finally{updatingRecipients=false;}
        RefreshInteractionParticipants();
        return changed;
    }
    void Participation_Click(object sender,RoutedEventArgs e)
    {
        if(updatingRecipients||powerBusy||gen!=null||VoiceConversation||cpuCalibrationUiBusy||server.IsCpuCalibrationActive){RefreshRecipients();return;}
        if(sender is not ToggleButton toggle)return;
        string participantId=toggle.Uid??ModelParticipantCatalog.LocalParticipantId;
        if(!string.Equals(participantId,ModelParticipantCatalog.LocalParticipantId,StringComparison.OrdinalIgnoreCase))selectedApiParticipantId=participantId;
        bool requested=toggle.IsChecked==true;
        if(requested&&!ParticipantReady(participantId)){RefreshRecipients();return;}
        SetParticipantActive(participantId,requested);
        var target=ResolveModelExecutionPlan().Targets.FirstOrDefault();
        if(target is not null)SelectModelTransport(target.Source==ModelSourceKind.OpenAiApi,target.ParticipantId);
        else SelectModelTransport(participantId!=ModelParticipantCatalog.LocalParticipantId,participantId);
        RefreshRecipients();SetLoadedModel(loadedModelPath);RefreshSend();
        var source=ModelParticipantCatalog.Find(appPreferences.Participants,participantId)?.SourceKind??ModelSourceKind.LocalGguf;
        var path=source==ModelSourceKind.OpenAiApi?server.CloudModelReference(participantId):localLoadedPath;
        if(path!=null)SetModelActivityStatus(source,path,requested?ModelActivityPhase.Ready:ModelActivityPhase.NotParticipating,participantId:participantId);
    }
    void ConfigureModelSources(){RefreshRecipients();ConfigureApiTokenSummary();UpdateModelSourceUi();}
    void ConfigureApiTokenSummary(){if(apiTokenSummary==null){apiTokenSummary=new TextBlock{Foreground=OrfenPalette.Get("TextBrush8E9DA4"),FontSize=UiTypography.Hint,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0),MaxWidth=182,TextTrimming=TextTrimming.CharacterEllipsis,Visibility=Visibility.Collapsed};apiTokenSummary.SetBinding(FrameworkElement.ToolTipProperty,new System.Windows.Data.Binding("Text"){Source=apiTokenSummary});ComposerLeftPanel.Children.Add(apiTokenSummary);}UpdateApiTokenSummary();}
    void UpdateApiTokenSummary(){if(apiTokenSummary==null)return;var summary=currentChat==null?null:ChatStatisticsFormatter.FormatConversationSummary(currentChat.Measurements);apiTokenSummary.Visibility=string.IsNullOrWhiteSpace(summary)?Visibility.Collapsed:Visibility.Visible;apiTokenSummary.Text=summary??string.Empty;}
    string? MessageTokenSummary(Guid messageId)=>currentChat==null?null:ChatStatisticsFormatter.FormatMessage(currentChat.Measurements.LastOrDefault(x=>x.MessageId==messageId));
    string? MessageTokenDetails(Guid messageId)=>currentChat==null?null:ChatStatisticsFormatter.FormatMessageDetails(currentChat.Measurements.LastOrDefault(x=>x.MessageId==messageId));
    bool IsOpenAiSource()=>powerCloud??(ResolveModelExecutionPlan().Targets.FirstOrDefault()?.Source==ModelSourceKind.OpenAiApi);
    void SelectModelTransport(bool cloud,string? participantId=null)
    {
        powerCloud=cloud;
        if(cloud)
        {
            if(!string.IsNullOrWhiteSpace(participantId))selectedApiParticipantId=participantId;
            server.SelectParticipant(selectedApiParticipantId,ModelSourceKind.OpenAiApi);
        }
        else server.SelectParticipant(ModelParticipantCatalog.LocalParticipantId,ModelSourceKind.LocalGguf);
    }
    string SelectedOpenAiModel()=>OpenAiModelFor(selectedApiParticipantId);
    void SaveOpenAiModelId()
    {
        var model=SelectedOpenAiModel();
        appPreferences.SetOpenAiModelReference(selectedApiParticipantId,model);
        if(!suppressPreferenceSave)SavePreferences();
        RefreshInteractionParticipants();
        UpdateModelSourceUi();
    }
    void UpdateModelSourceUi()
    {
        if(ModelSelectionPanel==null)return;
        LocalModelLabel.Text=AppText.Pick("Чат","Chat");
        bool available=!powerBusy&&gen==null&&!VoiceConversation&&!settingsVisible&&!cpuCalibrationUiBusy&&!server.IsCpuCalibrationActive;
        SetModelPowerState(localLoadedPath!=null,available&&(localLoadedPath!=null||selectedModelPath!=null));
        ModelSelectionPanel.IsEnabled=available;
        RefreshRecipients();
        LocalParticipation.IsEnabled=available&&ParticipantReady(ModelParticipantCatalog.LocalParticipantId);
        bool chatReady=ResolveModelExecutionPlan().IsReady;
        PromptBox.IsEnabled=!powerBusy&&!cpuCalibrationUiBusy&&!server.IsCpuCalibrationActive&&(chatReady||(gen!=null&&laboratorySupplements!=null));
        SetVoiceReady(chatReady&&!powerBusy&&!cpuCalibrationUiBusy&&!server.IsCpuCalibrationActive);
        UpdateModelSelectionPanel();
        UpdateModelOrderUi();RefreshSend();
    }
    void ChatList_RightClick(object sender,MouseButtonEventArgs e)
    {
        if(ItemsControl.ContainerFromElement(ChatList,e.OriginalSource as DependencyObject) is ListBoxItem item)
            ChatList.SelectedItem=item.DataContext;
        else e.Handled=true;
    }
    void ConfigureChatInstructionMenu()
    {
        var menu=new System.Windows.Controls.ContextMenu();
        var rename=new System.Windows.Controls.MenuItem{Header=AppText.Pick("Переименовать","Rename")};
        var delete=new System.Windows.Controls.MenuItem{Header=AppText.Pick("Удалить","Delete")};
        rename.Click+=RenameChat_Click;delete.Click+=DeleteChat_Click;
        menu.Items.Add(rename);menu.Items.Add(delete);menu.Items.Add(new System.Windows.Controls.Separator());
        var copy=new System.Windows.Controls.MenuItem{Header=AppText.Pick("Копировать чат","Copy chat")};
        copy.Click+=CopyConversation_Click;menu.Items.Add(copy);
        AddConversationActions(menu);
        menu.Opened+=(_,_)=>{rename.IsEnabled=delete.IsEnabled=ChatList.SelectedItem!=null&&ChatList.IsEnabled;copy.IsEnabled=CopyChatButton.IsEnabled;};
        ChatList.ContextMenu=menu;
    }
    void ConfigureComposerLayout(){PromptBox.MinHeight=64;PromptBox.MaxHeight=64;PromptBox.TextChanged+=(_,_)=>RefreshSend();SendButton.Height=64;SendButton.MinWidth=0;SendButton.VerticalAlignment=VerticalAlignment.Bottom;}
    void RestoreInternalLayout()
    {
        double ratio=double.IsFinite(windowPlacement.MainSplitRatio)?Math.Clamp(windowPlacement.MainSplitRatio,0.3,0.7):0.55;
        ChatContentColumn.Width=new GridLength(ratio,GridUnitType.Star);
        LaboratoryContentColumn.Width=new GridLength(1-ratio,GridUnitType.Star);
        EmbeddedLaboratory.JournalSplitRatio=windowPlacement.JournalSplitRatio;
        UpdateWorkspace();
    }
    void CaptureInternalLayout()
    {
        windowPlacement.JournalSplitRatio=EmbeddedLaboratory.JournalSplitRatio;
    }
    void ConversationBox_SizeChanged(object sender,SizeChangedEventArgs e)
    {
        var maxWidth=GetMessageCardMaxWidth();
        foreach(var block in ConversationBox.Document.Blocks)
            if(block is BlockUIContainer container&&container.Child is Border card)
                {card.MaxWidth=maxWidth;if(card.Child is Grid grid)foreach(var body in grid.Children.OfType<ChatMessageBody>())body.MaxWidth=Math.Max(120,maxWidth-20);}
    }
    double GetMessageCardMaxWidth()
    {
        var available=ConversationBox.ViewportWidth>0?ConversationBox.ViewportWidth:ConversationBox.ActualWidth;
        return available<=0?680:Math.Max(220,Math.Min(680,available-24));
    }
    void SavePreferences(){try{appPreferences.Save();}catch(Exception ex){AppDiagnostics.Log($"app preferences save failed: {ex.Message}");}RefreshSettingsSnapshot();}
    void RefreshSettingsSnapshot()
    {
        try
        {
            CaptureWindowSettingsForSnapshot();
            var sections=SettingsSnapshot.CreateSections(appPreferences,modelProfiles,windowPlacement,chatStore.SystemInstructions);
            var document=SettingsSnapshot.CreateDocument(sections,DateTimeOffset.UtcNow);
            SettingsSnapshot.TryWrite(SettingsSnapshot.FilePath,document);
        }
        catch(Exception error)
        {
            try{AppDiagnostics.Log($"settings snapshot generation failed: {error.GetType().Name}");}catch{}
        }
    }
    void QueueSettingsSnapshotRefresh()
    {
        if(!IsLoaded||closing)return;
        settingsSnapshotTimer.Stop();
        settingsSnapshotTimer.Start();
    }
    void SettingsSnapshotTimer_Tick(object? sender,EventArgs e)
    {
        settingsSnapshotTimer.Stop();
        RefreshSettingsSnapshot();
    }
    void CaptureWindowSettingsForSnapshot()
    {
        if(!IsLoaded)return;
        var bounds=WindowState==WindowState.Normal?new Rect(Left,Top,ActualWidth,ActualHeight):RestoreBounds;
        if(bounds.Width>0&&bounds.Height>0&&double.IsFinite(bounds.Left)&&double.IsFinite(bounds.Top)&&double.IsFinite(bounds.Width)&&double.IsFinite(bounds.Height))
        {windowPlacement.Left=bounds.Left;windowPlacement.Top=bounds.Top;windowPlacement.Width=bounds.Width;windowPlacement.Height=bounds.Height;}
        windowPlacement.Maximized=WindowState==WindowState.Minimized?lastNonMinimizedState==WindowState.Maximized:WindowState==WindowState.Maximized;
        double splitTotal=ChatContentColumn.ActualWidth+LaboratoryContentColumn.ActualWidth;
        if(!compact&&splitTotal>0)windowPlacement.MainSplitRatio=ChatContentColumn.ActualWidth/splitTotal;
        if(EmbeddedLaboratory.ActualHeight>0)CaptureInternalLayout();
    }
    void UpdateHistoryLabel(){bool enabled=HistoryCheck.IsChecked==true;HistoryCheck.Content=enabled?AppText.Pick("История чата включена","Chat history on"):AppText.Pick("История чата отключена","Chat history off");HistoryCheck.Tag=OrfenPalette.Get("NeutralActiveBrush");}
    void ModePreference_Changed(object sender,RoutedEventArgs e){UpdateHistoryLabel();if(suppressPreferenceSave)return;appPreferences.HistoryEnabled=HistoryCheck.IsChecked==true;SavePreferences();}
    async void MainWindow_Loaded(object sender,RoutedEventArgs e)
    {
        Loaded-=MainWindow_Loaded;
        if(OrfenData.IsPortable)
        {
            var startupProfile=string.IsNullOrWhiteSpace(selectedModelPath)?null:modelProfiles.Get(selectedModelPath);
            var verification=new{portableRoot=OrfenData.LocalRoot,selectedModel=selectedModelPath,modelExists=File.Exists(selectedModelPath),
                contextMode=EmbeddedLaboratory.CurrentContextMode,inspector=ContextInspector.Enabled,
                workspace=laboratoryWorkspace.RootPath,
                tools=laboratory.Enabled,fullAccess=laboratory.FullAccessEnabled,restricted=laboratoryWorkspace.RestrictToWorkspace,profile=startupProfile};
            var dir=Path.Combine(OrfenData.ProfileRoot);Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir,"startup-verification.json"),System.Text.Json.JsonSerializer.Serialize(verification,new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
            return;
        }
        CheckVoiceRuntime();var recovered=await server.TryAttachExistingAsync();if(recovered==null)return;
        selectedModelPath=recovered;localLoadedPath=recovered;var profile=modelProfiles.Get(recovered);server.UpdateLocalGenerationSettings(profile);
        appPreferences.LastModelPath=recovered;SetParticipantActive(ModelParticipantCatalog.LocalParticipantId,true);
        SetLoadedModel(recovered);RefreshSend();ShowRecoveredModelWarning(recovered);
    }
    void SetLoadedModel(string? path)
    {
        RefreshRecipients();
        var plan=ResolveModelExecutionPlan();
        var displayPath=plan.Targets.FirstOrDefault()?.Path??cloudLoadedPath??localLoadedPath;
        bool loaded=displayPath!=null;
        bool chatReady=plan.IsReady;
        var modelName=loaded?ModelIdentity.FromPath(displayPath!).Name:AppText.DefaultModelLabel;
        laboratory.CurrentModelName=modelName;
        EmbeddedLaboratory.SetModelLoaded(cloudLoadedPath!=null||localLoadedPath!=null);
        PromptBox.IsEnabled=chatReady&&!powerBusy;
        PromptBox.BorderBrush=(System.Windows.Media.Brush)FindResource(chatReady?"BorderBrush4A4856":"BorderBrush24242D");
        EmbeddedLaboratory.ModelTitle=loaded?modelName:AppText.NotLoaded;
        UpdateModelSourceUi();SetVoiceReady(chatReady&&!powerBusy);UpdateLaboratoryVisualState();
        if(currentChat!=null&&gen==null)RenderCurrentChat();
        if(!VoiceConversation&&gen==null)SetActivityStatus(IdleStatus());
    }
    void UpdateContextStatus()
    {
        if(ContextStatusBadge==null)return;
        var path=localLoadedPath??selectedModelPath;
        if(IsOpenAiSource()||string.IsNullOrWhiteSpace(path))
        {
            ContextStatusBadge.Visibility=Visibility.Collapsed;
            return;
        }
        bool loaded=localLoadedPath!=null;
        var configured=modelProfiles.Get(path);
        var active=loaded?server.ActiveLocalProfile:null;
        bool automatic=active?.AutomaticContext??configured.AutomaticContext;
        string mode=automatic?AppText.Pick("Авто","Auto"):AppText.Pick("Вручную","Manual");
        ContextPlan? activePlan=loaded&&contextPlans.TryGetValue(Path.GetFullPath(path),out var savedPlan)?savedPlan:null;
        if(activePlan?.ExceedsBudget==true)mode+=activePlan.BudgetOverrideConfirmed
            ?AppText.Pick(" · превышение принято"," · over budget accepted")
            :AppText.Pick(" · вне бюджета"," · over budget");
        string size=loaded?server.ContextSize.ToString("N0"):
            automatic?AppText.Pick("при загрузке","on load"):configured.ContextSize.ToString("N0");
        bool pending=active!=null&&(active.AutomaticContext!=configured.AutomaticContext ||
            (configured.AutomaticContext?active.MemoryPolicy!=configured.MemoryPolicy:server.ContextSize!=configured.ContextSize));
        ContextStatusText.Text=AppText.Pick("Контекст","Context")+": "+mode+" · "+size+(pending?" *":"");
        string detail=loaded?AppText.Pick("Размер загруженного контекста","Loaded context size"):
            AppText.Pick("Настройки выбранной модели","Selected model settings");
        if(activePlan!=null)detail+="\n"+activePlan.Describe();
        if(pending)detail+="\n"+AppText.Pick("Изменения вступят в силу после перезагрузки модели.","Changes apply after reloading the model.");
        ContextStatusBadge.ToolTip=detail;
        ContextStatusBadge.Visibility=Visibility.Visible;
    }
    void UpdateLaboratoryVisualState(){ChatAreaBorder.BorderBrush=OrfenPalette.Get("BorderBrush2B2A34");ChatAreaBorder.BorderThickness=new Thickness(0);EmbeddedLaboratory.SetToolsActive(laboratory.Enabled);}
    void LaboratoryToolsModeChanged(bool enabled){laboratory.Enabled=enabled;appPreferences.LaboratoryToolsEnabled=enabled;if(!suppressPreferenceSave)SavePreferences();UpdateLaboratoryVisualState();if(gen==null&&!VoiceConversation&&!PlaybackActive)SetActivityStatus(IdleStatus());}
    void LaboratoryFullAccessChanged(bool enabled){laboratory.FullAccessEnabled=enabled;appPreferences.LaboratoryFullAccessEnabled=enabled;if(!suppressPreferenceSave)SavePreferences();}
    void UpdateModelSelectionPanel()
    {
        var path=selectedModelPath??localLoadedPath;
        ModelSelectionPanel.Uid=string.IsNullOrWhiteSpace(path)?AppText.Pick("Выбрать локальную модель","Select local model"):Path.GetFileNameWithoutExtension(path);
        ModelSelectionPanel.ToolTip=path;
        bool localConnected=localLoadedPath!=null&&string.Equals(path,localLoadedPath,StringComparison.OrdinalIgnoreCase);
        bool localParticipates=LocalParticipation.IsChecked==true;
        ModelSelectionPanel.Foreground=OrfenPalette.Get(localConnected?"ModelLocalTextBrush":"ModelMutedTextBrush");
        ModelSelectionPanel.BorderBrush=OrfenPalette.Get(!localConnected?"TextBrush686868":localParticipates?"ModelLocalBorderBrush":"ModelLocalStandbyBorderBrush");
        UpdateLocalPickerDisplayText();
        if(!ModelSelectionPanel.IsDropDownOpen)RebuildLocalPicker();
        UpdateContextStatus();
    }
    void SetModelPowerState(bool loaded,bool enabled=true)
    {
        LoadButton.ClearValue(BackgroundProperty);LoadButton.ClearValue(ForegroundProperty);
        LoadButton.Content=loaded?AppText.Pick("Выгрузить","Unload"):AppText.Pick("Загрузить","Load");
        LoadButton.Style=(Style)FindResource(loaded?"UnloadModelButtonStyle":"LoadModelButtonStyle");
        LoadButton.IsEnabled=enabled;
    }
    void InitializeChats(){if(chatStore.Chats.Count==0)chatStore.Chats.Add(new());currentChat=chatStore.Chats.FirstOrDefault(x=>x.Id==chatStore.CurrentChatId)??chatStore.Chats[0];chatStore.CurrentChatId=currentChat.Id;RefreshChatList();RenderCurrentChat();ChatStorage.Save(chatStore);}
    void RefreshChatList(){loadingChats=true;ChatList.ItemsSource=null;ChatList.ItemsSource=chatStore.Chats;ChatList.SelectedItem=currentChat;loadingChats=false;}

    void RenderCurrentChat(){EmbeddedLaboratory.SetCurrentChatTitle(currentChat.Title,currentChat.Id);var changedChat=BeginChatRender(currentChat.Id);var scrollOffset=ChatScrollOffset();ConversationBox.Document.Blocks.Clear();messageCards.Clear();cardForBody.Clear();bodyIds.Clear();foreach(var message in currentChat.Messages){if(message.role=="activity"){AddActivityMessage(message);continue;}var fromUser=message.role=="user";AddParticipantMessage(fromUser?AppText.UserSender:ChatAttribution.Label(message),message.content,fromUser?"#B7D987":"",fromUser,MessageTokenSummary(message.Id),message.Id,message.ModelKey,message.ParticipantId,message.ParticipantDisplayName);}UpdateCopyChatAvailability();UpdateApiTokenSummary();QueueChatScroll(changedChat?null:scrollOffset);}
    void UpdateCopyChatAvailability()=>CopyChatButton.IsEnabled=currentChat!=null&&currentChat.Messages.Count>0;
    void SaveChats(){var scrollOffset=!followChat?ChatScrollOffset():(double?)null;currentChat.UpdatedAt=DateTime.Now;chatStore.CurrentChatId=currentChat.Id;ChatStorage.Save(chatStore);if(modelText?.Tag is TextBlock tokenInfo&&currentChat.Messages.LastOrDefault(x=>x.role=="assistant") is { } latest){tokenInfo.Text=MessageTokenSummary(latest.Id)??string.Empty;tokenInfo.ToolTip=MessageTokenDetails(latest.Id);}UpdateApiTokenSummary();if(scrollOffset.HasValue)QueueChatScroll(scrollOffset);}
    void SetChatControls(bool enabled){if(!enabled){LoadButton.IsEnabled=false;LocalParticipation.IsEnabled=ModelSelectionPanel.IsEnabled=false;foreach(var row in apiParticipantRows.Values){row.Power.IsEnabled=row.Participation.IsEnabled=row.Model.IsEnabled=row.Remove.IsEnabled=row.Up.IsEnabled=row.Down.IsEnabled=false;}AddApiParticipantButton.IsEnabled=false;}else UpdateModelSourceUi();HistoryCheck.IsEnabled=enabled&&!cpuCalibrationUiBusy;ChatList.IsEnabled=enabled&&!cpuCalibrationUiBusy;EmbeddedLaboratory.SetBusy(!enabled||cpuCalibrationUiBusy,laboratorySupplements!=null);CompactMode.IsEnabled=Access.IsEnabled=Folder.IsEnabled=enabled&&!cpuCalibrationUiBusy;ChatList.IsHitTestVisible=enabled&&!cpuCalibrationUiBusy;NewChatButton.IsEnabled=enabled&&!cpuCalibrationUiBusy;ModelSettingsButton.IsEnabled=enabled&&!powerBusy&&!cpuCalibrationUiBusy&&!server.IsCpuCalibrationActive;UpdateVoiceControls();}
    void UpdateGenerationExclusiveControls(){var generating=gen!=null;EmbeddedLaboratory.SetCleanModeState(interactionPolicy.CleanMode,generating||VoiceConversation);EmbeddedLaboratory.SetBusy(generating||VoiceConversation,laboratorySupplements!=null&&generating);UpdateModelSourceUi();UpdateVoiceControls();}
    void CopyConversation_Click(object s,RoutedEventArgs e){CopyToClipboard(ChatMessageActions.FormatConversation(currentChat,gen!=null?modelText?.Text:null,modelText?.AuthorLabel));}
    void CopyToClipboard(string text){if(string.IsNullOrWhiteSpace(text))return;try{System.Windows.Clipboard.SetText(text);}catch(Exception ex){OrfenDialog.Show(this,AppText.Pick("Ошибка","Error"),AppText.Pick("Не удалось скопировать текст","Failed to copy text"),ex.Message,OrfenDialogKind.Error);}}
    void ChatList_SelectionChanged(object s,SelectionChangedEventArgs e){if(loadingChats)return;if(gen!=null||VoiceConversation){RefreshChatList();return;}if(ChatList.SelectedItem is ChatSession selected&&selected.Id!=currentChat.Id){currentChat=selected;chatStore.CurrentChatId=selected.Id;RenderCurrentChat();ChatStorage.Save(chatStore);}}

    void NewChat_Click(object s,RoutedEventArgs e){if(gen!=null||VoiceConversation)return;currentChat=new();chatStore.Chats.Insert(0,currentChat);SaveChats();RefreshChatList();RenderCurrentChat();}
    void RenameChat_Click(object s,RoutedEventArgs e){if(gen!=null||VoiceConversation)return;var name=PromptText(AppText.Pick("Переименовать чат","Rename chat"),AppText.Pick("Название чата","Chat name"),currentChat.DisplayTitle);if(name==null)return;name=name.Trim();if(name.Length==0)return;currentChat.Title=name;EmbeddedLaboratory.SetCurrentChatTitle(currentChat.Title,currentChat.Id,true);SaveChats();RefreshChatList();}
    void DeleteChat_Click(object s,RoutedEventArgs e){if(gen!=null||VoiceConversation)return;if(!ShowDeleteConfirmation(AppText.Pick($"Удалить чат «{currentChat.Title}»?",$"Delete chat \"{currentChat.Title}\"?")))return;server.ForgetHistoryWindows(currentChat.Id);chatStore.Chats.Remove(currentChat);if(chatStore.Chats.Count==0)chatStore.Chats.Add(new());currentChat=chatStore.Chats[0];SaveChats();RefreshChatList();RenderCurrentChat();}
    bool ShowDeleteConfirmation(string message)
    {
        var dialog=new Window{Title=AppText.Pick("Orfen — Удаление чата","Orfen — Delete chat"),Owner=this,Width=430,Height=190,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=OrfenPalette.Get("SurfaceBrush17171E"),Foreground=OrfenPalette.Get("TextBrushC8C8C8"),ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(dialog,"delete-chat");
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=UiLayout.HeaderRow});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        var titleBar=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTitleBarStyle"),Background=OrfenPalette.Get("SurfaceBrush111116"),BorderBrush=OrfenPalette.Get("BorderBrush2A2935"),BorderThickness=new Thickness(0,0,0,1),Padding=UiLayout.HeaderPadding};
        var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        titleGrid.Children.Add(new TextBlock{Text="Orfen",FontSize=UiTypography.AuxiliaryTitle,FontWeight=UiTypography.Strong,Foreground=OrfenPalette.Get("NeutralHeadingBrush"),VerticalAlignment=VerticalAlignment.Center});
        var close=new System.Windows.Controls.Button{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenCloseButtonStyle"),Content="×",Width=UiLayout.CloseWidth,MinWidth=UiLayout.CloseWidth,Height=UiLayout.CloseHeight,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0)};close.Click+=(_,_)=>dialog.DialogResult=false;Grid.SetColumn(close,1);titleGrid.Children.Add(close);titleBar.Child=titleGrid;titleBar.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState==MouseButtonState.Pressed)dialog.DragMove();};root.Children.Add(titleBar);
        var content=new Grid{Margin=UiLayout.DialogPadding};content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetRow(content,1);root.Children.Add(content);
        var heading=new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSectionTitleStyle"),Text=AppText.Pick("Удаление чата","Delete chat"),FontSize=UiTypography.Body,FontWeight=UiTypography.Emphasis,Foreground=OrfenPalette.Get("TextBrushD0A0A4"),Margin=new Thickness(0,0,0,8)};content.Children.Add(heading);
        var description=new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,Foreground=OrfenPalette.Get("TextBrushBEBEBE"),FontSize=UiTypography.Label};Grid.SetRow(description,1);content.Children.Add(description);
        var buttons=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        var cancel=new System.Windows.Controls.Button{Content=AppText.Pick("Отмена","Cancel"),MinWidth=90,Style=(Style)FindResource("QuietButton")};var delete=new System.Windows.Controls.Button{Content=AppText.Pick("Удалить","Delete"),MinWidth=90,Margin=new Thickness(8,0,0,0),Style=(Style)FindResource("DestructiveQuietButton"),Background=OrfenPalette.Get("SurfaceBrush271A1C"),BorderBrush=OrfenPalette.Get("BorderBrush6E3E43"),Foreground=OrfenPalette.Get("TextBrushD0A0A4")};
        cancel.Click+=(_,_)=>dialog.DialogResult=false;delete.Click+=(_,_)=>dialog.DialogResult=true;buttons.Children.Add(cancel);buttons.Children.Add(delete);Grid.SetRow(buttons,2);content.Children.Add(buttons);dialog.Content=root;
        WindowPlacementSettings.FitWindowToMonitor(dialog,0.90,0.85);
        return dialog.ShowDialog()==true;
    }
    void ShowRecoveredModelWarning(string modelPath)
    {
        var dialog=new Window{Title=AppText.Pick("Orfen — Загруженная модель","Orfen — Loaded model"),Owner=this,Width=470,Height=205,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=OrfenPalette.Get("SurfaceBrush17171E"),Foreground=OrfenPalette.Get("TextBrushC8C8C8"),ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(dialog,"loaded-model");
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=UiLayout.HeaderRow});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});var titleBar=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTitleBarStyle"),Background=OrfenPalette.Get("SurfaceBrush111116"),BorderBrush=OrfenPalette.Get("BorderBrush2A2935"),BorderThickness=new Thickness(0,0,0,1),Padding=UiLayout.HeaderPadding};var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});titleGrid.Children.Add(new TextBlock{Text="Orfen",FontSize=UiTypography.AuxiliaryTitle,FontWeight=UiTypography.Strong,Foreground=OrfenPalette.Get("NeutralHeadingBrush"),VerticalAlignment=VerticalAlignment.Center});var close=new System.Windows.Controls.Button{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenCloseButtonStyle"),Content="×",Width=UiLayout.CloseWidth,MinWidth=UiLayout.CloseWidth,Height=UiLayout.CloseHeight,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0)};close.Click+=(_,_)=>dialog.Close();Grid.SetColumn(close,1);titleGrid.Children.Add(close);titleBar.Child=titleGrid;titleBar.MouseLeftButtonDown+=(_,args)=>{if(args.ButtonState==MouseButtonState.Pressed)dialog.DragMove();};root.Children.Add(titleBar);
        var content=new Grid{Margin=UiLayout.DialogPadding};content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetRow(content,1);root.Children.Add(content);content.Children.Add(new TextBlock{Text=AppText.Pick("Обнаружена загруженная модель","Running model detected"),FontSize=UiTypography.Body,FontWeight=UiTypography.Emphasis,Foreground=OrfenPalette.Get("TextBrushD6BF75"),Margin=new Thickness(0,0,0,8)});var description=new TextBlock{Text=AppText.Pick($"После предыдущего сбоя остался собственный процесс модели «{Path.GetFileNameWithoutExtension(modelPath)}». Orfen восстановил подключение и не запускал второй экземпляр.",$"A previously launched process for \"{Path.GetFileNameWithoutExtension(modelPath)}\" is still running. Orfen reconnected without starting a second instance."),TextWrapping=TextWrapping.Wrap,Foreground=OrfenPalette.Get("TextBrushBEBEBE"),FontSize=UiTypography.Label};Grid.SetRow(description,1);content.Children.Add(description);var ok=new System.Windows.Controls.Button{Content=AppText.Pick("Понятно","OK"),MinWidth=95,HorizontalAlignment=System.Windows.HorizontalAlignment.Right,Style=(Style)FindResource("QuietButton")};ok.Click+=(_,_)=>dialog.Close();Grid.SetRow(ok,2);content.Children.Add(ok);dialog.Content=root;WindowPlacementSettings.FitWindowToMonitor(dialog,0.90,0.85);dialog.ShowDialog();
    }
    internal ResourceDictionary CreateDialogResources()
    {
        var resources=new ResourceDictionary();
        resources.MergedDictionaries.Add(Resources);
        resources.MergedDictionaries.Add(CreateDarkComboStyles());
        return resources;
    }
    internal static ResourceDictionary CreateDarkComboStyles()=>OrfenAuxiliaryTheme.CreateInputResources();
    string? PromptText(string title,string label,string initial)
    {
        var dialog=new Window{Title=title,Owner=this,Width=420,Height=210,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=OrfenPalette.Get("SurfaceBrush17171E"),Foreground=OrfenPalette.Get("TextBrushC8C8C8"),ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(dialog,"prompt-text");
        var root=new Grid{Margin=new Thickness(12)};root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});var caption=new TextBlock{Text=label,Margin=new Thickness(0,0,0,6)};root.Children.Add(caption);var input=new System.Windows.Controls.TextBox{Text=initial};Grid.SetRow(input,1);root.Children.Add(input);var buttons=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};var cancel=new System.Windows.Controls.Button{Content=AppText.Pick("Отмена","Cancel"),MinWidth=80};var ok=new System.Windows.Controls.Button{Content=AppText.Pick("Сохранить","Save"),MinWidth=90,Margin=new Thickness(8,0,0,0)};cancel.Click+=(_,_)=>dialog.DialogResult=false;ok.Click+=(_,_)=>dialog.DialogResult=true;buttons.Children.Add(cancel);buttons.Children.Add(ok);Grid.SetRow(buttons,2);root.Children.Add(buttons);dialog.Content=root;OrfenAuxiliaryTheme.Apply(dialog);dialog.Loaded+=(_,_)=>{input.Focus();input.SelectAll();};WindowPlacementSettings.FitWindowToMonitor(dialog,0.90,0.85);return dialog.ShowDialog()==true?input.Text:null;
    }
    void Browse_Click(object s,RoutedEventArgs e)
    {
        if(cpuCalibrationUiBusy||server.IsCpuCalibrationActive)return;
        var d=new Microsoft.Win32.OpenFileDialog{Filter="GGUF (*.gguf)|*.gguf|All files|*.*"};
        if(d.ShowDialog(this)==true){selectedModelPath=d.FileName;appPreferences.LastModelPath=d.FileName;SavePreferences();}
        UpdateModelSourceUi();
    }
    ContextPanelInfo ReadContextPanelInfo(bool local,ModelPanelInfo model,ModelProfile? configured)
    {
        string unknown=AppText.Pick("Не определено","Unknown");
        bool loaded=loadedModelPath!=null;
        var active=local&&loaded?server.ActiveLocalProfile:null;
        var cloudCapabilities=OpenAiModelContextCatalog.Resolve(local?null:SelectedOpenAiModel());
        string maximum=local?model.MaximumContext:cloudCapabilities.MaximumContext?.ToString("N0")??unknown;
        string context=local
            ? loaded?server.ContextSize.ToString("N0")
                : configured==null?unknown
                : configured.AutomaticContext?AppText.Pick("При загрузке (авто)","On load (auto)"):configured.ContextSize.ToString("N0")
            : loaded?server.ContextSize.ToString("N0")+(cloudCapabilities.IsConfirmed?AppText.Pick(" · каталог OpenAI"," · OpenAI catalog"):AppText.Pick(" · оценка Orfen"," · Orfen estimate")):unknown;
        string generation=local
            ? (active??configured) is { } gp ? gp.MaxTokens==0?"Auto":gp.MaxTokens.ToString("N0") : unknown
            : AppText.Pick("Чат — по умолчанию API; агент задаёт свой лимит","Chat uses API default; agent sets its own limit");
        string source=local
            ? AppText.Pick("Максимум берётся из метаданных GGUF. При загрузке показан размер окна движка; до загрузки — сохранённая настройка. Лимит ответа берётся из профиля модели.",
                "Maximum comes from GGUF metadata. When loaded, the engine window is shown; before loading, the saved setting is shown. Response limit comes from the model profile.")
            : cloudCapabilities.IsConfirmed
                ? AppText.Pick("Окно взято из каталога характеристик OpenAI.", "Window from the OpenAI capabilities catalog.")
                : AppText.Pick("Модель отсутствует в каталоге. Рабочий предел 128 000 — оценка Orfen.",
                    "Model absent from the catalog. The 128,000 working limit is an Orfen estimate.");
        string history=local
            ? AppText.Pick("При включении обычный чат выбирает сообщения с конца в пределах контекста с резервом ответа. При выключении передаётся последнее сообщение пользователя. Инструкции добавляются отдельно.",
                "When enabled, chat selects recent messages within the context after reserving response space. When disabled, it sends the latest user message. Instructions are added separately.")
            : AppText.Pick("При включении обычный чат выбирает недавние сообщения с ограничением по размеру текста. При выключении передаётся последнее сообщение пользователя. Инструкции добавляются отдельно.",
                "When enabled, chat selects recent messages within a text-size limit. When disabled, it sends the latest user message. Instructions are added separately.");
        history+=AppText.Pick(" Лимит истории применяется к прошлым сообщениям; текущий запрос и активные вызовы агента учитываются отдельно.",
            " The history limit applies to past messages; the current request and active agent calls are counted separately.");
        return new(maximum,context,generation,source,HistoryCheck.IsChecked==true,history,
            chatStore.SystemInstructions,currentChat.Instructions);
}
    void ModelPower_Click(object s,RoutedEventArgs e){if(powerBusy||gen!=null||VoiceConversation||cpuCalibrationUiBusy||server.IsCpuCalibrationActive)return;powerParticipantId=ModelParticipantCatalog.LocalParticipantId;SelectModelTransport(false);SetPowerBusy(true);if(localLoadedPath==null)Load_Click(s,e);else Unload_Click(s,e);}
    async void Load_Click(object s,RoutedEventArgs e)
    {
        try
        {
            SetModelPowerState(false,false);
            LoadButton.Content=AppText.Pick("Загрузка…","Loading…");SetVoiceReady(false);
            var selected=selectedModelPath??string.Empty;
            var files=GgufModelFiles.Resolve(selected);
            var model=files.FirstPath;
            var profile=modelProfiles.Get(model);
            string executable=Environment.ProcessPath??System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName??"unknown";
            string profileRoot=OrfenData.ProfileRoot;
            AppDiagnostics.Log($"GGUF context preparation: executable={executable}, edition={OrfenData.Edition}, profile_root={profileRoot}");
            SetModelActivityStatus(ModelSourceKind.LocalGguf,model,ModelActivityPhase.PreparingContext,participantId:ModelParticipantCatalog.LocalParticipantId);
            SetEngineStatus(profile.AutomaticContext?AppText.Pick("Расчёт безопасного контекста…","Calculating safe context…"):AppText.Pick("Проверка памяти…","Checking memory…"));
            var plan=await ContextPlanner.CreateAsync(model,profile,AppContext.BaseDirectory);
            if(plan.AutomaticContext&&!plan.FitsBudget)
            {
                AppDiagnostics.Log($"GGUF automatic context rejected: model={Path.GetFileName(model)}, selection={plan.Selection}, selected_context={plan.ContextSize}, required_mib={plan.RequiredMiB}, budget_mib={plan.BudgetMiB}, available_mib={plan.AvailableMiB}");
                OrfenDialog.Show(this,AppText.Pick("Память модели","Model memory"),
                    AppText.Pick("Нет безопасного автоматического размера контекста","No safe automatic context size is available"),
                    AppText.Pick("Даже минимальный автоматический размер не помещается в безопасный бюджет. Освободите память или переключитесь в режим «Вручную», чтобы задать и отдельно подтвердить размер.",
                        "Even the minimum automatic size does not fit the safe budget. Free memory or switch to Manual to set and separately confirm a context size.")+"\n\n"+plan.Describe(),OrfenDialogKind.Warning);
                SetEngineStatus(AppText.Pick("Автозагрузка отменена: недостаточно памяти","Automatic loading cancelled: insufficient memory"));
                SetModelPowerState(false,true);
                return;
            }
            if(plan.RequiresExplicitConfirmation)
            {
                string reason=AppText.Pick("Расчётная потребность превышает бюджет. Возможны подкачка и зависание компьютера. Продолжить загрузку с выбранным вручную размером?\n\n",
                    "Estimated memory use exceeds the budget. Paging or system freezes are possible. Continue loading with the manually selected size?\n\n");
                if(!OrfenDialog.Confirm(this,AppText.Pick("Память модели","Model memory"),
                    AppText.Pick("Превышен расчётный бюджет","Estimated budget exceeded"),reason+plan.Describe(),
                    AppText.Pick("Продолжить","Continue"),AppText.Pick("Отмена","Cancel")))
                {
                    AppDiagnostics.Log($"GGUF context decision: mode=manual, selection={plan.Selection}, over_budget={plan.ExceedsBudget}, budget_override_confirmed=false, result=cancelled, selected_context={plan.ContextSize}, required_mib={plan.RequiredMiB}, budget_mib={plan.BudgetMiB}");
                    SetEngineStatus(AppText.Pick("Загрузка отменена","Loading cancelled"));
                    SetModelPowerState(false,true);
                    return;
                }
                plan=plan with{BudgetOverrideConfirmed=plan.ExceedsBudget};
            }
            var runtimeProfile=profile.Copy();runtimeProfile.ContextSize=plan.ContextSize;
            contextPlans[Path.GetFullPath(model)]=plan;
            AppDiagnostics.Log($"GGUF context plan: executable={executable}, edition={OrfenData.Edition}, profile_root={profileRoot}, model={Path.GetFileName(model)}, mode={(plan.AutomaticContext?"automatic":"manual")}, selection={plan.Selection}, selected_context={plan.ContextSize}, configured_context={profile.ContextSize}, kv_k={plan.KvCacheTypeK}, kv_v={plan.KvCacheTypeV}, flash_attention={plan.FlashAttentionMode}, kv_estimate={(plan.ConservativeKvEstimate?"conservative_f16_f16":"requested_format")}, over_budget={plan.ExceedsBudget}, budget_override_confirmed={plan.BudgetOverrideConfirmed}, model_maximum={plan.ModelMaximum}, file_bytes={plan.FileBytes}, shards={plan.ShardCount}, estimator={plan.ModelMiB}+{plan.ContextMiB}+{plan.ComputeMiB} MiB, peak_weight_mib={plan.PeakWeightMiB}, lazy_weight_allowance_mib={plan.LazyWeightReserveMiB}, estimated_margin_mib={plan.EstimatedMarginMiB}, required_mib={plan.RequiredMiB}, budget_mib={plan.BudgetMiB}, available_mib={plan.AvailableMiB}, policy_max_gib={plan.Policy.MaximumGiB}, policy_reserve_gib={plan.Policy.ReserveGiB}, policy_safety_percent={plan.Policy.SafetyPercent}, policy_additional_gib={plan.Policy.AdditionalGiB}");
            SetModelActivityStatus(ModelSourceKind.LocalGguf,model,ModelActivityPhase.Loading,participantId:ModelParticipantCatalog.LocalParticipantId);
            await server.ConnectLocalAsync(model,runtimeProfile);
            selectedModelPath=model;localLoadedPath=model;SetParticipantActive(ModelParticipantCatalog.LocalParticipantId,true);
            RememberLocalModel(model);UpdateModelSelectionPanel();SetLoadedModel(model);
            ModelSelectionPanel.ToolTip=model+"\n"+plan.Describe();


            SendButton.IsEnabled=true;SetVoiceReady(true);SetModelPowerState(true);appPreferences.LastModelPath=model;SavePreferences();SetModelActivityStatus(ModelSourceKind.LocalGguf,model,ModelActivityPhase.Ready,participantId:ModelParticipantCatalog.LocalParticipantId);
        }
        catch(Exception x)
        {
            SetVoiceReady(false);localLoadedPath=null;SetParticipantActive(ModelParticipantCatalog.LocalParticipantId,false);SetLoadedModel(null);SetModelPowerState(false);
            SetEngineStatus(AppText.Pick("Ошибка загрузки","Load error"));SetModelActivityStatus(ModelSourceKind.LocalGguf,selectedModelPath??string.Empty,ModelActivityPhase.Error,participantId:ModelParticipantCatalog.LocalParticipantId);AppDiagnostics.Log($"model load/context planning failed: {x}");
            OrfenDialog.Show(this,AppText.Pick("Загрузка модели","Model loading"),AppText.Pick("Не удалось загрузить модель","Failed to load model"),x.Message,OrfenDialogKind.Error);
        }
        finally{SetPowerBusy(false);}
    }
    async void Unload_Click(object s,RoutedEventArgs e)
    {
        var source=ModelSourceKind.LocalGguf;
        var path=localLoadedPath??string.Empty;
        SetParticipantActive(ModelParticipantCatalog.LocalParticipantId,false);
        try
        {
            SetModelPowerState(true,false);
            SetModelActivityStatus(source,path,source==ModelSourceKind.OpenAiApi?ModelActivityPhase.Disconnecting:ModelActivityPhase.Unloading,participantId:ModelParticipantCatalog.LocalParticipantId);
            ActivePowerButton.Content=AppText.Pick("Выгрузка…","Unloading…");await StopVoiceConversationAsync();
            await server.DisconnectLocalAsync();
            localLoadedPath=null;
            SetLoadedModel(null);SendButton.IsEnabled=false;SetVoiceReady(false);SetModelPowerState(false);SetEngineStatus(AppText.EngineNotLoaded);
        }
        catch(Exception x)
        {
            bool ready=server.IsLocalReady;
            localLoadedPath=ready?path:null;
            SetLoadedModel(null);SetModelActivityStatus(source,path,ModelActivityPhase.Error,participantId:ModelParticipantCatalog.LocalParticipantId);
            AppDiagnostics.Log($"model disconnect failed; runtime_ready={ready}, source={source}: {x}");
            OrfenDialog.Show(this,AppText.Pick("Отключение модели","Model disconnect"),AppText.Pick("Не удалось подтвердить отключение","Could not confirm disconnection"),
                AppText.Pick("Проверьте состояние модели. Участие отключено до повторной проверки.","Check the model state. Participation remains off until readiness is confirmed."),OrfenDialogKind.Error);
        }
        finally{SetPowerBusy(false);}
    }
    async void Send_Click(object s,RoutedEventArgs e)=>await SendMessageAsync();
    async Task SendMessageAsync(ChatMessage? existingPrompt=null)
    {
        var text=existingPrompt?.content??PromptBox.Text.Trim();if(text=="")return;
        if(gen!=null)
        {
            if(!ResolveModelExecutionPlan().IsReady)return;
            if(laboratorySupplements==null||laboratoryChat!=currentChat)return;
            PromptBox.Clear();var supplementMessage=new ChatMessage("user",text);laboratorySupplements.Add(supplementMessage);
            try{new TaskMemorySession(laboratory.ArchiveRoot??Path.Combine(OrfenData.ProfileRoot,"Laboratory","ModularAgent"),currentChat.Id,new ReflectivePlan{Modules=new MemoryModuleOptions()}).AppendUserRefinement(supplementMessage);}
            catch(Exception error){LaboratoryDiagnostics.Log($"protected task refinement save failed: {error}");}
            currentChat.Messages.Add(supplementMessage);SaveChats();RefreshChatList();UpdateCopyChatAvailability();AddMessage(AppText.UserSender,text,"#7899B7",true);SetActivityStatus(AppText.Pick("Дополнение принято","Note added"));return;
        }
        var laboratoryRequest=interactionPolicy.UseAgent(laboratory.Enabled);
        var plan=ResolveModelExecutionPlanForChat(allowMultipleOpenAiParticipants:true);
        if(!plan.IsReady){AppDiagnostics.Log($"model participant plan is not executable: {plan.Error}; participant_issues={string.Join(";",plan.Issues?.Select(x=>$"{x.ParticipantId}:{x.Code}")??[])}");SetActivityStatus(AppText.Pick("Нет активных готовых моделей","No ready active models"));return;}
        StopVoicePlayback();var activeChat=currentChat;var plannedTargets=plan.Targets;
        var participantIdentities=appPreferences.ResolveParticipantIdentities(plannedTargets);
        string? ParticipantDisplayName(string? id)=>id==null?null:participantIdentities.FirstOrDefault(x=>string.Equals(x.ParticipantId,id,StringComparison.OrdinalIgnoreCase))?.DisplayName;
        var modelPathForResponse=plannedTargets[0].Path;string? participantIdForResponse=plannedTargets[0].ParticipantId;bool developmentCompleted=false;Guid? developmentTaskGroupId=null;Guid? developmentCompletionMessageId=null;
        if(existingPrompt==null)PromptBox.Clear();generationCancellationReason=null;gen=new();var activityRun=Guid.NewGuid();activeActivityRun=activityRun;laboratorySupplements=laboratoryRequest?new LaboratorySupplementQueue():null;laboratoryChat=laboratoryRequest?activeChat:null;UpdateGenerationExclusiveControls();SendButton.IsEnabled=laboratoryRequest;SendButton.Content=laboratoryRequest?AppText.Pick("Дополнить задание","Add note"):AppText.Pick("Отправить","Send");PromptBox.IsEnabled=true;UpdateStop();SetChatControls(false);RefreshSend();
        var userMessage=existingPrompt??new ChatMessage("user",text);if(existingPrompt==null)activeChat.Messages.Add(userMessage);if(activeChat.Messages.Count(x=>x.role=="user")==1&&AppText.IsDefaultChatTitle(activeChat.Title))activeChat.Title=text.Length<=36?text:text[..36]+"…";SaveChats();RefreshChatList();UpdateCopyChatAvailability();
        var answer=new StringBuilder();
        ChatResult? chatResult=null;
        var firstIdentity=ModelIdentity.FromPath(modelPathForResponse!);
        laboratoryIterationModelKey=laboratoryRequest?firstIdentity.Key:null;
        laboratoryIterationModelName=laboratoryRequest?firstIdentity.Name:null;
        if(existingPrompt==null)AddMessage(AppText.UserSender,text,"#7899B7",true,messageId:userMessage.Id);modelText=laboratoryRequest?null:AddParticipantMessage($"{AppText.ModelSender} · {firstIdentity.Name}","","#C5A2D8",false,null,null,firstIdentity.Key,plannedTargets[0].ParticipantId,ParticipantDisplayName(plannedTargets[0].ParticipantId));
        var displayQueue=new ConcurrentQueue<string>();var displayed=new StringBuilder();
        var displayTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromMilliseconds(75)};
        bool displayPending=false,updatingDisplay=false;
        var displayTarget=modelText; string displayNotice=string.Empty;
        void ShowGenerationNotice(string notice)
        {
            if(modelText!=null){displayNotice+=notice;modelText.SetPlain(modelText.Text+notice);}
            else if(laboratoryRequest)
                AddMessage($"{AppText.ModelSender} · {ModelIdentity.FromPath(modelPathForResponse!).Name}",notice.Trim(),"#E08A80",false);
        }
        var streamFont=(System.Windows.Media.FontFamily)FindResource("ChatFont");
        var streamForeground=OrfenPalette.Get("TextBrushC8C8C8");
        var streamPreferences=new ResponseProcessingPreferences{RemoveMarkdown=false,RemoveEmoji=appPreferences.ResponseProcessing.RemoveEmoji};
        void FlushDisplay(){while(displayQueue.TryDequeue(out var chunk)){displayed.Append(chunk);displayPending=true;}if(!displayPending||displayTarget==null||displayTarget.HasActiveSelection)return;
            var offset=ChatScrollOffset();updatingDisplay=true;try{
                if(appPreferences.ResponseProcessing.RemoveMarkdown)
                    displayTarget.UpdateStreaming(ResponseTextNormalizer.ForMarkdownDisplay(displayed.ToString(),streamPreferences),streamFont,streamForeground);
                else displayTarget.UpdatePlainStreaming(ResponseTextNormalizer.ForDisplay(displayed.ToString(),streamPreferences),streamFont,streamForeground);
                displayTarget.SetOriginalSource(displayed.ToString());
                displayPending=false;
            }finally{updatingDisplay=false;}if(!followChat)QueueChatScroll(offset);}
        if(displayTarget!=null)displayTarget.SelectionChanged+=(_,_)=>{if(!updatingDisplay&&displayPending&&displayTarget?.HasActiveSelection==false)FlushDisplay();};
        displayTimer.Tick+=(_,_)=>FlushDisplay();displayTimer.Start();
        bool requestFailed=false;
        string? failureMessage=null;
        string? failedSource=null,failedPath=null;
        try
        {
            var instructions=interactionPolicy.UserInstructions(chatStore.SystemInstructions,activeChat.Instructions);
            var history=interactionPolicy.ChatHistory(activeChat.Messages);
            string? ParticipantInstructions(string participantId)
            {
                int position=participantIdentities.ToList().FindIndex(x=>string.Equals(x.ParticipantId,participantId,StringComparison.OrdinalIgnoreCase));
                if(position<0)throw new InvalidOperationException("The active participant identity is missing from the execution plan.");
                string identity=ModelParticipantPromptContext.Create(participantIdentities,position).ToIdentityPromptText();
                return !laboratoryRequest&&participantIdentities.Count>1
                    ?ModelParticipantPromptContext.AddExplicitHybridInstruction(identity,appPreferences.InstructionTemplates)
                    :identity;
            }
            ChatMessage[] Recipient(IEnumerable<ChatMessage> items,ModelExecutionTarget target)
            {
                var identity=participantIdentities.First(x=>string.Equals(x.ParticipantId,target.ParticipantId,StringComparison.OrdinalIgnoreCase));
                return ChatAttribution.ForParticipantRecipient(items,identity,participantIdentities);
            }
            SetModelActivityStatus(plannedTargets[0].Source,plannedTargets[0].Path,ModelActivityPhase.PreparingContext,
                plannedTargets.Count>1?plannedTargets[1].Source:null,plannedTargets.Count>1?plannedTargets[1].Path:null,
                plannedTargets[0].ParticipantId,plannedTargets.Count>1?plannedTargets[1].ParticipantId:null,
                ParticipantDisplayName(plannedTargets[0].ParticipantId),plannedTargets.Count>1?ParticipantDisplayName(plannedTargets[1].ParticipantId):null);
            IReadOnlyList<ChatMessage> messages=laboratoryRequest
                ?InstructionComposer.FullDevelopmentHistory(history,HistoryCheck.IsChecked==true,instructions.Common,instructions.Chat)
                :Array.Empty<ChatMessage>();
            if(laboratoryRequest)
            {
                var taskSession=new TaskMemorySession(laboratory.ArchiveRoot??Path.Combine(OrfenData.ProfileRoot,"Laboratory","ModularAgent"),activeChat.Id,
                    new ReflectivePlan{Modules=new MemoryModuleOptions(),InstructionTemplates=laboratory.InstructionTemplates});
                developmentTaskGroupId=taskSession.EnsureDevelopmentTask(userMessage.Id,activeChat.Messages.ToArray(),userMessage);
            }
            if(laboratoryRequest)
            {
                EmbeddedLaboratory.BeginTask(text,developmentTaskGroupId??userMessage.Id);SetActivityStatus(laboratory.ThinkingStatus);
                Guid link=userMessage.Id;
                var developmentFailures=new List<ModelParticipantFailure>();
                await ModelParticipantRunner.RunAsync(plannedTargets,async (target,queued,turn,token)=>
                {
                    token.ThrowIfCancellationRequested();
                    server.SelectParticipant(target.ParticipantId,target.Source);modelPathForResponse=target.Path;participantIdForResponse=target.ParticipantId;
                    SetModelActivityStatus(target.Source,target.Path,ModelActivityPhase.PreparingContext,queued?.Source,queued?.Path,target.ParticipantId,queued?.ParticipantId,ParticipantDisplayName(target.ParticipantId),ParticipantDisplayName(queued?.ParticipantId));
                    var identity=ModelIdentity.FromPath(target.Path);laboratory.CurrentModelName=identity.Name;
                    EmbeddedLaboratory.ModelTitle=ChatAttribution.ParticipantDisplayLabel(ParticipantDisplayName(target.ParticipantId),identity.Name)??identity.Name;
                    laboratoryIterationModelKey=identity.Key;laboratoryIterationModelName=identity.Name;
                    IReadOnlyList<ChatMessage>? source=HistoryCheck.IsChecked==true?activeChat.Messages:null;
                    if(turn==0&&source==null)
                        source=laboratory.PreviousExecutorHistory(activeChat.Messages,activeChat.Id,identity.Key,target.ParticipantId);
                    if(turn>0)
                    {
                        modelText=null;displayTarget=null;displayed.Clear();displayPending=false;
                        source??=activeChat.Messages.SkipWhile(m=>m.Id!=userMessage.Id).ToArray();
                        messages=InstructionComposer.FullDevelopmentHistory(source,true,instructions.Common,instructions.Chat);
                    }
                    var participantContext=ModelParticipantPromptContext.Create(participantIdentities,turn,developmentFailures);
                    string response;
                    try
                    {
                        response=await laboratory.RunWithParticipantContextAsync(messages,token,laboratorySupplements,source,activeChat.Id,link,handoff:turn>0,activityStatus:phase=>Dispatcher.BeginInvoke(()=>{if(activeActivityRun==activityRun&&gen!=null)SetModelActivityStatus(target.Source,target.Path,phase,queued?.Source,queued?.Path,target.ParticipantId,queued?.ParticipantId,ParticipantDisplayName(target.ParticipantId),ParticipantDisplayName(queued?.ParticipantId));},DispatcherPriority.Background),taskGroupId:developmentTaskGroupId??userMessage.Id,participantId:target.ParticipantId,modelSource:target.Source,participantContext:participantContext,includeChatHistory:HistoryCheck.IsChecked==true);
                    }
                    catch(Exception error) when(error is not OperationCanceledException&&laboratory.LastRunCanContinueAfterFailure)
                    {
                        requestFailed=true;failureMessage=error.Message;failedSource=target.Source;failedPath=target.Path;
                        developmentFailures.Add(new(target.ParticipantId,identity.Name,target.Source,error.GetType().Name));
                        string noticeText=AppText.Pick(
                            $"[Orfen: участник {identity.Name} завершился с ошибкой. Неполная группа вызовов инструментов не передана; проверьте текущее состояние задачи и продолжите работу.] ",
                            $"[Orfen: participant {identity.Name} stopped with an error. No incomplete tool-call group was handed off; inspect the current task state before continuing.] ");
                        var notice=new ChatMessage("assistant",noticeText){ModelName="Orfen"};
                        activeChat.Messages.Add(notice);link=notice.Id;
                        modelText=AddParticipantMessage("Orfen",noticeText,"#E08A80",false,null,notice.Id,null,null);
                        BindMessageCard(modelText,notice.Id);displayTarget=modelText;displayed.Clear();displayPending=false;SaveChats();
                        SetModelActivityStatus(target.Source,target.Path,ModelActivityPhase.Error,participantId:target.ParticipantId,participantDisplayName:ParticipantDisplayName(target.ParticipantId));
                        if(queued!=null)return true;
                        return false;
                    }
                    if(queued!=null&&laboratory.LastRunCanHandoff)
                    {
                        var displayName=ParticipantDisplayName(target.ParticipantId);
                        var first=new ChatMessage("assistant",response){ModelKey=identity.Key,ModelName=identity.Name,ParticipantId=target.ParticipantId,ParticipantDisplayName=displayName};
                        if(developmentTaskGroupId.HasValue)
                            new TaskMemorySession(laboratory.ArchiveRoot??Path.Combine(OrfenData.ProfileRoot,"Laboratory","ModularAgent"),activeChat.Id,
                                new ReflectivePlan{Modules=new MemoryModuleOptions(),InstructionTemplates=laboratory.InstructionTemplates}).AppendParticipantMessage(first,turn+1);
                        activeChat.Messages.Add(first);link=first.Id;
                        if(laboratory.LastUsage is {ModelResponses:>0} usage)
                            activeChat.Measurements.Add(new ModelResponseMeasurement{MessageId=first.Id,ParticipantId=target.ParticipantId,ModelKey=identity.Key,ModelName=identity.Name,ParticipantDisplayName=displayName,ModelSize=identity.Size,Quantization=identity.Quantization,MetricsVersion=2,InputTokens=usage.InputTokens,OutputTokens=usage.OutputTokens,CachedTokens=laboratory.LastMetrics?.CachedSum,CacheWriteTokens=laboratory.LastMetrics?.CacheWriteSum,ReasoningTokens=laboratory.LastMetrics?.ReasoningSum,ContextTokens=laboratory.LastMetrics?.LastInput,PeakContextTokens=laboratory.LastMetrics?.PeakInput,ContextWindow=server.ContextSize,TaskSeconds=laboratory.LastMetrics?.DurationMs/1000});
                        AddParticipantMessage(ChatAttribution.Label(first),response,"#C5A2D8",false,null,first.Id,identity.Key,target.ParticipantId,displayName);
                        SaveChats();return true;
                    }
                    answer.Append(response);modelText??=AddParticipantMessage($"{AppText.ModelSender} · {identity.Name}","","#C5A2D8",false,null,null,identity.Key,target.ParticipantId,ParticipantDisplayName(target.ParticipantId));
                    displayTarget=modelText;displayQueue.Enqueue(response);
                    if(queued==null&&laboratory.LastRunCanHandoff)developmentCompleted=true;
                    return false;
                },gen.Token);
            }
            else
            {
                await ModelParticipantRunner.RunAsync(plannedTargets,async (target,queued,turn,token)=>
                {
                    token.ThrowIfCancellationRequested();
                    modelPathForResponse=target.Path;var identity=ModelIdentity.FromPath(target.Path);
                    SetModelActivityStatus(target.Source,target.Path,ModelActivityPhase.PreparingContext,queued?.Source,queued?.Path,target.ParticipantId,queued?.ParticipantId,ParticipantDisplayName(target.ParticipantId),ParticipantDisplayName(queued?.ParticipantId));
                    server.SelectParticipant(target.ParticipantId,target.Source);
                    if(turn>0)
                    {
                        if(modelText!=null && appPreferences.ResponseProcessing.RemoveMarkdown) FinishChatBody(modelText,displayed.ToString());
                        modelText=AddParticipantMessage($"{AppText.ModelSender} · {identity.Name}","","#C5A2D8",false,null,null,identity.Key,target.ParticipantId);
                        displayTarget=modelText;displayed.Clear();displayPending=false;
                    }
                    var targetHistory=interactionPolicy.ChatHistory(activeChat.Messages);
                    messages=await server.BuildContextAsync(Recipient(targetHistory,target),HistoryCheck.IsChecked==true,instructions.Common,instructions.Chat,token,
                        ParticipantInstructions(target.ParticipantId),activeChat.Id,target.ParticipantId);
                    bool? turnThinking=server.SupportsThinking?modelProfiles.Get(target.Path).ThinkingEnabled:null;
                    using var chatMonitor=new TaskMonitor(activeChat.Id,Guid.NewGuid(),identity.Name,server.ContextSize,ContextInspector.Enabled,server.ResourceSample,
                        taskGroupId:userMessage.Id,participantId:target.ParticipantId,modelSource:target.Source,modelKey:identity.Key);
                    chatMonitor.Starting(turn+1);
                    var chatClock=System.Diagnostics.Stopwatch.StartNew();bool complete=false;
                    chatResult=null;
                    try
                    {
                        SetModelActivityStatus(target.Source,target.Path,ModelActivityPhase.Processing,queued?.Source,queued?.Path,target.ParticipantId,queued?.ParticipantId,ParticipantDisplayName(target.ParticipantId),ParticipantDisplayName(queued?.ParticipantId));
                        chatResult=await server.ChatAsync(messages,turnThinking,t=>{Dispatcher.BeginInvoke(()=>{if(activeActivityRun==activityRun&&gen!=null)SetModelActivityStatus(target.Source,target.Path,ModelActivityPhase.Generating,queued?.Source,queued?.Path,target.ParticipantId,queued?.ParticipantId,ParticipantDisplayName(target.ParticipantId),ParticipantDisplayName(queued?.ParticipantId));},DispatcherPriority.Background);answer.Append(t);displayQueue.Enqueue(t);
                        },isReasoning=>Dispatcher.BeginInvoke(()=>{if(activeActivityRun==activityRun&&gen!=null)SetModelActivityStatus(target.Source,target.Path,isReasoning?ModelActivityPhase.Thinking:ModelActivityPhase.Generating,queued?.Source,queued?.Path,target.ParticipantId,queued?.ParticipantId,ParticipantDisplayName(target.ParticipantId),ParticipantDisplayName(queued?.ParticipantId));},DispatcherPriority.Background),token);
                        complete=chatResult.HasContent&&chatResult.FinishReason!="length"&&chatResult.FinishReason?.StartsWith("incomplete:")!=true;
                        chatMonitor.Model(new(Guid.NewGuid(),"chat",turn+1,DateTimeOffset.UtcNow-chatClock.Elapsed,chatClock.Elapsed.TotalMilliseconds,server.ContextSize,null,
                            chatResult.Timing??new ServerTiming(chatResult.PromptTokens,chatResult.CompletionTokens,null,null,null,null),null,null));
                        chatMonitor.Finish(complete?"completed":chatResult.FinishReason??"empty");
                    }
                    finally
                    {
                        FlushDisplay();
                        if(answer.Length>0)
                        {
                            string? displayName=ParticipantDisplayName(target.ParticipantId);
                            var response=new ChatMessage("assistant",answer.ToString()){ModelKey=identity.Key,ModelName=identity.Name,ParticipantId=target.ParticipantId,ParticipantDisplayName=displayName,Interrupted=!complete};
                            activeChat.Messages.Add(response);if(modelText!=null)BindMessageCard(modelText,response.Id);
                            if(chatResult is {HasContent:true} turnResult)
                                activeChat.Measurements.Add(new ModelResponseMeasurement{MetricsVersion=2,MessageId=response.Id,ParticipantId=target.ParticipantId,ModelKey=identity.Key,ModelName=identity.Name,ParticipantDisplayName=displayName,ModelSize=identity.Size,Quantization=identity.Quantization,PeakContextTokens=turnResult.PromptTokens,PrefillSeconds=turnResult.Timing?.PrefillMs/1000,DecodeSeconds=turnResult.Timing?.DecodeMs/1000,InputTokens=turnResult.Timing?.Input??turnResult.PromptTokens,OutputTokens=turnResult.Timing?.Output??turnResult.CompletionTokens,CachedTokens=turnResult.Timing?.Cached,CacheWriteTokens=turnResult.Timing?.CacheWriteTokens,ReasoningTokens=turnResult.Timing?.ReasoningTokens,ContextTokens=turnResult.PromptTokens,ContextWindow=server.ContextSize,TimeToFirstTokenSeconds=turnResult.TimeToFirstToken?.TotalSeconds,GenerationSeconds=turnResult.GenerationDuration?.TotalSeconds});
                            if(modelText!=null)modelText.AuthorLabel=ChatAttribution.Label(response);
                            answer.Clear();SaveChats();
                        }
                    }
                    return complete;
                },gen.Token,continueAfterParticipantFailure:true,participantFailed:(target,error)=>
                {
                    requestFailed=true;failureMessage=error.Message;
                    failedSource=target.Source;failedPath=target.Path;
                    var identity=ModelIdentity.FromPath(target.Path);
                    var text=AppText.Pick($"[Участник {identity.Name} завершил ход с ошибкой: {error.Message}]",
                        $"[Participant {identity.Name} failed this turn: {error.Message}]");
                    string? displayName=ParticipantDisplayName(target.ParticipantId);
                    var failure=new ChatMessage("assistant",text){ModelKey=identity.Key,ModelName=identity.Name,ParticipantId=target.ParticipantId,ParticipantDisplayName=displayName};
                    activeChat.Messages.Add(failure);
                    modelText=AddParticipantMessage(ChatAttribution.Label(failure),text,"#E08A80",false,null,null,identity.Key,target.ParticipantId,displayName);
                    BindMessageCard(modelText,failure.Id);displayTarget=modelText;displayed.Clear();displayPending=false;
                    SaveChats();SetModelActivityStatus(target.Source,target.Path,ModelActivityPhase.Error,participantId:target.ParticipantId,participantDisplayName:displayName);
                });
            }
            displayTimer.Stop();FlushDisplay();
            if(!laboratoryRequest&&chatResult is { HasContent:false } result&&modelText!=null)modelText.Text=result.FinishReason=="length"&&result.HadReasoning?AppText.Pick("[Ответ не сформирован: модель израсходовала лимит токенов на размышление.]","[No response produced: the model spent the token limit on thinking.]"):AppText.Pick("[Модель завершила генерацию без текстового ответа.]","[The model finished generation without a text response.]");
        }
        catch(LaboratoryContextLimitException x){requestFailed=true;failureMessage=x.Message;displayTimer.Stop();FlushDisplay();StopVoicePlayback();SetModelActivityStatus(currentActivitySource??plannedTargets[0].Source,currentActivityPath??modelPathForResponse!,ModelActivityPhase.Error);LaboratoryDiagnostics.Log($"request ended by context limit: {x.Message}");if(modelText!=null)ShowGenerationNotice($" [{AppText.Pick("контекст","context")}: {x.Message}]");else if(laboratoryRequest)AddMessage(AppText.ModelSender,x.Message,"#E08A80",false);}
        catch(LaboratoryGenerationLimitException x){requestFailed=true;failureMessage=x.Message;displayTimer.Stop();FlushDisplay();StopVoicePlayback();SetModelActivityStatus(currentActivitySource??plannedTargets[0].Source,currentActivityPath??modelPathForResponse!,ModelActivityPhase.Error);LaboratoryDiagnostics.Log($"request ended by generation limit: {x.Message}");if(modelText!=null)ShowGenerationNotice($" [{AppText.Pick("лимит","limit")}: {x.Message}]");}
        catch(HttpRequestException x){requestFailed=true;failureMessage=x.Message;displayTimer.Stop();FlushDisplay();StopVoicePlayback();SetModelActivityStatus(currentActivitySource??plannedTargets[0].Source,currentActivityPath??modelPathForResponse!,ModelActivityPhase.Error);LaboratoryDiagnostics.Log($"request ended by server/network error: {x}");ShowGenerationNotice($" [{AppText.Pick("ошибка сервера","server error")}: {x.Message}]");}
        catch(TaskCanceledException x) when(gen?.IsCancellationRequested!=true){requestFailed=true;failureMessage=x.Message;displayTimer.Stop();FlushDisplay();StopVoicePlayback();SetModelActivityStatus(currentActivitySource??plannedTargets[0].Source,currentActivityPath??modelPathForResponse!,ModelActivityPhase.Error);if(laboratoryRequest)LaboratoryDiagnostics.Log($"request timed out without application cancellation: {x}");ShowGenerationNotice(AppText.Pick(" [тайм-аут запроса]"," [request timed out]"));}
        catch(OperationCanceledException x){displayTimer.Stop();FlushDisplay();StopVoicePlayback();var reason=generationCancellationReason??AppText.Pick("запрос отменён приложением","request cancelled by application");if(laboratoryRequest)LaboratoryDiagnostics.Log($"request cancelled: reason={reason}, exception={x.GetType().Name}");ShowGenerationNotice($" [{reason}]");}
        catch(Exception x){requestFailed=true;failureMessage=x.Message;displayTimer.Stop();FlushDisplay();StopVoicePlayback();SetModelActivityStatus(currentActivitySource??plannedTargets[0].Source,currentActivityPath??modelPathForResponse!,ModelActivityPhase.Error);if(laboratoryRequest)LaboratoryDiagnostics.Log($"request failed: {x}");if(modelText!=null)ShowGenerationNotice($" [{AppText.Pick("ошибка","error")}: {x.Message}]");else if(laboratoryRequest)AddMessage(AppText.ModelSender,AppText.Pick("Выполнение остановлено. ","Execution stopped. ")+x.Message,"#E08A80",false);}
        finally{displayTimer.Stop();FlushDisplay();if(modelText!=null && displayed.Length>0 && appPreferences.ResponseProcessing.RemoveMarkdown) FinishChatBody(modelText,displayed.ToString()+displayNotice);if(answer.Length>0){var responseIdentity=ModelIdentity.FromPath(modelPathForResponse!);string? responseDisplayName=ParticipantDisplayName(participantIdForResponse);var responseMessage=new ChatMessage("assistant",answer.ToString()){ModelKey=responseIdentity.Key,ModelName=responseIdentity.Name,ParticipantId=participantIdForResponse,ParticipantDisplayName=responseDisplayName};if(laboratoryRequest&&developmentTaskGroupId.HasValue){int position=Math.Max(1,Array.FindIndex(plannedTargets.ToArray(),target=>target.ParticipantId==participantIdForResponse)+1);try{new TaskMemorySession(laboratory.ArchiveRoot??Path.Combine(OrfenData.ProfileRoot,"Laboratory","ModularAgent"),activeChat.Id,new ReflectivePlan{Modules=new MemoryModuleOptions(),InstructionTemplates=laboratory.InstructionTemplates}).AppendParticipantMessage(responseMessage,position);}catch(Exception error){LaboratoryDiagnostics.Log($"protected participant result save failed: {error}");}}activeChat.Messages.Add(responseMessage);if(laboratoryRequest&&developmentTaskGroupId.HasValue)developmentCompletionMessageId=responseMessage.Id;if(laboratoryRequest&&laboratory.LastUsage is { ModelResponses:>0 } labUsage){var identity=responseIdentity;activeChat.Measurements.Add(new ModelResponseMeasurement{MessageId=responseMessage.Id,ParticipantId=participantIdForResponse,ModelKey=identity.Key,ModelName=identity.Name,ParticipantDisplayName=responseDisplayName,ModelSize=identity.Size,Quantization=identity.Quantization,MetricsVersion=2,InputTokens=labUsage.InputTokens,OutputTokens=labUsage.OutputTokens,CachedTokens=laboratory.LastMetrics?.CachedSum,CacheWriteTokens=laboratory.LastMetrics?.CacheWriteSum,ReasoningTokens=laboratory.LastMetrics?.ReasoningSum,ContextTokens=laboratory.LastMetrics?.LastInput,PeakContextTokens=laboratory.LastMetrics?.PeakInput,ContextWindow=server.ContextSize,PrefillSeconds=laboratory.LastMetrics?.PrefillMs/1000,DecodeSeconds=laboratory.LastMetrics?.DecodeMs/1000,TaskSeconds=laboratory.LastMetrics?.DurationMs/1000});}else if(chatResult is { HasContent:true }&&modelPathForResponse!=null){var identity=ModelIdentity.FromPath(modelPathForResponse);activeChat.Measurements.Add(new ModelResponseMeasurement{MetricsVersion=2,MessageId=responseMessage.Id,ParticipantId=participantIdForResponse,ModelKey=identity.Key,ModelName=identity.Name,ParticipantDisplayName=responseDisplayName,ModelSize=identity.Size,Quantization=identity.Quantization,PeakContextTokens=chatResult.PromptTokens,PrefillSeconds=chatResult.Timing?.PrefillMs/1000,DecodeSeconds=chatResult.Timing?.DecodeMs/1000,InputTokens=chatResult.Timing?.Input??chatResult.PromptTokens,OutputTokens=chatResult.Timing?.Output??chatResult.CompletionTokens,CachedTokens=chatResult.Timing?.Cached,CacheWriteTokens=chatResult.Timing?.CacheWriteTokens,ReasoningTokens=chatResult.Timing?.ReasoningTokens,ContextTokens=chatResult.PromptTokens,ContextWindow=server.ContextSize,TimeToFirstTokenSeconds=chatResult.TimeToFirstToken?.TotalSeconds,GenerationSeconds=chatResult.GenerationDuration?.TotalSeconds});}SaveChats();}if(laboratoryRequest&&developmentCompleted&&developmentTaskGroupId is Guid completedGroup)try{new TaskMemorySession(laboratory.ArchiveRoot??Path.Combine(OrfenData.ProfileRoot,"Laboratory","ModularAgent"),activeChat.Id,new ReflectivePlan{Modules=new MemoryModuleOptions()}).ArchiveCompleted(completedGroup,developmentCompletionMessageId);}catch(Exception error){LaboratoryDiagnostics.Log($"protected task archive failed: {error}");}var preferred=ResolveModelExecutionPlan().Targets.FirstOrDefault();if(preferred is not null)SelectModelTransport(preferred.Source==ModelSourceKind.OpenAiApi,preferred.ParticipantId);else SelectModelTransport(false);
        var readyPlan=ResolveModelExecutionPlan();var selectedTarget=readyPlan.Targets.FirstOrDefault();var selectedName=selectedTarget is{} first?ModelIdentity.FromPath(first.Path).Name:AppText.NotLoaded;
        laboratory.CurrentModelName=selectedName;EmbeddedLaboratory.ModelTitle=selectedTarget is{} selected?ChatAttribution.ParticipantDisplayLabel(ParticipantDisplayName(selected.ParticipantId),selectedName)??selectedName:selectedName;modelText=null;laboratorySupplements=null;laboratoryChat=null;laboratoryIterationModelKey=laboratoryIterationModelName=null;gen.Dispose();gen=null;activeActivityRun=null;UpdateGenerationExclusiveControls();SendButton.Content=AppText.Pick("Отправить","Send");SendButton.IsEnabled=readyPlan.IsReady;PromptBox.IsEnabled=readyPlan.IsReady;UpdateStop();RefreshSend();if(!VoiceConversation){SetChatControls(true);if(laboratoryRequest&&requestFailed&&!developmentCompleted)SetModelActivityStatus(failedSource??plannedTargets[0].Source,failedPath??modelPathForResponse!,ModelActivityPhase.Error);else if(requestFailed&&failedSource==null)SetModelActivityStatus(currentActivitySource??plannedTargets[0].Source,currentActivityPath??modelPathForResponse!,ModelActivityPhase.Error);else SetActivityStatus(PostGenerationStatus());}NotifyVoiceGenerationFinished();}
    }
    void PromptBox_PreviewKeyDown(object sender,System.Windows.Input.KeyEventArgs e){if(e.Key!=Key.Enter||Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))return;e.Handled=true;if(SendButton.IsEnabled&&!string.IsNullOrWhiteSpace(PromptBox.Text))Send_Click(SendButton,new RoutedEventArgs());}
    ChatMessageBody AddMessage(string sender,string text,string senderColor,bool fromUser,string? tokenSummary=null,Guid? messageId=null,string? modelKey=null)
        =>AddMessageCore(sender,text,fromUser,tokenSummary,messageId,modelKey,null,null);
    ChatMessageBody AddParticipantMessage(string sender,string text,string senderColor,bool fromUser,string? tokenSummary,Guid? messageId,string? modelKey,string? participantId,string? participantDisplayName=null)
        =>AddMessageCore(sender,text,fromUser,tokenSummary,messageId,modelKey,null,null,participantId,participantDisplayName);
    ChatMessageBody AddActivityMessage(ChatMessage message)
        =>AddMessageCore(AppText.ModelSender,message.content,false,null,message.Id,message.ModelKey,message.ModelName,message.AgentIteration,message.ParticipantId,message.ParticipantDisplayName);
    ChatMessageBody AddMessageCore(string sender,string text,bool fromUser,string? tokenSummary,Guid? messageId,string? modelKey,string? modelName,long? agentIteration,string? participantId=null,string? participantDisplayName=null)
    {
        var chatFont=(System.Windows.Media.FontFamily)FindResource("ChatFont");
        var attribution=new ChatMessage(fromUser?"user":"assistant",""){ModelKey=modelKey,ModelName=modelName,ParticipantId=participantId,ParticipantDisplayName=participantDisplayName};
        if(!fromUser&&participantId!=null)sender=ChatAttribution.Label(attribution);
        var senderBrush=OrfenPalette.Get(ChatAttribution.SenderColorResourceKey(attribution));
        var label=new TextBlock{Foreground=senderBrush,FontFamily=chatFont,FontWeight=UiTypography.Emphasis,FontSize=UiTypography.Body,Margin=new Thickness(0,0,0,3)};
        if(agentIteration is long iteration)
        {
            var name=ChatAttribution.ParticipantDisplayLabel(participantDisplayName,ChatAttribution.ModelName(attribution));
            label.Inlines.Add(new Run(string.IsNullOrWhiteSpace(name)?AppText.DefaultModelLabel:name){Foreground=senderBrush});
            label.Inlines.Add(new Run($" · {AppText.Pick("итерация","iteration")} {iteration}"){Foreground=OrfenPalette.Get("NeutralSecondaryBrush")});
        }
        else label.Text=ChatAttribution.ChatHeaderLabel(sender,fromUser);
        var body=new ChatMessageBody{AuthorLabel=sender,MaxWidth=Math.Max(120,GetMessageCardMaxWidth()-2*UiLayout.Chat.Inset),IsReadOnly=true,AcceptsReturn=true,Foreground=OrfenPalette.Get("TextBrushC8C8C8"),Background=System.Windows.Media.Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),FontFamily=chatFont,FontSize=UiTypography.AuxiliaryTitle,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};body.Document.LineHeight=UiLayout.Chat.LineHeight;
        if(appPreferences.ResponseProcessing.RemoveMarkdown)FormatChatBody(body,text); else body.SetPlain(ResponseTextNormalizer.ForDisplay(text,appPreferences.ResponseProcessing));
        body.SetOriginalSource(text);
        var menu=new System.Windows.Controls.ContextMenu();
        var copy=new System.Windows.Controls.MenuItem{Header=AppText.Pick("Копировать текст","Copy text")};
        copy.Click+=(_,_)=>CopyToClipboard(body.CopyPlainText);menu.Items.Add(copy);
        var markdownCopy=new System.Windows.Controls.MenuItem{Header=AppText.Pick("Копировать исходный Markdown","Copy original Markdown")};
        markdownCopy.Click+=(_,_)=>CopyToClipboard(body.CopyMarkdown);menu.Items.Add(markdownCopy);body.ContextMenu=menu;
        AttachMessageActions(body,menu,fromUser);
        var header=new Grid{Margin=new Thickness(0,0,0,UiLayout.Chat.Small)};label.Margin=new Thickness(0);header.Children.Add(label);
        var copyButton=new System.Windows.Controls.Button{Content=AppText.Pick("Копировать","Copy"),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,ToolTip=AppText.Pick("Копировать текст","Copy text"),Style=(Style)FindResource("ChatCopyButtonStyle")};copyButton.Click+=(_,_)=>CopyToClipboard(body.CopyPlainText);
        var footer=new Grid{Margin=new Thickness(0,UiLayout.Chat.Small,UiLayout.Chat.Gap+UiLayout.Chat.DocumentContentInset,0),MinHeight=UiLayout.CompactButtonHeight};footer.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});footer.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});var tokenInfo=new TextBlock{Text=tokenSummary??string.Empty,ToolTip=messageId is Guid measuredMessageId?MessageTokenDetails(measuredMessageId):null,Foreground=OrfenPalette.Get("TextBrush7E8B90"),FontSize=UiTypography.Hint,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,HorizontalAlignment=HorizontalAlignment.Stretch};footer.Children.Add(tokenInfo);Grid.SetColumn(copyButton,1);footer.Children.Add(copyButton);body.Tag=tokenInfo;
        var panel=new Grid();panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetRow(header,0);Grid.SetRow(body,1);Grid.SetRow(footer,2);panel.Children.Add(header);panel.Children.Add(body);panel.Children.Add(footer);
        var card=new Border{Background=OrfenPalette.Get(fromUser?"SurfaceBrush18181F":"ModelMessageBackground"),BorderThickness=new Thickness(0),CornerRadius=UiLayout.ButtonCorners,Padding=new Thickness(UiLayout.Chat.Inset,UiLayout.Chat.Inset,UiLayout.Chat.Inset,UiLayout.Chat.Gap),MaxWidth=GetMessageCardMaxWidth(),Child=panel,HorizontalAlignment=fromUser?System.Windows.HorizontalAlignment.Right:System.Windows.HorizontalAlignment.Left};
        body.Tag=tokenInfo;cardForBody[body]=card;if(messageId is Guid id)BindMessageCard(body,id);
        var offset=ChatScrollOffset();ConversationBox.Document.Blocks.Add(new BlockUIContainer(card){Margin=new Thickness(0,0,0,UiLayout.Chat.BlockGap)});if(!followChat)QueueChatScroll(offset);return body;
    }
    void FormatChatBody(ChatMessageBody body,string text)
    {
        var font=(System.Windows.Media.FontFamily)FindResource("ChatFont");
        var foreground=OrfenPalette.Get("TextBrushC8C8C8");
        body.SetFormatted(ResponseTextNormalizer.ForMarkdownDisplay(text,appPreferences.ResponseProcessing),font,foreground);
        body.SetOriginalSource(text);
    }
    void FinishChatBody(ChatMessageBody body,string text)
    {
        async void FinishAsync()
        {
            var chatId=currentChat.Id;var inputVersion=chatInputVersion;double? preserveOffset=followChat?null:ChatScrollOffset();
            if(!body.IsStreaming){FormatChatBody(body,text);if(chatId==currentChat.Id&&inputVersion==chatInputVersion)QueueChatScroll(followChat?null:preserveOffset);return;}
            var font=(System.Windows.Media.FontFamily)FindResource("ChatFont");
            var foreground=OrfenPalette.Get("TextBrushC8C8C8");
            var source=ResponseTextNormalizer.ForMarkdownDisplay(text,appPreferences.ResponseProcessing);
            if(!await body.FinishStreamingAsync(source,font,foreground)){FinishChatBody(body,text);return;}
            body.SetOriginalSource(text);
            if(chatId==currentChat.Id&&inputVersion==chatInputVersion)QueueChatScroll(followChat?null:preserveOffset);
        }
        if(!body.HasActiveSelection){FinishAsync();return;}
        void FinishWhenReady()
        {
            if(body.HasActiveSelection)return;
            body.SelectionChanged-=OnSelectionChanged;
            body.LostKeyboardFocus-=OnLostFocus;
            FinishAsync();
        }
        void OnSelectionChanged(object sender,RoutedEventArgs e)
        {
            FinishWhenReady();
        }
        void OnLostFocus(object sender,System.Windows.Input.KeyboardFocusChangedEventArgs e) =>
            Dispatcher.BeginInvoke((Action)FinishWhenReady,System.Windows.Threading.DispatcherPriority.Background);
        body.SelectionChanged+=OnSelectionChanged;
        body.LostKeyboardFocus+=OnLostFocus;
    }
    void Stop_Click(object s,RoutedEventArgs e){MarkVoiceResponseStopped();StopVoicePlayback();if(gen!=null){generationCancellationReason=AppText.Pick("остановлено пользователем","stopped by user");if(currentActivitySource!=null&&currentActivityPath!=null)SetModelActivityStatus(currentActivitySource,currentActivityPath,ModelActivityPhase.Stopping,currentQueuedSource,currentQueuedPath,currentActivityParticipantId,currentQueuedParticipantId,currentActivityDisplayName,currentQueuedDisplayName);gen.Cancel();}laboratory.StopProcesses();} void Clear_Click(object s,RoutedEventArgs e){if(gen!=null||VoiceConversation)return;server.ResetHistoryWindows(currentChat.Id);currentChat.Messages.Clear();SaveChats();ConversationBox.Document.Blocks.Clear();UpdateCopyChatAvailability();}
    void SetEngineStatus(string text){ActivePowerButton.ToolTip=text;if(powerBusy)SetActivityStatus(text);}
    string? ParticipantDisplayForUi(string? participantId,string? modelName)
    {
        if(string.IsNullOrWhiteSpace(participantId))return null;
        var participant=ReadInteractionParticipants().FirstOrDefault(x=>string.Equals(x.ParticipantId,participantId,StringComparison.OrdinalIgnoreCase));
        return participant?.DisplayName;
    }
    void SetModelActivityStatus(string source,string modelPath,ModelActivityPhase phase,string? queuedSource=null,string? queuedPath=null,
        string? participantId=null,string? queuedParticipantId=null,string? participantDisplayName=null,string? queuedParticipantDisplayName=null)
    {
        currentActivitySource=source;currentActivityPath=modelPath;currentQueuedSource=queuedSource;currentQueuedPath=queuedPath;
        if(participantId!=null)currentActivityParticipantId=participantId;
        currentQueuedParticipantId=queuedParticipantId;
        string modelName=ModelIdentity.FromPath(modelPath).Name;
        if(participantDisplayName!=null)currentActivityDisplayName=participantDisplayName;
        else if(participantId!=null)currentActivityDisplayName=ParticipantDisplayForUi(participantId,modelName);
        string? displayName=currentActivityDisplayName;
        string participantLabel=ChatAttribution.ParticipantDisplayLabel(displayName,modelName)??ModelActivityPresentation.SourceLabel(source);
        var display=participantLabel+" · "+ModelActivityPresentation.Label(phase);
        if(queuedSource!=null)
        {
            string queuedModel=ModelIdentity.FromPath(queuedPath??string.Empty).Name;
            if(queuedParticipantDisplayName!=null)currentQueuedDisplayName=queuedParticipantDisplayName;
            else if(queuedParticipantId!=null)currentQueuedDisplayName=ParticipantDisplayForUi(queuedParticipantId,queuedModel);
            string queuedName=ChatAttribution.ParticipantDisplayLabel(currentQueuedDisplayName,queuedModel)??ModelActivityPresentation.SourceLabel(queuedSource);
            display+=AppText.Pick($" · очередь {queuedName}",$" · {queuedName} queued");
        }
        else currentQueuedDisplayName=null;
        SetActivityStatusDetailed(display,phase,ModelActivityPresentation.Tooltip(source,modelPath,phase,queuedSource,queuedPath),source,modelPath,queuedSource,queuedPath);
    }
    string IdleStatus()
    {
        if(!ResolveModelExecutionPlan().IsReady)return AppText.Pick("Нет активных готовых моделей","No ready active models");
        return interactionPolicy.UseAgent(laboratory.Enabled)?AppText.StatusWaitingTask:ModelActivityPresentation.Label(ModelActivityPhase.Ready);
    }
    void SetActivityStatus(string text)=>SetActivityStatusDetailed(text,null,null);
    void SetActivityStatusDetailed(string text,ModelActivityPhase? phase,string? fullToolTip,string? panelModelSource=null,string? panelModelPath=null,string? panelQueuedSource=null,string? panelQueuedPath=null)
    {
        var display=AppText.TranslateStatus(text);
        activityError=phase==ModelActivityPhase.Error||display.StartsWith("Ошибка",StringComparison.Ordinal)||display.StartsWith("Error",StringComparison.Ordinal);
        var (background,border,dot,foreground)=phase switch
        {
            ModelActivityPhase.PreparingContext=>("SurfaceBrush24242E","BorderBrush4D4B59","MonitoringContextBrush","NeutralHeadingBrush"),
            ModelActivityPhase.Processing=>("SurfaceBrush24242E","BorderBrush4D4B59","NeutralHeadingBrush","NeutralHeadingBrush"),
            ModelActivityPhase.Planning=>("SurfaceBrush24242E","BorderBrush4D4B59","DevelopmentHighlightBrush","NeutralHeadingBrush"),
            ModelActivityPhase.Thinking=>("SurfaceBrush24242E","BorderBrush4D4B59","NeutralActiveBrush","NeutralHeadingBrush"),
            ModelActivityPhase.Generating=>("SurfaceBrush24242E","BorderBrush4D4B59","AgentGenerationPhaseBrush","NeutralHeadingBrush"),
            ModelActivityPhase.RunningTools=>("SurfaceBrush24242E","BorderBrush4D4B59","DevelopmentHighlightBrush","NeutralHeadingBrush"),
            ModelActivityPhase.Error=>("StatusErrorSurfaceBrush","StatusErrorBorderBrush","StatusErrorBrush","StatusErrorBrush"),
            ModelActivityPhase.Connecting or ModelActivityPhase.Loading or ModelActivityPhase.Disconnecting or ModelActivityPhase.Unloading=>("SurfaceBrush24242E","BorderBrush4D4B59","NeutralActiveBrush","NeutralHeadingBrush"),
            ModelActivityPhase.Queued or ModelActivityPhase.Ready or ModelActivityPhase.NotParticipating or ModelActivityPhase.Stopping=>("SurfaceBrush1E1E26","BorderBrush383643","NeutralSecondaryBrush","NeutralSecondaryBrush"),
            ModelActivityPhase.NotConnected or ModelActivityPhase.NotLoaded=>("SurfaceBrush1E1E26","BorderBrush383643","NeutralDisabledBrush","NeutralSecondaryBrush"),
            _=>display switch
        {
            _ when display.StartsWith("Ошибка",StringComparison.Ordinal)||display.StartsWith("Error",StringComparison.Ordinal) => ("StatusErrorSurfaceBrush","StatusErrorBorderBrush","StatusErrorBrush","StatusErrorBrush"),
            _ when display.StartsWith("Предупреждение",StringComparison.Ordinal)||display.StartsWith("Warning",StringComparison.Ordinal) => ("StatusWarningSurfaceBrush","StatusWarningBorderBrush","StatusWarningBrush","StatusWarningBrush"),
            "Генерирует ответ" or "Generating response" or "Ксения отвечает"
                => ("SurfaceBrush24242E","BorderBrush4D4B59","AgentGenerationPhaseBrush","NeutralHeadingBrush"),
            "Модель планирует действие" or "Model is planning an action"
                => ("SurfaceBrush24242E","BorderBrush4D4B59","DevelopmentHighlightBrush","NeutralHeadingBrush"),
            "Жду задание" or "Waiting for task"
                => ("SurfaceBrush24242E","BorderBrush4D4B59","NeutralSecondaryBrush","NeutralHeadingBrush"),
            "Модель размышляет" or "Model is thinking"
                => ("SurfaceBrush24242E","BorderBrush4D4B59","NeutralActiveBrush","NeutralHeadingBrush"),
            _ when display.EndsWith("…",StringComparison.Ordinal)||display.EndsWith("...",StringComparison.Ordinal)
                => ("SurfaceBrush24242E","BorderBrush4D4B59","NeutralActiveBrush","NeutralHeadingBrush"),
            _ when display.StartsWith("Работа с файлами",StringComparison.Ordinal)||display.StartsWith("Разработка:",StringComparison.Ordinal)||display.StartsWith("Dev:",StringComparison.Ordinal)||display.StartsWith("Working with files",StringComparison.Ordinal)
                => ("SurfaceBrush24242E","BorderBrush4D4B59","DevelopmentHighlightBrush","NeutralHeadingBrush"),
            _ => ("SurfaceBrush1E1E26","BorderBrush383643","NeutralDisabledBrush","NeutralSecondaryBrush")
        }};
        if(panelModelSource!=null&&phase is ModelActivityPhase modelPhase)
            EmbeddedLaboratory.SetModelActivity(panelModelSource,panelModelPath??string.Empty,modelPhase,dot,panelQueuedSource,panelQueuedPath);
        else EmbeddedLaboratory.SetPhase(display,dot);
        ActivityStatus.Text=display;ActivityStatus.ToolTip=fullToolTip??display;ActivityStatusBorder.Background=OrfenPalette.Get(background);ActivityStatusBorder.BorderBrush=OrfenPalette.Get(border);ActivityStatusDot.Fill=OrfenPalette.Get(dot);ActivityStatus.Foreground=OrfenPalette.Get(foreground);
    }
    void Window_StateChanged(object? s,EventArgs e){if(WindowState!=WindowState.Minimized)lastNonMinimizedState=WindowState;if(!closing&&WindowState==WindowState.Minimized){Hide();ShowInTaskbar=false;}QueueSettingsSnapshotRefresh();}
    void MainMinimize_Click(object s,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void MainMaximize_Click(object s,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void MainClose_Click(object s,RoutedEventArgs e)=>Close();
    public void RestoreFromTray(){Show();ShowInTaskbar=true;WindowState=lastNonMinimizedState;Activate();Topmost=true;Topmost=false;Focus();}
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (cpuCalibrationUiBusy || server.IsCpuCalibrationActive)
        {
            e.Cancel = true;
            if (!calibrationClosePending && localSettingsPanel is { CpuCalibrationRunning: true } panel)
            {
                calibrationClosePending = true;
                _ = CancelCalibrationAndCloseApplicationAsync(panel);
            }
            return;
        }
        if (calibrationClosePending) { e.Cancel = true; return; }
        settingsSnapshotTimer.Stop();try{CaptureInternalLayout();windowPlacement.Save(this,WindowState==WindowState.Minimized?lastNonMinimizedState==WindowState.Maximized:null);RefreshSettingsSnapshot();}catch{}closing=true;StopEmbeddedViews();gen?.Cancel();CloseVoice();server.StopAllAsync().GetAwaiter().GetResult();tray.Visible=false;tray.Dispose();base.OnClosing(e);
    }
    async Task CancelCalibrationAndCloseApplicationAsync(ControlPanelView panel)
    {
        await panel.CancelCpuCalibrationAsync();
        calibrationClosePending = false;
        Close();
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd,int attr,ref int value,int size);void SetDarkTitleBar(){var h=new WindowInteropHelper(this).Handle;var v=1;DwmSetWindowAttribute(h,20,ref v,sizeof(int));}
}
