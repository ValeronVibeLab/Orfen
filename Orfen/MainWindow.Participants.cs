using System.Windows;
using System.Collections.ObjectModel;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Button=System.Windows.Controls.Button;
using ComboBox=System.Windows.Controls.ComboBox;

namespace Orfen;

public partial class MainWindow
{
    sealed class ApiParticipantRowControls
    {
        internal required string ParticipantId { get; init; }
        internal required Grid Root { get; init; }
        internal required TextBlock Label { get; init; }
        internal required Button Up { get; init; }
        internal required Button Down { get; init; }
        internal required ToggleButton Participation { get; init; }
        internal required ComboBox Model { get; init; }
        internal required Button Power { get; init; }
        internal required Button Remove { get; init; }
        internal bool UpdatingSelection { get; set; }
    }

    readonly Dictionary<string,ApiParticipantRowControls> apiParticipantRows=new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> apiParticipantsConnecting=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> apiParticipantErrors=new(StringComparer.OrdinalIgnoreCase);
    readonly ObservableCollection<string> apiModelChoices=new();
    DateTimeOffset apiModelCatalogUpdatedUtc=DateTimeOffset.MinValue;
    DateTimeOffset apiModelCatalogRetryAfterUtc=DateTimeOffset.MinValue;
    Task? apiModelCatalogRefreshTask;
    IReadOnlyList<string>? pendingApiModelCatalog;
    string? apiModelCatalogError;
    static readonly TimeSpan ApiModelCatalogLifetime=TimeSpan.FromMinutes(5);
    static readonly TimeSpan ApiModelCatalogRetryDelay=TimeSpan.FromSeconds(15);
    string selectedApiParticipantId=ModelParticipantCatalog.ApiParticipantId;
    string? powerParticipantId;

    void UpdateParticipantRows()
    {
        if(ParticipantRowsHost is null)return;
        var participants=appPreferences.Participants.Where(x=>x.ParticipantId==ModelParticipantCatalog.LocalParticipantId||
            string.Equals(x.SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase)).ToArray();
        var displayNames=ReadInteractionParticipants().ToDictionary(x=>x.ParticipantId,x=>x.DisplayName,StringComparer.OrdinalIgnoreCase);
        var desiredRows=new List<FrameworkElement>(participants.Length);
        int apiIndex=0;
        var apiCount=participants.Count(x=>string.Equals(x.SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase));
        foreach(var participant in participants)
        {
            if(participant.ParticipantId==ModelParticipantCatalog.LocalParticipantId)
            {
                LocalParticipantRow.Visibility=Visibility.Visible;
                desiredRows.Add(LocalParticipantRow);
                continue;
            }
            apiIndex++;
            var row=GetOrCreateApiParticipantRow(participant.ParticipantId);
            bool ready=ParticipantReady(participant.ParticipantId);
            bool connecting=apiParticipantsConnecting.Contains(participant.ParticipantId);
            bool failed=apiParticipantErrors.ContainsKey(participant.ParticipantId);
            string status=connecting?AppText.Pick("Подключение","Connecting"):
                ready?AppText.Pick("· Готова","· Ready"):
                failed?AppText.Pick("· Ошибка","· Error"):AppText.Pick("· Нет связи","· Offline");
            EnsureApiModelChoice(OpenAiModelFor(participant.ParticipantId));
            displayNames.TryGetValue(participant.ParticipantId,out var displayName);
            string identity=string.IsNullOrWhiteSpace(displayName)
                ?apiCount==1?"API":AppText.Pick($"API {apiIndex}",$"API {apiIndex}")
                :displayName;
            row.Label.Text=identity;
            row.Label.Foreground=failed?OrfenPalette.Get("StatusErrorBrush"):
                ready?OrfenPalette.Get("ModelApiTextBrush"):OrfenPalette.Get("ModelMutedTextBrush");
            row.Label.ToolTip=participant.ParticipantId+Environment.NewLine+OpenAiModelFor(participant.ParticipantId)+Environment.NewLine+status;
            AutomationProperties.SetName(row.Label,identity+" "+status);
            ConfigureApiParticipantRow(row,participant,apiIndex,participants.Length,displayName);
            desiredRows.Add(row.Root);
        }
        bool sameRows=ParticipantRowsHost.Children.Count==desiredRows.Count;
        for(int i=0;sameRows&&i<desiredRows.Count;i++)sameRows=ReferenceEquals(ParticipantRowsHost.Children[i],desiredRows[i]);
        if(!sameRows)
        {
            ParticipantRowsHost.Children.Clear();
            foreach(var desired in desiredRows)ParticipantRowsHost.Children.Add(desired);
        }
        var unlocked=ParticipantsCanBeEdited();
        AddApiParticipantButton.Content=AppText.Pick("＋  Добавить API","＋  Add API");
        AddApiParticipantButton.ToolTip=AppText.Pick("Добавить облачного участника","Add a cloud participant");
        AddApiParticipantButton.IsEnabled=unlocked;
        foreach(var stale in apiParticipantRows.Keys.Where(id=>!participants.Any(p=>p.ParticipantId.Equals(id,StringComparison.OrdinalIgnoreCase))).ToArray())
            apiParticipantRows.Remove(stale);
    }

    bool ParticipantsCanBeEdited()=>gen is null&&!powerBusy&&!VoiceConversation&&!settingsVisible&&!cpuCalibrationUiBusy&&!server.IsCpuCalibrationActive;

    ApiParticipantRowControls GetOrCreateApiParticipantRow(string participantId)
    {
        if(apiParticipantRows.TryGetValue(participantId,out var existing))return existing;
        var root=new Grid{Height=UiLayout.ButtonHeight,Margin=new Thickness(0,0,0,8),Tag=participantId};
        root.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(150)});
        root.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        root.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(UiLayout.ModelPowerWidth)});
        root.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(34)});
        root.PreviewMouseLeftButtonDown+=ApiParticipantRow_PreviewMouseLeftButtonDown;
        var left=new Grid();
        left.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        left.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(20)});
        left.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(42)});
        var label=new TextBlock{Text="API",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,8,0),FontSize=UiTypography.Label,FontWeight=UiTypography.Emphasis,
            Foreground=OrfenPalette.Get("ModelApiTextBrush"),TextTrimming=TextTrimming.CharacterEllipsis};
        left.Children.Add(label);
        var order=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,3,0)};
        var up=new Button{Tag=participantId,Content="▲",Style=(Style)FindResource("ModelOrderButtonStyle"),ToolTip=AppText.Pick("Поднять модель в очереди","Move model up")};
        up.Click+=ModelOrderUp_Click;order.Children.Add(up);
        var down=new Button{Tag=participantId,Content="▼",Style=(Style)FindResource("ModelOrderButtonStyle"),ToolTip=AppText.Pick("Опустить модель в очереди","Move model down")};
        down.Click+=ModelOrderDown_Click;order.Children.Add(down);Grid.SetColumn(order,1);left.Children.Add(order);
        var participation=new ToggleButton{Uid=participantId,Style=(Style)FindResource("ModelParticipationSwitchStyle"),VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(participation,participantId);participation.Click+=Participation_Click;Grid.SetColumn(participation,2);left.Children.Add(participation);
        Grid.SetColumn(left,0);root.Children.Add(left);
        var model=new ComboBox{Tag=participantId,Margin=new Thickness(0,0,8,0),Style=(Style)FindResource("ModelPickerStyle"),FontSize=15,FontWeight=UiTypography.Emphasis,
            MinWidth=0,VerticalAlignment=VerticalAlignment.Center,ItemsSource=apiModelChoices};
        ModelPickerPresentation.SetKind(model,"OpenAI API");
        model.DropDownOpened+=OpenAiParticipantPicker_Opened;
        model.DropDownClosed+=OpenAiParticipantPicker_Closed;
        model.SelectionChanged+=OpenAiParticipantModel_SelectionChanged;
        Grid.SetColumn(model,1);root.Children.Add(model);
        var power=new Button{Tag=participantId,Content=AppText.Pick("Подключить","Connect"),Style=(Style)FindResource("ApiModelButtonStyle"),Width=UiLayout.ModelPowerWidth,Height=UiLayout.ButtonHeight,MinWidth=0,Margin=new Thickness(0)};
        power.Click+=ApiParticipantPower_Click;Grid.SetColumn(power,2);root.Children.Add(power);
        var remove=new Button{Tag=participantId,Content="×",Style=(Style)FindResource("HeaderUtilityButtonStyle"),Width=34,MinWidth=34,Height=UiLayout.ButtonHeight,Padding=new Thickness(0),Margin=new Thickness(4,0,0,0)};
        remove.Foreground=OrfenPalette.Get("TextBrushFFFFFF");
        remove.ToolTip=AppText.Pick("Удалить дополнительного участника","Remove additional participant");AutomationProperties.SetName(remove,remove.ToolTip.ToString());remove.Click+=RemoveApiParticipant_Click;
        Grid.SetColumn(remove,3);root.Children.Add(remove);
        var created=new ApiParticipantRowControls{ParticipantId=participantId,Root=root,Label=label,Up=up,Down=down,Participation=participation,Model=model,Power=power,Remove=remove};
        if(participantId==ModelParticipantCatalog.ApiParticipantId)
        {
            foreach(var (name,control) in new (string,FrameworkElement)[]{("ApiParticipation",participation),("OpenAiModelBox",model),
                ("ApiPowerButton",power),("ApiUpButton",up),("ApiDownButton",down)})
            {
                control.Name=name;
                try{RegisterName(name,control);}catch(ArgumentException){}
            }
        }
        apiParticipantRows[participantId]=created;
        return created;
    }

    void ConfigureApiParticipantRow(ApiParticipantRowControls row,ModelParticipantSettings participant,int apiIndex,int totalParticipants,string? displayName)
    {
        string modelName=OpenAiModelFor(participant.ParticipantId);
        bool ready=ParticipantReady(participant.ParticipantId);
        bool connecting=apiParticipantsConnecting.Contains(participant.ParticipantId);
        bool allowed=ParticipantsCanBeEdited();
        if(row.Model.SelectedItem as string!=modelName)
        {
            row.UpdatingSelection=true;
            try{row.Model.SelectedItem=string.IsNullOrWhiteSpace(modelName)?null:modelName;}
            finally{row.UpdatingSelection=false;}
        }
        ModelPickerPresentation.SetDisplayText(row.Model,string.IsNullOrWhiteSpace(modelName)?string.Empty:
            ChatAttribution.ParticipantDisplayLabel(displayName,modelName));
        AutomationProperties.SetName(row.Model,string.IsNullOrWhiteSpace(modelName)?AppText.Pick("Модель API не выбрана","No API model selected"):
            ChatAttribution.ParticipantDisplayLabel(displayName,modelName)??modelName);
        row.Model.IsEnabled=allowed&&!ready&&!connecting;
        row.Model.ToolTip=apiModelCatalogError??(apiParticipantErrors.TryGetValue(participant.ParticipantId,out var modelError)
            ?modelError:(string.IsNullOrWhiteSpace(modelName)?AppText.Pick("Выберите облачную модель","Select a cloud model"):modelName));
        row.Model.Foreground=OrfenPalette.Get(ready?"ModelApiTextBrush":"ModelMutedTextBrush");
        row.Model.BorderBrush=OrfenPalette.Get(!ready?"TextBrush686868":participant.IsActive?"ModelApiBorderBrush":"ModelApiStandbyBorderBrush");
        row.Participation.IsChecked=participant.IsActive;
        row.Participation.IsEnabled=allowed&&ready;
        row.Power.Content=connecting?AppText.Pick("Подключение…","Connecting…"):
            ready?AppText.Pick("Отключить","Disconnect"):
            apiParticipantErrors.ContainsKey(participant.ParticipantId)?AppText.Pick("Повторить","Retry"):AppText.Pick("Подключить","Connect");
        row.Power.Style=(Style)FindResource(ready?"UnloadModelButtonStyle":"ApiModelButtonStyle");
        row.Power.IsEnabled=allowed&&!connecting&&(ready||!string.IsNullOrWhiteSpace(modelName));
        var state=connecting?AppText.Pick("Подключение к API","Connecting to API"):
            ready?AppText.Pick(participant.IsActive?"Подключено · участвует":"Подключено · не участвует",participant.IsActive?"Connected · participating":"Connected · not participating"):
            apiParticipantErrors.ContainsKey(participant.ParticipantId)?AppText.Pick("Ошибка подключения","Connection error"):
            AppText.Pick("Не подключено","Not connected");
        row.Power.ToolTip=apiParticipantErrors.TryGetValue(participant.ParticipantId,out var error)?state+"\n"+error:state;
        row.Participation.ToolTip=ready?AppText.Pick("Участие подключённой облачной модели в чате","Include this connected cloud model in chat"):
            AppText.Pick("Подключите выбранную модель, чтобы включить участие в чате","Connect the selected model to enable chat participation");
        row.Remove.Visibility=participant.ParticipantId==ModelParticipantCatalog.ApiParticipantId?Visibility.Collapsed:Visibility.Visible;
        row.Remove.IsEnabled=allowed&&!connecting;
        row.Remove.ToolTip=AppText.Pick("Удалить дополнительного участника","Remove additional participant");
        AutomationProperties.SetName(row.Remove,row.Remove.ToolTip.ToString());
        int index=appPreferences.Participants.FindIndex(x=>x.ParticipantId.Equals(participant.ParticipantId,StringComparison.OrdinalIgnoreCase));
        row.Up.IsEnabled=allowed&&index>0;
        row.Down.IsEnabled=allowed&&index>=0&&index<appPreferences.Participants.Count-1;
        row.Up.ToolTip=AppText.Pick("Поднять модель в очереди","Move model up");
        row.Down.ToolTip=AppText.Pick("Опустить модель в очереди","Move model down");
    }

    string OpenAiModelFor(string participantId)
    {
        var reference=ModelParticipantCatalog.Find(appPreferences.Participants,participantId)?.ModelReference??string.Empty;
        return reference.StartsWith("openai:",StringComparison.OrdinalIgnoreCase)?reference[7..]:reference;
    }

    string ApiParticipantLabel(string participantId)
    {
        int index=appPreferences.Participants.Where(x=>string.Equals(x.SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase))
            .TakeWhile(x=>!x.ParticipantId.Equals(participantId,StringComparison.OrdinalIgnoreCase)).Count()+1;
        return AppText.Pick($"API {index}",$"API {index}");
    }

    string? CurrentCloudLoadedPath
    {
        get
        {
            if(!string.IsNullOrWhiteSpace(selectedApiParticipantId)&&ParticipantReady(selectedApiParticipantId)&&server.CloudModelReference(selectedApiParticipantId) is{} selected)return selected;
            var ready=appPreferences.Participants.FirstOrDefault(x=>string.Equals(x.SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase)&&ParticipantReady(x.ParticipantId)&&server.CloudModelReference(x.ParticipantId)!=null);
            return ready is null?null:server.CloudModelReference(ready.ParticipantId);
        }
    }

    void AddApiParticipant_Click(object sender,RoutedEventArgs e)
    {
        if(!ParticipantsCanBeEdited())return;
        var participant=appPreferences.AddOpenAiParticipant();
        var inherited=appPreferences.Participants.FirstOrDefault(x=>x.ParticipantId==ModelParticipantCatalog.ApiParticipantId)?.ModelReference;
        if(!string.IsNullOrWhiteSpace(inherited))appPreferences.SetOpenAiModelReference(participant.ParticipantId,inherited);
        selectedApiParticipantId=participant.ParticipantId;
        SavePreferences();UpdateModelSourceUi();
    }

    async void RemoveApiParticipant_Click(object sender,RoutedEventArgs e)
    {
        if(sender is not Button{Tag:string participantId}||participantId==ModelParticipantCatalog.ApiParticipantId||!ParticipantsCanBeEdited())return;
        if(!OrfenDialog.Confirm(this,AppText.Pick("Удаление участника","Remove participant"),AppText.Pick("Удалить этого облачного участника?","Remove this cloud participant?"),
            AppText.Pick("Сообщения и авторство участника останутся в истории чата.","The participant's messages and authorship will remain in chat history."),
            AppText.Pick("Удалить","Remove"),AppText.Pick("Отмена","Cancel"),OrfenDialogKind.Warning))return;
        if(server.IsCloudParticipantReady(participantId))
        {
            if(!await DisconnectApiParticipantAsync(participantId,showError:true))return;
        }
        apiParticipantErrors.Remove(participantId);
        if(!appPreferences.RemoveOpenAiParticipant(participantId))return;
        if(selectedApiParticipantId==participantId)selectedApiParticipantId=ModelParticipantCatalog.ApiParticipantId;
        SavePreferences();SetLoadedModel(loadedModelPath);UpdateModelSourceUi();
    }

    void ApiParticipantRow_PreviewMouseLeftButtonDown(object sender,MouseButtonEventArgs e)
    {
        if(sender is Grid{Tag:string participantId}&&apiParticipantRows.ContainsKey(participantId))selectedApiParticipantId=participantId;
    }

    void OpenAiParticipantModel_SelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(sender is not ComboBox{Tag:string participantId} combo||!apiParticipantRows.TryGetValue(participantId,out var row)||row.UpdatingSelection)return;
        if(ParticipantReady(participantId))
        {
            combo.SelectedItem=OpenAiModelFor(participantId);
            return;
        }
        var model=combo.SelectedItem as string;
        appPreferences.SetOpenAiModelReference(participantId,model);
        if(!string.IsNullOrWhiteSpace(model))apiParticipantErrors.Remove(participantId);
        selectedApiParticipantId=participantId;
        SavePreferences();RefreshInteractionParticipants();UpdateModelSourceUi();
    }

    async void OpenAiParticipantPicker_Opened(object? sender,EventArgs e)
    {
        if(sender is not ComboBox{Tag:string participantId})return;
        selectedApiParticipantId=participantId;
        server.SelectParticipant(participantId,ModelSourceKind.OpenAiApi);
        var now=DateTimeOffset.UtcNow;
        if(apiModelCatalogUpdatedUtc!=DateTimeOffset.MinValue&&now-apiModelCatalogUpdatedUtc<ApiModelCatalogLifetime||now<apiModelCatalogRetryAfterUtc)return;
        await RefreshApiModelCatalogAsync(participantId);
    }

    async Task RefreshApiModelCatalogAsync(string participantId)
    {
        if(apiModelCatalogRefreshTask is{} inFlight)
        {
            await inFlight;
            return;
        }
        var refresh=LoadApiModelCatalogAsync(participantId);
        apiModelCatalogRefreshTask=refresh;
        try
        {
            await refresh;
        }
        finally
        {
            if(ReferenceEquals(apiModelCatalogRefreshTask,refresh))apiModelCatalogRefreshTask=null;
            RefreshApiParticipantRowStates();
        }
    }

    async Task LoadApiModelCatalogAsync(string participantId)
    {
        try
        {
            using var token=new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var models=await server.ListOpenAiModelsAsync(token.Token);
            if(models.Count==0)throw new InvalidOperationException(AppText.Pick("Список моделей пуст","The model list is empty"));
            UpdateApiModelCatalog(models);
            apiModelCatalogUpdatedUtc=DateTimeOffset.UtcNow;
            apiModelCatalogRetryAfterUtc=DateTimeOffset.MinValue;
            apiModelCatalogError=null;
        }
        catch(Exception error)
        {
            apiModelCatalogError=error.Message;
            apiModelCatalogRetryAfterUtc=DateTimeOffset.UtcNow+ApiModelCatalogRetryDelay;
            AppDiagnostics.Log($"API model catalog refresh failed for participant {participantId}: {error.GetType().Name}");
        }
    }

    void UpdateApiModelCatalog(IReadOnlyList<string> models)
    {
        var desired=models.Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach(var participant in appPreferences.Participants.Where(x=>string.Equals(x.SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase)))
        {
            var selected=OpenAiModelFor(participant.ParticipantId);
            if(!string.IsNullOrWhiteSpace(selected)&&!desired.Contains(selected,StringComparer.OrdinalIgnoreCase))desired.Add(selected);
        }
        if(apiParticipantRows.Values.Any(x=>x.Model.IsDropDownOpen))
        {
            foreach(var model in desired)EnsureApiModelChoice(model);
            pendingApiModelCatalog=desired;
            return;
        }
        ApplyApiModelCatalog(desired);
    }

    void ApplyPendingApiModelCatalog()
    {
        if(pendingApiModelCatalog is null||apiParticipantRows.Values.Any(x=>x.Model.IsDropDownOpen))return;
        var desired=pendingApiModelCatalog;
        pendingApiModelCatalog=null;
        ApplyApiModelCatalog(desired);
    }

    void ApplyApiModelCatalog(IReadOnlyList<string> desired)
    {
        foreach(var row in apiParticipantRows.Values)row.UpdatingSelection=true;
        try
        {
            apiModelChoices.Clear();
            foreach(var model in desired)if(!apiModelChoices.Contains(model,StringComparer.OrdinalIgnoreCase))apiModelChoices.Add(model);
            foreach(var row in apiParticipantRows.Values)
            {
                var model=OpenAiModelFor(row.ParticipantId);
                row.Model.SelectedItem=string.IsNullOrWhiteSpace(model)?null:model;
            }
        }
        finally{foreach(var row in apiParticipantRows.Values)row.UpdatingSelection=false;}
    }

    void EnsureApiModelChoice(string? model)
    {
        if(!string.IsNullOrWhiteSpace(model)&&!apiModelChoices.Contains(model,StringComparer.OrdinalIgnoreCase))apiModelChoices.Add(model);
    }

    void OpenAiParticipantPicker_Closed(object? sender,EventArgs e)=>ApplyPendingApiModelCatalog();

    void RefreshApiParticipantRowStates()=>UpdateParticipantRows();

    async void ApiParticipantPower_Click(object sender,RoutedEventArgs e)
    {
        if(sender is not Button{Tag:string participantId}||!ParticipantsCanBeEdited())return;
        selectedApiParticipantId=participantId;
        if(ParticipantReady(participantId))await DisconnectApiParticipantAsync(participantId,showError:true);
        else await ConnectApiParticipantAsync(participantId);
    }

    async Task ConnectApiParticipantAsync(string participantId)
    {
        var model=OpenAiModelFor(participantId);
        if(string.IsNullOrWhiteSpace(model))return;
        var path="openai:"+model;
        var profile=appPreferences.GetOpenAiProfile(participantId);
        selectedApiParticipantId=participantId;
        powerParticipantId=participantId;SelectModelTransport(true,participantId);SetPowerBusy(true);
        apiParticipantErrors.Remove(participantId);apiParticipantsConnecting.Add(participantId);UpdateModelSourceUi();
        try
        {
            SetModelActivityStatus(ModelSourceKind.OpenAiApi,path,ModelActivityPhase.Connecting);
            await server.ConnectCloudAsync(participantId,model,profile.ReasoningEffort,profile.MaxTokens);
            SetParticipantActive(participantId,true);SetLoadedModel(path);
            SetEngineStatus(AppText.Pick("Облачная модель готова","Cloud model ready"));
            SetModelActivityStatus(ModelSourceKind.OpenAiApi,path,ModelActivityPhase.Ready);
        }
        catch(Exception error)
        {
            apiParticipantErrors[participantId]=error.Message;SetParticipantActive(participantId,false);
            SetModelActivityStatus(ModelSourceKind.OpenAiApi,path,ModelActivityPhase.Error);
            SetEngineStatus(AppText.Pick("Ошибка подключения API","API connection error"));
            OrfenDialog.Show(this,AppText.Pick("Облачный участник","Cloud participant"),AppText.Pick("Не удалось подключить модель","Could not connect the model"),error.Message,OrfenDialogKind.Error);
        }
        finally{apiParticipantsConnecting.Remove(participantId);SetPowerBusy(false);UpdateModelSourceUi();}
    }

    async Task<bool> DisconnectApiParticipantAsync(string participantId,bool showError)
    {
        if(!server.IsCloudParticipantReady(participantId))return true;
        var path=server.CloudModelReference(participantId)??"";
        selectedApiParticipantId=participantId;powerParticipantId=participantId;SelectModelTransport(true,participantId);
        SetParticipantActive(participantId,false);SetPowerBusy(true);apiParticipantsConnecting.Add(participantId);UpdateModelSourceUi();
        try
        {
            SetModelActivityStatus(ModelSourceKind.OpenAiApi,path,ModelActivityPhase.Disconnecting);
            await server.DisconnectCloudAsync(participantId);
            apiParticipantErrors.Remove(participantId);
            SetLoadedModel(CurrentCloudLoadedPath??localLoadedPath);
            if(CurrentCloudLoadedPath is null&&localLoadedPath is null)SetEngineStatus(AppText.EngineNotLoaded);
            SetModelActivityStatus(ModelSourceKind.OpenAiApi,path,ModelActivityPhase.NotParticipating);
            return true;
        }
        catch(Exception error)
        {
            bool ready=server.IsCloudParticipantReady(participantId);
            if(!ready)SetParticipantActive(participantId,false);
            apiParticipantErrors[participantId]=error.Message;
            SetModelActivityStatus(ModelSourceKind.OpenAiApi,path,ModelActivityPhase.Error);
            if(showError)OrfenDialog.Show(this,AppText.Pick("Отключение модели","Model disconnect"),AppText.Pick("Не удалось подтвердить отключение","Could not confirm disconnection"),
                AppText.Pick("Проверьте состояние подключения участника.","Check this participant's connection state.")+"\n"+error.Message,OrfenDialogKind.Error);
            return false;
        }
        finally{apiParticipantsConnecting.Remove(participantId);SetPowerBusy(false);UpdateModelSourceUi();}
    }
}
