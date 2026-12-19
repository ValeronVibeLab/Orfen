using Icon = System.Drawing.Icon;
using System.IO;
using System.Net.Http;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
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
    partial void LinkVoiceMenu(ContextMenu menu);
    partial void StopVoicePlayback();
    partial void MarkVoiceResponseStopped();
    partial void NotifyVoiceGenerationFinished();
    partial void CloseVoice();
    partial void QueueVoiceSegments(StringBuilder speech);
    partial void CompleteVoiceResponse(StringBuilder speech);
    partial void SaveSpeechOption(System.Windows.Controls.CheckBox? speech);
    bool VoiceConversation=>false;
    bool VoiceRecording=>false;
    bool PlaybackActive=>false;
    string PostGenerationStatus()=>IdleStatus();
    System.Windows.Controls.CheckBox? CreateSpeechOption()=>null;
    Task StopVoiceConversationAsync()=>Task.CompletedTask;

    readonly HybridModelEngine server = new(); readonly Forms.NotifyIcon tray; readonly WindowPlacementSettings windowPlacement=WindowPlacementSettings.Load();WindowState lastNonMinimizedState=WindowState.Normal; readonly ChatStore chatStore=ChatStorage.Load(); readonly ModelProfileStore modelProfiles=ModelProfileStore.Load(); readonly AppPreferences appPreferences=AppPreferences.Load(); readonly Dictionary<string,ContextPlan> contextPlans=new(StringComparer.OrdinalIgnoreCase); readonly LaboratoryWorkspace laboratoryWorkspace=new(); readonly LaboratoryAgent laboratory; ChatSession currentChat=null!; bool loadingChats; bool suppressPreferenceSave=true;
    CancellationTokenSource? gen; string? generationCancellationReason; Emoji.Wpf.RichTextBox? modelText; bool closing; string? selectedModelPath; string? loadedModelPath; LaboratorySupplementQueue? laboratorySupplements; ChatSession? laboratoryChat;
    public MainWindow(){AppText.Language=appPreferences.Language;InitializeComponent();EmbeddedLaboratory.AttachContextSettingsButton(ContextSettingsHost);InitializeChatScrolling();if(!string.IsNullOrWhiteSpace(appPreferences.DevelopmentWorkspacePath))laboratoryWorkspace.SetRootPath(appPreferences.DevelopmentWorkspacePath);laboratoryWorkspace.RestrictToWorkspace=appPreferences.LaboratoryRestrictToWorkspace;laboratory=new LaboratoryAgent(server,laboratoryWorkspace){ExecutionOptions=appPreferences.AgentExecution??new(),Enabled=appPreferences.LaboratoryToolsEnabled,FullAccessEnabled=appPreferences.LaboratoryFullAccessEnabled,ExecutionApprovalAsync=ConfirmLaboratoryExecutionAsync};LlamaServer.PreparationTimeoutSeconds=laboratory.ExecutionOptions.PreparationTimeoutSeconds;
        laboratory.Modules=appPreferences.AgentModules??new();
        EmbeddedLaboratory.ModulesChanged+=modules=>{laboratory.Modules=modules;appPreferences.AgentModules=modules;SavePreferences();};
        EmbeddedLaboratory.ExecutionOptionsChanged+=options=>{laboratory.ExecutionOptions=options;appPreferences.AgentExecution=options;LlamaServer.PreparationTimeoutSeconds=options.PreparationTimeoutSeconds;SavePreferences();};
        laboratory.IntermediateText+=(iteration,text)=>Dispatcher.Invoke(()=>{
            if(laboratoryChat==null)return;
            laboratoryChat.Messages.Add(new ChatMessage("activity",text){AgentIteration=iteration});
            SaveChats();
            AddMessage($"Модель · итерация {iteration}",ResponseTextNormalizer.ForDisplay(text,appPreferences.ResponseProcessing),"#B58BDD",false);
        });EmbeddedLaboratory.ContextSelectionChanged+=(mode,inspector)=>{appPreferences.StartupContextInspector=inspector;if(!suppressPreferenceSave)SavePreferences();};EmbeddedLaboratory.ToolsModeChanged+=LaboratoryToolsModeChanged;EmbeddedLaboratory.FullAccessChanged+=LaboratoryFullAccessChanged;EmbeddedLaboratory.WorkspacePathChanged+=path=>{try{laboratoryWorkspace.SetRootPath(path);appPreferences.DevelopmentWorkspacePath=path;SavePreferences();}catch(Exception error){LaboratoryDiagnostics.Log($"workspace change failed: {error}");}};EmbeddedLaboratory.WorkspaceRestrictionChanged+=restricted=>{laboratoryWorkspace.RestrictToWorkspace=restricted;appPreferences.LaboratoryRestrictToWorkspace=restricted;SavePreferences();};EmbeddedLaboratory.Initialize(laboratory);
        EmbeddedLaboratory.ApplyStartupContext(null,appPreferences.StartupContextInspector);
        RestorePreferences();SetLoadedModel(null);ApplyLanguage();InitializeVoice();WindowPlacementSettings.AttachChromeMaximizeHook(this);windowPlacement.Apply(this);lastNonMinimizedState=windowPlacement.Maximized?WindowState.Maximized:WindowState.Normal;InitializeChats();SetActivityStatus(AppText.StatusNoModel);SetEngineStatus(AppText.EngineNotLoaded);SizeChanged+=LayoutChanged;Loaded+=(_,_)=>{RestoreInternalLayout();StartStatus();};Loaded+=MainWindow_Loaded;SourceInitialized+=(_,_)=>SetDarkTitleBar();StateChanged+=Window_StateChanged;tray=new Forms.NotifyIcon{Icon=new Icon(Path.Combine(AppContext.BaseDirectory,"Assets","OrfenIcon.ico")),Text=CoreEdition.IsEnabled?"Orfen Core":"Orfen",Visible=true};tray.DoubleClick+=(_,_)=>RestoreFromTray();InitializeVoiceEvents();server.StatusChanged+=(_,s)=>Dispatcher.Invoke(()=>SetEngineStatus(s));}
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
        BrowseModelButton.Content=AppText.Pick("Выбрать модель","Select model");
        ModelSettingsButton.Content=AppText.Pick("Настройки модели","Model settings");
        ResponseProcessingButton.Content=AppText.Pick("Обработка ответов","Response processing");
        LocalizeVoice();
        InstructionsButton.Content=AppText.Pick("Инструкции","Instructions");
        foreach(var chat in chatStore.Chats)chat.RefreshDisplayTitle();
        NewChatButton.Content=AppText.Pick("Новый чат","New chat");
        ConfigureChatInstructionMenu();
        var sidebarVisible=ChatSidebar.Visibility==Visibility.Visible;
        ChatSidebarToggle.ToolTip=sidebarVisible?AppText.Pick("Скрыть список чатов","Hide chat list"):AppText.Pick("Показать список чатов","Show chat list");
        HistoryCheck.Content=AppText.Pick("История","History");
        LocalizeVoice();
        StopButton.Content=AppText.Pick("■  Остановить ответ","■  Stop response");
        CopyChatButton.Content=AppText.Pick("⧉  Копировать чат","⧉  Copy chat");
        CopyChatButton.ToolTip=AppText.Pick("Копировать весь чат","Copy entire chat");
        SendButton.Content=(gen!=null&&laboratorySupplements!=null)?AppText.Pick("Дополнить задание","Add note"):AppText.Pick("Отправить","Send");
        if(LoadButton.IsEnabled)SetModelPowerState(loadedModelPath!=null,true);
        var sourceId=(ModelSourceBox.SelectedItem as ModelSourceOption)?.Id??ModelSourceKind.Normalize(appPreferences.ModelSource);
        ModelSourceBox.ItemsSource=new[]{new ModelSourceOption(ModelSourceKind.LocalGguf,AppText.Pick("Локальная GGUF","Local GGUF")),new ModelSourceOption(ModelSourceKind.OpenAiApi,"OpenAI API")};
        ModelSourceBox.SelectedItem=((IEnumerable<ModelSourceOption>)ModelSourceBox.ItemsSource).First(item=>item.Id==sourceId);
        UpdateModelSourceUi();
        ConfigureOpenAiButton();
        var modelName=loadedModelPath!=null?(IsOpenAiSource()?SelectedOpenAiModel():ModelIdentity.FromPath(loadedModelPath).Name):AppText.DefaultModelLabel;
        laboratory.CurrentModelName=modelName;
        EmbeddedLaboratory.ModelTitle=loadedModelPath!=null?modelName:AppText.NotLoaded;
        EmbeddedLaboratory.ApplyLanguage();
        if(currentChat!=null&&gen==null)RenderCurrentChat();
        if(gen==null&&!VoiceConversation&&!PlaybackActive)SetActivityStatus(IdleStatus());
        else SetActivityStatus(AppText.TranslateStatus(ActivityStatus.Text));
        if(loadedModelPath==null)SetEngineStatus(AppText.EngineNotLoaded);
        if(gen!=null||powerBusy||VoiceConversation)LoadButton.IsEnabled=false;
        LocalizeWorkspace();
        UpdateWorkspace();
    }
    async Task<bool> ConfirmLaboratoryExecutionAsync(LaboratoryExecutionRequest request,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var mode=request.Visible?AppText.Pick("Видимый запуск, потоки не перехватываются.","Visible launch, streams are not captured."):AppText.Pick("Скрытый запуск.","Hidden launch.");
        return await Dispatcher.InvokeAsync(()=>OrfenDialog.Confirm(this,AppText.Pick("Подтверждение запуска","Execution confirmation"),AppText.Pick("Модель запрашивает запуск программы","The model requests to run a program"),AppText.Pick($"Команда:\n{request.DisplayCommand}\n\nРабочий каталог:\n{request.WorkingDirectory}\n\n{mode}\nОграничение времени скрытого запуска: {request.TimeoutSeconds} с\n\nЗапущенный код работает с обычными правами пользователя Windows и не изолирован полноценной песочницей.",$"Command:\n{request.DisplayCommand}\n\nWorking directory:\n{request.WorkingDirectory}\n\n{mode}\nHidden launch timeout: {request.TimeoutSeconds} s\n\nExecuted code runs with standard Windows user permissions and is not fully sandboxed."),AppText.Pick("Запустить","Run"),AppText.Pick("Отмена","Cancel"),OrfenDialogKind.Warning));
    }
    void RestorePreferences(){ConfigureComposerLayout();ConfigureChatInstructionMenu();ConfigureModelSources();InstructionsButton.Content=AppText.Pick("Инструкции","Instructions");laboratory.StatusChanged+=(_,status)=>Dispatcher.Invoke(()=>SetActivityStatus(status));HistoryCheck.IsChecked=appPreferences.HistoryEnabled;if(!string.IsNullOrWhiteSpace(appPreferences.LastModelPath)&&File.Exists(appPreferences.LastModelPath)){selectedModelPath=appPreferences.LastModelPath;ModelSettingsButton.IsEnabled=true;}SetVoiceReady(false);suppressPreferenceSave=false;}
    void ConfigureModelSources(){ModelSourceBox.ItemsSource=new[]{new ModelSourceOption(ModelSourceKind.LocalGguf,AppText.Pick("Локальная GGUF","Local GGUF")),new ModelSourceOption(ModelSourceKind.OpenAiApi,"OpenAI API")};ModelSourceBox.SelectedItem=((IEnumerable<ModelSourceOption>)ModelSourceBox.ItemsSource).First(x=>x.Id==ModelSourceKind.Normalize(appPreferences.ModelSource));if(!string.IsNullOrWhiteSpace(appPreferences.OpenAiModelId)){OpenAiModelBox.Items.Add(appPreferences.OpenAiModelId);OpenAiModelBox.SelectedItem=appPreferences.OpenAiModelId;}ConfigureApiTokenSummary();UpdateModelSourceUi();ConfigureOpenAiButton();}
    void ConfigureApiTokenSummary(){if(apiTokenSummary==null){apiTokenSummary=new TextBlock{Foreground=OrfenPalette.Get("TextBrush8E9DA4"),FontSize=UiTypography.Hint,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,0,0),Visibility=Visibility.Collapsed};ComposerLeftPanel.Children.Insert(Math.Min(3,ComposerLeftPanel.Children.Count),apiTokenSummary);}UpdateApiTokenSummary();}
    void UpdateApiTokenSummary(){if(apiTokenSummary==null)return;if(!IsOpenAiSource()||currentChat==null){apiTokenSummary.Visibility=Visibility.Collapsed;return;}var entries=currentChat.Measurements.Where(x=>x.ModelKey.StartsWith("openai:",StringComparison.OrdinalIgnoreCase)).ToArray();if(entries.Length==0){apiTokenSummary.Visibility=Visibility.Visible;apiTokenSummary.Text=AppText.Pick("API: токенов пока нет","API: no tokens yet");return;}var input=entries.Where(x=>x.InputTokens.HasValue).Sum(x=>x.InputTokens!.Value);var output=entries.Where(x=>x.OutputTokens.HasValue).Sum(x=>x.OutputTokens!.Value);apiTokenSummary.Visibility=Visibility.Visible;apiTokenSummary.Text=AppText.Pick($"API · вход {input:N0} · выход {output:N0}",$"API · input {input:N0} · output {output:N0}");}
    string? ApiMessageTokenSummary(Guid messageId){if(!IsOpenAiSource())return null;var entry=currentChat.Measurements.LastOrDefault(x=>x.MessageId==messageId&&x.ModelKey.StartsWith("openai:",StringComparison.OrdinalIgnoreCase));return entry==null?null:AppText.Pick($"API · вход {entry.InputTokens?.ToString("N0")??"—"} · выход {entry.OutputTokens?.ToString("N0")??"—"} токенов",$"API · input {entry.InputTokens?.ToString("N0")??"—"} · output {entry.OutputTokens?.ToString("N0")??"—"} tokens");}
    void SetComboTextLight(){var light=(Brush)new BrushConverter().ConvertFromString("#E2E2E2")!;ModelSourceBox.Foreground=light;OpenAiModelBox.Foreground=light;TextElement.SetForeground(ModelSourceBox,light);TextElement.SetForeground(OpenAiModelBox,light);}
    bool IsOpenAiSource()=>appPreferences.ModelSource==ModelSourceKind.OpenAiApi;
    void ModelSource_SelectionChanged(object sender,SelectionChangedEventArgs e){if(ModelSourceBox.SelectedItem is not ModelSourceOption source)return;if(loadedModelPath!=null&&source.Id!=appPreferences.ModelSource){ModelSourceBox.SelectedItem=((IEnumerable<ModelSourceOption>)ModelSourceBox.ItemsSource).First(x=>x.Id==appPreferences.ModelSource);return;}appPreferences.ModelSource=source.Id;if(!suppressPreferenceSave)SavePreferences();UpdateModelSourceUi();ConfigureOpenAiButton();}
    void OpenAiModel_SelectionChanged(object sender,SelectionChangedEventArgs e)=>SaveOpenAiModelId();
    string SelectedOpenAiModel()=>OpenAiModelBox.SelectedItem as string??string.Empty;
    void SaveOpenAiModelId(){if(!IsOpenAiSource())return;appPreferences.OpenAiModelId=SelectedOpenAiModel();if(!suppressPreferenceSave)SavePreferences();UpdateModelSourceUi();ConfigureOpenAiButton();}
    void ConfigureOpenAiButton(){if(!IsOpenAiSource())return;var connected=loadedModelPath!=null;LoadButton.Content=connected?AppText.Pick("Отключить API","Disconnect API"):AppText.Pick("Подключить API","Connect API");LoadButton.Style=(Style)FindResource("ApiModelButtonStyle");LoadButton.Background=(Brush)new BrushConverter().ConvertFromString(connected?"#283842":"#E6E6E6")!;LoadButton.Foreground=(Brush)new BrushConverter().ConvertFromString(connected?"#A9D4E5":"#202020")!;LoadButton.Height=UiLayout.ButtonHeight;LoadButton.IsEnabled=connected||!string.IsNullOrWhiteSpace(SelectedOpenAiModel());}
    async void RefreshOpenAiModels_Click(object sender,RoutedEventArgs e){try{RefreshOpenAiModelsButton.IsEnabled=false;OpenAiModeHint.Text=AppText.Pick("Получаю список моделей, доступных вашему ключу…","Fetching models available to your key…");using var token=new CancellationTokenSource(TimeSpan.FromSeconds(30));var models=await server.ListOpenAiModelsAsync(token.Token);var current=SelectedOpenAiModel();OpenAiModelBox.Items.Clear();foreach(var model in models)OpenAiModelBox.Items.Add(model);var selected=models.Contains(current,StringComparer.OrdinalIgnoreCase)?current:models.FirstOrDefault();OpenAiModelBox.SelectedItem=selected;if(models.Count==0)throw new InvalidOperationException(AppText.Pick("API не вернул доступных GPT-моделей для этого ключа.","The API returned no available GPT models for this key."));SaveOpenAiModelId();OpenAiModeHint.Text=AppText.Pick($"Доступно моделей: {models.Count}. Выберите нужную и подключите её.",$"Available models: {models.Count}. Select one and connect it.");}catch(Exception x){OpenAiModeHint.Text=AppText.Pick("Не удалось получить список моделей.","Could not fetch the model list.");OrfenDialog.Show(this,"OpenAI API",AppText.Pick("Не удалось обновить модели","Could not refresh models"),x.Message,OrfenDialogKind.Error);}finally{RefreshOpenAiModelsButton.IsEnabled=true;}}
    void UpdateModelSourceUi(){var cloud=IsOpenAiSource();UpdateContextStatus();ModelSourceLabel.Text=AppText.Pick("Источник","Source");OpenAiModelBox.Visibility=cloud?Visibility.Visible:Visibility.Collapsed;ModelPathBox.Visibility=cloud&&!string.IsNullOrWhiteSpace(SelectedOpenAiModel())?Visibility.Collapsed:Visibility.Visible;RefreshOpenAiModelsButton.Visibility=cloud?Visibility.Visible:Visibility.Collapsed;OpenAiModeHint.Visibility=cloud?Visibility.Visible:Visibility.Collapsed;OpenAiModeHint.Text=AppText.Pick("OpenAI API: нажмите «Обновить модели» после настройки OPENAI_API_KEY.","OpenAI API: click Refresh models after configuring OPENAI_API_KEY.");BrowseModelButton.Visibility=cloud?Visibility.Collapsed:Visibility.Visible;ModelSettingsButton.Visibility=cloud?Visibility.Collapsed:Visibility.Visible;if(!cloud){UpdateModelSelectionPanel();SetModelPowerState(loadedModelPath!=null,loadedModelPath!=null||!string.IsNullOrWhiteSpace(selectedModelPath));return;}var model=SelectedOpenAiModel();if(string.IsNullOrWhiteSpace(model))ModelPathBox.Text=AppText.Pick("Модель OpenAI не выбрана","No OpenAI model selected");ModelPathBox.Foreground=OrfenPalette.Get("TextBrush7AB6D2");bool active=loadedModelPath!=null;OpenAiModelBox.Foreground=OrfenPalette.Get(active?"TextBrushA9D4E5":"TextBrush7AB6D2");ModelSelectionPanel.Background=OrfenPalette.Get("SurfaceBrush");ModelSelectionPanel.BorderBrush=OrfenPalette.Get(active?"BorderBrush46616F":"BorderBrush383643");ModelSelectionPanel.ToolTip=string.IsNullOrWhiteSpace(model)?AppText.Pick("Обновите список моделей OpenAI.","Refresh the OpenAI model list."):model+(OpenAiApiEngine.SupportsReasoningEffort(model)?AppText.Pick("\nНажмите имя подключённой модели для выбора глубины рассуждений.","\nClick the connected model name to select reasoning effort."):"");ConfigureOpenAiButton();}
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
        var edit=new System.Windows.Controls.MenuItem{Header=AppText.Pick("Инструкции чата…","Chat instructions…")};
        edit.Click+=ChatInstructions_Click;menu.Items.Add(edit);
        var copy=new System.Windows.Controls.MenuItem{Header=AppText.Pick("Копировать чат","Copy chat")};
        copy.Click+=CopyConversation_Click;menu.Items.Add(copy);
        menu.Opened+=(_,_)=>{rename.IsEnabled=delete.IsEnabled=edit.IsEnabled=ChatList.SelectedItem!=null&&ChatList.IsEnabled;copy.IsEnabled=CopyChatButton.IsEnabled;};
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
                card.MaxWidth=maxWidth;
    }
    double GetMessageCardMaxWidth()
    {
        var available=ConversationBox.ViewportWidth>0?ConversationBox.ViewportWidth:ConversationBox.ActualWidth;
        return available<=0?680:Math.Max(220,Math.Min(680,available-24));
    }
    void SavePreferences(){try{appPreferences.Save();}catch(Exception ex){AppDiagnostics.Log($"app preferences save failed: {ex.Message}");}}
    void ModePreference_Changed(object sender,RoutedEventArgs e){if(suppressPreferenceSave)return;appPreferences.HistoryEnabled=HistoryCheck.IsChecked==true;SavePreferences();}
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
        CheckVoiceRuntime();if(IsOpenAiSource())return;var recovered=await server.TryAttachExistingAsync();if(recovered==null)return;
        selectedModelPath=recovered;loadedModelPath=recovered;ModelSettingsButton.IsEnabled=false;var profile=modelProfiles.Get(recovered);server.UpdateGenerationSettings(profile);SetLoadedModel(recovered);RefreshSend();SetModelPowerState(true);SendButton.IsEnabled=true;SetVoiceReady(true);appPreferences.LastModelPath=recovered;SavePreferences();ShowRecoveredModelWarning(recovered);
    }
    void SetLoadedModel(string? path){var loaded=!string.IsNullOrWhiteSpace(path);ModelSettingsButton.IsEnabled=!loaded&&!powerBusy&&selectedModelPath!=null;var modelName=loaded?(IsOpenAiSource()?SelectedOpenAiModel():ModelIdentity.FromPath(path!).Name):AppText.DefaultModelLabel;laboratory.CurrentModelName=modelName;EmbeddedLaboratory.SetModelLoaded(loaded);ModelSourceBox.IsEnabled=!loaded;BrowseModelButton.IsEnabled=!loaded;PromptBox.IsEnabled=loaded;EmbeddedLaboratory.ModelTitle=loaded?modelName:AppText.NotLoaded;PromptBox.BorderBrush=(System.Windows.Media.Brush)FindResource(loaded?"BorderBrush4A4856":"BorderBrush24242D");UpdateModelSourceUi();ConfigureOpenAiButton();UpdateLaboratoryVisualState();if(currentChat!=null)RenderCurrentChat();if(!loaded){if(!VoiceConversation)SetActivityStatus(AppText.StatusNoModel);return;}if(!VoiceConversation&&gen==null)SetActivityStatus(IdleStatus());}
    void UpdateContextStatus()
    {
        if(ContextStatusBadge==null)return;
        var path=loadedModelPath??selectedModelPath;
        if(IsOpenAiSource()||string.IsNullOrWhiteSpace(path))
        {
            ContextStatusBadge.Visibility=Visibility.Collapsed;
            return;
        }
        bool loaded=loadedModelPath!=null;
        var configured=modelProfiles.Get(path);
        var active=loaded?server.ActiveLocalProfile:null;
        bool automatic=active?.AutomaticContext??configured.AutomaticContext;
        string mode=automatic?AppText.Pick("Авто","Auto"):AppText.Pick("Вручную","Manual");
        string size=loaded?server.ContextSize.ToString("N0"):
            automatic?AppText.Pick("при загрузке","on load"):configured.ContextSize.ToString("N0");
        bool pending=active!=null&&(active.AutomaticContext!=configured.AutomaticContext ||
            (configured.AutomaticContext?active.MemoryPolicy!=configured.MemoryPolicy:server.ContextSize!=configured.ContextSize));
        ContextStatusText.Text=AppText.Pick("Контекст","Context")+": "+mode+" · "+size+(pending?" *":"");
        string detail=loaded?AppText.Pick("Размер загруженного контекста","Loaded context size"):
            AppText.Pick("Настройки выбранной модели","Selected model settings");
        if(loaded&&contextPlans.TryGetValue(Path.GetFullPath(path),out var plan))detail+="\n"+plan.Describe();
        if(pending)detail+="\n"+AppText.Pick("Изменения вступят в силу после перезагрузки модели.","Changes apply after reloading the model.");
        ContextStatusBadge.ToolTip=detail;
        ContextStatusBadge.Visibility=Visibility.Visible;
    }
    void UpdateLaboratoryVisualState(){ChatAreaBorder.BorderBrush=OrfenPalette.Get("BorderBrush2B2A34");ChatAreaBorder.BorderThickness=new Thickness(0);EmbeddedLaboratory.SetToolsActive(laboratory.Enabled);}
    void LaboratoryToolsModeChanged(bool enabled){laboratory.Enabled=enabled;appPreferences.LaboratoryToolsEnabled=enabled;if(!suppressPreferenceSave)SavePreferences();UpdateLaboratoryVisualState();if(gen==null&&!VoiceConversation&&!PlaybackActive)SetActivityStatus(IdleStatus());}
    void LaboratoryFullAccessChanged(bool enabled){laboratory.FullAccessEnabled=enabled;appPreferences.LaboratoryFullAccessEnabled=enabled;if(!suppressPreferenceSave)SavePreferences();}
    void UpdateModelSelectionPanel(){var active=!string.IsNullOrWhiteSpace(loadedModelPath);var path=active?loadedModelPath:selectedModelPath;ModelPathBox.Text=string.IsNullOrWhiteSpace(path)?AppText.Pick("Модель не выбрана","No model selected"):Path.GetFileNameWithoutExtension(path);ModelPathBox.FontSize=15;ModelPathBox.Foreground=OrfenPalette.Get(active?"ModelLocalTextBrush":"ModelMutedTextBrush");ModelSelectionPanel.Background=OrfenPalette.Get("SurfaceBrush");ModelSelectionPanel.BorderBrush=OrfenPalette.Get(active?"ModelLocalBorderBrush":"BorderBrush383643");ModelSelectionPanel.ToolTip=active?path+"\n"+AppText.Pick("Нажмите для просмотра контекста и настройки рассуждений","Click for context and reasoning"):path;UpdateContextStatus();}
    void SetModelPowerState(bool loaded,bool enabled=true){if(IsOpenAiSource()){ConfigureOpenAiButton();return;}LoadButton.ClearValue(BackgroundProperty);LoadButton.ClearValue(ForegroundProperty);LoadButton.Content=loaded?AppText.Pick("Выгрузить","Unload"):AppText.Pick("Загрузить","Load");LoadButton.Style=(Style)FindResource(loaded?"UnloadModelButtonStyle":"LoadModelButtonStyle");LoadButton.IsEnabled=enabled;}
    void InitializeChats(){if(chatStore.Chats.Count==0)chatStore.Chats.Add(new());currentChat=chatStore.Chats.FirstOrDefault(x=>x.Id==chatStore.CurrentChatId)??chatStore.Chats[0];chatStore.CurrentChatId=currentChat.Id;RefreshChatList();RenderCurrentChat();ChatStorage.Save(chatStore);}
    void RefreshChatList(){loadingChats=true;ChatList.ItemsSource=null;ChatList.ItemsSource=chatStore.Chats;ChatList.SelectedItem=currentChat;loadingChats=false;}

    void RenderCurrentChat(){var changedChat=BeginChatRender(currentChat.Id);var scrollOffset=ChatScrollOffset();ConversationBox.Document.Blocks.Clear();foreach(var message in currentChat.Messages){var fromUser=message.role=="user";var text=fromUser?message.content:ResponseTextNormalizer.ForDisplay(message.content,appPreferences.ResponseProcessing);AddMessage(message.role=="activity"?$"Модель · итерация {message.AgentIteration}":fromUser?AppText.UserSender:AppText.ModelSender,text,fromUser?"#7899B7":"#B58BDD",fromUser,ApiMessageTokenSummary(message.Id));}UpdateCopyChatAvailability();UpdateApiTokenSummary();QueueChatScroll(changedChat?null:scrollOffset);}
    void UpdateCopyChatAvailability()=>CopyChatButton.IsEnabled=currentChat!=null&&currentChat.Messages.Count>0;
    void SaveChats(){currentChat.UpdatedAt=DateTime.Now;chatStore.CurrentChatId=currentChat.Id;ChatStorage.Save(chatStore);if(modelText?.Tag is TextBlock tokenInfo&&currentChat.Messages.LastOrDefault(x=>x.role=="assistant") is { } latest)tokenInfo.Text=ApiMessageTokenSummary(latest.Id)??string.Empty;UpdateApiTokenSummary();}
    void SetChatControls(bool enabled){if(!enabled)LoadButton.IsEnabled=false;HistoryCheck.IsEnabled=enabled;ChatList.IsEnabled=enabled;EmbeddedLaboratory.SetBusy(!enabled,laboratorySupplements!=null);CompactMode.IsEnabled=Access.IsEnabled=Folder.IsEnabled=enabled;ChatList.IsHitTestVisible=enabled;NewChatButton.IsEnabled=enabled;ResponseProcessingButton.IsEnabled=enabled;ModelSettingsButton.IsEnabled=enabled&&!powerBusy&&loadedModelPath==null&&selectedModelPath!=null;UpdateVoiceControls();}
    void UpdateGenerationExclusiveControls(){var generating=gen!=null;EmbeddedLaboratory.SetBusy(generating||VoiceConversation,laboratorySupplements!=null&&generating);LoadButton.IsEnabled=!generating&&!VoiceConversation&&!powerBusy;if(!generating&&!VoiceConversation&&!powerBusy)ConfigureOpenAiButton();InstructionsButton.IsEnabled=!generating;UpdateVoiceControls();}
    void CopyConversation_Click(object s,RoutedEventArgs e){var text=new StringBuilder();foreach(var message in currentChat.Messages){if(text.Length>0)text.AppendLine().AppendLine();text.AppendLine(message.role=="user"?AppText.UserSender:AppText.ModelSender);text.Append(message.content);}if(gen!=null&&modelText!=null&&!string.IsNullOrWhiteSpace(modelText.Text)){if(text.Length>0)text.AppendLine().AppendLine();text.AppendLine(AppText.ModelSender);text.Append(modelText.Text);}var statistics=ChatStatisticsFormatter.Format(currentChat.Measurements);if(!string.IsNullOrWhiteSpace(statistics)){if(text.Length>0)text.AppendLine().AppendLine();text.Append(statistics);}CopyToClipboard(text.ToString());}
    void CopyToClipboard(string text){if(string.IsNullOrWhiteSpace(text))return;try{System.Windows.Clipboard.SetText(text);}catch(Exception ex){OrfenDialog.Show(this,AppText.Pick("Ошибка","Error"),AppText.Pick("Не удалось скопировать текст","Failed to copy text"),ex.Message,OrfenDialogKind.Error);}}
    void ChatList_SelectionChanged(object s,SelectionChangedEventArgs e){if(loadingChats)return;if(gen!=null||VoiceConversation){RefreshChatList();return;}if(ChatList.SelectedItem is ChatSession selected&&selected.Id!=currentChat.Id){currentChat=selected;chatStore.CurrentChatId=selected.Id;RenderCurrentChat();ChatStorage.Save(chatStore);}}

    void NewChat_Click(object s,RoutedEventArgs e){if(gen!=null||VoiceConversation)return;currentChat=new();chatStore.Chats.Insert(0,currentChat);SaveChats();RefreshChatList();RenderCurrentChat();}
    void RenameChat_Click(object s,RoutedEventArgs e){if(gen!=null||VoiceConversation)return;var name=PromptText(AppText.Pick("Переименовать чат","Rename chat"),AppText.Pick("Название чата","Chat name"),currentChat.DisplayTitle);if(name==null)return;name=name.Trim();if(name.Length==0)return;currentChat.Title=name;SaveChats();RefreshChatList();}
    void DeleteChat_Click(object s,RoutedEventArgs e){if(gen!=null||VoiceConversation)return;if(!ShowDeleteConfirmation(AppText.Pick($"Удалить чат «{currentChat.Title}»?",$"Delete chat \"{currentChat.Title}\"?")))return;chatStore.Chats.Remove(currentChat);if(chatStore.Chats.Count==0)chatStore.Chats.Add(new());currentChat=chatStore.Chats[0];SaveChats();RefreshChatList();RenderCurrentChat();}
    bool ShowDeleteConfirmation(string message)
    {
        var dialog=new Window{Title=AppText.Pick("Orfen — Удаление чата","Orfen — Delete chat"),Owner=this,Width=430,Height=190,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=OrfenPalette.Get("SurfaceBrush17171E"),Foreground=OrfenPalette.Get("TextBrushC8C8C8"),ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(dialog,"delete-chat");
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=UiLayout.HeaderRow});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        var titleBar=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTitleBarStyle"),Background=OrfenPalette.Get("SurfaceBrush111116"),BorderBrush=OrfenPalette.Get("BorderBrush2A2935"),BorderThickness=new Thickness(0,0,0,1),Padding=UiLayout.HeaderPadding};
        var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        titleGrid.Children.Add(new TextBlock{Text="Orfen",FontSize=UiTypography.AuxiliaryTitle,FontWeight=UiTypography.Strong,Foreground=OrfenPalette.Get("AccentBrush"),VerticalAlignment=VerticalAlignment.Center});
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
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=UiLayout.HeaderRow});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});var titleBar=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTitleBarStyle"),Background=OrfenPalette.Get("SurfaceBrush111116"),BorderBrush=OrfenPalette.Get("BorderBrush2A2935"),BorderThickness=new Thickness(0,0,0,1),Padding=UiLayout.HeaderPadding};var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});titleGrid.Children.Add(new TextBlock{Text="Orfen",FontSize=UiTypography.AuxiliaryTitle,FontWeight=UiTypography.Strong,Foreground=OrfenPalette.Get("AccentBrush"),VerticalAlignment=VerticalAlignment.Center});var close=new System.Windows.Controls.Button{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenCloseButtonStyle"),Content="×",Width=UiLayout.CloseWidth,MinWidth=UiLayout.CloseWidth,Height=UiLayout.CloseHeight,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0)};close.Click+=(_,_)=>dialog.Close();Grid.SetColumn(close,1);titleGrid.Children.Add(close);titleBar.Child=titleGrid;titleBar.MouseLeftButtonDown+=(_,args)=>{if(args.ButtonState==MouseButtonState.Pressed)dialog.DragMove();};root.Children.Add(titleBar);
        var content=new Grid{Margin=UiLayout.DialogPadding};content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetRow(content,1);root.Children.Add(content);content.Children.Add(new TextBlock{Text=AppText.Pick("Обнаружена загруженная модель","Running model detected"),FontSize=UiTypography.Body,FontWeight=UiTypography.Emphasis,Foreground=OrfenPalette.Get("TextBrushD6BF75"),Margin=new Thickness(0,0,0,8)});var description=new TextBlock{Text=AppText.Pick($"После предыдущего сбоя остался собственный процесс модели «{Path.GetFileNameWithoutExtension(modelPath)}». Orfen восстановил подключение и не запускал второй экземпляр.",$"A previously launched process for \"{Path.GetFileNameWithoutExtension(modelPath)}\" is still running. Orfen reconnected without starting a second instance."),TextWrapping=TextWrapping.Wrap,Foreground=OrfenPalette.Get("TextBrushBEBEBE"),FontSize=UiTypography.Label};Grid.SetRow(description,1);content.Children.Add(description);var ok=new System.Windows.Controls.Button{Content=AppText.Pick("Понятно","OK"),MinWidth=95,HorizontalAlignment=System.Windows.HorizontalAlignment.Right,Style=(Style)FindResource("QuietButton")};ok.Click+=(_,_)=>dialog.Close();Grid.SetRow(ok,2);content.Children.Add(ok);dialog.Content=root;WindowPlacementSettings.FitWindowToMonitor(dialog,0.90,0.85);dialog.ShowDialog();
    }
    void Instructions_Click(object s,RoutedEventArgs e)
    {
        var brush=new BrushConverter();
        var editor=new Window{Title=AppText.Pick("Orfen — Общие инструкции","Orfen — Global instructions"),Owner=this,Width=820,Height=640,MinWidth=380,MinHeight=280,ResizeMode=ResizeMode.CanResize,WindowStyle=WindowStyle.None,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=OrfenPalette.Get("SurfaceBrush14141A"),Foreground=OrfenPalette.Get("TextBrushC9C9C9"),ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(editor,"global-instructions");
        System.Windows.Shell.WindowChrome.SetWindowChrome(editor,new System.Windows.Shell.WindowChrome{CaptionHeight=42,ResizeBorderThickness=new Thickness(6),CornerRadius=new CornerRadius(0),GlassFrameThickness=new Thickness(0),UseAeroCaptionButtons=false});
        WindowPlacementSettings.AttachChromeMaximizeHook(editor);
        var frame=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenWindowFrameStyle"),Background=OrfenPalette.Get("SurfaceBrush14141A"),BorderBrush=OrfenPalette.Get("BorderBrush343240"),BorderThickness=new Thickness(1),ClipToBounds=true};
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=UiLayout.HeaderRow});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});frame.Child=root;
        var titleBar=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTitleBarStyle"),Background=OrfenPalette.Get("SurfaceBrush111116"),BorderBrush=OrfenPalette.Get("BorderBrush2A2935"),BorderThickness=new Thickness(0,0,0,1),Padding=UiLayout.HeaderPadding};
        var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var icon=new System.Windows.Controls.Image{Source=new System.Windows.Media.Imaging.BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory,"Assets","OrfenIcon.png"))),Width=23,Height=23,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center};titleGrid.Children.Add(icon);
        var title=new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenWindowTitleStyle"),Text=AppText.Pick("Orfen — Общие инструкции","Orfen — Global instructions"),FontSize=UiTypography.SectionTitle,FontWeight=UiTypography.Strong,Foreground=OrfenPalette.Get("AccentBrush"),VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(title,1);titleGrid.Children.Add(title);
        var close=new System.Windows.Controls.Button{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenCloseButtonStyle"),Content="×",Width=UiLayout.CloseWidth,MinWidth=UiLayout.CloseWidth,Height=UiLayout.CloseHeight,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0),Background=OrfenPalette.Get("SurfaceBrush281B1D"),BorderBrush=OrfenPalette.Get("BorderBrush57353A"),Foreground=OrfenPalette.Get("TextBrushD5BFC1")};System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(close,true);close.Click+=(_,_)=>editor.DialogResult=false;Grid.SetColumn(close,2);titleGrid.Children.Add(close);titleBar.Child=titleGrid;root.Children.Add(titleBar);
        var text=new System.Windows.Controls.TextBox{Text=chatStore.SystemInstructions,AcceptsReturn=true,AcceptsTab=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Background=OrfenPalette.Get("SurfaceBrush17171E"),Foreground=OrfenPalette.Get("TextBrushD0CDD2"),BorderBrush=OrfenPalette.Get("BorderBrush343240"),CaretBrush=OrfenPalette.Get("CaretBrushB9A3C8"),BorderThickness=new Thickness(1),Padding=new Thickness(12,10,12,10),FontSize=UiTypography.Label,SelectionBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#554763")!,SelectionOpacity=.65,VerticalContentAlignment=VerticalAlignment.Top};var textFrame=new Border{Margin=new Thickness(14,14,14,10),CornerRadius=new CornerRadius(6),ClipToBounds=true,Child=text};Grid.SetRow(textFrame,1);root.Children.Add(textFrame);
        var footer=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenDialogFooterStyle"),Background=OrfenPalette.Get("SurfaceBrush16161D"),BorderBrush=OrfenPalette.Get("BorderBrush2B2A34"),BorderThickness=new Thickness(0,1,0,0),Padding=UiLayout.FooterPadding};var buttons=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right};var cancelButton=new System.Windows.Controls.Button{Content=AppText.Pick("Отмена","Cancel"),MinWidth=90};var saveButton=new System.Windows.Controls.Button{Content=AppText.Pick("Сохранить","Save"),MinWidth=100,Margin=new Thickness(8,0,0,0),Background=OrfenPalette.Get("SurfaceBrush2B2535"),BorderBrush=OrfenPalette.Get("BorderBrush655572"),Foreground=OrfenPalette.Get("TextBrushD6C0E2")};cancelButton.Click+=(_,_)=>editor.DialogResult=false;saveButton.Click+=(_,_)=>editor.DialogResult=true;buttons.Children.Add(cancelButton);buttons.Children.Add(saveButton);footer.Child=buttons;Grid.SetRow(footer,2);root.Children.Add(footer);editor.Content=frame;editor.PreviewKeyDown+=(_,args)=>{if(args.Key==Key.Escape){editor.DialogResult=false;args.Handled=true;}};
        WindowPlacementSettings.FitWindowToMonitor(editor,0.90,0.85);
        editor.Loaded+=(_,_)=>UiLayout.FitContent(editor,text);
        if(editor.ShowDialog()==true){chatStore.SystemInstructions=text.Text;ChatStorage.Save(chatStore);}
    }
    void ChatInstructions_Click(object? s,RoutedEventArgs e)
    {
        if(gen!=null||VoiceConversation)return;
        var edited=EditInstructions(AppText.Pick("Инструкции чата","Chat instructions"),currentChat.Instructions,AppText.Pick("Дополняют общие инструкции и действуют только в этом чате.","Appended to global instructions for this chat only."));
        if(edited==null)return;
        currentChat.Instructions=edited;SaveChats();RefreshChatList();
    }
    string? EditInstructions(string heading,string initial,string description)
    {
        var brush=new BrushConverter();
        var dialog=new Window{Title="Orfen — "+heading,Owner=this,Width=820,Height=640,MinWidth=380,MinHeight=280,ResizeMode=ResizeMode.CanResize,WindowStyle=WindowStyle.None,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=OrfenPalette.Get("SurfaceBrush14141A"),Foreground=OrfenPalette.Get("TextBrushC9C9C9"),ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(dialog,"chat-instructions");
        System.Windows.Shell.WindowChrome.SetWindowChrome(dialog,new System.Windows.Shell.WindowChrome{CaptionHeight=42,ResizeBorderThickness=new Thickness(6),CornerRadius=new CornerRadius(0),GlassFrameThickness=new Thickness(0),UseAeroCaptionButtons=false});
        WindowPlacementSettings.AttachChromeMaximizeHook(dialog);
        var frame=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenWindowFrameStyle"),Background=OrfenPalette.Get("SurfaceBrush14141A"),BorderBrush=OrfenPalette.Get("BorderBrush343240"),BorderThickness=new Thickness(1),ClipToBounds=true};var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=UiLayout.HeaderRow});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});frame.Child=root;
        var titleBar=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTitleBarStyle"),Background=OrfenPalette.Get("SurfaceBrush111116"),BorderBrush=OrfenPalette.Get("BorderBrush2A2935"),BorderThickness=new Thickness(0,0,0,1),Padding=UiLayout.HeaderPadding};var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});titleGrid.Children.Add(new TextBlock{Text="Orfen — "+heading,FontSize=UiTypography.SectionTitle,FontWeight=UiTypography.Strong,Foreground=OrfenPalette.Get("AccentBrush"),VerticalAlignment=VerticalAlignment.Center});var close=new System.Windows.Controls.Button{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenCloseButtonStyle"),Content="×",Width=UiLayout.CloseWidth,MinWidth=UiLayout.CloseWidth,Height=UiLayout.CloseHeight,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0)};System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(close,true);close.Click+=(_,_)=>dialog.DialogResult=false;Grid.SetColumn(close,1);titleGrid.Children.Add(close);titleBar.Child=titleGrid;root.Children.Add(titleBar);
        var hint=new TextBlock{Text=description,Foreground=OrfenPalette.Get("TextBrush969696"),FontSize=UiTypography.Control,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(14,12,14,0)};Grid.SetRow(hint,1);root.Children.Add(hint);var text=new System.Windows.Controls.TextBox{Text=initial,AcceptsReturn=true,AcceptsTab=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Background=OrfenPalette.Get("SurfaceBrush17171E"),Foreground=OrfenPalette.Get("TextBrushD0CDD2"),BorderBrush=OrfenPalette.Get("BorderBrush343240"),CaretBrush=OrfenPalette.Get("CaretBrushB9A3C8"),BorderThickness=new Thickness(1),Padding=new Thickness(12,10,12,10),FontSize=UiTypography.Label,SelectionBrush=(Brush)brush.ConvertFromString("#554763")!,SelectionOpacity=.65,VerticalContentAlignment=VerticalAlignment.Top};var textFrame=new Border{Margin=UiLayout.FooterPadding,CornerRadius=new CornerRadius(6),ClipToBounds=true,Child=text};Grid.SetRow(textFrame,2);root.Children.Add(textFrame);
        var footer=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenDialogFooterStyle"),Background=OrfenPalette.Get("SurfaceBrush16161D"),BorderBrush=OrfenPalette.Get("BorderBrush2B2A34"),BorderThickness=new Thickness(0,1,0,0),Padding=UiLayout.FooterPadding};var buttons=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};var cancel=new System.Windows.Controls.Button{Content=AppText.Pick("Отмена","Cancel"),MinWidth=90,Style=(Style)FindResource("QuietButton")};var save=new System.Windows.Controls.Button{Content=AppText.Pick("Сохранить","Save"),MinWidth=100,Margin=new Thickness(8,0,0,0),Background=OrfenPalette.Get("SurfaceBrush2B2535"),BorderBrush=OrfenPalette.Get("BorderBrush655572"),Foreground=OrfenPalette.Get("TextBrushD6C0E2")};cancel.Click+=(_,_)=>dialog.DialogResult=false;save.Click+=(_,_)=>dialog.DialogResult=true;buttons.Children.Add(cancel);buttons.Children.Add(save);footer.Child=buttons;Grid.SetRow(footer,3);root.Children.Add(footer);dialog.Content=frame;dialog.PreviewKeyDown+=(_,args)=>{if(args.Key==Key.Escape){dialog.DialogResult=false;args.Handled=true;}};
        WindowPlacementSettings.FitWindowToMonitor(dialog,0.90,0.85);
        dialog.Loaded+=(_,_)=>UiLayout.FitContent(dialog,text);
        return dialog.ShowDialog()==true?text.Text:null;
    }
    void ResponseProcessing_Click(object s,RoutedEventArgs e)
    {
        if(gen!=null||VoiceConversation)return;
        var brush=new BrushConverter();
        var dialog=new Window{Title=AppText.Pick("Orfen — Обработка ответов","Orfen — Response processing"),Owner=this,Width=480,Height=300,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,AllowsTransparency=true,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=System.Windows.Media.Brushes.Transparent,Foreground=OrfenPalette.Get("TextBrushC9C9C9"),ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(dialog,"response-processing");
        var frame=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenWindowFrameStyle"),Background=OrfenPalette.Get("SurfaceBrush14141A"),BorderBrush=OrfenPalette.Get("BorderBrush343240"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),ClipToBounds=true};
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=UiLayout.HeaderRow});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});frame.Child=root;
        var titleBar=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTitleBarStyle"),Background=OrfenPalette.Get("SurfaceBrush111116"),BorderBrush=OrfenPalette.Get("BorderBrush2A2935"),BorderThickness=new Thickness(0,0,0,1),Padding=UiLayout.HeaderPadding};
        var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});titleGrid.Children.Add(new TextBlock{Text=AppText.Pick("Orfen — Обработка ответов","Orfen — Response processing"),FontSize=UiTypography.AuxiliaryTitle,FontWeight=UiTypography.Strong,Foreground=OrfenPalette.Get("AccentBrush"),VerticalAlignment=VerticalAlignment.Center});var close=new System.Windows.Controls.Button{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenCloseButtonStyle"),Content="×",Width=UiLayout.CloseWidth,MinWidth=UiLayout.CloseWidth,Height=UiLayout.CloseHeight,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0)};close.Click+=(_,_)=>dialog.DialogResult=false;Grid.SetColumn(close,1);titleGrid.Children.Add(close);titleBar.Child=titleGrid;titleBar.MouseLeftButtonDown+=(_,args)=>{if(args.ButtonState==MouseButtonState.Pressed)dialog.DragMove();};root.Children.Add(titleBar);
        var options=new StackPanel{Margin=new Thickness(18,16,18,10)};Grid.SetRow(options,1);root.Children.Add(options);
        var markdown=new System.Windows.Controls.CheckBox{Content=AppText.Pick("Убирать Markdown","Strip Markdown"),IsChecked=appPreferences.ResponseProcessing.RemoveMarkdown,Margin=new Thickness(0,0,0,12)};
        var emoji=new System.Windows.Controls.CheckBox{Content=AppText.Pick("Убирать эмодзи","Strip emoji"),IsChecked=appPreferences.ResponseProcessing.RemoveEmoji,Margin=new Thickness(0,0,0,12)};
        var speech=CreateSpeechOption();
        options.Children.Add(markdown);options.Children.Add(emoji);if(speech!=null)options.Children.Add(speech);options.Children.Add(new TextBlock{Text=speech!=null?AppText.Pick("Исходный ответ модели всегда сохраняется без изменений. Настройки влияют только на отображение и озвучивание.","The raw model response is always saved unchanged. Settings only affect display and text-to-speech."):AppText.Pick("Исходный ответ модели всегда сохраняется без изменений. Настройки влияют только на отображение.","The raw model response is always saved unchanged. Settings only affect display."),Foreground=OrfenPalette.Get("TextBrush8F8F8F"),FontSize=UiTypography.Technical,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,0)});
        var footer=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenDialogFooterStyle"),Background=OrfenPalette.Get("SurfaceBrush16161D"),BorderBrush=OrfenPalette.Get("BorderBrush2B2A34"),BorderThickness=new Thickness(0,1,0,0),Padding=UiLayout.FooterPadding};Grid.SetRow(footer,2);root.Children.Add(footer);var buttons=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right};var cancel=new System.Windows.Controls.Button{Content=AppText.Pick("Отмена","Cancel"),MinWidth=90,Style=(Style)FindResource("QuietButton")};var save=new System.Windows.Controls.Button{Content=AppText.Pick("Сохранить","Save"),MinWidth=100,Margin=new Thickness(8,0,0,0),Background=OrfenPalette.Get("SurfaceBrush2B2535"),BorderBrush=OrfenPalette.Get("BorderBrush655572"),Foreground=OrfenPalette.Get("TextBrushD6C0E2")};cancel.Click+=(_,_)=>dialog.DialogResult=false;save.Click+=(_,_)=>dialog.DialogResult=true;buttons.Children.Add(cancel);buttons.Children.Add(save);footer.Child=buttons;dialog.Content=frame;
        WindowPlacementSettings.FitWindowToMonitor(dialog,0.90,0.85);
        if(dialog.ShowDialog()!=true)return;
        appPreferences.ResponseProcessing.RemoveMarkdown=markdown.IsChecked==true;appPreferences.ResponseProcessing.RemoveEmoji=emoji.IsChecked==true;SaveSpeechOption(speech);SavePreferences();RenderCurrentChat();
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
    void Browse_Click(object s,RoutedEventArgs e){var d=new Microsoft.Win32.OpenFileDialog{Filter="GGUF (*.gguf)|*.gguf|All files|*.*"};if(d.ShowDialog(this)==true){selectedModelPath=d.FileName;UpdateModelSelectionPanel();ModelSettingsButton.IsEnabled=true;if(loadedModelPath==null&&gen==null)SetModelPowerState(false,true);appPreferences.LastModelPath=d.FileName;SavePreferences();}}
    void ModelSettings_Click(object s,RoutedEventArgs e)
    {
        if(powerBusy||loadedModelPath!=null||gen!=null||VoiceConversation||VoiceRecording||selectedModelPath==null)return;var profile=modelProfiles.Get(selectedModelPath);var loaded=loadedModelPath!=null&&Path.GetFullPath(loadedModelPath).Equals(Path.GetFullPath(selectedModelPath),StringComparison.OrdinalIgnoreCase);contextPlans.TryGetValue(Path.GetFullPath(selectedModelPath),out var plan);var dialog=new ModelSettingsWindow(selectedModelPath,profile,loaded,plan,loaded?server.ThinkingSupport:ThinkingSupport.Unknown){Owner=this};if(dialog.ShowDialog()!=true||dialog.Result==null)return;
        try{modelProfiles.Set(selectedModelPath,dialog.Result);if(loaded)server.UpdateGenerationSettings(dialog.Result);if(loaded&&dialog.RequiresReload){SetEngineStatus(AppText.Pick("Настройки сохранены — перезагрузите модель","Settings saved — reload model"));ModelSelectionPanel.ToolTip=$"{loadedModelPath}\n{AppText.Pick("Изменены параметры загрузки: выгрузите и загрузите модель снова.","Load parameters changed: unload and load the model again.")}";}}catch(Exception ex){OrfenDialog.Show(this,AppText.Pick("Настройки модели","Model settings"),AppText.Pick("Не удалось сохранить настройки","Failed to save settings"),ex.Message,OrfenDialogKind.Error);}
        UpdateContextStatus();
    }
    void ModelPower_Click(object s,RoutedEventArgs e){if(powerBusy||gen!=null||VoiceConversation)return;SetPowerBusy(true);if(IsOpenAiSource()){if(loadedModelPath==null)LoadOpenAi_Click();else Unload_Click(s,e);return;}if(loadedModelPath==null)Load_Click(s,e);else Unload_Click(s,e);}
    async void LoadOpenAi_Click(){try{SetModelPowerState(false,false);LoadButton.Content=AppText.Pick("Подключение…","Connecting…");var model=SelectedOpenAiModel();await server.StartOpenAiAsync(model,appPreferences.OpenAiReasoningEfforts?.GetValueOrDefault(model));loadedModelPath="openai:"+model;SetLoadedModel(loadedModelPath);SendButton.IsEnabled=true;SetVoiceReady(true);SetModelPowerState(true);ConfigureOpenAiButton();SetEngineStatus(AppText.Pick("OpenAI API готов","OpenAI API ready"));}catch(Exception x){loadedModelPath=null;SetLoadedModel(null);ConfigureOpenAiButton();SetEngineStatus(AppText.Pick("Ошибка OpenAI API","OpenAI API error"));OrfenDialog.Show(this,"OpenAI API",AppText.Pick("Не удалось подключить модель","Could not connect the model"),x.Message,OrfenDialogKind.Error);}finally{SetPowerBusy(false);}}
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
            SetEngineStatus(profile.AutomaticContext?AppText.Pick("Расчёт безопасного контекста…","Calculating safe context…"):AppText.Pick("Проверка памяти…","Checking memory…"));
            var plan=await ContextPlanner.CreateAsync(model,profile,AppContext.BaseDirectory);
            if(!plan.FitsBudget)
            {
                string reason=AppText.Pick("Расчётная потребность превышает безопасный бюджет. Возможны подкачка и зависание компьютера. При продолжении будут использованы заданные вами параметры контекста.\n\n",
                    "The estimated requirement exceeds the safe budget. Paging or system freezes are possible. Continuing uses your configured context size.\n\n");
                if(!OrfenDialog.Confirm(this,AppText.Pick("Память модели","Model memory"),
                    AppText.Pick("Превышен расчётный бюджет","Estimated budget exceeded"),reason+plan.Describe(),
                    AppText.Pick("Запустить","Launch"),AppText.Pick("Отмена","Cancel")))
                {
                    SetEngineStatus(AppText.Pick("Загрузка отменена","Loading cancelled"));
                    SetModelPowerState(false,true);
                    return;
                }
            }
            var runtimeProfile=profile.Copy();runtimeProfile.ContextSize=plan.ContextSize;
            contextPlans[Path.GetFullPath(model)]=plan;
            AppDiagnostics.Log($"context plan: model={Path.GetFileName(model)}, selected={plan.ContextSize}, maximum={plan.ModelMaximum}, file_bytes={plan.FileBytes}, shards={plan.ShardCount}, estimator={plan.ModelMiB}+{plan.ContextMiB}+{plan.ComputeMiB} MiB, reserve={plan.ReserveMiB}, required={plan.RequiredMiB} MiB, budget={plan.BudgetMiB} MiB, available={plan.AvailableMiB} MiB, manual_override={!plan.FitsBudget}");
            AppDiagnostics.Log($"context selection: reason={plan.Selection}, max_gib={plan.Policy.MaximumGiB}, reserve_gib={plan.Policy.ReserveGiB}, safety_percent={plan.Policy.SafetyPercent}, additional_gib={plan.Policy.AdditionalGiB}");
            await server.StartAsync(model,runtimeProfile);
            selectedModelPath=model;loadedModelPath=model;UpdateModelSelectionPanel();SetLoadedModel(model);
            ModelSelectionPanel.ToolTip=model+"\n"+plan.Describe();


            SendButton.IsEnabled=true;SetVoiceReady(true);SetModelPowerState(true);appPreferences.LastModelPath=model;SavePreferences();
        }
        catch(Exception x)
        {
            SetVoiceReady(false);loadedModelPath=null;SetLoadedModel(null);SetModelPowerState(false);
            SetEngineStatus(AppText.Pick("Ошибка загрузки","Load error"));AppDiagnostics.Log($"model load/context planning failed: {x}");
            OrfenDialog.Show(this,AppText.Pick("Загрузка модели","Model loading"),AppText.Pick("Не удалось загрузить модель","Failed to load model"),x.Message,OrfenDialogKind.Error);
        }
        finally{SetPowerBusy(false);}
    }
    async void Unload_Click(object s,RoutedEventArgs e){try{SetModelPowerState(true,false);LoadButton.Content=AppText.Pick("Выгрузка…","Unloading…");await StopVoiceConversationAsync();await server.StopAsync();loadedModelPath=null;SetLoadedModel(null);SendButton.IsEnabled=false;SetVoiceReady(false);SetModelPowerState(false);SetEngineStatus(AppText.EngineNotLoaded);}finally{SetPowerBusy(false);}}
    async void Send_Click(object s,RoutedEventArgs e)
    {
        var text=PromptBox.Text.Trim();if(text==""||loadedModelPath==null)return;
        if(gen!=null)
        {
            if(laboratorySupplements==null||laboratoryChat!=currentChat)return;
            PromptBox.Clear();var supplementMessage=new ChatMessage("user",text);laboratorySupplements.Add(supplementMessage);currentChat.Messages.Add(supplementMessage);SaveChats();RefreshChatList();UpdateCopyChatAvailability();AddMessage(AppText.UserSender,text,"#7899B7",true);SetActivityStatus(AppText.Pick("Дополнение принято","Note added"));return;
        }
        StopVoicePlayback();var thinking=server.SupportsThinking&&loadedModelPath!=null&&modelProfiles.Get(loadedModelPath).ThinkingEnabled;var activeChat=currentChat;var modelPathForResponse=loadedModelPath;var laboratoryRequest=laboratory.Enabled;PromptBox.Clear();generationCancellationReason=null;gen=new();laboratorySupplements=laboratoryRequest?new LaboratorySupplementQueue():null;laboratoryChat=laboratoryRequest?activeChat:null;UpdateGenerationExclusiveControls();SendButton.IsEnabled=laboratoryRequest;SendButton.Content=laboratoryRequest?AppText.Pick("Дополнить задание","Add note"):AppText.Pick("Отправить","Send");PromptBox.IsEnabled=true;UpdateStop();SetChatControls(false);RefreshSend();
        var userMessage=new ChatMessage("user",text);activeChat.Messages.Add(userMessage);if(activeChat.Messages.Count(x=>x.role=="user")==1&&AppText.IsDefaultChatTitle(activeChat.Title))activeChat.Title=text.Length<=36?text:text[..36]+"…";SaveChats();RefreshChatList();UpdateCopyChatAvailability();
        var answer=new StringBuilder();
        ChatResult? chatResult=null;AddMessage(AppText.UserSender,text,"#7899B7",true);modelText=laboratoryRequest?null:AddMessage(AppText.ModelSender,"","#B58BDD",false);
        var displayQueue=new ConcurrentQueue<string>();var displayed=new StringBuilder();
        var displayTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromMilliseconds(75)};
        bool displayPending=false,updatingDisplay=false;
        var displayTarget=modelText;
        void FlushDisplay(){while(displayQueue.TryDequeue(out var chunk)){displayed.Append(chunk);displayPending=true;}if(!displayPending||displayTarget==null||!displayTarget.Selection.IsEmpty)return;
            var offset=ChatScrollOffset();updatingDisplay=true;try{displayTarget.Text=ResponseTextNormalizer.ForDisplay(displayed.ToString(),appPreferences.ResponseProcessing);displayPending=false;}finally{updatingDisplay=false;}QueueChatScroll(offset);}
        if(displayTarget!=null)displayTarget.SelectionChanged+=(_,_)=>{if(!updatingDisplay&&displayPending&&displayTarget?.Selection.IsEmpty==true)FlushDisplay();};
        displayTimer.Tick+=(_,_)=>FlushDisplay();displayTimer.Start();
        try
        {
            var messages=laboratoryRequest?InstructionComposer.FullDevelopmentHistory(activeChat.Messages,HistoryCheck.IsChecked==true,chatStore.SystemInstructions,activeChat.Instructions):await server.BuildContextAsync(activeChat.Messages,HistoryCheck.IsChecked==true,chatStore.SystemInstructions,activeChat.Instructions,gen.Token);
            if(laboratoryRequest)
            {
                EmbeddedLaboratory.BeginTask(activeChat.Title,userMessage.Id);SetActivityStatus(laboratory.ThinkingStatus);var laboratoryResponse=await laboratory.RunAsync(messages,gen.Token,laboratorySupplements,HistoryCheck.IsChecked==true?activeChat.Messages:null,activeChat.Id,userMessage.Id);answer.Append(laboratoryResponse);modelText??=AddMessage(AppText.ModelSender,"","#B58BDD",false);displayTarget=modelText;displayQueue.Enqueue(laboratoryResponse);
            }
            else
            {
                using var chatMonitor=new TaskMonitor(activeChat.Id,userMessage.Id,ModelIdentity.FromPath(loadedModelPath??"model").Name,server.ContextSize,ContextInspector.Enabled,server.ResourceSample);
                var chatClock=System.Diagnostics.Stopwatch.StartNew();
                var chatResponse=await server.ChatAsync(messages,thinking,t=>{answer.Append(t);displayQueue.Enqueue(t);
                },isReasoning=>Dispatcher.BeginInvoke(()=>{if(gen!=null)SetActivityStatus(isReasoning?AppText.StatusReasoning:AppText.StatusGenerating);},DispatcherPriority.Background),gen.Token);chatResult=chatResponse;
                chatMonitor.Model(new(Guid.NewGuid(),"chat",0,DateTimeOffset.UtcNow-chatClock.Elapsed,chatClock.Elapsed.TotalMilliseconds,server.ContextSize,null,
                    chatResponse.Timing??new ServerTiming(chatResponse.PromptTokens,chatResponse.CompletionTokens,null,null,null,null),null,null));
                chatMonitor.Finish("completed");
            }
            displayTimer.Stop();FlushDisplay();
            if(!laboratoryRequest&&chatResult is { HasContent:false } result&&modelText!=null)modelText.Text=result.FinishReason=="length"&&result.HadReasoning?AppText.Pick("[Ответ не сформирован: модель израсходовала лимит токенов на размышление.]","[No response produced: the model spent the token limit on thinking.]"):AppText.Pick("[Модель завершила генерацию без текстового ответа.]","[The model finished generation without a text response.]");
        }
        catch(LaboratoryGenerationLimitException x){displayTimer.Stop();FlushDisplay();StopVoicePlayback();LaboratoryDiagnostics.Log($"request ended by generation limit: {x.Message}");if(modelText!=null)modelText.Text+=$" [{AppText.Pick("лимит","limit")}: {x.Message}]";}
        catch(HttpRequestException x){displayTimer.Stop();FlushDisplay();StopVoicePlayback();LaboratoryDiagnostics.Log($"request ended by server/network error: {x}");if(modelText!=null)modelText.Text+=$" [{AppText.Pick("ошибка сервера","server error")}: {x.Message}]";}
        catch(TaskCanceledException x) when(gen?.IsCancellationRequested!=true){displayTimer.Stop();FlushDisplay();StopVoicePlayback();if(laboratoryRequest)LaboratoryDiagnostics.Log($"request timed out without application cancellation: {x}");if(modelText!=null)modelText.Text+=AppText.Pick(" [тайм-аут запроса]"," [request timed out]");}
        catch(OperationCanceledException x){displayTimer.Stop();FlushDisplay();StopVoicePlayback();var reason=generationCancellationReason??AppText.Pick("запрос отменён приложением","request cancelled by application");if(laboratoryRequest)LaboratoryDiagnostics.Log($"request cancelled: reason={reason}, exception={x.GetType().Name}");if(modelText!=null)modelText.Text+=$" [{reason}]";}
        catch(Exception x){displayTimer.Stop();FlushDisplay();StopVoicePlayback();if(laboratoryRequest)LaboratoryDiagnostics.Log($"request failed: {x}");if(modelText!=null)modelText.Text+=$" [{AppText.Pick("ошибка","error")}: {x.Message}]";else if(laboratoryRequest)AddMessage(AppText.ModelSender,AppText.Pick("Выполнение остановлено. ","Execution stopped. ")+x.Message,"#E08A80",false);}
        finally{displayTimer.Stop();FlushDisplay();if(answer.Length>0){var responseMessage=new ChatMessage("assistant",answer.ToString());activeChat.Messages.Add(responseMessage);if(laboratoryRequest&&laboratory.LastUsage is { ModelResponses:>0 } labUsage){var identity=ModelIdentity.FromPath(IsOpenAiSource()?"openai:"+SelectedOpenAiModel():(loadedModelPath??"model"));activeChat.Measurements.Add(new ModelResponseMeasurement{MessageId=responseMessage.Id,ModelKey=identity.Key,ModelName=identity.Name,ModelSize=identity.Size,Quantization=identity.Quantization,MetricsVersion=2,InputTokens=labUsage.InputTokens,OutputTokens=labUsage.OutputTokens,ContextTokens=laboratory.LastMetrics?.LastInput,PeakContextTokens=laboratory.LastMetrics?.PeakInput,ContextWindow=server.ContextSize,PrefillSeconds=laboratory.LastMetrics?.PrefillMs/1000,DecodeSeconds=laboratory.LastMetrics?.DecodeMs/1000,TaskSeconds=laboratory.LastMetrics?.DurationMs/1000});}else if(chatResult is { HasContent:true }&&modelPathForResponse!=null){var identity=ModelIdentity.FromPath(modelPathForResponse);activeChat.Measurements.Add(new ModelResponseMeasurement{MetricsVersion=2,MessageId=responseMessage.Id,ModelKey=identity.Key,ModelName=identity.Name,ModelSize=identity.Size,Quantization=identity.Quantization,PeakContextTokens=chatResult.PromptTokens,PrefillSeconds=chatResult.Timing?.PrefillMs/1000,DecodeSeconds=chatResult.Timing?.DecodeMs/1000,InputTokens=chatResult.PromptTokens,OutputTokens=chatResult.CompletionTokens,ContextTokens=chatResult.PromptTokens,ContextWindow=server.ContextSize,TimeToFirstTokenSeconds=chatResult.TimeToFirstToken?.TotalSeconds,GenerationSeconds=chatResult.GenerationDuration?.TotalSeconds});}SaveChats();}modelText=null;laboratorySupplements=null;laboratoryChat=null;gen.Dispose();gen=null;UpdateGenerationExclusiveControls();SendButton.Content=AppText.Pick("Отправить","Send");SendButton.IsEnabled=loadedModelPath!=null;PromptBox.IsEnabled=loadedModelPath!=null;UpdateStop();RefreshSend();if(!VoiceConversation){SetChatControls(true);SetActivityStatus(PostGenerationStatus());}NotifyVoiceGenerationFinished();}
    }
    void PromptBox_PreviewKeyDown(object sender,System.Windows.Input.KeyEventArgs e){if(e.Key!=Key.Enter||Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))return;e.Handled=true;if(SendButton.IsEnabled&&!string.IsNullOrWhiteSpace(PromptBox.Text))Send_Click(SendButton,new RoutedEventArgs());}
    Emoji.Wpf.RichTextBox AddMessage(string sender,string text,string senderColor,bool fromUser,string? tokenSummary=null)
    {
        var chatFont=(System.Windows.Media.FontFamily)FindResource("ChatFont");
        var label=new TextBlock{Text=sender,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString(fromUser?"#78B6D5":loadedModelPath!=null?senderColor:"#A0A0A0")!,FontFamily=chatFont,FontWeight=UiTypography.Emphasis,FontSize=UiTypography.Body,Margin=new Thickness(0,0,0,3)};
        var body=new Emoji.Wpf.RichTextBox{Text=text,IsReadOnly=true,AcceptsReturn=true,Foreground=OrfenPalette.Get("TextBrushC8C8C8"),Background=System.Windows.Media.Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),FontFamily=chatFont,FontSize=UiTypography.AuxiliaryTitle,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};body.Document.LineHeight=17.4;
        var menu=new System.Windows.Controls.ContextMenu();var copy=new System.Windows.Controls.MenuItem{Header=AppText.Pick("Копировать сообщение","Copy message")};copy.Click+=(_,_)=>System.Windows.Clipboard.SetText(body.Text);menu.Items.Add(copy);body.ContextMenu=menu;
        var header=new Grid{Margin=new Thickness(0,0,0,3)};label.Margin=new Thickness(0);header.Children.Add(label);
        var copyButton=new System.Windows.Controls.Button{Content=AppText.Pick("⧉  Копировать","⧉  Copy"),Height=UiLayout.CompactButtonHeight,MinWidth=82,Padding=new Thickness(8,1,8,1),FontSize=UiTypography.Technical,ToolTip=AppText.Pick("Копировать сообщение","Copy message"),Style=(Style)FindResource("QuietButton")};copyButton.Click+=(_,_)=>CopyToClipboard(body.Text);
        var footer=new Grid{Margin=new Thickness(0,7,0,0)};footer.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});footer.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});var tokenInfo=new TextBlock{Text=tokenSummary??string.Empty,Foreground=OrfenPalette.Get("TextBrush7E8B90"),FontSize=UiTypography.Hint,VerticalAlignment=VerticalAlignment.Center};footer.Children.Add(tokenInfo);Grid.SetColumn(copyButton,1);footer.Children.Add(copyButton);body.Tag=tokenInfo;
        var panel=new Grid();panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetRow(header,0);Grid.SetRow(body,1);Grid.SetRow(footer,2);panel.Children.Add(header);panel.Children.Add(body);panel.Children.Add(footer);
        var card=new Border{Background=OrfenPalette.Get(fromUser?"SurfaceBrush18181F":"ModelMessageBackground"),BorderThickness=new Thickness(0),CornerRadius=new CornerRadius(5),Padding=new Thickness(10,7,10,8),MaxWidth=GetMessageCardMaxWidth(),Child=panel,HorizontalAlignment=fromUser?System.Windows.HorizontalAlignment.Right:System.Windows.HorizontalAlignment.Left};
        var offset=ChatScrollOffset();ConversationBox.Document.Blocks.Add(new BlockUIContainer(card){Margin=new Thickness(0,0,0,15)});QueueChatScroll(offset);return body;
    }
    void Stop_Click(object s,RoutedEventArgs e){MarkVoiceResponseStopped();StopVoicePlayback();if(gen!=null){generationCancellationReason=AppText.Pick("остановлено пользователем","stopped by user");gen.Cancel();}laboratory.StopProcesses();} void Clear_Click(object s,RoutedEventArgs e){if(gen!=null||VoiceConversation)return;currentChat.Messages.Clear();SaveChats();ConversationBox.Document.Blocks.Clear();UpdateCopyChatAvailability();}
    void SetEngineStatus(string text){LoadButton.ToolTip=text;if(powerBusy)SetActivityStatus(text);}
    string IdleStatus()=>loadedModelPath==null?AppText.StatusNoModel:laboratory.Enabled?AppText.StatusWaitingTask:AppText.StatusReady;
    void SetActivityStatus(string text)
    {
        var display=AppText.TranslateStatus(text);
        EmbeddedLaboratory.SetPhase(display);
        var (background,border,dot,foreground)=display switch
        {
            "Нет модели" or "No model" => ("#1E1E26","#383643","#666666","#909090"),
            "Жду задание" or "Waiting for task" => ("#24232D","#574D61","#D4B764","#E0CA82"),
            "Ожидание" or "Idle" => ("#1E1E26","#403E4D","#777777","#A8A8A8"),
            "Модель планирует действие" or "Model is planning an action" => ("#24232D","#574D61","#D4B764","#E0CA82"),
            _ when display.EndsWith(" думает",StringComparison.Ordinal)||display.EndsWith(" thinking",StringComparison.Ordinal) => ("#25212E","#665176","#A181B7","#D8C7E4"),
            _ when display.StartsWith("Работа с файлами",StringComparison.Ordinal)||display.StartsWith("Разработка:",StringComparison.Ordinal)||display.StartsWith("Dev:",StringComparison.Ordinal)||display.StartsWith("Working with files",StringComparison.Ordinal) => ("#24232D","#574D61","#D4B764","#E0CA82"),
            "Модель размышляет" or "Model is thinking" => ("#25212E","#665176","#A181B7","#D8C7E4"),
            "Ксения отвечает" or "Генерирует ответ" or "Generating response" => ("#1F2029","#555B78","#8B91BE","#CBCDE3"),
            _ when display.StartsWith("Ошибка",StringComparison.Ordinal)||display.StartsWith("Error",StringComparison.Ordinal) => ("#2A2026","#75464A","#C47379","#E0BFC1"),
            _ => ("#1D2725","#476252","#70A383","#C5D7CB")
        };
        var converter=new BrushConverter();
        System.Windows.Media.Brush Brighter(string value)
        {
            var color=((System.Windows.Media.SolidColorBrush)converter.ConvertFromString(value)!).Color;
            byte Lift(byte channel)=>(byte)(channel+(255-channel)*0.16);
            return new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(Lift(color.R),Lift(color.G),Lift(color.B)));
        }
        ActivityStatus.Text=display;ActivityStatus.ToolTip=display;ActivityStatusBorder.Background=(System.Windows.Media.Brush)converter.ConvertFromString(background)!;ActivityStatusBorder.BorderBrush=(System.Windows.Media.Brush)converter.ConvertFromString(border)!;ActivityStatusDot.Fill=Brighter(dot);ActivityStatus.Foreground=Brighter(foreground);
    }
    void Window_StateChanged(object? s,EventArgs e){if(WindowState!=WindowState.Minimized)lastNonMinimizedState=WindowState;if(!closing&&WindowState==WindowState.Minimized){Hide();ShowInTaskbar=false;}}
    void MainMinimize_Click(object s,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void MainMaximize_Click(object s,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void MainClose_Click(object s,RoutedEventArgs e)=>Close();
    public void RestoreFromTray(){Show();ShowInTaskbar=true;WindowState=lastNonMinimizedState;Activate();Topmost=true;Topmost=false;Focus();}
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e){try{CaptureInternalLayout();windowPlacement.Save(this,WindowState==WindowState.Minimized?lastNonMinimizedState==WindowState.Maximized:null);}catch{}closing=true;gen?.Cancel();CloseVoice();server.StopAsync().GetAwaiter().GetResult();tray.Visible=false;tray.Dispose();base.OnClosing(e);}
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd,int attr,ref int value,int size);void SetDarkTitleBar(){var h=new WindowInteropHelper(this).Handle;var v=1;DwmSetWindowAttribute(h,20,ref v,sizeof(int));}
}
