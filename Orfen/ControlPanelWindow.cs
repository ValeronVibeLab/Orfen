using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.IO;
using System.Windows.Documents;
using System.Diagnostics;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using TabControl = System.Windows.Controls.TabControl;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using ListBox = System.Windows.Controls.ListBox;

namespace Orfen;

internal sealed record ModelPanelInfo(
    string Name, string Source, string Architecture, string Quantization, string FileSize,
    string Connection, string Identifier, string Protocol, string ApiKey,
    string MaximumContext, string ActiveContext, string SystemRole, string Tools, string Reasoning)
{
    static string Unknown => AppText.Pick("Не определено", "Unknown");
    static string NotApplicable => AppText.Pick("Не применимо", "Not applicable");
    static string Support(bool? value) => value switch
    {
        true => AppText.Pick("Поддерживается", "Supported"),
        false => AppText.Pick("Не поддерживается", "Not supported"),
        _ => Unknown
    };

    internal static ModelPanelInfo Read(bool local, string? selection, bool loaded, HybridModelEngine engine)
    {
        string name = string.IsNullOrWhiteSpace(selection) ? Unknown : selection;
        string architecture = Unknown, quantization = local ? Unknown : NotApplicable;
        string size = local ? Unknown : NotApplicable, maximum = Unknown;
        string active = Unknown, system = Unknown, tools = Unknown, reasoning = Unknown;
        if (local && !string.IsNullOrWhiteSpace(selection))
        {
            try
            {
                var files = GgufModelFiles.Resolve(selection);
                var identity = ModelIdentity.FromPath(files.FirstPath);
                name = identity.Name;
                architecture = files.Architecture ?? Unknown;
                quantization = identity.Quantization is { } q
                    ? q + AppText.Pick(" (по имени файла)", " (from filename)") : Unknown;
                size = $"{files.TotalBytes / 1073741824d:F2} GiB";
                maximum = files.ContextLimit.ToString("N0");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
            {
                name = Path.GetFileNameWithoutExtension(selection);
            }
        }
        if (local && loaded)
        {
            active = engine.ContextSize.ToString("N0") + AppText.Pick(" (при загрузке)", " (loaded)");
            system = Support(engine.ReportedLocalSystemRole);
            tools = Support(engine.ReportedLocalTools);
            reasoning = Support(engine.ThinkingSupport switch
            {
                ThinkingSupport.Supported => true,
                ThinkingSupport.Unsupported => false,
                _ => null
            });
        }
        if (!local && !string.IsNullOrWhiteSpace(selection) && OpenAiApiEngine.SupportsReasoningEffort(selection))
            reasoning = AppText.Pick("Поддерживается (по правилу Orfen)", "Supported (Orfen rule)");
        if (!local && !string.IsNullOrWhiteSpace(selection))
        {
            var capabilities = OpenAiModelContextCatalog.Resolve(selection);
            if (capabilities.MaximumContext is int max) maximum = max.ToString("N0") + " · OpenAI";
            if (loaded) active = capabilities.WorkingContext.ToString("N0") +
                (capabilities.IsConfirmed ? AppText.Pick(" (каталог OpenAI)", " (OpenAI catalog)") :
                    AppText.Pick(" (оценка Orfen)", " (Orfen estimate)"));
        }

        string protocol = local ? "llama-server · Chat Completions" :
            string.IsNullOrWhiteSpace(selection) ? Unknown :
            OpenAiApiEngine.UsesResponses(selection) ? "Responses API" : "Chat Completions";
        string key = local ? NotApplicable :
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY"))
                ? AppText.Pick("Отсутствует", "Missing") : AppText.Pick("Задан", "Present");
        return new(name, local ? "GGUF" : "OpenAI", architecture, quantization, size,
            loaded ? AppText.Pick("Подключено в Orfen", "Connected in Orfen") : AppText.Pick("Не подключено", "Not connected"),
            string.IsNullOrWhiteSpace(selection) ? Unknown : selection, protocol, key,
            maximum, active, system, tools, reasoning);
    }
}

internal sealed record ContextPanelInfo(string Maximum, string Configured, string Generation,
    string Source, bool HistoryEnabled, string HistoryDescription, string GlobalInstructions, string ChatInstructions);
internal sealed record MemoryPanelInfo(ChatSession? Chat,string ArchiveRoot);
internal sealed record InteractionParticipantPanelInfo(string ParticipantId,string ModelName,string DisplayName,
    string AutomaticName,string? DisplayNameOverride,string SourceKind,string ModelTooltip,
    bool RuntimeAvailable,bool Connected,bool IsActive,bool CanEdit,int Order);

internal sealed class ControlPanelView : System.Windows.Controls.UserControl
{
    internal int ApiWorkingContextLimit {get;private set;}=AppPreferences.FactoryApiWorkingContextLimit;
    internal int GgufWorkingContextLimit {get;private set;}=32768;
    TextBox? apiWorkLimitBox,ggufWorkLimitBox;
    internal bool LocalFullHistory {get;private set;}
    internal int HistoryTokenLimit {get;private set;}=8192;
    TextBox? historyLimitBox;
    CheckBox? fullHistoryCheck;
    internal string? RequestedEditor { get; private set; }
    internal AgentModuleSettings Modules { get; }
    internal bool InspectorEnabled { get; private set; }
    internal bool ApplyAgentSettings { get; private set; }
    internal bool CleanMode { get; private set; }
    internal AgentExecutionOptions ExecutionOptions { get; private set; }
    AgentExecutionOptions executionOriginal;
    AgentModuleSettings moduleOriginal=new();
    readonly Action refreshEnvironment;
    readonly Func<IReadOnlyDictionary<string,ContextComponent>>? contextComponents;
    readonly CpuCalibrationPanelActions? cpuCalibrationActions;
    TextBox? iterationBox, secondsBox, preparationBox;
    TabItem? agentTab;
    internal ModelProfile? LoadProfile { get; private set; }
    internal bool LoadChanged => LoadProfile != null && loadOriginal != null &&
        (!LoadProfile.SameLoadSettings(loadOriginal) || LoadProfile.MemoryPolicy != loadOriginal.MemoryPolicy);
    internal bool ProfileChanged => LoadProfile != null && loadOriginal != null &&
        (LoadChanged || LoadProfile.Temperature != loadOriginal.Temperature || LoadProfile.TopP != loadOriginal.TopP ||
         LoadProfile.TopK != loadOriginal.TopK || LoadProfile.MinP != loadOriginal.MinP ||
         LoadProfile.RepeatPenalty != loadOriginal.RepeatPenalty || LoadProfile.FrequencyPenalty != loadOriginal.FrequencyPenalty ||
         LoadProfile.PresencePenalty != loadOriginal.PresencePenalty || LoadProfile.MaxTokens != loadOriginal.MaxTokens ||
         LoadProfile.Seed != loadOriginal.Seed || LoadProfile.ThinkingEnabled != loadOriginal.ThinkingEnabled ||
         !LoadProfile.StopSequences.SequenceEqual(loadOriginal.StopSequences));
    internal int CloudMaxTokens { get; private set; }
    internal bool CloudMaxChanged => CloudMaxTokens != initialCloudMaxTokens;
    int initialCloudMaxTokens;
    internal string? CloudEffort { get; private set; }
    internal bool CloudEffortChanged => CloudEffort != initialCloudEffort;
    string? initialCloudEffort;
    ModelProfile? loadOriginal;
    readonly Dictionary<string, TextBox> generationFields = new();
    CheckBox? thinkingBox;
    ComboBox? effortBox;
    readonly Dictionary<string, TextBox> loadFields = new();
    ComboBox? contextMode, loadMode, kvCacheMode;
    int manualContextSizeDraft=32768;
    TextBlock? loadError;
    StackPanel? cpuCalibrationResultHost;
    TextBlock? cpuCalibrationStatus, cpuCalibrationCurrent, cpuCalibrationElapsed;
    Button? cpuCalibrationStart, cpuCalibrationCancel, cpuCalibrationUse, cpuCalibrationKeep, cpuCalibrationRepeat;
    ComboBox? cpuCalibrationBudget;
    CancellationTokenSource? cpuCalibrationCancellation;
    Task? cpuCalibrationTask;
    DispatcherTimer? cpuCalibrationTimer;
    Stopwatch? cpuCalibrationClock;
    CpuCalibrationProgress? cpuCalibrationProgress;
    CpuCalibrationRunOutcome? cpuCalibrationOutcome;
    CpuCalibrationPreviousResult? cpuCalibrationPrevious;
    readonly Dictionary<TextBox, bool> cpuCalibrationEditorStates = new();
    bool cpuCalibrationContextModeEnabled, cpuCalibrationLoadModeEnabled, cpuCalibrationKvCacheEnabled, cpuCalibrationCancellationRequested;
    bool cpuCalibrationKeepCurrent;
    internal bool CpuCalibrationRunning => cpuCalibrationTask is not null;
    internal string GlobalInstructions => globalInstructionsBox?.Text ?? "";
    internal string ChatInstructions => chatInstructionsBox?.Text ?? "";
    TextBox? globalInstructionsBox, chatInstructionsBox;
    ListBox? contextComponentList;
    ListBox? memoryComponentList;
    ListBox? experimentalComponentList;
    TextBox? workingMemoryBox;
    Guid? workingMemoryTaskId;
    string originalWorkingMemory="";
    Guid? originalWorkingMemoryTaskId;
    internal bool WorkingMemoryChanged=>workingMemoryBox!=null&&
        (workingMemoryBox.Text!=originalWorkingMemory||workingMemoryTaskId!=originalWorkingMemoryTaskId);
    internal Guid? WorkingMemoryTaskId=>workingMemoryTaskId;
    internal string WorkingMemoryDocument=>workingMemoryBox?.Text??"";
    readonly Dictionary<string,string> instructionDrafts;
    Dictionary<string,string> originalInstructionDrafts;
    StackPanel? interactionParticipantsPanel;
    InteractionParticipantPanelInfo[]? lastInteractionParticipants;
    StackPanel? lastInteractionParticipantsHost;
    string? lastInteractionParticipantsLanguage;
    bool rebuildingInteractionParticipants;
    string originalGlobalInstructions,originalChatInstructions;
    bool originalCleanMode,originalInspectorEnabled,originalRemoveMarkdown,originalRemoveEmoji;
    bool originalLocalFullHistory;
    int originalHistoryTokenLimit,originalApiWorkingContextLimit,originalGgufWorkingContextLimit;
    internal IReadOnlyDictionary<string,string> InstructionTemplates=>instructionDrafts;
    internal bool InstructionsDirty=>GlobalInstructions!=originalGlobalInstructions||ChatInstructions!=originalChatInstructions||
        instructionDrafts.Count!=originalInstructionDrafts.Count||instructionDrafts.Any(x=>!originalInstructionDrafts.TryGetValue(x.Key,out var value)||value!=x.Value);
    internal bool HasUnsavedChanges=>InstructionsDirty||ProfileChanged||CloudMaxChanged||CloudEffortChanged||CleanMode!=originalCleanMode||
        InspectorEnabled!=originalInspectorEnabled||RemoveMarkdown!=originalRemoveMarkdown||RemoveEmoji!=originalRemoveEmoji||
        LocalFullHistory!=originalLocalFullHistory||HistoryTokenLimit!=originalHistoryTokenLimit||
        ApiWorkingContextLimit!=originalApiWorkingContextLimit||GgufWorkingContextLimit!=originalGgufWorkingContextLimit||
        ExecutionOptions!=executionOriginal||!SameModules(Modules,moduleOriginal)||WorkingMemoryChanged;
    internal Func<bool>? ConfirmDiscardInstructions {get;set;}
    internal event Action<string>? ActionRequested;
    internal Action<string,string?>? ParticipantDisplayNameChanged { get; }
    internal TabControl Tabs=>tabs;
    internal TextBlock LoadError=>loadError!;
    internal bool RemoveMarkdown { get; private set; }
    internal bool RemoveEmoji { get; private set; }
    internal Action? SaveVoiceSettings { get; set; }
    internal bool ConfirmClose()
    {
        if(!HasUnsavedChanges)return true;
        if(ConfirmDiscardInstructions!=null)return ConfirmDiscardInstructions();
        var owner=Window.GetWindow(this)??System.Windows.Application.Current.MainWindow;
        return OrfenDialog.Confirm(owner,AppText.Pick("Несохранённые изменения","Unsaved changes"),
            AppText.Pick("Закрыть настройки без сохранения?","Close settings without applying changes?"),
            AppText.Pick("Изменения не применены. Закрыть настройки?","Some changes have not been applied. Close settings?"),
            AppText.Pick("Закрыть без сохранения","Discard and close"),AppText.Pick("Продолжить редактирование","Keep editing"));
    }
    internal void AcceptChanges()
    {
        originalGlobalInstructions=GlobalInstructions;originalChatInstructions=ChatInstructions;
        originalInstructionDrafts=new(instructionDrafts);loadOriginal=LoadProfile?.Copy();
        originalWorkingMemory=WorkingMemoryDocument;originalWorkingMemoryTaskId=workingMemoryTaskId;
        initialCloudMaxTokens=CloudMaxTokens;initialCloudEffort=CloudEffort;
        originalCleanMode=CleanMode;originalInspectorEnabled=InspectorEnabled;originalRemoveMarkdown=RemoveMarkdown;originalRemoveEmoji=RemoveEmoji;
        originalLocalFullHistory=LocalFullHistory;originalHistoryTokenLimit=HistoryTokenLimit;
        originalApiWorkingContextLimit=ApiWorkingContextLimit;originalGgufWorkingContextLimit=GgufWorkingContextLimit;
        executionOriginal=ExecutionOptions;moduleOriginal=CopyModules(Modules);
    }
    internal void DetachSections()
    {
        if(Content is DockPanel root){root.Children.Remove(loadError);root.Children.Remove(tabs);}
    }
    static AgentModuleSettings CopyModules(AgentModuleSettings source)=>new(){MemoryRead=source.MemoryRead,MemoryWrite=source.MemoryWrite,
        CommentActions=source.CommentActions,InitialAnalysis=source.InitialAnalysis,PeriodicAnalysis=source.PeriodicAnalysis,
        AnalysisInterval=source.AnalysisInterval,TaskObservation=source.TaskObservation,ToolRecovery=source.ToolRecovery,EvidenceObservation=source.EvidenceObservation};
    static bool SameModules(AgentModuleSettings a,AgentModuleSettings b)=>a.MemoryRead==b.MemoryRead&&a.MemoryWrite==b.MemoryWrite&&
        a.CommentActions==b.CommentActions&&a.InitialAnalysis==b.InitialAnalysis&&a.PeriodicAnalysis==b.PeriodicAnalysis&&
        a.AnalysisInterval==b.AnalysisInterval&&a.TaskObservation==b.TaskObservation&&a.ToolRecovery==b.ToolRecovery&&a.EvidenceObservation==b.EvidenceObservation;
    readonly TabControl tabs = new() { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenTabControlStyle") };

    internal ControlPanelView(bool local, bool loaded, bool canEdit, bool canReason, ModelPanelInfo model,
        AgentModuleSettings modules, bool inspector, ResponseProcessingPreferences display, ModelProfile? loadProfile, ThinkingSupport thinkingSupport, string? cloudEffort, ContextPanelInfo contextInfo,
        AgentExecutionOptions executionOptions, Action refreshEnvironment, int cloudMaxTokens=0, bool cleanMode=false, bool developmentMode=false, bool localFullHistory=false, int historyTokenLimit=8192,
        int apiWorkingContextLimit=65536, int ggufWorkingContextLimit=32768, Func<IReadOnlyDictionary<string,ContextComponent>>? contextComponents=null,
        IReadOnlyDictionary<string,string>? instructionTemplates=null,MemoryPanelInfo? memoryInfo=null,
        IReadOnlyList<InteractionParticipantPanelInfo>? interactionParticipants=null,
        CpuCalibrationPanelActions? cpuCalibrationActions=null,
        Action<string,string?>? participantDisplayNameChanged=null)
    {
        ParticipantDisplayNameChanged=participantDisplayNameChanged;
        instructionDrafts=instructionTemplates==null?new():new(instructionTemplates);
        originalInstructionDrafts=new(instructionDrafts);
        originalGlobalInstructions=contextInfo.GlobalInstructions;originalChatInstructions=contextInfo.ChatInstructions;
        CleanMode=cleanMode;
        Modules = new AgentModuleSettings
        {
            MemoryRead = modules.MemoryRead, MemoryWrite = modules.MemoryWrite,
            CommentActions = modules.CommentActions, InitialAnalysis = modules.InitialAnalysis,
            PeriodicAnalysis = modules.PeriodicAnalysis, AnalysisInterval = modules.AnalysisInterval,
            TaskObservation = modules.TaskObservation, ToolRecovery = modules.ToolRecovery,
            EvidenceObservation = modules.EvidenceObservation
        };
        moduleOriginal=CopyModules(Modules);
        ApiWorkingContextLimit=Math.Max(1,apiWorkingContextLimit);
        GgufWorkingContextLimit=Math.Max(1,ggufWorkingContextLimit);
        LocalFullHistory=localFullHistory;
        HistoryTokenLimit=Math.Max(1,historyTokenLimit);
        executionOriginal = ExecutionOptions = executionOptions;
        this.refreshEnvironment = refreshEnvironment;
        this.contextComponents=contextComponents;
        this.cpuCalibrationActions=cpuCalibrationActions;
        loadOriginal = loadProfile?.Copy();
        initialCloudEffort = CloudEffort = cloudEffort;
        initialCloudMaxTokens=CloudMaxTokens=cloudMaxTokens;
        InspectorEnabled = inspector;
        RemoveMarkdown = display.RemoveMarkdown;
        RemoveEmoji = display.RemoveEmoji;
        originalCleanMode=CleanMode;originalInspectorEnabled=InspectorEnabled;originalRemoveMarkdown=RemoveMarkdown;originalRemoveEmoji=RemoveEmoji;
        originalLocalFullHistory=LocalFullHistory;originalHistoryTokenLimit=HistoryTokenLimit;
        originalApiWorkingContextLimit=ApiWorkingContextLimit;originalGgufWorkingContextLimit=GgufWorkingContextLimit;

        var root = new DockPanel { Margin = UiLayout.AuxiliaryContentPadding };
        Content = root;
        loadError = new TextBlock { Foreground = OrfenPalette.Get("TextBrushD28E93"), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        DockPanel.SetDock(loadError, Dock.Bottom);
        root.Children.Add(loadError);

        root.Children.Add(tabs);
        var pages = new[]
        {
            ("Модель", "Model"), ("Загрузка", "Loading"), ("Генерация", "Generation"),
            ("Контекст", "Context"), ("Взаимодействие", "Interaction"), ("Память", "Memory"), ("Агент", "Agent"),
            ("Экспериментальные", "Experimental"), ("Отображение", "Display")
        };
        var modeHints=new List<TextBlock>();
        void RefreshModeHints()
        {
            foreach(var hint in modeHints)
            {
                hint.Visibility=CleanMode||!developmentMode?Visibility.Visible:Visibility.Collapsed;
                hint.Text=CleanMode?AppText.Pick("Чистый режим отключает агентские механизмы. Настройки можно подготовить заранее.", "Clean Mode disables agent mechanisms. Settings can be configured in advance."):
                    AppText.Pick("Механизмы применяются в режиме разработки. Настройки можно изменить заранее.", "These mechanisms apply in development mode. Settings can be configured in advance.");
            }
        }
        foreach (var (ru, en) in pages)
        {
            var body = new StackPanel { Margin = UiLayout.PanelPadding };
            if (ru == "Модель") AddModelBlocks(body, model, local);
            else if (ru == "Контекст") AddContextSettings(body, contextInfo, local);
            else if (ru == "Взаимодействие") AddInteractionSettings(body,interactionParticipants);
            else if (ru == "Память") AddMemorySettings(body,memoryInfo);
            else if (ru == "Загрузка") AddLoadSettings(body);
            else if (ru == "Генерация") AddGenerationSettings(body, local, canReason, thinkingSupport);
            else if (ru == "Отображение")
            {
                var markdown = new CheckBox { Content = AppText.Pick("Форматировать Markdown в чате", "Format Markdown in chat"), IsChecked = RemoveMarkdown, Margin = UiLayout.SectionGapMargin };
                var emoji = new CheckBox { Content = AppText.Pick("Убирать эмодзи", "Strip emoji"), IsChecked = RemoveEmoji, Margin = UiLayout.SectionGapMargin };
                markdown.Checked += (_, _) => RemoveMarkdown = true;
                markdown.Unchecked += (_, _) => RemoveMarkdown = false;
                emoji.Checked += (_, _) => RemoveEmoji = true;
                emoji.Unchecked += (_, _) => RemoveEmoji = false;
                var displayGroup = new StackPanel();
                body.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = displayGroup });
                displayGroup.Children.Add(markdown);
                displayGroup.Children.Add(emoji);
                displayGroup.Children.Add(new TextBlock { Text = AppText.Pick("Исходный ответ модели сохраняется без изменений.", "The raw model response is saved unchanged."), TextWrapping = TextWrapping.Wrap, Foreground = OrfenPalette.Get("TextBrush8C8C8C"), Margin = UiLayout.SectionTopMargin });
            }
            else if (ru is not ("Память" or "Агент" or "Экспериментальные"))
            {
                body.Children.Add(new TextBlock
                {
                    Text = AppText.Pick("Раздел настроек", "Settings section") + " · " + AppText.Pick(ru, en),
                    Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSectionTitleStyle"),
                    Margin = UiLayout.SectionGapMargin
                });
                body.Children.Add(new TextBlock
                {
                    Text = AppText.Pick("Поля этого раздела будут перенесены в панель на следующем этапе.", "Settings for this section will be moved into the panel in a later stage."),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = UiLayout.SectionGapMargin
                });
            }

            if (ru is "Агент" or "Экспериментальные")
            {
                if(ru=="Агент")
                {
                    var cleanToggle=new System.Windows.Controls.Primitives.ToggleButton {
                        Content=AppText.Pick("Чистый режим","Clean Mode"), IsChecked=CleanMode,
                        Style=(Style)FindResource("CleanModeControlStyle"), Height=UiLayout.ToggleHeight,
                        HorizontalAlignment=HorizontalAlignment.Left, Margin=UiLayout.SectionGapMargin
                    };
                    cleanToggle.Checked+=(_,_)=>{CleanMode=true;RefreshModeHints();};
                    cleanToggle.Unchecked+=(_,_)=>{CleanMode=false;RefreshModeHints();};
                    body.Children.Add(cleanToggle);
                }
                var modeHint=new TextBlock {
                    TextWrapping=TextWrapping.Wrap, Foreground=OrfenPalette.Get("TextBrushBEBEBE"), Margin=UiLayout.SectionGapMargin
                };
                modeHints.Add(modeHint);
                RefreshModeHints();
                body.Children.Add(modeHint);
                AddAgentSettings(body, ru);
            }

            var tab = new TabItem
            {
                Header = AppText.Pick(ru, en),
                Tag=ru,
                Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenTabItemStyle"),
                Content = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Content = body
                }
            };
            tabs.Items.Add(tab);
            if (ru == "Агент") agentTab = tab;
        }
        tabs.SelectedIndex = 0;
        OrfenAuxiliaryTheme.ApplySettingsResources(this);
    }

    internal void UpdateInteractionParticipants(IReadOnlyList<InteractionParticipantPanelInfo> participants)
    {
        if(interactionParticipantsPanel is not{} host)return;
        if(ReferenceEquals(lastInteractionParticipantsHost,host)&&string.Equals(lastInteractionParticipantsLanguage,AppText.Language,StringComparison.Ordinal)&&
            lastInteractionParticipants is not null&&lastInteractionParticipants.SequenceEqual(participants))return;
        var focusedName=System.Windows.Input.Keyboard.FocusedElement as TextBox;
        string? editingParticipantId=focusedName?.Tag as string;
        bool preserveEditing=focusedName is not null&&!string.IsNullOrWhiteSpace(editingParticipantId)&&
            participants.Any(item=>string.Equals(item.ParticipantId,editingParticipantId,StringComparison.OrdinalIgnoreCase));
        string? draftText=preserveEditing?focusedName!.Text:null;
        int selectionStart=preserveEditing?focusedName!.SelectionStart:0;
        int selectionLength=preserveEditing?focusedName!.SelectionLength:0;
        lastInteractionParticipants=participants.ToArray();
        lastInteractionParticipantsHost=host;
        lastInteractionParticipantsLanguage=AppText.Language;
        rebuildingInteractionParticipants=true;
        host.Children.Clear();
        if(participants.Count==0)
        {
            host.Children.Add(new TextBlock{Text=AppText.Pick("Нет настроенных участников.","No configured participants."),
                Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle")});
            rebuildingInteractionParticipants=false;
            return;
        }
        Grid NewRow()
        {
            var grid=new Grid{Margin=new Thickness(0,0,0,3)};
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(34)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.4,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2.4,GridUnitType.Star)});
            return grid;
        }
        void Cell(Grid row,int column,string text,string brush,string? tooltip=null,bool heading=false)
        {
            var label=new TextBlock{Text=text,Foreground=OrfenPalette.Get(brush),TextTrimming=TextTrimming.CharacterEllipsis,
                TextWrapping=TextWrapping.NoWrap,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,4,8,4),
                ToolTip=tooltip??text,FontWeight=heading?UiTypography.Emphasis:FontWeights.Normal};
            Grid.SetColumn(label,column);row.Children.Add(label);
        }
        var header=NewRow();
        Cell(header,0,"#","MutedBrush",heading:true);
        Cell(header,1,AppText.Pick("Модель","Model"),"MutedBrush",heading:true);
        Cell(header,2,AppText.Pick("Источник","Source"),"MutedBrush",heading:true);
        Cell(header,3,AppText.Pick("Подключение","Connection"),"MutedBrush",heading:true);
        Cell(header,4,AppText.Pick("Участие","Participation"),"MutedBrush",heading:true);
        Cell(header,5,AppText.Pick("Имя участника","Participant name"),"MutedBrush",heading:true);
        host.Children.Add(header);
        foreach(var participant in participants)
        {
            string source=participant.SourceKind switch
            {
                ModelSourceKind.LocalGguf=>AppText.Pick("Локальная GGUF","Local GGUF"),
                ModelSourceKind.OpenAiApi=>"OpenAI API",
                ""=>AppText.Pick("Неизвестный источник","Unknown source"),
                _=>participant.SourceKind
            };
            string connection=!participant.RuntimeAvailable?AppText.Pick("Runtime недоступен","Runtime unavailable"):
                participant.Connected?AppText.Pick("Подключено","Connected"):AppText.Pick("Не подключено","Not connected");
            var sourceBrush=participant.SourceKind==ModelSourceKind.LocalGguf?"ModelLocalTextBrush":
                participant.SourceKind==ModelSourceKind.OpenAiApi?"ModelApiTextBrush":"NeutralTextBrush";
            var row=NewRow();
            Cell(row,0,participant.Order.ToString(System.Globalization.CultureInfo.InvariantCulture),"NeutralSecondaryBrush");
            Cell(row,1,participant.ModelName,sourceBrush,participant.ModelTooltip);
            Cell(row,2,source,"NeutralTextBrush",participant.SourceKind);
            Cell(row,3,connection,participant.Connected?"StatusSuccessBrush":"NeutralDisabledBrush");
            Cell(row,4,participant.IsActive?AppText.Pick("Участвует","Included"):AppText.Pick("Выключено","Off"),
                participant.IsActive?"NeutralActiveBrush":"NeutralDisabledBrush");
            var nameEditor=new Grid{Margin=new Thickness(4,2,4,2),VerticalAlignment=VerticalAlignment.Center};
            nameEditor.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            nameEditor.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            nameEditor.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            nameEditor.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var nameBox=new TextBox{Text=participant.DisplayNameOverride??string.Empty,Tag=participant.ParticipantId,MinWidth=0,Height=UiLayout.ComboBoxHeight,
                VerticalContentAlignment=VerticalAlignment.Center,IsEnabled=ParticipantDisplayNameChanged!=null&&participant.CanEdit,
                Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsTextBoxStyle"),
                ToolTip=AppText.Pick("Пустое поле использует автоматическое имя","Leave empty to use the automatic name")};
            AutomationProperties.SetName(nameBox,AppText.Pick($"Пользовательское имя участника {participant.Order}",$"Participant display name override {participant.Order}"));
            void CommitName()
            {
                if(ParticipantDisplayNameChanged==null)return;
                string? value=string.IsNullOrWhiteSpace(nameBox.Text)?null:nameBox.Text.Trim();
                string? old=string.IsNullOrWhiteSpace(participant.DisplayNameOverride)?null:participant.DisplayNameOverride.Trim();
                if(!string.Equals(value,old,StringComparison.Ordinal))ParticipantDisplayNameChanged(participant.ParticipantId,value);
            }
            nameBox.LostKeyboardFocus+=(_,_)=>{if(!rebuildingInteractionParticipants)CommitName();};
            nameBox.PreviewKeyDown+=(_,e)=>
            {
                if(e.Key!=System.Windows.Input.Key.Enter)return;
                e.Handled=true;CommitName();System.Windows.Input.Keyboard.ClearFocus();
            };
            Grid.SetColumn(nameBox,0);nameEditor.Children.Add(nameBox);
            var resetName=new Button{Content="↺",Width=30,MinWidth=30,Height=UiLayout.ComboBoxHeight,Padding=new Thickness(0),
                Margin=new Thickness(4,0,0,0),Style=OrfenAuxiliaryTheme.ResourceStyle("QuietButton"),
                IsEnabled=ParticipantDisplayNameChanged!=null&&participant.CanEdit&&!string.IsNullOrWhiteSpace(participant.DisplayNameOverride),
                ToolTip=AppText.Pick("Сбросить к автоматическому имени","Reset to automatic name")};
            AutomationProperties.SetName(resetName,resetName.ToolTip.ToString());
            resetName.Click+=(_,_)=>{nameBox.Text=string.Empty;CommitName();};
            Grid.SetColumn(resetName,1);nameEditor.Children.Add(resetName);
            var automatic=new TextBlock{Text=AppText.Pick($"Автоматически: {participant.AutomaticName}",$"Automatic: {participant.AutomaticName}"),
                Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle"),TextTrimming=TextTrimming.CharacterEllipsis,
                ToolTip=participant.AutomaticName,Margin=new Thickness(0,2,0,0)};
            Grid.SetRow(automatic,1);Grid.SetColumnSpan(automatic,2);nameEditor.Children.Add(automatic);
            Grid.SetColumn(nameEditor,5);row.Children.Add(nameEditor);
            host.Children.Add(row);
        }
        rebuildingInteractionParticipants=false;
        if(preserveEditing&&draftText is not null)
        {
            host.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>
            {
                var editor=host.Children.OfType<Grid>().SelectMany(row=>row.Children.OfType<Grid>())
                    .SelectMany(grid=>grid.Children.OfType<TextBox>())
                    .FirstOrDefault(box=>string.Equals(box.Tag as string,editingParticipantId,StringComparison.OrdinalIgnoreCase));
                if(editor is null||!editor.IsEnabled)return;
                editor.Text=draftText;
                editor.Focus();
                System.Windows.Input.Keyboard.Focus(editor);
                editor.Select(Math.Clamp(selectionStart,0,editor.Text.Length),Math.Clamp(selectionLength,0,editor.Text.Length-Math.Clamp(selectionStart,0,editor.Text.Length)));
            }));
        }
    }

    void AddInteractionSettings(StackPanel body,IReadOnlyList<InteractionParticipantPanelInfo>? participants)
    {
        string T(string ru,string en)=>AppText.Pick(ru,en);
        var participantSection=new StackPanel();
        participantSection.Children.Add(new TextBlock{Text=T("Участники взаимодействия","Interaction participants"),
            Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle")});
        participantSection.Children.Add(new TextBlock{Text=T("Порядок и участие берутся из основных элементов управления. Состояние подключения отражает текущий runtime.",
            "Order and participation come from the main controls. Connection status reflects the current runtime."),
            Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle"),Margin=UiLayout.SectionTopMargin});
        interactionParticipantsPanel=new StackPanel{Margin=UiLayout.SectionTopMargin};
        participantSection.Children.Add(interactionParticipantsPanel);
        body.Children.Add(new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"),Child=participantSection});
        UpdateInteractionParticipants(participants??Array.Empty<InteractionParticipantPanelInfo>());

        var instructionSection=new StackPanel();
        instructionSection.Children.Add(new TextBlock{Text=T("Инструкции взаимодействия","Interaction instructions"),
            Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle")});
        instructionSection.Children.Add(new TextBlock{Text=T("Эти тексты используются для совместного диалога и передачи задачи следующему участнику в режиме разработки.",
            "These texts are used for joint chat and task handoff to the next participant in development mode."),
            Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle"),Margin=UiLayout.SectionTopMargin});
        var grid=new Grid{Height=360,Margin=UiLayout.SectionTopMargin};
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(220)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var list=new ListBox{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenContextComponentListStyle"),
            ItemContainerStyle=OrfenAuxiliaryTheme.ResourceStyle("OrfenContextComponentListItemStyle"),
            Margin=new Thickness(0,0,8,0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        list.Items.Add(new ListBoxItem{Content=T("Совместный диалог","Hybrid dialogue"),Tag="hybrid",ToolTip=T("Инструкция для последовательных ответов моделей в чате.","Instruction for sequential model replies in chat.")});
        list.Items.Add(new ListBoxItem{Content=T("Передача задачи","Task handoff"),Tag="handoff",ToolTip=T("Инструкция при передаче результатов следующему участнику в разработке.","Instruction used when passing results to the next development participant.")});
        grid.Children.Add(list);
        var detail=new Grid();
        detail.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        detail.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        detail.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        detail.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        Grid.SetColumn(detail,1);grid.Children.Add(detail);
        var title=new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle"),TextWrapping=TextWrapping.Wrap};
        detail.Children.Add(title);
        var description=new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle"),TextWrapping=TextWrapping.Wrap};
        Grid.SetRow(description,1);detail.Children.Add(description);
        var editor=new TextBox{AcceptsReturn=true,AcceptsTab=true,TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=VerticalAlignment.Top,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=UiLayout.SectionGapMargin};
        Grid.SetRow(editor,2);detail.Children.Add(editor);
        string? activeKey=null;bool loadingInstruction=false;
        editor.TextChanged+=(_,_)=>{if(!loadingInstruction&&activeKey!=null)instructionDrafts[activeKey]=editor.Text;};
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        Grid.SetRow(actions,3);detail.Children.Add(actions);
        var clear=new Button{Content=T("Очистить","Clear"),Style=OrfenAuxiliaryTheme.ResourceStyle("QuietButton"),Padding=UiLayout.ButtonPadding,MinHeight=UiLayout.ButtonHeight};
        var reset=new Button{Content=T("По умолчанию","Default"),Style=OrfenAuxiliaryTheme.ResourceStyle("QuietButton"),Padding=UiLayout.ButtonPadding,
            MinHeight=UiLayout.ButtonHeight,Margin=UiLayout.TrailingActionGap};
        actions.Children.Add(clear);actions.Children.Add(reset);
        void SelectInstruction()
        {
            if(list.SelectedItem is not ListBoxItem selected||selected.Tag is not string key)return;
            activeKey=key;title.Text=selected.Content?.ToString()??"";description.Text=selected.ToolTip?.ToString()??"";
            loadingInstruction=true;
            try{editor.Text=instructionDrafts.TryGetValue(key,out var custom)?custom:EditableInstructions.Factory(key)!;}
            finally{loadingInstruction=false;}
        }
        list.SelectionChanged+=(_,_)=>SelectInstruction();
        clear.Click+=(_,_)=>{if(activeKey!=null){editor.Text="";instructionDrafts[activeKey]="";}};
        reset.Click+=(_,_)=>{if(activeKey!=null){var key=activeKey;editor.Text=EditableInstructions.Factory(key)!;instructionDrafts.Remove(key);}};
        list.SelectedIndex=0;
        instructionSection.Children.Add(grid);
        body.Children.Add(new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"),Child=instructionSection});
    }

    internal static (double Min,double Max,double Step) GenerationSliderRange(string key) => key switch
    {
        "temperature" => (0d, 2d, 0.05d),
        "topP" or "minP" => (0d, 1d, 0.01d),
        "repeat" => (0d, 2d, 0.01d),
        "frequency" or "presence" => (-2d, 2d, 0.1d),
        _ => throw new ArgumentOutOfRangeException(nameof(key))
    };

    static void AttachIntegerStep(TextBox box, int step)
    {
        box.PreviewKeyDown += (_, e) =>
        {
            if(e.Key is not (System.Windows.Input.Key.Up or System.Windows.Input.Key.Down))return;
            if(!box.IsEnabled)return;
            string text=box.Text.Trim();
            if(string.Equals(text,"Auto",StringComparison.OrdinalIgnoreCase))text="0";
            if(!int.TryParse(text,System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out int value))return;
            long next=(long)value+(e.Key==System.Windows.Input.Key.Up?step:-step);
            if(next>=int.MinValue && next<=int.MaxValue)
                box.Text=next.ToString(System.Globalization.CultureInfo.InvariantCulture);
            e.Handled=true;
        };
    }

    // Shared layout for short settings. The editor remains the original control.
    internal static Grid SettingRow(string label, string? hint, FrameworkElement editor)
    {
        var row = new Grid { Margin = UiLayout.FieldMargin };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var caption = new StackPanel { Margin = UiLayout.HorizontalActionGap, VerticalAlignment = VerticalAlignment.Center };
        caption.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(hint))
            caption.Children.Add(new TextBlock { Text = hint, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle") });
        row.Children.Add(caption);
        editor.Width = 220;
        editor.Height = UiLayout.ComboBoxHeight;
        editor.VerticalAlignment = VerticalAlignment.Center;
        editor.Margin = new Thickness(0);
        Grid.SetColumn(editor, 1);
        row.Children.Add(editor);
        return row;
    }

    static void SetSettingsValueAccent(TextBox box, string brushKey)
    {
        var style = new Style(typeof(TextBox), OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsTextBoxStyle"));
        style.Setters.Add(new Setter(TextBox.ForegroundProperty, OrfenPalette.Get(brushKey)));
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(TextBox.ForegroundProperty, OrfenPalette.Get("TextBrush707070")));
        style.Triggers.Add(disabled);
        box.Style = style;
    }

    static bool IsNumericContextValue(string value) => decimal.TryParse(value,
        System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.CurrentCulture, out _);

    void AddMemorySettings(StackPanel body,MemoryPanelInfo? info)
    {
        string T(string ru,string en)=>AppText.Pick(ru,en);
        var chat=info?.Chat;
        var tasks=new TaskMemorySession(info?.ArchiveRoot??string.Empty,chat?.Id,
            new ReflectivePlan{Modules=new MemoryModuleOptions()});
        var snapshots=tasks.ReadSnapshots();
        workingMemoryTaskId=tasks.ActiveTaskId;
        originalWorkingMemoryTaskId=workingMemoryTaskId;
        originalWorkingMemory=tasks.ActiveDocument??"";
        var operations=chat==null?Array.Empty<AgentHistoryArchive.ArchivedOperation>():
            AgentHistoryArchive.ReadDialogueOperations(info!.ArchiveRoot,chat.Id,chat.Messages).ToArray();

        var grid=new Grid{Height=500,Margin=UiLayout.SectionGapMargin};
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(220)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        body.Children.Add(grid);
        var list=memoryComponentList=new ListBox{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenContextComponentListStyle"),
            ItemContainerStyle=OrfenAuxiliaryTheme.ResourceStyle("OrfenContextComponentListItemStyle"),
            Height=500,Margin=new Thickness(0,0,8,0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        grid.Children.Add(list);

        var detail=new Grid();
        detail.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        detail.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        detail.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        Grid.SetColumn(detail,1);grid.Children.Add(detail);
        var title=new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle"),TextWrapping=TextWrapping.Wrap};detail.Children.Add(title);
        var status=new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle"),TextWrapping=TextWrapping.Wrap,Margin=UiLayout.SectionTopMargin};
        Grid.SetRow(status,1);detail.Children.Add(status);
        var pages=new Grid();Grid.SetRow(pages,2);detail.Children.Add(pages);
        var pageByKey=new Dictionary<string,UIElement>(StringComparer.Ordinal);
        void Page(string key,UIElement element){pageByKey[key]=element;pages.Children.Add(element);}

        var memorySettings=new StackPanel{Margin=UiLayout.SectionGapMargin};
        AddAgentSettings(memorySettings,"Память");
        Page("settings",new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=memorySettings});

        TextBox Viewer(string text)=>new(){Text=text,IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=UiLayout.SectionGapMargin};
        var historyViewer=new System.Windows.Controls.RichTextBox{IsReadOnly=true,IsDocumentEnabled=false,AcceptsReturn=true,
            VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=UiLayout.SectionGapMargin,
            Background=System.Windows.Media.Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),
            Foreground=OrfenPalette.Get("TextBrushC8C8C8"),FontFamily=(System.Windows.Media.FontFamily)FindResource("ChatFont"),
            FontSize=UiTypography.AuxiliaryTitle};
        if(chat==null)
            historyViewer.Document.Blocks.Add(new Paragraph(new Run(T("Чат недоступен.","Chat is unavailable."))));
        else if(chat.Messages.Count==0)
            historyViewer.Document.Blocks.Add(new Paragraph(new Run(T("В истории этого чата пока нет сообщений.","This chat has no saved messages yet."))));
        else
        {
            foreach(var message in chat.Messages)
            {
                string author=message.role switch
                {
                    "user"=>AppText.UserSender,
                    "assistant"=>ChatAttribution.Label(message),
                    "activity"=>ChatAttribution.Label(message),
                    _=>message.role
                };
                var authorBrush=OrfenPalette.Get(ChatAttribution.SenderColorResourceKey(message));
                var authorParagraph=new Paragraph{Margin=new Thickness(0,0,0,2)};
                if(message.role=="activity")
                {
                    var name=ChatAttribution.ModelName(message);
                    authorParagraph.Inlines.Add(new Run(string.IsNullOrWhiteSpace(name)?AppText.ModelSender:$"{AppText.ModelSender} · {name}")
                        {Foreground=authorBrush,FontWeight=UiTypography.Emphasis});
                    authorParagraph.Inlines.Add(new Run($" · {AppText.Pick("итерация","iteration")} {message.AgentIteration?.ToString()??"—"}")
                        {Foreground=OrfenPalette.Get("NeutralSecondaryBrush"),FontWeight=UiTypography.Emphasis});
                }
                else authorParagraph.Inlines.Add(new Run(author){Foreground=authorBrush,FontWeight=UiTypography.Emphasis});
                historyViewer.Document.Blocks.Add(authorParagraph);
                historyViewer.Document.Blocks.Add(new Paragraph(new Run(message.content){Foreground=OrfenPalette.Get("NeutralTextBrush")})
                    {Margin=new Thickness(0,0,0,UiLayout.SectionGap)});
            }
        }
        Page("history",historyViewer);

        workingMemoryBox=new TextBox{Text=tasks.ActiveDocument??"",IsReadOnly=!tasks.HasActive,AcceptsReturn=true,AcceptsTab=true,
            TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=VerticalAlignment.Top,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
            Margin=UiLayout.SectionGapMargin};
        Page("working",workingMemoryBox);

        var taskPage=new Grid{Margin=UiLayout.SectionGapMargin};
        taskPage.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});taskPage.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        var taskSelector=new ComboBox{Margin=new Thickness(0,0,0,8),MinHeight=UiLayout.ButtonHeight};
        foreach(var item in snapshots)
        {
            string taskStatus=item.Task.Status switch{"InProgress"=>T("Выполняется","In progress"),"Completed"=>T("Завершена","Completed"),"Blocked"=>T("Заблокирована","Blocked"),_=>item.Task.Status};
            string taskKind=item.Task.Archived?T("архив","archived"):T("текущая","current");
            taskSelector.Items.Add(new ComboBoxItem{Content=$"{item.Task.Title} · {taskStatus} · {taskKind}",Tag=item});
        }
        var taskDocument=Viewer("");
        Grid.SetRow(taskDocument,1);taskPage.Children.Add(taskSelector);taskPage.Children.Add(taskDocument);
        taskSelector.SelectionChanged+=(_,_)=>
        {
            if(taskSelector.SelectedItem is ComboBoxItem{Tag:TaskMemorySession.TaskSnapshot snapshot})
                taskDocument.Text=snapshot.Error==null?snapshot.Document??"":T("Не удалось прочитать память задачи: ","Could not read task memory: ")+snapshot.Error;
            else taskDocument.Text=tasks.RestoreError!=null?T("Не удалось прочитать архив задач: ","Could not read task archive: ")+tasks.RestoreError:
                T("В этом чате нет сохранённых задач.","This chat has no archived tasks.");
        };
        if(taskSelector.Items.Count>0)taskSelector.SelectedIndex=0;
        else taskDocument.Text=tasks.RestoreError!=null?T("Не удалось прочитать архив задач: ","Could not read task archive: ")+tasks.RestoreError:
            T("В этом чате нет сохранённых задач.","This chat has no archived tasks.");
        Page("tasks",taskPage);

        string operationText=operations.Length==0?T("Архивированных вызовов инструментов для этого чата нет.","There are no archived tool calls for this chat."):
            string.Join(Environment.NewLine+Environment.NewLine,operations.Select(op=>
                $"{T("Модель","Model")}: {chat?.Messages.FirstOrDefault(message=>message.role=="assistant"&&message.ModelKey==op.ModelKey)?.ModelName??op.ModelKey??T("неизвестно","unknown")} · {op.Tool} · {T("событие","event")} {op.Sequence}{Environment.NewLine}"+
                $"{T("Аргументы","Arguments")}: {op.Arguments}{Environment.NewLine}"+
                $"{T("Результат","Result")} ({(op.Success?T("успех","success"):T("ошибка","error"))}):{Environment.NewLine}{op.Result}"));
        Page("operations",Viewer(operationText));

        void Group(string text)=>list.Items.Add(new ListBoxItem{Content=text,IsEnabled=false,FontWeight=UiTypography.Emphasis,
            Foreground=OrfenPalette.Get("TextBrushC8C8C8")});
        void Item(string key,string text)=>list.Items.Add(new ListBoxItem{Content=text,Tag=key,ToolTip=text});
        Group(T("Память","Memory"));
        Item("settings",T("Настройки памяти","Memory settings"));
        Item("history",T("История диалога","Dialogue history"));
        Item("working",T("Рабочая память","Working memory"));
        Group(T("Архив","Archive"));
        Item("tasks",T("Архив задач","Task archive"));
        Item("operations",T("Архив операций","Operation archive"));
        void SelectPage()
        {
            if(list.SelectedItem is not ListBoxItem{Tag:string key}||!pageByKey.TryGetValue(key,out var selected))return;
            title.Text=key switch
            {
                "settings"=>T("Настройки памяти","Memory settings"),"history"=>T("История диалога","Dialogue history"),
                "working"=>T("Рабочая память","Working memory"),"tasks"=>T("Архив задач","Task archive"),
                _=>T("Архив операций","Operation archive")
            };
            status.Text=key switch
            {
                "settings"=>T("Параметры применяются существующим механизмом настроек.","These options use the existing settings mechanism."),
                "history"=>chat==null?T("Данные чата недоступны.","Chat data is unavailable."):T("Сохранённые сообщения выбранного чата · только просмотр","Saved messages from the selected chat · read only"),
                "working"=>tasks.RestoreError!=null?T("Не удалось восстановить рабочую память: ","Could not restore working memory: ")+tasks.RestoreError:
                    tasks.HasActive?T("Активная задача · изменения сохраняются кнопкой «Применить».","Active task · changes are saved with Apply."):
                    T("В этом чате нет активной задачи. Архивная память доступна для просмотра.","This chat has no active task. Archived memory is available for viewing."),
                "tasks"=>tasks.RestoreError!=null?T("Ошибка чтения архива задач: ","Task archive read error: ")+tasks.RestoreError:
                    T("Задачи и связанная рабочая память выбранного чата · только просмотр","Tasks and their working memory for the selected chat · read only"),
                _=>T("Сохранённые вызовы инструментов и результаты выбранного чата · только просмотр","Saved tool calls and results for the selected chat · read only")
            };
            foreach(var page in pageByKey.Values)page.Visibility=ReferenceEquals(page,selected)?Visibility.Visible:Visibility.Collapsed;
            workingMemoryTaskId=tasks.ActiveTaskId;
        }
        list.SelectionChanged+=(_,_)=>SelectPage();
        list.SelectedIndex=1;
    }

    void AddContextSettings(StackPanel body, ContextPanelInfo info, bool local)
    {
        string T(string ru, string en) => AppText.Pick(ru, en);
        StackPanel Section(string title, string? headingBrush = null)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = title,
                Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle"),
                Foreground = headingBrush == null ? null : OrfenPalette.Get(headingBrush) });
            body.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = content });
            return content;
        }
        void Hint(StackPanel parent, string text) => parent.Children.Add(new TextBlock
        {
            Text = text, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle")
        });
        void Row(StackPanel parent, string label, string value, string? valueBrush = null)
        {
            var row = new Grid { Margin = UiLayout.SectionGapMargin };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap,
                Foreground = OrfenPalette.Get("TextBrushBEBEBE") });
            var valueText = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap,
                Foreground = valueBrush != null && IsNumericContextValue(value) ? OrfenPalette.Get(valueBrush) : null };
            Grid.SetColumn(valueText, 1); row.Children.Add(valueText); parent.Children.Add(row);
        }
        var context = Section(T("Контекстное окно", "Context window"), "MonitoringContextBrush");
        Row(context, T("Максимум модели", "Model maximum"), info.Maximum, "MonitoringContextBrush");
        Row(context, T("Настроенный контекст", "Configured context"), info.Configured, "MonitoringContextBrush");
        Row(context, T("Лимит генерации", "Generation limit"), info.Generation);
        Hint(context, info.Source);
        Hint(context, T("Размер и лимит изменяются во вкладках «Загрузка» и «Генерация».",
            "Change context size and generation limits in Loading and Generation."));
        var history = Section(T("История", "History"));
        Row(history, T("Передача истории", "History delivery"), info.HistoryEnabled ? T("Включена", "Enabled") : T("Выключена", "Disabled"));
        if(local)
        {
            fullHistoryCheck=new CheckBox {Content=T("Полная история","Full History"),IsChecked=LocalFullHistory,
                Margin=UiLayout.SectionGapMargin};
            history.Children.Add(fullHistoryCheck);
            fullHistoryCheck.Checked+=(_,_)=>{LocalFullHistory=true;if(historyLimitBox!=null)historyLimitBox.IsEnabled=false;};
            fullHistoryCheck.Unchecked+=(_,_)=>{LocalFullHistory=false;if(historyLimitBox!=null)historyLimitBox.IsEnabled=true;};
        }
        historyLimitBox=new TextBox {Text=HistoryTokenLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            IsEnabled=!local||!LocalFullHistory};
        SetSettingsValueAccent(historyLimitBox, "MonitoringContextBrush");
        AttachIntegerStep(historyLimitBox,1);
        history.Children.Add(SettingRow(T("Лимит истории, токены","History limit, tokens"),
            T("История выбирается с конца; пересекающее лимит сообщение включается целиком.",
              "History is selected from the end; the message crossing the limit is included in full."),historyLimitBox));
        Hint(history, info.HistoryDescription);
        Hint(history, T("Переключатель истории находится в главном окне.", "The history switch is in the main window."));
        var section=Section(T("Компоненты контекста", "Context components"));
        var grid=new Grid { Height=500,Margin=UiLayout.SectionGapMargin };
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(220)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        section.Children.Add(grid);
        var list=contextComponentList=new ListBox { Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenContextComponentListStyle"),
            ItemContainerStyle=OrfenAuxiliaryTheme.ResourceStyle("OrfenContextComponentListItemStyle"),
            Height=500,Margin=new Thickness(0,0,8,0),HorizontalContentAlignment=HorizontalAlignment.Stretch };
        grid.Children.Add(list);
        var detail=new Grid();detail.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});detail.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});detail.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});detail.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetColumn(detail,1);grid.Children.Add(detail);
        var title=new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle"),TextWrapping=TextWrapping.Wrap};detail.Children.Add(title);
        var status=new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle"),TextWrapping=TextWrapping.Wrap};Grid.SetRow(status,1);detail.Children.Add(status);
        var editors=new Grid();Grid.SetRow(editors,2);detail.Children.Add(editors);
        TextBox Editor(string value,bool readOnly)=>new(){Text=value,IsReadOnly=readOnly,AcceptsReturn=true,AcceptsTab=!readOnly,TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=UiLayout.SectionGapMargin};
        globalInstructionsBox=Editor(info.GlobalInstructions,false);chatInstructionsBox=Editor(info.ChatInstructions,false);var viewer=Editor("",true);
        editors.Children.Add(globalInstructionsBox);editors.Children.Add(chatInstructionsBox);editors.Children.Add(viewer);
        var templateEditors=new Dictionary<string,TextBox>();
        foreach(var key in new[]{"laboratory","agent_work","comment_actions","initial_analysis","periodic_analysis","tool_recovery"})
        {
            string value=instructionDrafts.TryGetValue(key,out var custom)?custom:EditableInstructions.Factory(key)!;
            var editor=Editor(value,false);editor.TextChanged+=(_,_)=>instructionDrafts[key]=editor.Text;
            templateEditors.Add(key,editor);editors.Children.Add(editor);
        }
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};Grid.SetRow(actions,3);detail.Children.Add(actions);
        var clear=new Button{Content=T("Очистить","Clear"),Style=OrfenAuxiliaryTheme.ResourceStyle("QuietButton"),Padding=UiLayout.ButtonPadding,MinHeight=UiLayout.ButtonHeight};
        var reset=new Button{Content=T("По умолчанию","Default"),Style=OrfenAuxiliaryTheme.ResourceStyle("QuietButton"),Padding=UiLayout.ButtonPadding,MinHeight=UiLayout.ButtonHeight,Margin=UiLayout.TrailingActionGap};actions.Children.Add(clear);actions.Children.Add(reset);
        TextBox? ActiveEditor()=>list.SelectedItem is ListBoxItem selected&&selected.Tag is string k?k=="global"?globalInstructionsBox:k=="chat"?chatInstructionsBox:templateEditors.GetValueOrDefault(k):null;
        clear.Click+=(_,_)=>{if(ActiveEditor() is { } editor){editor.Text="";if(list.SelectedItem is ListBoxItem selected&&selected.Tag is string k&&templateEditors.ContainsKey(k))instructionDrafts[k]="";}};
        reset.Click+=(_,_)=>{if(list.SelectedItem is not ListBoxItem selected||selected.Tag is not string key)return;if(key=="global")globalInstructionsBox.Text="";else if(key=="chat")chatInstructionsBox.Text="";else if(templateEditors.TryGetValue(key,out var editor)){editor.Text=EditableInstructions.Factory(key)!;instructionDrafts.Remove(key);}};
        void Group(string name)=>list.Items.Add(new ListBoxItem{Content=name,IsEnabled=false,FontWeight=UiTypography.Emphasis});
        void Item(string key,string name)=>list.Items.Add(new ListBoxItem{Content=name,Tag=key,ToolTip=name});
        Group(T("Инструкции","Instructions"));
        Item("global",T("Общие инструкции","Global instructions"));Item("chat",T("Инструкции текущего чата","Current chat instructions"));
        Item("laboratory",T("Лаборатория","Laboratory"));Item("agent_work",T("Рабочий режим агента","Agent work"));
        Item("comment_actions",T("Комментирование действий","Action comments"));Item("initial_analysis",T("Первичный анализ","Initial analysis"));Item("periodic_analysis",T("Периодический анализ","Periodic analysis"));Item("tool_recovery",T("Восстановление инструментов","Tool recovery"));
        Group(T("Служебные данные","Operational data"));Item("environment",T("Окружение","Environment"));Item("tools",T("Инструменты","Tools"));Item("task_state",T("Состояние задачи","Task state"));Item("operation_registry",T("Реестр операций","Operation registry"));
        Group(T("Диагностика","Diagnostics"));Item("last_request",T("Итоговый контекст","Final context"));
        list.SelectionChanged+=(_,_)=>{
            if(list.SelectedItem is not ListBoxItem item||item.Tag is not string key)return;
            title.Text=item.Content?.ToString()??"";bool global=key=="global",chat=key=="chat";
            bool editable=global||chat||templateEditors.ContainsKey(key);actions.Visibility=editable?Visibility.Visible:Visibility.Collapsed;
            globalInstructionsBox.Visibility=global?Visibility.Visible:Visibility.Collapsed;chatInstructionsBox.Visibility=chat?Visibility.Visible:Visibility.Collapsed;viewer.Visibility=editable?Visibility.Collapsed:Visibility.Visible;
            foreach(var pair in templateEditors)pair.Value.Visibility=pair.Key==key?Visibility.Visible:Visibility.Collapsed;
            if(editable){status.Text=global||chat?T("Редактируется пользователем","User editable"):T("Редактируемый текст; технические данные добавляются автоматически","Editable text; technical data is added automatically");return;}
            var data=contextComponents?.Invoke();
            if(data==null||!data.TryGetValue(key,out var component)||!component.Available){status.Text=T("Данные недоступны","Data unavailable");viewer.Text="";return;}
            status.Text=component.Kind=="snapshot"?T("Последний сохранённый снимок","Last saved snapshot"):component.Kind=="current"?T("Текущее состояние","Current state"):component.Kind=="template"?T("Постоянная инструкция","Static instruction"):T("Сформировано по текущим параметрам","Generated from current parameters");viewer.Text=component.Text??"";
        };
        list.SelectedIndex=1;
    }

    void AddGenerationSettings(StackPanel body, bool local, bool canReason, ThinkingSupport thinkingSupport)
    {
        string T(string ru, string en) => AppText.Pick(ru, en);
        var p = loadOriginal ?? new ModelProfile();
        bool editable = local && loadOriginal != null;
        string unavailable = local ? T("Выберите локальную модель.", "Select a local model.") :
            T("Этот параметр не передаётся существующим транспортом OpenAI.", "This parameter is not sent by the existing OpenAI transport.");
        void Hint(StackPanel parent, string text) => parent.Children.Add(new TextBlock
        {
            Text = text, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle")
        });
        StackPanel Section(string title)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = title, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle") });
            body.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = content });
            return content;
        }
        void Field(StackPanel parent, string key, string label, string value, string description, bool multiline = false)
        {
            bool enabled=editable || (!local && key=="max");
            var box = new TextBox { Text = enabled ? (!local && key=="max" ? (CloudMaxTokens==0?"Auto":CloudMaxTokens.ToString()) : value) : "", IsEnabled = enabled };
            generationFields[key] = box;
            var defaults = new ModelProfile();
            string? factory = key switch {
                "temperature" => defaults.Temperature.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "topP" => defaults.TopP.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "topK" => defaults.TopK.ToString(), "minP" => defaults.MinP.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "repeat" => defaults.RepeatPenalty.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "frequency" => defaults.FrequencyPenalty.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "presence" => defaults.PresencePenalty.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "max" => "Auto", "seed" => defaults.Seed.ToString(), _ => null
            };
            string? stepHint = key switch {
                "temperature" => "0.05", "topP" or "minP" or "repeat" => "0.01",
                "frequency" or "presence" => "0.1", "stop" => null, _ => "1"
            };
            string hint = description + (factory==null?"":T(" По умолчанию: ", " Default: ")+factory+".") +
                (stepHint==null?"":T(" Шаг: ", " Step: ")+stepHint+".") + (enabled ? "" : " " + unavailable);
            if (multiline)
            {
                box.AcceptsReturn = true; box.Height = 80; box.TextWrapping = TextWrapping.Wrap;
                parent.Children.Add(new TextBlock { Text = label });
                parent.Children.Add(box);
                Hint(parent, hint);
            }
            else if (key is "temperature" or "topP" or "minP" or "repeat" or "frequency" or "presence")
            {
                var (min, max, step) = GenerationSliderRange(key);
                double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double initial);
                var slider = new System.Windows.Controls.Slider {
                    Minimum=min, Maximum=max, Value=Math.Clamp(initial,min,max), TickFrequency=step,
                    SmallChange=step, LargeChange=step*5, IsSnapToTickEnabled=true,
                    IsEnabled=enabled, VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,6,0)
                };
                slider.Style=(Style)FindResource("OrfenSliderStyle");
                bool syncing=false;
                slider.ValueChanged += (_, e) => {
                    if(syncing)return;
                    syncing=true;
                    box.Text=Math.Round(e.NewValue, 4).ToString("0.####",System.Globalization.CultureInfo.InvariantCulture);
                    syncing=false;
                };
                box.TextChanged += (_, _) => {
                    if(syncing || !double.TryParse(box.Text.Trim().Replace(',','.'),System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,out double n) || !double.IsFinite(n) || n<min || n>max)return;
                    syncing=true;slider.Value=n;syncing=false;
                };
                var editor=new Grid();
                editor.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
                editor.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(76) });
                editor.Children.Add(slider);Grid.SetColumn(box,1);editor.Children.Add(box);
                parent.Children.Add(SettingRow(label,hint,editor));
            }
            else
            {
                AttachIntegerStep(box,1);
                parent.Children.Add(SettingRow(label, hint, box));
            }
        }
        string N(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        var sampling = Section(T("Выборка", "Sampling"));
        Field(sampling, "temperature", "Temperature", N(p.Temperature), T("Выше значение — разнообразнее ответы. 0–2.", "Higher values increase variety. 0–2."));
        Field(sampling, "topP", "Top P", N(p.TopP), T("Ограничивает выбор суммарной вероятностью. 0–1.", "Limits selection by cumulative probability. 0–1."));
        Field(sampling, "topK", "Top K", p.TopK.ToString(), T("Число наиболее вероятных вариантов; 0 отключает. 0–1000.", "Number of top candidates; 0 disables. 0–1000."));
        Field(sampling, "minP", "Min P", N(p.MinP), T("Отсекает маловероятные варианты; 0 отключает. 0–1.", "Filters unlikely tokens; 0 disables. 0–1."));
        var penalties = Section(T("Контроль повторений", "Repetition control"));
        Field(penalties, "repeat", "Repeat Penalty", N(p.RepeatPenalty), T("Уменьшает повторы; 1 отключает штраф. 0–2.", "Reduces repetition; 1 disables the penalty. 0–2."));
        Field(penalties, "frequency", "Frequency Penalty", N(p.FrequencyPenalty), T("Учитывает частоту повторений. −2–2.", "Penalizes tokens by frequency. −2–2."));
        Field(penalties, "presence", "Presence Penalty", N(p.PresencePenalty), T("Учитывает появление токена ранее. −2–2.", "Penalizes tokens that appeared earlier. −2–2."));
        var limits = Section(T("Ограничения генерации", "Generation limits"));
        Field(limits, "max", "Max Tokens", p.MaxTokens==0?"Auto":p.MaxTokens.ToString(), T("Auto использует свободный бюджет контекста с учётом технического резерва. Число задаёт верхний предел.", "Auto uses the available context budget after the technical reserve. A number sets an upper limit."));
        Field(limits, "seed", "Seed", p.Seed.ToString(), T("−1 — случайный выбор; фиксированное число помогает повторить результат.", "−1 is random; a fixed number helps repeat results."));
        Field(limits, "stop", "Stop Sequences", string.Join(Environment.NewLine, p.StopSequences),
            T("По одной строке. Генерация останавливается перед совпадением.", "One per line. Generation stops before a match."), true);
        var reasoning = Section(T("Рассуждения", "Reasoning"));
        bool thinkingAvailable = editable && thinkingSupport == ThinkingSupport.Supported;
        thinkingBox = new CheckBox { Content = T("Thinking", "Thinking"), IsThreeState = true, IsChecked = thinkingAvailable ? p.ThinkingEnabled : null,
            IsEnabled = thinkingAvailable, Margin = UiLayout.SectionGapMargin };
        void UpdateThinkingLabel() => thinkingBox.Content = thinkingBox.IsChecked switch
        {
            true => T("Thinking · Вкл.", "Thinking · On"),
            false => T("Thinking · Выкл.", "Thinking · Off"),
            _ => T("Thinking · Авто", "Thinking · Auto")
        };
        thinkingBox.Checked += (_, _) => UpdateThinkingLabel();
        thinkingBox.Unchecked += (_, _) => UpdateThinkingLabel();
        thinkingBox.Indeterminate += (_, _) => UpdateThinkingLabel();
        UpdateThinkingLabel();
        reasoning.Children.Add(thinkingBox);
        Hint(reasoning, thinkingAvailable ? T("Переключает режимы Auto, On и Off. Auto использует поведение шаблона.", "Cycles through Auto, On and Off. Auto uses the template default.") :
            !local ? T("Thinking относится к локальным моделям.", "Thinking applies to local models.") :
            T("Поддержка переключения не подтверждена шаблоном загруженной модели.", "The loaded model template has not confirmed switching support."));
        effortBox = new ComboBox { IsEnabled = !local && canReason, Margin = UiLayout.SectionGapMargin };
        foreach (var (value, label) in new (string?, string)[] { (null, T("По умолчанию", "Default")), ("low", "Low"), ("medium", "Medium"), ("high", "High") })
            effortBox.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        effortBox.SelectedItem = effortBox.Items.Cast<ComboBoxItem>().FirstOrDefault(x => Equals(x.Tag, CloudEffort)) ?? effortBox.Items[0];
        reasoning.Children.Add(SettingRow("Reasoning Effort", !local && canReason ? T("Уровень рассуждений для выбранной модели OpenAI.", "Reasoning level for the selected OpenAI model.") :
            T("Доступно для поддерживаемых моделей OpenAI.", "Available for supported OpenAI models."), effortBox));
        if (editable)
        {
            var reset = new Button { Content = T("По умолчанию", "Defaults"), Padding = UiLayout.ButtonPadding,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = UiLayout.SectionTopMargin };
            reset.Click += (_, _) =>
            {
                var defaults = ModelProfile.FactoryDefaults();
                foreach (var (key, value) in new Dictionary<string, string> {
                    ["temperature"] = N(defaults.Temperature), ["topP"] = N(defaults.TopP), ["topK"] = defaults.TopK.ToString(),
                    ["minP"] = N(defaults.MinP), ["repeat"] = N(defaults.RepeatPenalty), ["frequency"] = N(defaults.FrequencyPenalty),
                    ["presence"] = N(defaults.PresencePenalty), ["max"] = defaults.MaxTokens==0?"Auto":defaults.MaxTokens.ToString(), ["seed"] = defaults.Seed.ToString(), ["stop"] = "" })
                    generationFields[key].Text = value;
                if (thinkingAvailable) thinkingBox.IsChecked = defaults.ThinkingEnabled;
            };
            body.Children.Add(reset);
            Hint(body, T("Сбрасывает параметры генерации этой модели. Параметры загрузки сохраняются.", "Resets this model's generation settings. Loading settings are retained."));
        }
    }

    void AddLoadSettings(StackPanel body)
    {
        string T(string ru, string en) => AppText.Pick(ru, en);
        var p = loadOriginal ?? new ModelProfile();
        if (loadOriginal == null)
            body.Children.Add(new TextBlock
            {
                Text = T("Эти параметры относятся к локальной загрузке GGUF. Для OpenAI ими управляет сервис.",
                    "These settings apply to local GGUF loading. OpenAI manages these parameters on its service."),
                TextWrapping = TextWrapping.Wrap, Margin = UiLayout.SectionGapMargin
            });
        var fields = new StackPanel { IsEnabled = loadOriginal != null };
        body.Children.Add(fields);
        fields.Children.Add(new TextBlock
        {
            Text = T("Изменения вступят в силу после перезагрузки модели.", "Changes take effect after reloading the model."),
            TextWrapping = TextWrapping.Wrap, Foreground = OrfenPalette.Get("TextBrush8C8C8C"), Margin = UiLayout.SectionGapMargin
        });
        StackPanel Section(string title)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = title,
                Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle") });
            fields.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = content });
            return content;
        }
        void Hint(StackPanel parent, string text) => parent.Children.Add(new TextBlock
        {
            Text = text, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle")
        });
        TextBox Field(StackPanel parent, string key, string label, int value, string hint)
        {
            var box = new TextBox { Text = value.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            var defaults = ModelProfile.FactoryDefaults();
            var policyDefaults = defaults.MemoryPolicy;
            string factory = key switch {
                "context" => defaults.ContextSize.ToString(), "threads" => "0", "prompt" => "0",
                "batch" => defaults.BatchSize.ToString(), "micro" => defaults.MicroBatchSize.ToString(),
                "maximum" => policyDefaults.MaximumGiB.ToString(), "reserve" => policyDefaults.ReserveGiB.ToString(),
                "safety" => policyDefaults.SafetyPercent.ToString(), "additional" => policyDefaults.AdditionalGiB.ToString(), _ => ""
            };
            hint += T(" По умолчанию: ", " Default: ")+factory+T(". Шаг: ", ". Step: ")+(key=="context"?"256":"1")+".";
            loadFields.Add(key, box);
            AttachIntegerStep(box,key=="context"?256:1);
            string? accent = key switch
            {
                "context" => "MonitoringContextBrush",
                "threads" or "prompt" => "MonitoringCpuBrush",
                "maximum" or "reserve" => "MonitoringRamBrush",
                _ => null
            };
            if (accent != null) SetSettingsValueAccent(box, accent);
            parent.Children.Add(SettingRow(label, hint, box));
            return box;
        }
        var context = Section(T("Контекстное окно", "Context window"));
        manualContextSizeDraft=p.ContextSize;
        contextMode = new ComboBox { Margin = UiLayout.SectionGapMargin };
        contextMode.Items.Add(T("Автоматически (рекомендуется)", "Automatic (recommended)"));
        contextMode.Items.Add(T("Вручную", "Manual"));
        contextMode.SelectedIndex = p.AutomaticContext ? 0 : 1;
        context.Children.Add(SettingRow(T("Режим контекста", "Context mode"), T("При загрузке модели Auto рассчитывает размер по GGUF и доступной RAM. Вручную используется заданный размер.",
            "At model load, Auto calculates the size from GGUF and available RAM. Manual uses the specified size."), contextMode));
        var size = Field(context, "context", T("Размер контекстного окна", "Context size"), p.ContextSize,
            T("Ручной размер в токенах, от 512 до 1 048 576.", "Manual size in tokens, from 512 to 1,048,576."));
        var perf = Section(T("Производительность", "Performance"));
        Field(perf, "threads", T("Потоки CPU", "CPU threads"), p.Threads,
            T("0 — автоматический выбор llama.cpp.", "0 lets llama.cpp choose automatically."));
        Field(perf, "prompt", T("Потоки обработки промпта", "Prompt processing threads"), p.PromptThreads,
            T("0 — использовать настройку CPU.", "0 uses the CPU thread setting."));
        kvCacheMode = new ComboBox { Margin = UiLayout.SectionGapMargin };
        kvCacheMode.Items.Add(new ComboBoxItem { Content = T("Стандартный (F16)", "Standard (F16)"), Tag = "f16" });
        kvCacheMode.Items.Add(new ComboBoxItem { Content = T("Экономичный (Q8, экспериментальный)", "Memory-saving (Q8, experimental)"), Tag = "q8_0" });
        kvCacheMode.SelectedIndex = string.Equals(p.KvCacheTypeK,"q8_0",StringComparison.OrdinalIgnoreCase) &&
            string.Equals(p.KvCacheTypeV,"q8_0",StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        kvCacheMode.SelectionChanged += (_, _) => RefreshCpuCalibrationPreviousResult();
        perf.Children.Add(SettingRow(T("Формат KV-кэша", "KV cache format"),
            T("Экономичный режим уменьшает размер KV-кэша и может позволить использовать больший контекст при ограниченной оперативной памяти. Влияние на скорость и качество зависит от модели.",
                "The memory-saving mode reduces KV cache size and may allow a larger context with limited RAM. Its effect on speed and quality depends on the model."), kvCacheMode));
        Hint(perf,T("Q8 экономит память KV-кэша; влияние на скорость и качество зависит от модели. Перезагрузка очищает KV-кэш, история чата сохраняется.",
            "Q8 saves KV cache memory; speed and quality impact depends on the model. Reload clears the KV cache while chat history is retained."));
        if (cpuCalibrationActions != null) AddCpuCalibration(perf, p);
        Field(perf, "batch", "Batch", p.BatchSize, T("Логический пакет промпта, 32–4096.", "Logical prompt batch, 32–4096."));
        Field(perf, "micro", "Microbatch", p.MicroBatchSize, T("Физический пакет, 32–2048, не больше Batch.", "Physical batch, 32–2048, at most Batch."));
        var memory = Section(T("Управление памятью", "Memory management"));
        loadMode = new ComboBox { Margin = UiLayout.SectionGapMargin };
        foreach (var (value, label) in new[] {
            ("auto", T("Авто (рекомендуется)", "Auto (recommended)")), ("mmap", "Memory map"),
            ("none", T("Без memory map", "No memory map")), ("mlock", T("Фиксировать в RAM (mlock)", "Lock in RAM (mlock)")),
            ("mmap+mlock", "Memory map + mlock") })
            loadMode.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        loadMode.SelectedItem = loadMode.Items.Cast<ComboBoxItem>().FirstOrDefault(x => Equals(x.Tag, p.LoadMode)) ?? loadMode.Items[0];
        memory.Children.Add(SettingRow(T("Режим загрузки модели", "Model load mode"), null, loadMode));
        Hint(memory, T("Определяет способ размещения весов модели в памяти.", "Controls how model weights are placed in memory."));
        var policy = p.MemoryPolicy ?? new();
        var budget = new StackPanel();
        memory.Children.Add(budget);
        Hint(budget, T("Бюджет применяется при автоматическом выборе контекста.", "The budget applies to automatic context selection."));
        Field(budget, "maximum", T("Максимальный бюджет RAM, ГиБ", "Maximum RAM budget, GiB"), policy.MaximumGiB,
            T("0 — без фиксированного ограничения.", "0 means no fixed cap."));
        Field(budget, "reserve", T("Резерв RAM, ГиБ", "RAM reserve, GiB"), policy.ReserveGiB,
            T("Объём свободной памяти, оставляемый системе.", "Free memory reserved for the system."));
        Field(budget, "safety", T("Процентный запас, %", "Safety margin, %"), policy.SafetyPercent,
            T("Дополнительный запас к расчётной потребности.", "Extra margin on estimated memory use."));
        Field(budget, "additional", T("Дополнительный запас, ГиБ", "Additional reserve, GiB"), policy.AdditionalGiB,
            T("Фиксированный запас сверх процентного.", "Fixed reserve in addition to the percentage margin."));
        void UpdateMode()
        {
            bool automatic = contextMode.SelectedIndex == 0;
            if(size.IsEnabled&&int.TryParse(size.Text.Trim(),System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,out int editedManualContext)&&editedManualContext is >=512 and <=1048576)
                manualContextSizeDraft=editedManualContext;
            if(!automatic)size.Text=manualContextSizeDraft.ToString(System.Globalization.CultureInfo.InvariantCulture);
            size.IsEnabled = !automatic;
            budget.IsEnabled = automatic;
        }
        contextMode.SelectionChanged += (_, _) => UpdateMode();
        UpdateMode();
        if (cpuCalibrationActions is not null)
        {
            foreach (string key in new[] { "threads", "prompt", "context", "batch", "micro", "maximum", "reserve", "safety", "additional" })
                loadFields[key].LostFocus += (_, _) => RefreshCpuCalibrationPreviousResult();
            contextMode.SelectionChanged += (_, _) => RefreshCpuCalibrationPreviousResult();
            loadMode.SelectionChanged += (_, _) => RefreshCpuCalibrationPreviousResult();
        }
    }

    void AddCpuCalibration(StackPanel performance, ModelProfile initialProfile)
    {
        string T(string ru, string en) => AppText.Pick(ru, en);
        var content = new StackPanel();
        content.Children.Add(new TextBlock
        {
            Text = T("Калибровка CPU", "CPU calibration"),
            Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle")
        });
        cpuCalibrationCurrent = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = OrfenPalette.Get("MonitoringCpuBrush"),
            Margin = UiLayout.SectionGapMargin
        };
        content.Children.Add(cpuCalibrationCurrent);
        var budgetRow = new Grid { Margin = UiLayout.SectionGapMargin };
        budgetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        budgetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        budgetRow.Children.Add(new TextBlock
        {
            Text = T("Максимальная длительность", "Maximum duration"),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        });
        cpuCalibrationBudget = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (int minutes in new[] { 10, 15, 20, 30 })
            cpuCalibrationBudget.Items.Add(new ComboBoxItem { Content = T($"{minutes} мин", $"{minutes} min"), Tag = minutes });
        cpuCalibrationBudget.SelectedIndex = 0;
        Grid.SetColumn(cpuCalibrationBudget, 1);
        budgetRow.Children.Add(cpuCalibrationBudget);
        content.Children.Add(budgetRow);
        content.Children.Add(new TextBlock
        {
            Text = T("Калибровка использует локальные ресурсы; ориентировочное оставшееся время не выводится, поскольку план измерений адаптивный.",
                "Calibration uses local resources. No remaining-time estimate is shown because the measurement plan is adaptive."),
            Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle")
        });

        var actions = new WrapPanel { Margin = UiLayout.SectionTopMargin };
        cpuCalibrationStart = new Button
        {
            Content = T("Калибровать", "Calibrate"),
            Style = OrfenAuxiliaryTheme.ResourceStyle("QuietButton"),
            Padding = UiLayout.ButtonPadding, MinHeight = UiLayout.ButtonHeight,
            Margin = UiLayout.TrailingActionGap
        };
        cpuCalibrationStart.Click += (_, _) => StartCpuCalibration();
        cpuCalibrationCancel = new Button
        {
            Content = T("Отменить", "Cancel"),
            Style = OrfenAuxiliaryTheme.ResourceStyle("QuietButton"),
            Padding = UiLayout.ButtonPadding, MinHeight = UiLayout.ButtonHeight,
            Margin = UiLayout.TrailingActionGap, Visibility = Visibility.Collapsed
        };
        cpuCalibrationCancel.Click += (_, _) => RequestCpuCalibrationCancellation();
        cpuCalibrationUse = new Button
        {
            Content = T("Использовать рекомендацию", "Use recommendation"),
            Style = OrfenAuxiliaryTheme.ResourceStyle("QuietButton"),
            Padding = UiLayout.ButtonPadding, MinHeight = UiLayout.ButtonHeight,
            Margin = UiLayout.TrailingActionGap, Visibility = Visibility.Collapsed
        };
        cpuCalibrationUse.Click += (_, _) => UseCpuCalibrationRecommendation();
        cpuCalibrationKeep = new Button
        {
            Content = T("Оставить текущие", "Keep current"),
            Style = OrfenAuxiliaryTheme.ResourceStyle("QuietButton"),
            Padding = UiLayout.ButtonPadding, MinHeight = UiLayout.ButtonHeight,
            Margin = UiLayout.TrailingActionGap, Visibility = Visibility.Collapsed
        };
        cpuCalibrationKeep.Click += (_, _) =>
        {
            cpuCalibrationKeepCurrent = true;
            RenderCpuCalibration();
        };
        cpuCalibrationRepeat = new Button
        {
            Content = T("Повторить", "Run again"),
            Style = OrfenAuxiliaryTheme.ResourceStyle("QuietButton"),
            Padding = UiLayout.ButtonPadding, MinHeight = UiLayout.ButtonHeight,
            Margin = UiLayout.TrailingActionGap, Visibility = Visibility.Collapsed
        };
        cpuCalibrationRepeat.Click += (_, _) => StartCpuCalibration();
        actions.Children.Add(cpuCalibrationStart);
        actions.Children.Add(cpuCalibrationCancel);
        actions.Children.Add(cpuCalibrationUse);
        actions.Children.Add(cpuCalibrationKeep);
        actions.Children.Add(cpuCalibrationRepeat);
        content.Children.Add(actions);

        cpuCalibrationStatus = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = UiLayout.SectionGapMargin,
            Foreground = OrfenPalette.Get("NeutralTextBrush")
        };
        cpuCalibrationElapsed = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(UiLayout.SectionGap, 0, UiLayout.SectionGap, UiLayout.SectionGap),
            Foreground = OrfenPalette.Get("TextBrush8C8C8C"),
            Visibility = Visibility.Collapsed
        };
        cpuCalibrationResultHost = new StackPanel { Margin = UiLayout.SectionGapMargin, Visibility = Visibility.Collapsed };
        content.Children.Add(cpuCalibrationStatus);
        content.Children.Add(cpuCalibrationElapsed);
        content.Children.Add(cpuCalibrationResultHost);
        performance.Children.Add(new Border
        {
            Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"),
            Child = content,
            Margin = UiLayout.SectionGapMargin
        });

        foreach (string key in new[] { "threads", "prompt" })
            loadFields[key].TextChanged += (_, _) => UpdateCpuCalibrationCurrentValues();
        cpuCalibrationPrevious = cpuCalibrationActions?.ReadPrevious(initialProfile);
        UpdateCpuCalibrationCurrentValues();
        RenderCpuCalibration();
    }

    void UpdateCpuCalibrationCurrentValues()
    {
        if (cpuCalibrationCurrent is null) return;
        cpuCalibrationCurrent.Text = AppText.Pick("Текущие поля редактора: потоки CPU {0}; потоки промпта {1}.",
            "Current editor values: CPU threads {0}; prompt threads {1}.")
            .Replace("{0}", loadFields.GetValueOrDefault("threads")?.Text ?? "0", StringComparison.Ordinal)
            .Replace("{1}", loadFields.GetValueOrDefault("prompt")?.Text ?? "0", StringComparison.Ordinal);
    }

    void RefreshCpuCalibrationPreviousResult()
    {
        if (cpuCalibrationActions is null || loadOriginal is null || cpuCalibrationCancellation is not null ||
            !TryReadLoadSettings() || LoadProfile is null) return;
        cpuCalibrationPrevious = cpuCalibrationActions.ReadPrevious(LoadProfile);
        RenderCpuCalibration();
    }

    void StartCpuCalibration()
    {
        if (cpuCalibrationActions is null || cpuCalibrationCancellation is not null ||
            !TryReadLoadSettings() || LoadProfile is null || cpuCalibrationBudget?.SelectedItem is not ComboBoxItem { Tag: int minutes }) return;
        string notice = AppText.Pick(
            $"Калибровка выполняется локально и временно займёт вычислительные ресурсы компьютера. Загруженная локальная модель может быть временно выгружена. Исходные настройки останутся без изменений до отдельного нажатия «Применить». Перезапуск runtime уничтожит физический KV-кэш, но история диалога останется неизменной. Максимальное время: {minutes} мин.",
            $"Calibration runs locally and temporarily uses this computer's resources. A loaded local model may be unloaded temporarily. Original settings remain unchanged until you separately click Apply. Restarting the runtime loses its physical KV cache; chat history remains unchanged. Maximum duration: {minutes} min.");
        if (!cpuCalibrationActions.Confirm(notice)) return;

        cpuCalibrationKeepCurrent = false;
        cpuCalibrationCancellationRequested = false;
        cpuCalibrationOutcome = null;
        cpuCalibrationProgress = new(CpuCalibrationPhase.Preparing, 0);
        cpuCalibrationCancellation = new CancellationTokenSource();
        cpuCalibrationClock = Stopwatch.StartNew();
        SetCpuCalibrationEditorBusy(true);
        cpuCalibrationBudget.IsEnabled = false;
        cpuCalibrationActions.SetBusy(true);
        cpuCalibrationTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        cpuCalibrationTimer.Tick += (_, _) => RenderCpuCalibration();
        cpuCalibrationTimer.Start();
        var token = cpuCalibrationCancellation.Token;
        var profile = LoadProfile.Copy();
        var budget = TimeSpan.FromMinutes(minutes);
        cpuCalibrationTask = RunCpuCalibrationAsync(profile, budget, token);
        RenderCpuCalibration();
    }

    async Task RunCpuCalibrationAsync(ModelProfile profile, TimeSpan budget, CancellationToken token)
    {
        await Task.Yield();
        try
        {
            var progress = new Progress<CpuCalibrationProgress>(value =>
            {
                void Update()
                {
                    cpuCalibrationProgress = value;
                    RenderCpuCalibration();
                }
                if (Dispatcher.CheckAccess()) Update();
                else Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(Update));
            });
            cpuCalibrationOutcome = await cpuCalibrationActions!.RunAsync(profile, budget, progress, token);
            cpuCalibrationPrevious = cpuCalibrationActions.ReadPrevious(profile);
        }
        catch (Exception error)
        {
            var failed = new CpuCalibrationStoredRecord(1, "ui-failure", DateTimeOffset.UtcNow,
                new CpuCalibrationFingerprint("unknown", 0, "unknown", "unknown", "unknown", "unknown", 0, 0, 0, "unknown"),
                CpuThreadConfiguration.From(profile), [], null, CpuCalibrationStatus.Failed,
                "Calibration could not start.", false, error.GetType().Name);
            cpuCalibrationOutcome = new(failed, new(true));
        }
        finally
        {
            void Complete()
            {
                cpuCalibrationTimer?.Stop();
                cpuCalibrationTimer = null;
                cpuCalibrationClock?.Stop();
                cpuCalibrationClock = null;
                cpuCalibrationCancellation?.Dispose();
                cpuCalibrationCancellation = null;
                cpuCalibrationCancellationRequested = false;
                SetCpuCalibrationEditorBusy(false);
                cpuCalibrationBudget!.IsEnabled = true;
                cpuCalibrationActions!.SetBusy(false);
                cpuCalibrationTask = null;
                RenderCpuCalibration();
            }
            if (Dispatcher.CheckAccess()) Complete();
            else await Dispatcher.InvokeAsync(Complete);
        }
    }

    void RequestCpuCalibrationCancellation()
    {
        if (cpuCalibrationCancellation is null) return;
        cpuCalibrationCancellationRequested = true;
        RenderCpuCalibration();
        cpuCalibrationCancellation.Cancel();
    }

    internal async Task CancelCpuCalibrationAsync()
    {
        if (cpuCalibrationCancellation is not null) RequestCpuCalibrationCancellation();
        if (cpuCalibrationTask is { } task)
        {
            try { await task; }
            catch (OperationCanceledException) { }
        }
    }

    void UseCpuCalibrationRecommendation()
    {
        var record = cpuCalibrationOutcome?.Result ?? cpuCalibrationPrevious?.Record;
        if (record is null || record.Status != CpuCalibrationStatus.Completed ||
            (cpuCalibrationOutcome is null && cpuCalibrationPrevious?.IsStale == true) ||
            record.Recommendation is not { } recommendation || recommendation == record.CurrentConfiguration ||
            cpuCalibrationOutcome is { Recovery.Restored: false } || !TryReadLoadSettings() || LoadProfile is null) return;
        var profile = recommendation.ApplyTo(LoadProfile);
        loadFields["threads"].Text = profile.Threads.ToString(System.Globalization.CultureInfo.InvariantCulture);
        loadFields["prompt"].Text = profile.PromptThreads.ToString(System.Globalization.CultureInfo.InvariantCulture);
        LoadProfile = profile;
        cpuCalibrationKeepCurrent = false;
        RenderCpuCalibration();
    }

    void SetCpuCalibrationEditorBusy(bool busy)
    {
        if (busy)
        {
            cpuCalibrationEditorStates.Clear();
            foreach (var box in loadFields.Values)
            {
                cpuCalibrationEditorStates[box] = box.IsEnabled;
                box.IsEnabled = false;
            }
            cpuCalibrationContextModeEnabled = contextMode?.IsEnabled == true;
            cpuCalibrationLoadModeEnabled = loadMode?.IsEnabled == true;
            cpuCalibrationKvCacheEnabled = kvCacheMode?.IsEnabled == true;
            if (contextMode is not null) contextMode.IsEnabled = false;
            if (loadMode is not null) loadMode.IsEnabled = false;
            if (kvCacheMode is not null) kvCacheMode.IsEnabled = false;
            return;
        }
        foreach (var (box, wasEnabled) in cpuCalibrationEditorStates) box.IsEnabled = wasEnabled;
        cpuCalibrationEditorStates.Clear();
        if (contextMode is not null) contextMode.IsEnabled = cpuCalibrationContextModeEnabled;
        if (loadMode is not null) loadMode.IsEnabled = cpuCalibrationLoadModeEnabled;
        if (kvCacheMode is not null) kvCacheMode.IsEnabled = cpuCalibrationKvCacheEnabled;
    }

    void RenderCpuCalibration()
    {
        if (cpuCalibrationStatus is null || cpuCalibrationStart is null || cpuCalibrationCancel is null ||
            cpuCalibrationUse is null || cpuCalibrationKeep is null || cpuCalibrationRepeat is null || cpuCalibrationResultHost is null)
            return;
        bool running = cpuCalibrationCancellation is not null;
        cpuCalibrationStart.IsEnabled = !running;
        cpuCalibrationStart.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        cpuCalibrationCancel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        cpuCalibrationCancel.IsEnabled = running && cpuCalibrationProgress?.Phase != CpuCalibrationPhase.RestoringRuntime;
        cpuCalibrationResultHost.Children.Clear();
        var record = cpuCalibrationOutcome?.Result ?? cpuCalibrationPrevious?.Record;
        bool hasResult = record is not null;
        cpuCalibrationResultHost.Visibility = hasResult ? Visibility.Visible : Visibility.Collapsed;
        cpuCalibrationUse.Visibility = Visibility.Collapsed;
        cpuCalibrationKeep.Visibility = Visibility.Collapsed;
        cpuCalibrationRepeat.Visibility = hasResult && !running ? Visibility.Visible : Visibility.Collapsed;
        if (running)
        {
            var phase = cpuCalibrationProgress?.Phase ?? CpuCalibrationPhase.Preparing;
            string phaseText = cpuCalibrationCancellationRequested && phase != CpuCalibrationPhase.RestoringRuntime
                ? AppText.Pick("Остановка калибровки", "Stopping calibration") : CalibrationPhaseText(phase);
            string configuration = cpuCalibrationProgress?.Configuration is { } config
                ? $" · Threads {config.Threads}, PromptThreads {config.PromptThreads}" : "";
            cpuCalibrationStatus.Text = AppText.Pick("{0} · завершено измерений: {1}{2}",
                "{0} · completed measurements: {1}{2}").Replace("{0}", phaseText, StringComparison.Ordinal)
                .Replace("{1}", (cpuCalibrationProgress?.CompletedMeasurements ?? 0).ToString(), StringComparison.Ordinal)
                .Replace("{2}", configuration, StringComparison.Ordinal);
            cpuCalibrationElapsed!.Visibility = Visibility.Visible;
            var elapsed = cpuCalibrationClock?.Elapsed ?? TimeSpan.Zero;
            var selectedMinutes = cpuCalibrationBudget?.SelectedItem is ComboBoxItem { Tag: int value } ? value : 10;
            cpuCalibrationElapsed.Text = AppText.Pick("Прошло {0} из {1} мин. Оставшееся время не оценивается: число измерений зависит от результатов.",
                "Elapsed {0} of {1} min. Remaining time is not estimated because the number of measurements depends on results.")
                .Replace("{0}", FormatDuration(elapsed), StringComparison.Ordinal)
                .Replace("{1}", selectedMinutes.ToString(), StringComparison.Ordinal);
            return;
        }
        cpuCalibrationElapsed!.Visibility = Visibility.Collapsed;
        if (!hasResult)
        {
            cpuCalibrationStatus.Text = AppText.Pick("Калибровка ещё не выполнялась.", "Calibration has not been run yet.");
            return;
        }

        string statusText = CalibrationStatusText(record!, cpuCalibrationOutcome?.Recovery.Restored ?? true,
            cpuCalibrationPrevious?.IsStale == true);
        var dateText = record!.UpdatedUtc.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);
        cpuCalibrationStatus.Text = AppText.Pick("{0} · последнее измерение: {1}", "{0} · last measurement: {1}")
            .Replace("{0}", statusText, StringComparison.Ordinal).Replace("{1}", dateText, StringComparison.Ordinal);
        if (cpuCalibrationOutcome?.StorageFailureCode is { } storageFailure)
            cpuCalibrationStatus.Text += AppText.Pick($" · не удалось сохранить ({storageFailure})", $" · save failed ({storageFailure})");
        RenderCpuCalibrationMetrics(record);
        bool canUse = !cpuCalibrationKeepCurrent && record.Status == CpuCalibrationStatus.Completed &&
            (cpuCalibrationOutcome is not null || cpuCalibrationPrevious?.IsStale != true) &&
            record.Recommendation is { } recommendation && recommendation != record.CurrentConfiguration &&
            (cpuCalibrationOutcome is null || cpuCalibrationOutcome.Recovery.Restored) &&
            CpuCalibrationScorer.AreComparable(
                CpuCalibrationScorer.SummarizeConfiguration(record.Measurements, record.CurrentConfiguration),
                CpuCalibrationScorer.SummarizeConfiguration(record.Measurements, recommendation));
        cpuCalibrationUse.Visibility = canUse ? Visibility.Visible : Visibility.Collapsed;
        cpuCalibrationKeep.Visibility = !cpuCalibrationKeepCurrent ? Visibility.Visible : Visibility.Collapsed;
        if (cpuCalibrationKeepCurrent)
            cpuCalibrationResultHost.Children.Insert(0, new TextBlock
            {
                Text = AppText.Pick("Текущие настройки оставлены без изменений.", "Current settings were kept unchanged."),
                Foreground = OrfenPalette.Get("NeutralHeadingBrush"),
                Margin = UiLayout.SectionGapMargin
            });
    }

    static string CalibrationPhaseText(CpuCalibrationPhase phase) => AppText.Pick(phase switch
    {
        CpuCalibrationPhase.Preparing => "Подготовка",
        CpuCalibrationPhase.CheckingResources => "Проверка ресурсов",
        CpuCalibrationPhase.StartingRuntime => "Запуск измерительного runtime",
        CpuCalibrationPhase.Warming => "Прогрев",
        CpuCalibrationPhase.Measuring => "Измерение",
        CpuCalibrationPhase.SavingCheckpoint => "Сохранение результата измерения",
        CpuCalibrationPhase.RestoringRuntime => "Восстановление исходного runtime",
        _ => "Завершение"
    }, phase switch
    {
        CpuCalibrationPhase.Preparing => "Preparing",
        CpuCalibrationPhase.CheckingResources => "Checking resources",
        CpuCalibrationPhase.StartingRuntime => "Starting measurement runtime",
        CpuCalibrationPhase.Warming => "Warming up",
        CpuCalibrationPhase.Measuring => "Measuring",
        CpuCalibrationPhase.SavingCheckpoint => "Saving measurement result",
        CpuCalibrationPhase.RestoringRuntime => "Restoring original runtime",
        _ => "Finishing"
    });

    static string CalibrationStatusText(CpuCalibrationStoredRecord record, bool recovered, bool stale)
    {
        string value = record.Status switch
        {
            CpuCalibrationStatus.Completed when record.Recommendation is { } rec && rec != record.CurrentConfiguration => AppText.Pick("Найдено значимое улучшение", "Significant improvement found"),
            CpuCalibrationStatus.Completed => AppText.Pick("Значимого улучшения не обнаружено", "No significant improvement found"),
            CpuCalibrationStatus.Partial => AppText.Pick("Частичный результат", "Partial result"),
            CpuCalibrationStatus.Cancelled => AppText.Pick("Калибровка отменена", "Calibration cancelled"),
            CpuCalibrationStatus.RecoveryFailed => AppText.Pick("Исходный runtime не удалось восстановить", "Original runtime could not be restored"),
            CpuCalibrationStatus.Busy => AppText.Pick("Калибровка недоступна при активной работе", "Calibration is unavailable while work is active"),
            CpuCalibrationStatus.InsufficientMemory => AppText.Pick("Недостаточно свободной памяти", "Not enough available memory"),
            _ => AppText.Pick("Ошибка калибровки", "Calibration failed")
        };
        if (!recovered) value = AppText.Pick("Исходный runtime не удалось восстановить", "Original runtime could not be restored");
        if (stale) value = AppText.Pick("Результат устарел · ", "Result is outdated · ") + value;
        return value;
    }

    void RenderCpuCalibrationMetrics(CpuCalibrationStoredRecord record)
    {
        var current = CpuCalibrationScorer.SummarizeConfiguration(record.Measurements, record.CurrentConfiguration);
        CpuThreadConfiguration? recommendation = record.Status == CpuCalibrationStatus.Completed &&
            record.Recommendation is { } proposed && proposed != record.CurrentConfiguration ? proposed : null;
        var proposedMetrics = recommendation is { } configuration
            ? CpuCalibrationScorer.SummarizeConfiguration(record.Measurements, configuration) : null;
        bool comparable = CpuCalibrationScorer.AreComparable(current, proposedMetrics);
        var grid = new Grid { Margin = UiLayout.SectionGapMargin };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.45, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        string[] labels =
        [
            AppText.Pick("Показатель", "Metric"), AppText.Pick("Текущие", "Current"), AppText.Pick("Рекомендация", "Recommended"),
            "Threads / PromptThreads", AppText.Pick("Обработка контекста", "Context processing"),
            AppText.Pick("Скорость генерации", "Generation speed"), AppText.Pick("До первого токена", "Time to first token"),
            "CPU", "RAM"
        ];
        for (int row = 0; row < 6; row++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AddCell(grid, labels[0], 0, 0, true); AddCell(grid, labels[1], 0, 1, true); AddCell(grid, labels[2], 0, 2, true);
        string currentConfig = $"{record.CurrentConfiguration.Threads} / {record.CurrentConfiguration.PromptThreads}";
        string proposedConfig = recommendation is { } rec ? $"{rec.Threads} / {rec.PromptThreads}" : "—";
        AddCell(grid, labels[3], 1, 0); AddCell(grid, currentConfig, 1, 1); AddCell(grid, proposedConfig, 1, 2);
        AddMetric(labels[4], current?.Prefill.Median, proposedMetrics?.Prefill.Median, " tok/s", true);
        AddMetric(labels[5], current?.Decode.Median, proposedMetrics?.Decode.Median, " tok/s", true);
        AddMetric(labels[6], current?.Ttft.Median, proposedMetrics?.Ttft.Median, " ms", false);
        AddMetric(labels[7], current?.Cpu.Median, proposedMetrics?.Cpu.Median, "%", null);
        AddMetric(labels[8], current?.PeakRam.Median / (1024d * 1024 * 1024), proposedMetrics?.PeakRam.Median / (1024d * 1024 * 1024), " GiB", null);
        cpuCalibrationResultHost!.Children.Add(grid);
        if (recommendation is not null && !comparable)
            cpuCalibrationResultHost.Children.Add(new TextBlock
            {
                Text = AppText.Pick("Наборы токенов не совпадают; относительное сравнение не показано.",
                    "Token counts differ; relative comparison is not shown."),
                Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle")
            });
        else if (current is null)
            cpuCalibrationResultHost.Children.Add(new TextBlock
            {
                Text = AppText.Pick("Для сравнения нет двух завершённых сопоставимых измерений.",
                    "There are not two completed comparable samples for a comparison."),
                Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle")
            });

        void AddMetric(string label, double? currentValue, double? proposedValue, string suffix, bool? higherIsBetter)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            AddCell(grid, label, row, 0);
            AddCell(grid, currentValue is { } cur ? cur.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + suffix : "—", row, 1);
            string display = proposedValue is { } value ? value.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + suffix : "—";
            if (comparable && currentValue is { } before && proposedValue is { } after && before > 0 && after > 0 && higherIsBetter.HasValue)
            {
                double change = higherIsBetter.Value ? after / before - 1 : before / after - 1;
                display += $" ({(change >= 0 ? "+" : "")}{change:P1})";
            }
            AddCell(grid, display, row, 2);
        }
        static void AddCell(Grid target, string text, int row, int column, bool header = false)
        {
            var block = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 3, 8, 3),
                FontWeight = header ? UiTypography.Emphasis : System.Windows.FontWeights.Normal,
                Foreground = OrfenPalette.Get(header ? "NeutralHeadingBrush" : "NeutralTextBrush")
            };
            Grid.SetRow(block, row); Grid.SetColumn(block, column); target.Children.Add(block);
        }
    }

    static string FormatDuration(TimeSpan elapsed) => $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";

    bool TryReadLoadSettings()
    {
        if (effortBox?.SelectedItem is ComboBoxItem effort && effortBox.IsEnabled)
            CloudEffort = effort.Tag as string;
        if(generationFields.TryGetValue("max",out var maxField) && maxField.IsEnabled && loadOriginal==null)
        {
            if(string.Equals(maxField.Text.Trim(),"Auto",StringComparison.OrdinalIgnoreCase))CloudMaxTokens=0;
            else if(!int.TryParse(maxField.Text.Trim(),out int value)||value<0) { if(loadError!=null){loadError.Text=AppText.Pick("Max Tokens: Auto или положительное число.","Max Tokens must be Auto or a positive integer.");loadError.Visibility=Visibility.Visible;} return false; }
            else CloudMaxTokens=value;
        }
        if (loadOriginal == null || contextMode == null || loadMode == null || kvCacheMode == null) return true;
        try
        {
            int Read(string key)
            {
                if (int.TryParse(loadFields[key].Text.Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int value)) return value;
                throw new FormatException(AppText.Pick("Введите целое число во всех полях загрузки.", "Enter an integer in each loading field."));
            }
            var p = loadOriginal.Copy();
            bool automaticContext=contextMode.SelectedIndex==0;
            int? manualContextSize=automaticContext?manualContextSizeDraft:Read("context");
            if(manualContextSize is int enteredManualContext)manualContextSizeDraft=enteredManualContext;
            p.ApplyContextMode(automaticContext,manualContextSize);
            p.Threads = Read("threads"); p.PromptThreads = Read("prompt");
            p.BatchSize = Read("batch"); p.MicroBatchSize = Read("micro");
            p.LoadMode = ((ComboBoxItem)loadMode.SelectedItem).Tag.ToString()!;
            if(kvCacheMode.SelectedItem is not ComboBoxItem cacheMode)
                throw new FormatException(AppText.Pick("Выберите формат KV-кэша.","Select a KV cache format."));
            p.KvCacheTypeK=p.KvCacheTypeV=cacheMode.Tag?.ToString()??"f16";
            p.MemoryPolicy = new() { MaximumGiB = Read("maximum"), ReserveGiB = Read("reserve"),
                SafetyPercent = Read("safety"), AdditionalGiB = Read("additional") };
            if (generationFields.Count != 0 && generationFields["temperature"].IsEnabled)
            {
                string Value(string key) => generationFields[key].Text.Trim();
                double Number(string key)
                {
                    if (double.TryParse(Value(key).Replace(',', '.'), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)) return value;
                    throw new FormatException(AppText.Pick("Введите корректное число для " + key + ".", "Enter a valid number for " + key + "."));
                }
                int Integer(string key)
                {
                    if (int.TryParse(Value(key), System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out int value)) return value;
                    throw new FormatException(AppText.Pick("Введите целое число для " + key + ".", "Enter an integer for " + key + "."));
                }
                p.Temperature = Number("temperature"); p.TopP = Number("topP"); p.TopK = Integer("topK"); p.MinP = Number("minP");
                p.RepeatPenalty = Number("repeat"); p.FrequencyPenalty = Number("frequency"); p.PresencePenalty = Number("presence");
                p.MaxTokens = string.Equals(Value("max"),"Auto",StringComparison.OrdinalIgnoreCase)?0:Integer("max"); p.Seed = Integer("seed");
                p.StopSequences = Value("stop").Split(['\r','\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
            if (thinkingBox?.IsEnabled == true) p.ThinkingEnabled = thinkingBox.IsChecked;
            }
            var error = p.Validate();
            if (error != null) throw new FormatException(error);
            LoadProfile = p;
            if (loadError != null) loadError.Visibility = Visibility.Collapsed;
            return true;
        }
        catch (FormatException ex)
        {
            if (loadError != null) { loadError.Text = ex.Message; loadError.Visibility = Visibility.Visible; }
            return false;
        }
    }

    internal void AddVoiceTab(Func<StackPanel, Action> build, bool enabled)
    {
        var body = new StackPanel { Margin = UiLayout.PanelPadding };
        var tab = new TabItem
        {
            Header = AppText.Pick("Озвучивание", "Speech"),
            Tag="Озвучивание",
            IsEnabled = enabled,
            Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenTabItemStyle"),
            Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body }
        };
        tabs.Items.Add(tab);
        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source == tabs && tabs.SelectedItem == tab && SaveVoiceSettings == null)
            {
                var content = new StackPanel();
                body.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = content });
                SaveVoiceSettings = build(content);
            }
        };
    }

    void RequestAgentAction(string action)
    {
        if(!PrepareAction(action))return;
        ActionRequested?.Invoke(action);
    }
    internal bool PrepareAction(string action)
    {
        if (!TryReadLoadSettings() || !TryReadExecutionOptions()) return false;
        if(historyLimitBox!=null && (!int.TryParse(historyLimitBox.Text,System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture,out int limit)||limit<1))
        {
            loadError!.Text=AppText.Pick("Лимит истории должен быть положительным целым числом.","History limit must be a positive integer.");
            loadError.Visibility=Visibility.Visible;return false;
        }
        if(apiWorkLimitBox!=null && ggufWorkLimitBox!=null)
        {
            if(!int.TryParse(apiWorkLimitBox.Text,out int api)||api<1||!int.TryParse(ggufWorkLimitBox.Text,out int gguf)||gguf<1)
            {
                if(loadError!=null){loadError.Text=AppText.Pick("Лимиты рабочего контекста должны быть положительными целыми числами.",
                    "Working context limits must be positive integers.");loadError.Visibility=Visibility.Visible;}
                return false;
            }
            ApiWorkingContextLimit=api;GgufWorkingContextLimit=gguf;
        }
        if(historyLimitBox!=null)HistoryTokenLimit=int.Parse(historyLimitBox.Text,System.Globalization.CultureInfo.InvariantCulture);
        ApplyAgentSettings = true;
        RequestedEditor = action;
        return true;
    }

    bool TryReadExecutionOptions()
    {
        if (iterationBox == null || secondsBox == null || preparationBox == null) return true;
        if (!int.TryParse(iterationBox.Text, out int iterations) || iterations < 0 ||
            !int.TryParse(secondsBox.Text, out int seconds) || seconds < 0 || seconds > 86400 ||
            !int.TryParse(preparationBox.Text, out int preparation) || preparation < 1 || preparation > 600)
        {
            if (agentTab != null) tabs.SelectedItem = agentTab;
            if (loadError != null)
            {
                loadError.Text = AppText.Pick("Проверьте лимиты агента: итерации ≥ 0, время задачи 0–86400 с, подготовка 1–600 с.",
                    "Check agent limits: iterations ≥ 0, task time 0–86400 s, preparation 1–600 s.");
                loadError.Visibility = Visibility.Visible;
            }
            return false;
        }
        ExecutionOptions = new(iterations, seconds, preparation);
        return true;
    }

    void AddAgentSettings(StackPanel body, string section)
    {
        string T(string ru, string en) => AppText.Pick(ru, en);
        StackPanel target = body;
        void Section(string title)
        {
            target = new StackPanel();
            target.Children.Add(new TextBlock { Text = title, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle") });
            body.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = target });
        }
        void Option(string label, bool initial, Action<bool> set)
        {
            var box = new CheckBox { Content = label, IsChecked = initial, Margin = UiLayout.SectionGapMargin };
            box.Checked += (_, _) => set(true);
            box.Unchecked += (_, _) => set(false);
            target.Children.Add(box);
        }
        void Hint(string text) => target.Children.Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Foreground = OrfenPalette.Get("TextBrushBEBEBE"),
            Margin = UiLayout.SectionGapMargin
        });
        if (section == "Память")
        {
            Section(T("Чтение памяти", "Memory Read"));
            Option(T("Чтение памяти", "Memory Read"), Modules.MemoryRead, v => Modules.MemoryRead = v);
            Hint(T("Разрешает агенту читать рабочую память задачи через memory_read.",
                "Allows the agent to read task working memory through memory_read."));
            Section(T("Запись памяти", "Memory Write"));
            var mode = new ComboBox { Margin = UiLayout.SectionGapMargin };
            foreach (var label in new[] { T("Выключена", "Off"), T("По запросу", "On request"), T("Автоматическая", "Automatic") })
                mode.Items.Add(label);
            mode.SelectedIndex = (int)Modules.MemoryWrite;
            target.Children.Add(SettingRow(T("Режим записи", "Write mode"), null, mode));
            var description = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = OrfenPalette.Get("TextBrushBEBEBE"),
                Margin = UiLayout.SectionGapMargin };
            void DescribeMode() => description.Text = mode.SelectedIndex switch
            {
                0 => T("Запись в память запрещена.", "Memory writing is disabled."),
                1 => T("Запись разрешена для задачи, если сообщение начинается с /remember.",
                    "Writing is authorized for a task when the message starts with /remember."),
                2 => T("Агент может самостоятельно обновлять рабочую память без /remember.",
                    "The agent may update working memory without /remember."),
                _ => ""
            };
            mode.SelectionChanged += (_, _) =>
            {
                if (mode.SelectedIndex >= 0) Modules.MemoryWrite = (MemoryWriteMode)mode.SelectedIndex;
                DescribeMode();
            };
            DescribeMode();
            target.Children.Add(description);
        }
        else if (section == "Агент")
        {
            TextBox Field(string label, int value, string hint, string? accent = null)
            {
                var box = new TextBox { Text = value.ToString() };
                if (accent != null) SetSettingsValueAccent(box, accent);
                AttachIntegerStep(box,1);
                target.Children.Add(SettingRow(label, hint, box));
                return box;
            }
            Section(T("Ограничения", "Limits"));
            iterationBox = Field(T("Лимит итераций", "Iteration limit"), executionOriginal.MaxIterations,
                T("Максимум рабочих итераций агента. 0 — без лимита.", "Maximum agent work iterations. 0 means unlimited."));
            secondsBox = Field(T("Лимит времени задачи, с", "Task time limit, s"), executionOriginal.MaxSeconds,
                T("Ограничивает длительность задачи. 0 — без лимита, максимум 86400 с.", "Limits task duration. 0 means unlimited, maximum 86400 s."));
            preparationBox = Field(T("Время подготовки контекста, с", "Context preparation timeout, s"), executionOriginal.PreparationTimeoutSeconds,
                T("Тайм-аут подготовки и подсчёта контекста локальным движком, 1–600 с.", "Local engine context preparation and counting timeout, 1–600 s."));
            Section(T("Рабочий контекст", "Working context"));
            apiWorkLimitBox=Field(T("Лимит API, токены","API limit, tokens"),ApiWorkingContextLimit,
                T("Мягкий лимит последних блоков операций для API.","Soft limit for recent operation blocks on API."), "MonitoringContextBrush");
            ggufWorkLimitBox=Field(T("Лимит GGUF, токены","GGUF limit, tokens"),GgufWorkingContextLimit,
                T("Мягкий лимит последних блоков операций для GGUF.","Soft limit for recent operation blocks on GGUF."), "MonitoringContextBrush");
            Section(T("Взаимодействие", "Interaction"));
            Option(T("Комментирование действий", "Comment on actions"), Modules.CommentActions, v => Modules.CommentActions = v);
            Hint(T("Добавляет агенту инструкцию комментировать свои действия.", "Instructs the agent to comment on its actions."));
            Section(T("Окружение", "Environment"));
            var refresh = new Button { Content = T("Обновить паспорт окружения", "Refresh environment passport"),
                Padding = UiLayout.ButtonPadding, HorizontalAlignment = HorizontalAlignment.Left, Margin = UiLayout.SectionGapMargin };
            refresh.Click += (_, _) => { refreshEnvironment(); refresh.Content = T("Паспорт обновится при следующем запросе", "Passport will refresh on next use"); };
            target.Children.Add(refresh);
            Hint(T("Сбрасывает сохранённый паспорт. Проверка окружения выполняется при следующем обращении.",
                "Invalidates the cached passport. Environment checks run on the next use."));
        }
        else
        {
            var grid=new Grid{Height=500,Margin=UiLayout.SectionGapMargin};
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(220)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            body.Children.Add(grid);
            var list=experimentalComponentList=new ListBox{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenContextComponentListStyle"),
                ItemContainerStyle=OrfenAuxiliaryTheme.ResourceStyle("OrfenContextComponentListItemStyle"),
                Height=500,Margin=new Thickness(0,0,8,0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            grid.Children.Add(list);
            var detail=new Grid();
            detail.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            detail.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            detail.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            Grid.SetColumn(detail,1);grid.Children.Add(detail);
            var title=new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle"),TextWrapping=TextWrapping.Wrap};
            detail.Children.Add(title);
            var status=new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle"),TextWrapping=TextWrapping.Wrap,Margin=UiLayout.SectionTopMargin};
            Grid.SetRow(status,1);detail.Children.Add(status);
            var pages=new Grid();Grid.SetRow(pages,2);detail.Children.Add(pages);
            var pageByKey=new Dictionary<string,UIElement>(StringComparer.Ordinal);
            void Page(string key,UIElement element){pageByKey[key]=element;pages.Children.Add(element);}
            StackPanel Block(string heading, string? headingBrush = null)
            {
                var content=new StackPanel();
                content.Children.Add(new TextBlock{Text=heading,Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle"),
                    Foreground=headingBrush==null?null:OrfenPalette.Get(headingBrush)});
                return content;
            }
            void ExperimentalOption(string key,string heading,string label,bool value,Action<bool> set,string hint)
            {
                var content=Block(heading);
                var box=new CheckBox{Content=label,IsChecked=value,Margin=UiLayout.SectionGapMargin};
                box.Checked+=(_,_)=>set(true);box.Unchecked+=(_,_)=>set(false);
                content.Children.Add(box);
                content.Children.Add(new TextBlock{Text=hint,TextWrapping=TextWrapping.Wrap,Foreground=OrfenPalette.Get("TextBrushBEBEBE"),Margin=UiLayout.SectionGapMargin});
                Page(key,new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                    Content=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"),Child=content}});
            }
            ExperimentalOption("task_observation",T("Наблюдение за задачей","Task observation"),
                T("Наблюдение за задачей · Task Observation","Task Observation"),Modules.TaskObservation,v=>Modules.TaskObservation=v,
                T("Учитывает результаты операций и записывает кандидаты завершения задачи в архив.","Tracks operation results and records completion candidates in the archive."));
            ExperimentalOption("evidence_observation",T("Наблюдение за фактами","Evidence observation"),
                T("Наблюдение за фактами · Evidence Observation","Evidence Observation"),Modules.EvidenceObservation,v=>Modules.EvidenceObservation=v,
                T("Записывает наблюдаемые операции, изменения и противоречия; данные доступны в диагностике.","Records observed operations, changes and contradictions for diagnostics."));
            ExperimentalOption("tool_recovery",T("Восстановление инструментальных вызовов","Tool recovery"),
                T("Восстановление инструментальных вызовов · Tool Recovery","Tool Recovery"),Modules.ToolRecovery,v=>Modules.ToolRecovery=v,
                T("При обрыве вызова по лимиту длины допускает одну попытку повторного формирования при наличии бюджета.","Allows one retry for an interrupted tool call at the length limit when budget remains."));
            var inspector=Block("Context Inspector", "MonitoringContextBrush");
            var inspectorToggle=new CheckBox{Content="Context Inspector",IsChecked=InspectorEnabled,Margin=UiLayout.SectionGapMargin};
            inspectorToggle.Checked+=(_,_)=>InspectorEnabled=true;inspectorToggle.Unchecked+=(_,_)=>InspectorEnabled=false;
            inspector.Children.Add(inspectorToggle);
            inspector.Children.Add(new TextBlock{Text=T("Сохраняет запросы и ответы модели для диагностики контекста.","Saves model requests and responses for context diagnostics."),
                TextWrapping=TextWrapping.Wrap,Foreground=OrfenPalette.Get("TextBrushBEBEBE"),Margin=UiLayout.SectionGapMargin});
            var clearSnapshots=new Button{Content=T("Очистить снимки","Clear snapshots"),Padding=UiLayout.ButtonPadding,
                HorizontalAlignment=HorizontalAlignment.Left,Margin=UiLayout.SectionTopMargin};
            clearSnapshots.Click+=(_,_)=>RequestAgentAction("clear");inspector.Children.Add(clearSnapshots);
            Page("context_inspector",new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                Content=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"),Child=inspector}});
            var analysis=Block(T("Анализ памяти","Memory analysis"));
            var initial=new CheckBox{Content=T("Первоначальный анализ","Initial analysis"),IsChecked=Modules.InitialAnalysis,Margin=UiLayout.SectionGapMargin};
            initial.Checked+=(_,_)=>Modules.InitialAnalysis=true;initial.Unchecked+=(_,_)=>Modules.InitialAnalysis=false;analysis.Children.Add(initial);
            var periodic=new CheckBox{Content=T("Периодический анализ","Periodic analysis"),IsChecked=Modules.PeriodicAnalysis,Margin=UiLayout.SectionGapMargin};
            var interval=new TextBox{Text=Modules.AnalysisInterval.ToString(),IsEnabled=Modules.PeriodicAnalysis,Margin=UiLayout.SectionGapMargin};
            AttachIntegerStep(interval,1);
            periodic.Checked+=(_,_)=>{Modules.PeriodicAnalysis=true;interval.IsEnabled=true;};
            periodic.Unchecked+=(_,_)=>{Modules.PeriodicAnalysis=false;interval.IsEnabled=false;};
            interval.TextChanged+=(_,_)=>{if(int.TryParse(interval.Text,out int n)&&n is >=1 and <=1000)Modules.AnalysisInterval=n;};
            analysis.Children.Add(periodic);analysis.Children.Add(SettingRow(T("Интервал групп вызовов","Interval in tool groups"),null,interval));
            analysis.Children.Add(new TextBlock{Text=T("Начальный и периодический анализ отдельными запросами формируют и пересматривают рабочую память. Требуется разрешение записи. Интервал — 1–1000 групп рабочих вызовов.",
                "Initial and periodic analysis use separate model requests to create and revise working memory. Writing must be authorized. Interval: 1–1000 groups of work calls."),
                TextWrapping=TextWrapping.Wrap,Foreground=OrfenPalette.Get("TextBrushBEBEBE"),Margin=UiLayout.SectionGapMargin});
            Page("memory_analysis",new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                Content=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"),Child=analysis}});
            foreach(var (key,label) in new[]{("task_observation",T("Наблюдение за задачей","Task observation")),
                ("evidence_observation",T("Наблюдение за фактами","Evidence observation")),
                ("tool_recovery",T("Восстановление инструментальных вызовов","Tool recovery")),
                ("context_inspector","Context Inspector"),("memory_analysis",T("Анализ памяти","Memory analysis"))})
                list.Items.Add(new ListBoxItem{Content=label,Tag=key,ToolTip=label});
            void SelectExperimental()
            {
                if(list.SelectedItem is not ListBoxItem{Tag:string key}||!pageByKey.TryGetValue(key,out var selected))return;
                title.Text=key switch
                {
                    "task_observation"=>T("Наблюдение за задачей","Task observation"),
                    "evidence_observation"=>T("Наблюдение за фактами","Evidence observation"),
                    "tool_recovery"=>T("Восстановление инструментальных вызовов","Tool recovery"),
                    "context_inspector"=>"Context Inspector",
                    _=>T("Анализ памяти","Memory analysis")
                };
                status.Text=T("Существующие экспериментальные параметры","Existing experimental settings");
                foreach(var page in pageByKey.Values)page.Visibility=ReferenceEquals(page,selected)?Visibility.Visible:Visibility.Collapsed;
            }
            list.SelectionChanged+=(_,_)=>SelectExperimental();list.SelectedIndex=0;
        }
    }

    static void AddModelBlocks(StackPanel body, ModelPanelInfo model, bool local)
    {
        string T(string ru, string en) => AppText.Pick(ru, en);
        void Group(string title, string? hint, params (string Label, string Value)[] rows)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock
            {
                Text = title, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSectionTitleStyle"),
                Margin = UiLayout.SectionGapMargin
            });
            foreach (var (label, value) in rows)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(new TextBlock
                {
                    Text = label, Foreground = OrfenPalette.Get("TextBrushBEBEBE"),
                    TextWrapping = TextWrapping.Wrap
                });
                var field = new TextBlock
                {
                    Text = value, TextWrapping = TextWrapping.Wrap,
                    Foreground = OrfenPalette.Get(value == T("Не определено", "Unknown") ||
                        value == T("Не применимо", "Not applicable") ? "TextBrush8C8C8C" :
                        title == T("Модель", "Model") && label == T("Название", "Name")
                            ? local ? "ModelLocalTextBrush" : "ModelApiTextBrush"
                            : "TextBrushD0D0D0")
                };
                Grid.SetColumn(field, 1);
                row.Children.Add(field);
                content.Children.Add(row);
            }
            if (hint != null) content.Children.Add(new TextBlock
            {
                Text = hint, TextWrapping = TextWrapping.Wrap,
                Foreground = OrfenPalette.Get("TextBrush8C8C8C"), Margin = UiLayout.SectionTopMargin
            });
            body.Children.Add(new Border
            {
                Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = content
            });
        }
        Group(T("Модель", "Model"), null,
            (T("Название", "Name"), model.Name), (T("Источник", "Source"), model.Source),
            (T("Архитектура", "Architecture"), model.Architecture),
            (T("Квантизация", "Quantization"), model.Quantization),
            (T("Общий размер файлов", "Total file size"), model.FileSize));
        Group(T("Подключение", "Connection"),
            T("Для OpenAI состояние отражает подключение в Orfen. Доступность API проверяется при запросе.",
              "For OpenAI, the state reflects the Orfen connection. API availability is checked on request."),
            (T("Состояние", "State"), model.Connection),
            (T("Путь / идентификатор", "Path / identifier"), model.Identifier),
            (T("Протокол", "Protocol"), model.Protocol), (T("API-ключ", "API key"), model.ApiKey));
        Group(T("Возможности", "Capabilities"),
            T("Контекст при загрузке — размер окна движка, не остаток свободных токенов. Облачный предел не подтверждён.",
              "Loaded context is the engine window size, not the remaining token budget. The cloud limit is unverified."),
            (T("Максимальный контекст", "Maximum context"), model.MaximumContext),
            (T("Доступный контекст", "Available context"), model.ActiveContext),
            (T("Системная роль", "System role"), model.SystemRole),
            (T("Вызовы инструментов", "Tool calls"), model.Tools),
            (T("Управление рассуждениями", "Reasoning control"), model.Reasoning));
    }
}
