using System.IO;
using System.Windows;
using System.Windows.Controls;
using Button=System.Windows.Controls.Button;
using TabControl=System.Windows.Controls.TabControl;
using Orientation=System.Windows.Controls.Orientation;
using HorizontalAlignment=System.Windows.HorizontalAlignment;

namespace Orfen;

public partial class MainWindow
{
    Button? settingsApplyButton;

    IReadOnlyList<InteractionParticipantPanelInfo> ReadInteractionParticipants()
    {
        string DisplayName(string? reference,string source)
        {
            if(string.IsNullOrWhiteSpace(reference))return AppText.Pick("Модель не выбрана","No model selected");
            if(string.Equals(source,ModelSourceKind.LocalGguf,StringComparison.OrdinalIgnoreCase))
            {
                try{return ModelIdentity.FromPath(reference).Name;}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
                {return Path.GetFileNameWithoutExtension(reference);}
            }
            return reference.StartsWith("openai:",StringComparison.OrdinalIgnoreCase)?reference["openai:".Length..]:reference;
        }
        var configured=appPreferences.Participants.ToArray();
        var targets=configured.Where(participant=>!string.IsNullOrWhiteSpace(participant.ModelReference)&&
                participant.SourceKind is ModelSourceKind.LocalGguf or ModelSourceKind.OpenAiApi)
            .Select(participant=>
            {
                string reference=participant.ModelReference!;
                if(string.Equals(participant.SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase)&&
                   !reference.StartsWith("openai:",StringComparison.OrdinalIgnoreCase))reference="openai:"+reference;
                string key=ModelIdentity.FromPath(reference).Key;
                return new ModelExecutionTarget(participant.ParticipantId,participant.SourceKind,reference,reference,key);
            }).ToArray();
        var resolved=ModelParticipantCatalog.ResolveIdentities(targets,configured)
            .ToDictionary(identity=>identity.ParticipantId,StringComparer.OrdinalIgnoreCase);
        var automaticSettings=configured.Select(participant=>participant with{DisplayNameOverride=null}).ToArray();
        var automatic=ModelParticipantCatalog.ResolveIdentities(targets,automaticSettings)
            .ToDictionary(identity=>identity.ParticipantId,StringComparer.OrdinalIgnoreCase);
        bool editable=gen==null&&!powerBusy&&!VoiceConversation&&!VoiceRecording&&!cpuCalibrationUiBusy&&!server.IsCpuCalibrationActive;
        return configured.Select((participant,index)=>
        {
            string? expectedSource=string.Equals(participant.SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase)
                ?ModelSourceKind.OpenAiApi
                :string.Equals(participant.ParticipantId,ModelParticipantCatalog.LocalParticipantId,StringComparison.OrdinalIgnoreCase)&&
                 string.Equals(participant.SourceKind,ModelSourceKind.LocalGguf,StringComparison.OrdinalIgnoreCase)?ModelSourceKind.LocalGguf:null;
            bool runtimeAvailable=expectedSource!=null&&string.Equals(expectedSource,participant.SourceKind,StringComparison.OrdinalIgnoreCase);
            string? connectedReference=runtimeAvailable&&string.Equals(participant.SourceKind,ModelSourceKind.LocalGguf,StringComparison.OrdinalIgnoreCase)?localLoadedPath:
                runtimeAvailable&&string.Equals(participant.SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase)?server.CloudModelReference(participant.ParticipantId):null;
            bool connected=!string.IsNullOrWhiteSpace(connectedReference);
            string configuredName=DisplayName(participant.ModelReference,participant.SourceKind);
            string actualName=connected?DisplayName(connectedReference,participant.SourceKind):configuredName;
            string automaticName=automatic.TryGetValue(participant.ParticipantId,out var autoIdentity)?autoIdentity.DisplayName:
                (!string.IsNullOrWhiteSpace(participant.AutomaticDisplayName)?participant.AutomaticDisplayName:
                    string.IsNullOrWhiteSpace(participant.ModelReference)?AppText.Pick("Модель не выбрана","No model selected"):configuredName);
            string displayName=resolved.TryGetValue(participant.ParticipantId,out var identity)?identity.DisplayName:
                string.IsNullOrWhiteSpace(participant.DisplayNameOverride)?automaticName:participant.DisplayNameOverride.Trim();
            string tooltip=connected&&!string.Equals(configuredName,actualName,StringComparison.OrdinalIgnoreCase)
                ?AppText.Pick($"Подключена: {actualName}\nВыбрана: {configuredName}",$"Connected: {actualName}\nSelected: {configuredName}")
                :actualName;
            return new InteractionParticipantPanelInfo(participant.ParticipantId,actualName,displayName,automaticName,
                participant.DisplayNameOverride,participant.SourceKind,tooltip,runtimeAvailable,connected,participant.IsActive,editable,index+1);
        }).ToArray();
    }

    void SaveParticipantDisplayName(string participantId,string? displayName)
    {
        if(gen!=null||powerBusy||VoiceConversation||VoiceRecording||cpuCalibrationUiBusy||server.IsCpuCalibrationActive)return;
        appPreferences.SetParticipantDisplayName(participantId,displayName);
        SavePreferences();
        UpdateModelSourceUi();
        RefreshInteractionParticipants();
    }

    void RefreshInteractionParticipants()
    {
        var participants=ReadInteractionParticipants();
        localSettingsPanel?.UpdateInteractionParticipants(participants);
        apiSettingsPanel?.UpdateInteractionParticipants(participants);
    }

    void ModelSettings_Click(object sender,RoutedEventArgs e)
    {
        if(powerBusy||gen!=null||VoiceConversation||VoiceRecording||cpuCalibrationUiBusy||server.IsCpuCalibrationActive)return;
        if(settingsVisible)CloseSettingsView();else OpenSettingsView();
    }

    ControlPanelView CreateSettingsPanel(bool local,string? apiParticipantId=null)
    {
        apiParticipantId??=selectedApiParticipantId;
        var selection=local?(localLoadedPath??selectedModelPath):OpenAiModelFor(apiParticipantId);
        string? profilePath=local?selection:null;
        if(!string.IsNullOrWhiteSpace(profilePath))
        {
            try{profilePath=GgufModelFiles.Resolve(profilePath).FirstPath;}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or OverflowException){}
        }
        var loadProfile=string.IsNullOrWhiteSpace(profilePath)?null:modelProfiles.Get(profilePath);
        var modelInfo=ModelPanelInfo.Read(local,selection,local?localLoadedPath!=null:ParticipantReady(apiParticipantId),server);
        var apiProfile=appPreferences.GetOpenAiProfile(apiParticipantId);
        var contextInfo=ReadContextPanelInfo(local,modelInfo,loadProfile);
        CpuCalibrationPanelActions? calibration = local && profilePath is not null
            ? new CpuCalibrationPanelActions(profilePath,
                (profile, budget, progress, token) => RunCpuCalibrationAsync(profilePath, profile, budget, progress, token),
                profile => ReadPreviousCpuCalibration(profilePath, profile),
                notice => OrfenDialog.Confirm(this,
                    AppText.Pick("Калибровка CPU", "CPU calibration"),
                    AppText.Pick("Перед запуском", "Before starting"), notice,
                    AppText.Pick("Запустить калибровку", "Start calibration"),
                    AppText.Pick("Отмена", "Cancel")),
                SetCpuCalibrationUiBusy)
            : null;
        return new ControlPanelView(local,local?localLoadedPath!=null:cloudLoadedPath!=null,
            local&&selectedModelPath!=null&&localLoadedPath==null,
            !local&&OpenAiApiEngine.SupportsReasoningEffort(selection),modelInfo,laboratory.Modules,
            ContextInspector.Enabled,appPreferences.ResponseProcessing,loadProfile,
            local&&localLoadedPath!=null?server.ThinkingSupport:ThinkingSupport.Unknown,
            !local?apiProfile.ReasoningEffort:null,
            contextInfo,laboratory.ExecutionOptions,EmbeddedLaboratory.RefreshEnvironment,
            !local?apiProfile.MaxTokens:0,
            interactionPolicy.CleanMode,laboratory.Enabled,appPreferences.LocalFullHistory,appPreferences.HistoryTokenLimit,
            appPreferences.ApiWorkingContextLimit,appPreferences.GgufWorkingContextLimit,()=>
            {
                var chat=settingsChat??currentChat;
                string? localName=localLoadedPath==null?null:ModelIdentity.FromPath(localLoadedPath).Name;
                string? cloudName=CurrentCloudLoadedPath==null?null:CurrentCloudLoadedPath["openai:".Length..];
                var contextPlan=ResolveModelExecutionPlan();
                var participantIdentities=appPreferences.ResolveParticipantIdentities(contextPlan.Targets);
                bool authorized=AgentModuleSettings.IsExplicitMemoryRequest(chat.Messages.LastOrDefault(m=>m.role=="user")?.content);
                return ContextComponents.Read(new ContextComponentInputs(GlobalInstructions:chatStore.SystemInstructions,
                    ChatInstructions:chat.Instructions,CurrentModel:local?localName:cloudName,OtherModel:local?cloudName:localName,
                    WorkspaceRoot:laboratoryWorkspace.RootPath,RestrictToWorkspace:laboratoryWorkspace.RestrictToWorkspace,
                    FullAccess:laboratory.FullAccessEnabled,MemoryRead:laboratory.Modules.MemoryRead,
                    MemoryWrite:laboratory.Modules.CanWrite(authorized),AutomaticMemory:laboratory.Modules.MemoryWrite==MemoryWriteMode.Automatic,
                    Plan:new ReflectivePlan{Modules=new MemoryModuleOptions()},Participants:participantIdentities,
                    CurrentParticipantId:server.SelectedParticipantId,ParticipantInstructionTemplates:appPreferences.InstructionTemplates),laboratory);
            },appPreferences.InstructionTemplates,
            new MemoryPanelInfo(settingsChat??currentChat,laboratory.ArchiveRoot??Path.Combine(OrfenData.ProfileRoot,"Laboratory","ModularAgent")),
            ReadInteractionParticipants(),calibration,SaveParticipantDisplayName);
    }

    async Task<CpuCalibrationRunOutcome> RunCpuCalibrationAsync(string modelPath, ModelProfile profile,
        TimeSpan budget, IProgress<CpuCalibrationProgress> progress, CancellationToken cancellationToken)
    {
        var topology = CpuTopologyReader.ReadCurrent();
        var request = CpuCalibrationRequest.Create(modelPath, profile, AppContext.BaseDirectory, topology, budget);
        bool participantEnabled = ModelParticipantCatalog.Find(appPreferences.Participants,
            ModelParticipantCatalog.LocalParticipantId)?.IsActive == true;
        void RestoreParticipation(bool enabled)
        {
            void Apply()
            {
                SetParticipantActive(ModelParticipantCatalog.LocalParticipantId, enabled);
                RefreshRecipients();
                UpdateModelSourceUi();
            }
            if (Dispatcher.CheckAccess()) Apply(); else Dispatcher.Invoke(Apply);
        }
        var context = new CpuCalibrationSessionContext(
            () => !closing && !powerBusy && gen is null && !VoiceConversation && !VoiceRecording && laboratorySupplements is null,
            participantEnabled, RestoreParticipation);
        return await new CpuCalibrationCoordinator(new CpuCalibrationStore())
            .RunAsync(request, server, context, cancellationToken, progress);
    }

    CpuCalibrationPreviousResult? ReadPreviousCpuCalibration(string modelPath, ModelProfile profile)
    {
        try
        {
            var topology = CpuTopologyReader.ReadCurrent();
            var fingerprint = CpuCalibrationFingerprints.Create(modelPath, profile, AppContext.BaseDirectory, topology);
            var records = new CpuCalibrationStore().ReadAll()
                .Where(x => string.Equals(x.Fingerprint.ModelFingerprint, fingerprint.ModelFingerprint, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.UpdatedUtc).ToArray();
            var record = records.FirstOrDefault(x => x.Fingerprint.SameEnvironment(fingerprint)) ?? records.FirstOrDefault();
            if (record is null) return null;
            bool configurationChanged = record.CurrentConfiguration != CpuThreadConfiguration.From(profile);
            return new(record, record.Freshness(fingerprint, DateTimeOffset.UtcNow), configurationChanged);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidDataException or OverflowException or System.Security.SecurityException)
        {
            return null;
        }
    }

    void SetCpuCalibrationUiBusy(bool busy)
    {
        cpuCalibrationUiBusy = busy;
        LanguageToggleButton.IsEnabled = !busy && !powerBusy;
        if (settingsApplyButton is not null) settingsApplyButton.IsEnabled = !busy;
        bool chatControlsAvailable = !busy && !powerBusy && gen is null && !VoiceConversation;
        HistoryCheck.IsEnabled = chatControlsAvailable;
        ChatList.IsEnabled = chatControlsAvailable && !settingsVisible;
        ChatList.IsHitTestVisible = chatControlsAvailable && !settingsVisible;
        NewChatButton.IsEnabled = chatControlsAvailable && !settingsVisible;
        CompactMode.IsEnabled = Access.IsEnabled = Folder.IsEnabled = chatControlsAvailable;
        ModelSettingsButton.IsEnabled = !busy && !powerBusy && !server.IsCpuCalibrationActive;
        EmbeddedLaboratory.SetBusy(busy || powerBusy || gen is not null || VoiceConversation,
            laboratorySupplements is not null && gen is not null);
        RefreshRecipients();
        UpdateModelOrderUi();
        UpdateModelSourceUi();
        RefreshSend();
    }

    void OpenSettingsView(string? apiParticipantId=null)
    {
        if(powerBusy||gen!=null||VoiceConversation||VoiceRecording)return;
        if(!string.IsNullOrWhiteSpace(apiParticipantId))selectedApiParticipantId=apiParticipantId;
        settingsApiParticipantId=selectedApiParticipantId;
        server.SelectParticipant(settingsApiParticipantId,ModelSourceKind.OpenAiApi);
        PrepareChatAreaForPanel();
        settingsChat=currentChat;
        settingsLocalProfilePath=localLoadedPath??selectedModelPath;
        if(!string.IsNullOrWhiteSpace(settingsLocalProfilePath))
        {
            try{settingsLocalProfilePath=GgufModelFiles.Resolve(settingsLocalProfilePath).FirstPath;}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or OverflowException){}
        }
        settingsApiModel=OpenAiModelFor(settingsApiParticipantId);
        localSettingsPanel=CreateSettingsPanel(true);apiSettingsPanel=CreateSettingsPanel(false,settingsApiParticipantId);
        ConfigureVoicePanel(localSettingsPanel);
        localSettingsPanel.ActionRequested+=HandleSettingsAction;apiSettingsPanel.ActionRequested+=HandleSettingsAction;

        var content=new Grid();content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        OrfenAuxiliaryTheme.ApplySettingsResources(content);
        var categories=new TabControl{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTabControlStyle")};
        categories.Items.Add(SettingsCategory(AppText.Pick("Общие настройки","General settings"),
            BuildSettingsSections(localSettingsPanel,x=>x is not ("Модель" or "Загрузка" or "Генерация"))));
        categories.Items.Add(SettingsCategory("Local GGUF",BuildSettingsSections(localSettingsPanel,x=>x is "Модель" or "Загрузка" or "Генерация")));
        var apiSettingsTitle=settingsApiParticipantId==ModelParticipantCatalog.ApiParticipantId
            ?"OpenAI API"
            :"OpenAI API · "+ApiParticipantLabel(settingsApiParticipantId);
        categories.Items.Add(SettingsCategory(apiSettingsTitle,BuildSettingsSections(apiSettingsPanel,x=>x is "Модель" or "Генерация")));
        content.Children.Add(categories);
        var errors=new StackPanel();errors.Children.Add(localSettingsPanel.LoadError);errors.Children.Add(apiSettingsPanel.LoadError);
        Grid.SetRow(errors,1);content.Children.Add(errors);
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=UiLayout.AuxiliarySectionTopSpacing};
        var apply=new Button{Content=AppText.Pick("Применить","Apply"),Padding=UiLayout.ButtonPadding,MinHeight=UiLayout.ButtonHeight,Margin=UiLayout.TrailingActionGap};
        settingsApplyButton=apply;
        apply.Click+=(_,_)=>
        {
            if(!cpuCalibrationUiBusy&&localSettingsPanel.PrepareAction("save")&&apiSettingsPanel.PrepareAction("save")&&ApplySettings("save"))
                RestoreChatArea();
        };
        var close=new Button{Content=AppText.Pick("Закрыть","Close"),Padding=UiLayout.ButtonPadding,MinHeight=UiLayout.ButtonHeight};
        close.Click+=(_,_)=>CloseSettingsView();footer.Children.Add(apply);footer.Children.Add(close);Grid.SetRow(footer,2);content.Children.Add(footer);
        ChatAreaBorder.Child=content;ComposerAreaGrid.Visibility=Visibility.Collapsed;
        ChatList.IsEnabled=false;NewChatButton.IsEnabled=false;
        settingsVisible=true;mainAreaMode=MainAreaMode.Settings;ModelSettingsButton.ToolTip=AppText.Pick("Закрыть настройки","Close settings");
        UpdateModelSourceUi();
    }

    static TabItem SettingsCategory(string header,UIElement content)
    {
        var item=new TabItem{Header=header,Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTabItemStyle"),Content=content};
        item.Foreground=OrfenPalette.Get(header switch{"Local GGUF"=>"ModelLocalTextBrush",_ when header.StartsWith("OpenAI API",StringComparison.Ordinal)=>"ModelApiTextBrush",_=>"NeutralHeadingBrush"});
        return item;
    }

    static UIElement BuildSettingsSections(ControlPanelView panel,Func<string,bool> include)
    {
        panel.DetachSections();
        var nested=new TabControl{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTabControlStyle")};
        foreach(var section in panel.Tabs.Items.OfType<TabItem>().ToArray())
        {
            if(!include(section.Tag?.ToString()??string.Empty))continue;
            panel.Tabs.Items.Remove(section);nested.Items.Add(section);
        }
        return nested;
    }

    void HandleSettingsAction(string action)=>ApplySettings(action);

    bool ApplySettings(string requestedEditor)
    {
        if(cpuCalibrationUiBusy||server.IsCpuCalibrationActive)return false;
        if(localSettingsPanel is not{} panel||apiSettingsPanel is not{} apiPanel)return false;
        var profilePath=settingsLocalProfilePath;
        if(panel.ProfileChanged&&panel.LoadProfile!=null&&profilePath!=null)
        {
            try
            {
                modelProfiles.Set(profilePath,panel.LoadProfile);
                bool sameLoaded=string.Equals(localLoadedPath,profilePath,StringComparison.OrdinalIgnoreCase);
                if(sameLoaded)server.UpdateGenerationSettings(panel.LoadProfile);
                if(sameLoaded&&panel.LoadChanged)
                {
                    SetEngineStatus(AppText.Pick("Настройки сохранены. При перезагрузке сбросится KV-кэш; история чата сохранится.",
                        "Settings saved. Reloading clears the physical KV cache; chat history is retained."));
                    ModelSelectionPanel.ToolTip=$"{localLoadedPath}\n{AppText.Pick("Чтобы применить параметры загрузки, выгрузите и загрузите модель снова. Физический KV-кэш будет сброшен; история чата сохранится.",
                        "Unload and reload the model to apply load settings. The physical KV cache will be cleared; chat history will be retained.")}";
                }
                UpdateContextStatus();
            }
            catch(Exception ex)
            {OrfenDialog.Show(this,AppText.Pick("Настройки модели","Model settings"),AppText.Pick("Не удалось сохранить настройки","Failed to save settings"),ex.Message,OrfenDialogKind.Error);return false;}
        }
        var editedChat=settingsChat??currentChat;
        if(requestedEditor=="save")
        {
            if(panel.WorkingMemoryChanged)
            {
                try
                {
                    var memoryChat=settingsChat??currentChat;
                    var memory=new TaskMemorySession(laboratory.ArchiveRoot??Path.Combine(OrfenData.ProfileRoot,"Laboratory","ModularAgent"),
                        memoryChat.Id,new ReflectivePlan{Modules=new MemoryModuleOptions()});
                    if(panel.WorkingMemoryTaskId==null||memory.ActiveTaskId!=panel.WorkingMemoryTaskId)
                        throw new InvalidOperationException(AppText.Pick("Активная задача изменилась. Обновите настройки и повторите сохранение.","The active task changed. Reopen settings and try again."));
                    memory.ReplaceActiveDocument(panel.WorkingMemoryDocument);
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException or System.Text.Json.JsonException)
                {
                    OrfenDialog.Show(this,AppText.Pick("Рабочая память","Working memory"),
                        AppText.Pick("Не удалось сохранить память задачи","Could not save task memory"),ex.Message,OrfenDialogKind.Error);
                    return false;
                }
            }
            appPreferences.InstructionTemplates=new Dictionary<string,string>(panel.InstructionTemplates);
            laboratory.InstructionTemplates=appPreferences.InstructionTemplates;
            if(chatStore.SystemInstructions!=panel.GlobalInstructions||editedChat.Instructions!=panel.ChatInstructions)
            {
                bool chatChanged=editedChat.Instructions!=panel.ChatInstructions;
                chatStore.SystemInstructions=panel.GlobalInstructions;editedChat.Instructions=panel.ChatInstructions;
                if(chatChanged)SaveChats();else ChatStorage.Save(chatStore);
            }
        }
        var apiParticipantId=settingsApiParticipantId??selectedApiParticipantId;
        var apiModel=settingsApiModel??OpenAiModelFor(apiParticipantId);
        var apiProfile=appPreferences.GetOpenAiProfile(apiParticipantId);
        if(apiPanel.CloudMaxChanged)
        {
            appPreferences.OpenAiMaxTokens??=new();appPreferences.OpenAiMaxTokens[apiModel]=apiPanel.CloudMaxTokens;
            apiProfile=apiProfile with{MaxTokens=apiPanel.CloudMaxTokens};
            if(string.Equals(server.CloudModel(apiParticipantId),apiModel,StringComparison.OrdinalIgnoreCase))
                server.SetCloudMaxTokens(apiParticipantId,apiPanel.CloudMaxTokens);
        }
        if(apiPanel.CloudEffortChanged)
        {
            appPreferences.OpenAiReasoningEfforts??=new();
            if(apiPanel.CloudEffort==null)appPreferences.OpenAiReasoningEfforts.Remove(apiModel);else appPreferences.OpenAiReasoningEfforts[apiModel]=apiPanel.CloudEffort;
            apiProfile=apiProfile with{ReasoningEffort=apiPanel.CloudEffort};
            if(string.Equals(server.CloudModel(apiParticipantId),apiModel,StringComparison.OrdinalIgnoreCase))
                server.SetCloudReasoningEffort(apiParticipantId,apiPanel.CloudEffort);
        }
        if(apiPanel.CloudMaxChanged||apiPanel.CloudEffortChanged)
            appPreferences.SetOpenAiProfile(apiParticipantId,apiProfile);
        interactionPolicy.CleanMode=appPreferences.CleanMode=panel.CleanMode;
        EmbeddedLaboratory.SetCleanModeState(interactionPolicy.CleanMode,gen!=null||VoiceConversation);
        if(!PlaybackActive)SetActivityStatus(IdleStatus());
        appPreferences.LocalFullHistory=panel.LocalFullHistory;appPreferences.HistoryTokenLimit=panel.HistoryTokenLimit;
        server.LocalFullHistory=panel.LocalFullHistory;server.HistoryTokenLimit=panel.HistoryTokenLimit;
        appPreferences.ApiWorkingContextLimit=server.ApiWorkingContextLimit=panel.ApiWorkingContextLimit;
        appPreferences.GgufWorkingContextLimit=server.GgufWorkingContextLimit=panel.GgufWorkingContextLimit;
        appPreferences.ResponseProcessing.RemoveMarkdown=panel.RemoveMarkdown;appPreferences.ResponseProcessing.RemoveEmoji=panel.RemoveEmoji;
        ApplyVoicePanel(panel);
        if(laboratory.ExecutionOptions!=panel.ExecutionOptions)
        {laboratory.ExecutionOptions=panel.ExecutionOptions;appPreferences.AgentExecution=panel.ExecutionOptions;LlamaServer.PreparationTimeoutSeconds=panel.ExecutionOptions.PreparationTimeoutSeconds;}
        laboratory.Modules=panel.Modules;appPreferences.AgentModules=panel.Modules;
        ContextInspector.Enabled=panel.InspectorEnabled;appPreferences.StartupContextInspector=panel.InspectorEnabled;
        SavePreferences();
        if(requestedEditor=="save"){panel.AcceptChanges();apiPanel.AcceptChanges();}
        RenderCurrentChat();
        if(requestedEditor=="clear")EmbeddedLaboratory.ClearInspector_Click(this,new RoutedEventArgs());
        return true;
    }

    void CloseSettingsView()
    {
        if(!settingsVisible||!ConfirmSettingsLeave())return;
        if(localSettingsPanel is { CpuCalibrationRunning: true } panel)
        {
            _ = CancelCalibrationAndCloseSettingsAsync(panel);
            return;
        }
        FinishSettingsLeave();
        RestoreChatArea();
    }

    async Task CancelCalibrationAndCloseSettingsAsync(ControlPanelView panel)
    {
        await panel.CancelCpuCalibrationAsync();
        if (!settingsVisible || !ReferenceEquals(localSettingsPanel, panel)) return;
        FinishSettingsLeave();
        RestoreChatArea();
    }

    bool ConfirmSettingsLeave()
    {
        if(!(localSettingsPanel?.HasUnsavedChanges??false)&&!(apiSettingsPanel?.HasUnsavedChanges??false))return true;
        return OrfenDialog.Confirm(this,AppText.Pick("Несохранённые изменения","Unsaved changes"),
            AppText.Pick("Закрыть настройки без сохранения?","Close settings without applying changes?"),
            AppText.Pick("Некоторые изменения не применены. Закрыть настройки?","Some changes have not been applied. Close settings?"),
            AppText.Pick("Закрыть без сохранения","Discard and close"),AppText.Pick("Продолжить редактирование","Keep editing"));
    }

    void FinishSettingsLeave()
    {
        settingsVisible=false;localSettingsPanel=apiSettingsPanel=null;settingsChat=null;settingsLocalProfilePath=settingsApiModel=settingsApiParticipantId=null;settingsApplyButton=null;
        ModelSettingsButton.ToolTip=AppText.Pick("Настройки","Settings");
        ChatList.IsEnabled=true;NewChatButton.IsEnabled=true;UpdateModelSourceUi();
    }
}
