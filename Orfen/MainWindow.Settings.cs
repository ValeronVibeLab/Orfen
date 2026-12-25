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
    void ModelSettings_Click(object sender,RoutedEventArgs e)
    {
        if(powerBusy||gen!=null||VoiceConversation||VoiceRecording)return;
        if(settingsVisible)CloseSettingsView();else OpenSettingsView();
    }

    ControlPanelView CreateSettingsPanel(bool local)
    {
        var selection=local?(localLoadedPath??selectedModelPath):SelectedOpenAiModel();
        string? profilePath=local?selection:null;
        if(!string.IsNullOrWhiteSpace(profilePath))
        {
            try{profilePath=GgufModelFiles.Resolve(profilePath).FirstPath;}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or OverflowException){}
        }
        var loadProfile=string.IsNullOrWhiteSpace(profilePath)?null:modelProfiles.Get(profilePath);
        var modelInfo=ModelPanelInfo.Read(local,selection,local?localLoadedPath!=null:cloudLoadedPath!=null,server);
        var contextInfo=ReadContextPanelInfo(local,modelInfo,loadProfile);
        return new ControlPanelView(local,local?localLoadedPath!=null:cloudLoadedPath!=null,
            local&&selectedModelPath!=null&&localLoadedPath==null,
            !local&&OpenAiApiEngine.SupportsReasoningEffort(SelectedOpenAiModel()),modelInfo,laboratory.Modules,
            ContextInspector.Enabled,appPreferences.ResponseProcessing,loadProfile,
            local&&localLoadedPath!=null?server.ThinkingSupport:ThinkingSupport.Unknown,
            !local?appPreferences.OpenAiReasoningEfforts?.GetValueOrDefault(SelectedOpenAiModel()):null,
            contextInfo,laboratory.ExecutionOptions,EmbeddedLaboratory.RefreshEnvironment,
            !local?(appPreferences.OpenAiMaxTokens?.GetValueOrDefault(SelectedOpenAiModel())??0):0,
            interactionPolicy.CleanMode,laboratory.Enabled,appPreferences.LocalFullHistory,appPreferences.HistoryTokenLimit,
            appPreferences.ApiWorkingContextLimit,appPreferences.GgufWorkingContextLimit,()=>
            {
                var chat=settingsChat??currentChat;
                string? localName=localLoadedPath==null?null:ModelIdentity.FromPath(localLoadedPath).Name;
                string? cloudName=cloudLoadedPath==null?null:cloudLoadedPath["openai:".Length..];
                bool authorized=AgentModuleSettings.IsExplicitMemoryRequest(chat.Messages.LastOrDefault(m=>m.role=="user")?.content);
                return ContextComponents.Read(new ContextComponentInputs(GlobalInstructions:chatStore.SystemInstructions,
                    ChatInstructions:chat.Instructions,CurrentModel:local?localName:cloudName,OtherModel:local?cloudName:localName,
                    WorkspaceRoot:laboratoryWorkspace.RootPath,RestrictToWorkspace:laboratoryWorkspace.RestrictToWorkspace,
                    FullAccess:laboratory.FullAccessEnabled,MemoryRead:laboratory.Modules.MemoryRead,
                    MemoryWrite:laboratory.Modules.CanWrite(authorized),AutomaticMemory:laboratory.Modules.MemoryWrite==MemoryWriteMode.Automatic,
                    Plan:new ReflectivePlan{Modules=new MemoryModuleOptions()}),laboratory);
            },appPreferences.InstructionTemplates,
            new MemoryPanelInfo(settingsChat??currentChat,laboratory.ArchiveRoot??Path.Combine(OrfenData.ProfileRoot,"Laboratory","ModularAgent")));
    }

    void OpenSettingsView()
    {
        if(powerBusy||gen!=null||VoiceConversation||VoiceRecording)return;
        PrepareChatAreaForPanel();
        settingsChat=currentChat;
        settingsLocalProfilePath=localLoadedPath??selectedModelPath;
        if(!string.IsNullOrWhiteSpace(settingsLocalProfilePath))
        {
            try{settingsLocalProfilePath=GgufModelFiles.Resolve(settingsLocalProfilePath).FirstPath;}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or OverflowException){}
        }
        settingsApiModel=SelectedOpenAiModel();
        localSettingsPanel=CreateSettingsPanel(true);apiSettingsPanel=CreateSettingsPanel(false);
        ConfigureVoicePanel(localSettingsPanel);
        localSettingsPanel.ActionRequested+=HandleSettingsAction;apiSettingsPanel.ActionRequested+=HandleSettingsAction;

        var content=new Grid();content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        OrfenAuxiliaryTheme.ApplySettingsResources(content);
        var categories=new TabControl{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTabControlStyle")};
        categories.Items.Add(SettingsCategory(AppText.Pick("Общие настройки","General settings"),
            BuildSettingsSections(localSettingsPanel,x=>x is not ("Модель" or "Загрузка" or "Генерация"))));
        categories.Items.Add(SettingsCategory("Local GGUF",BuildSettingsSections(localSettingsPanel,x=>x is "Модель" or "Загрузка" or "Генерация")));
        categories.Items.Add(SettingsCategory("OpenAI API",BuildSettingsSections(apiSettingsPanel,x=>x is "Модель" or "Генерация")));
        content.Children.Add(categories);
        var errors=new StackPanel();errors.Children.Add(localSettingsPanel.LoadError);errors.Children.Add(apiSettingsPanel.LoadError);
        Grid.SetRow(errors,1);content.Children.Add(errors);
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=UiLayout.AuxiliarySectionTopSpacing};
        var apply=new Button{Content=AppText.Pick("Применить","Apply"),Padding=UiLayout.ButtonPadding,MinHeight=UiLayout.ButtonHeight,Margin=UiLayout.TrailingActionGap};
        apply.Click+=(_,_)=>
        {
            if(localSettingsPanel.PrepareAction("save")&&apiSettingsPanel.PrepareAction("save")&&ApplySettings("save"))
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
        item.Foreground=OrfenPalette.Get(header switch{"Local GGUF"=>"ModelLocalTextBrush","OpenAI API"=>"ModelApiTextBrush",_=>"NeutralHeadingBrush"});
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
                    SetEngineStatus(AppText.Pick("Настройки сохранены — перезагрузите модель","Settings saved — reload the model"));
                    ModelSelectionPanel.ToolTip=$"{localLoadedPath}\n{AppText.Pick("Изменены параметры загрузки: выгрузите и загрузите модель снова.","Load parameters changed: unload and reload the model.")}";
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
        var apiModel=settingsApiModel??SelectedOpenAiModel();
        if(apiPanel.CloudMaxChanged)
        {
            appPreferences.OpenAiMaxTokens??=new();appPreferences.OpenAiMaxTokens[apiModel]=apiPanel.CloudMaxTokens;
            if(string.Equals(cloudLoadedPath,"openai:"+apiModel,StringComparison.OrdinalIgnoreCase))server.SetCloudMaxTokens(apiPanel.CloudMaxTokens);
        }
        if(apiPanel.CloudEffortChanged)
        {
            appPreferences.OpenAiReasoningEfforts??=new();
            if(apiPanel.CloudEffort==null)appPreferences.OpenAiReasoningEfforts.Remove(apiModel);else appPreferences.OpenAiReasoningEfforts[apiModel]=apiPanel.CloudEffort;
            if(string.Equals(cloudLoadedPath,"openai:"+apiModel,StringComparison.OrdinalIgnoreCase))server.SetCloudReasoningEffort(apiPanel.CloudEffort);
        }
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
        settingsVisible=false;localSettingsPanel=apiSettingsPanel=null;settingsChat=null;settingsLocalProfilePath=settingsApiModel=null;
        ModelSettingsButton.ToolTip=AppText.Pick("Настройки","Settings");
        ChatList.IsEnabled=true;NewChatButton.IsEnabled=true;UpdateModelSourceUi();
    }
}
