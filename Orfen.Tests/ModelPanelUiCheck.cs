using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Orfen;

internal static class ModelPanelUiCheck
{
    internal static int CaptureHeader(string output)
    {
        if(!OrfenData.IsPortable || !Path.GetFullPath(AppContext.BaseDirectory).StartsWith(
            Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Temporary portable output required.");
        int result=1;
        var thread=new Thread(()=>
        {
            var app=new Orfen.App();app.InitializeComponent();app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            var window=new MainWindow{Title="Orfen · header preview",WindowState=WindowState.Normal,Width=1200,Height=620};
            window.ContentRendered+=(_,_)=>window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(async ()=>
            {
                try
                {
                    T Find<T>(string name) where T:class=>window.FindName(name) as T??throw new Exception("Missing "+name);
                    var local=Find<ToggleButton>("LocalParticipation");var api=Find<ToggleButton>("ApiParticipation");
                    foreach(var button in new[]{local,api})if(button.IsChecked!=true)
                    {button.IsChecked=true;button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));}
                    var moveUp=Find<Button>("ApiUpButton");
                    if(moveUp.IsEnabled)moveUp.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    typeof(MainWindow).GetField("selectedModelPath",BindingFlags.Instance|BindingFlags.NonPublic)!
                        .SetValue(window,Path.Combine(Path.GetTempPath(),"Qwen-Example.gguf"));
                    var remote=Find<ComboBox>("OpenAiModelBox");
                    var preferences=(AppPreferences)typeof(MainWindow).GetField("appPreferences",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(window)!;
                    ModelParticipantCatalog.SetReference(preferences.Participants,ModelParticipantCatalog.ApiParticipantId,"openai:gpt-example");
                    typeof(MainWindow).GetMethod("UpdateModelSourceUi",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
                    await Task.Delay(350);window.UpdateLayout();
                    var picker=Find<ComboBox>("ModelSelectionPanel");picker.IsDropDownOpen=true;
                    await Task.Delay(100);window.UpdateLayout();
                    var browse=picker.ItemContainerGenerator.ContainerFromIndex(0) as ComboBoxItem;
                    if(browse?.Background is not System.Windows.Media.SolidColorBrush actual||
                        actual.Color!=((System.Windows.Media.SolidColorBrush)OrfenPalette.Get("SurfaceBrush101016")).Color)
                        throw new Exception("GGUF browse row did not receive its dark background");
                    picker.IsDropDownOpen=false;
                    var root=(FrameworkElement)window.FindName("ShellRoot");
                    var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(root);
                    var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(
                        (int)Math.Ceiling(root.ActualWidth*dpi.DpiScaleX),(int)Math.Ceiling(root.ActualHeight*dpi.DpiScaleY),
                        96*dpi.DpiScaleX,96*dpi.DpiScaleY,System.Windows.Media.PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    var crop=new System.Windows.Media.Imaging.CroppedBitmap(bitmap,new Int32Rect(0,0,bitmap.PixelWidth,
                        Math.Min(bitmap.PixelHeight,(int)Math.Ceiling(150*dpi.DpiScaleY))));
                    var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(crop));
                    using var stream=File.Create(output);encoder.Save(stream);result=0;
                }
                catch(Exception error){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"model-header-error.txt"),error.ToString());}
                finally{window.Close();app.Shutdown();Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);}
            }));
            window.Show();Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();return result;
    }

    internal static int Run()
    {
        if(!OrfenData.IsPortable||!Path.GetFullPath(AppContext.BaseDirectory).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Temporary portable output required.");
        int result=1;
        string? previousApiKey=Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        Environment.SetEnvironmentVariable("OPENAI_API_KEY","model-state-ui-synthetic-key");
        var thread=new Thread(()=>
        {
            var app=new Orfen.App();app.InitializeComponent();app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            var window=new MainWindow{Title="Orfen · isolated model panel check",WindowState=WindowState.Normal};
            window.ContentRendered+=(_,_)=>window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>
            {
                try
                {
                    T Find<T>(string name) where T:class=>window.FindName(name) as T??throw new Exception("Missing "+name);
                    var local=Find<ToggleButton>("LocalParticipation");
                    var api=Find<ToggleButton>("ApiParticipation");
                    var picker=Find<ComboBox>("ModelSelectionPanel");
                    var remote=Find<ComboBox>("OpenAiModelBox");
                    var apiPower=Find<Button>("ApiPowerButton");
                    var localPower=Find<Button>("LoadButton");
                    var pref=(AppPreferences)typeof(MainWindow).GetField("appPreferences",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(window)!;
                    var server=(HybridModelEngine)typeof(MainWindow).GetField("server",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(window)!;
                    ModelParticipantCatalog.SetReference(pref.Participants,ModelParticipantCatalog.ApiParticipantId,null);
                    remote.SelectedItem=null;
                    typeof(MainWindow).GetField("selectedModelPath",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(window,null);
                    typeof(MainWindow).GetField("localLoadedPath",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(window,null);
                    typeof(MainWindow).GetMethod("UpdateModelSourceUi",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
                    if(apiPower.IsEnabled||localPower.IsEnabled)
                        throw new Exception("Connect and load buttons must both be disabled when their model selections are empty");
                    const string syntheticLocalPath="C:\\model-state-ui-synthetic.gguf";
                    server.UseDiagnosticClient(new HttpClient(),8192,syntheticLocalPath);
                    typeof(MainWindow).GetField("localLoadedPath",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(window,syntheticLocalPath);
                    typeof(MainWindow).GetField("selectedModelPath",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(window,syntheticLocalPath);
                    ModelParticipantCatalog.SetReference(pref.Participants,ModelParticipantCatalog.ApiParticipantId,"openai:gpt-example");
                    typeof(MainWindow).GetMethod("UpdateModelSourceUi",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
                    server.ConnectCloudAsync("gpt-example").GetAwaiter().GetResult();
                    ModelParticipantCatalog.SetReference(pref.Participants,ModelParticipantCatalog.LocalParticipantId,syntheticLocalPath);
                    typeof(MainWindow).GetMethod("SetParticipantActive",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,new object[]{ModelParticipantCatalog.LocalParticipantId,true});
                    typeof(MainWindow).GetMethod("SetParticipantActive",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,new object[]{ModelParticipantCatalog.ApiParticipantId,true});
                    typeof(MainWindow).GetMethod("UpdateModelSourceUi",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
                    if(!ReferenceEquals(local.Tag,OrfenPalette.Get("ModelLocalTextBrush"))||
                       !ReferenceEquals(api.Tag,OrfenPalette.Get("ModelApiTextBrush")))
                        throw new Exception("Participation markers must retain their model-source colors");
                    local.IsChecked=false;api.IsChecked=false;window.UpdateLayout();
                    if(local.Template.FindName("Thumb",local) is not System.Windows.Shapes.Ellipse localOff||
                       localOff.Fill.ToString()!=OrfenPalette.Get("NeutralDisabledBrush").ToString()||
                       !ReferenceEquals(local.Foreground,OrfenPalette.Get("NeutralSecondaryBrush")))
                        throw new Exception($"Local participation OFF should be neutral gray (thumb={local.Template.FindName("Thumb",local)}, foreground={local.Foreground}, expected={OrfenPalette.Get("NeutralSecondaryBrush")})");
                    local.IsChecked=true;api.IsChecked=true;window.UpdateLayout();
                    if(local.Template.FindName("Thumb",local) is not System.Windows.Shapes.Ellipse localOn||
                       localOn.Fill.ToString()!=OrfenPalette.Get("ModelLocalTextBrush").ToString()||
                       !ReferenceEquals(local.Foreground,OrfenPalette.Get("NeutralActiveBrush")))
                        throw new Exception("Local participation ON keeps its source-colored dot and white text");
                    api.IsChecked=true;api.IsEnabled=false;window.UpdateLayout();
                    if(api.Template.FindName("Thumb",api) is not System.Windows.Shapes.Ellipse disabledApiDot||
                       !ReferenceEquals(disabledApiDot.Fill,OrfenPalette.Get("NeutralDisabledBrush")))
                        throw new Exception("Unavailable participation marker should be muted neutral");
                    api.IsEnabled=true;api.IsChecked=false;window.UpdateLayout();
                    var settings=Find<Button>("ModelSettingsButton");
                    var localUp=Find<Button>("LocalUpButton");var localDown=Find<Button>("LocalDownButton");
                    var apiUp=Find<Button>("ApiUpButton");var apiDown=Find<Button>("ApiDownButton");
                    var participantRows=Find<StackPanel>("ParticipantRowsHost");
                    pref.ModelOrder=[ModelSourceKind.LocalGguf,ModelSourceKind.OpenAiApi];
                    typeof(MainWindow).GetMethod("UpdateModelOrderUi",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
                    void Move(Button arrow)=>arrow.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    FrameworkElement RowFor(string participantId)=>participantId==ModelParticipantCatalog.LocalParticipantId
                        ?Find<Grid>("LocalParticipantRow")
                        :participantRows.Children.OfType<FrameworkElement>().Single(row=>string.Equals(row.Tag as string,participantId,StringComparison.OrdinalIgnoreCase));
                    void CheckOrder(string first)
                    {
                        string firstId=first==ModelSourceKind.LocalGguf?ModelParticipantCatalog.LocalParticipantId:ModelParticipantCatalog.ApiParticipantId;
                        string secondId=first==ModelSourceKind.LocalGguf?ModelParticipantCatalog.ApiParticipantId:ModelParticipantCatalog.LocalParticipantId;
                        if(pref.ModelOrder[0]!=first||!ReferenceEquals(participantRows.Children[0],RowFor(firstId))||
                            !ReferenceEquals(participantRows.Children[1],RowFor(secondId)))
                            throw new Exception("Visual order differs from preference");
                    }
                    CheckOrder(ModelSourceKind.LocalGguf);
                    if(localUp.IsEnabled||!localDown.IsEnabled||!apiUp.IsEnabled||apiDown.IsEnabled)
                        throw new Exception("Initial arrow boundary states");
                    Move(apiUp);CheckOrder(ModelSourceKind.OpenAiApi);
                    if(apiUp.IsEnabled||!apiDown.IsEnabled||!localUp.IsEnabled||localDown.IsEnabled)
                        throw new Exception("Reordered arrow boundary states");
                    if(!AppPreferences.Load().ModelOrder.SequenceEqual(pref.ModelOrder))throw new Exception("Order was not saved");
                    Move(localUp);CheckOrder(ModelSourceKind.LocalGguf);
                    var generating=typeof(MainWindow).GetField("gen",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    using(var cancellation=new CancellationTokenSource())
                    {
                        generating.SetValue(window,cancellation);
                        typeof(MainWindow).GetMethod("UpdateModelOrderUi",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
                        if(localUp.IsEnabled||localDown.IsEnabled||apiUp.IsEnabled||apiDown.IsEnabled)throw new Exception("Arrows enabled during generation");
                        Move(apiUp);CheckOrder(ModelSourceKind.LocalGguf);
                        generating.SetValue(window,null);
                    }
                    typeof(MainWindow).GetMethod("UpdateModelOrderUi",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
                    void Click(ToggleButton button,bool value){button.IsChecked=value;button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));}
                    Click(local,true);Click(api,true);
                    if(pref.ModelSource!=ModelSourceKind.Both)throw new Exception("Both mode");
                    Click(local,false);
                    if(pref.ModelSource!=ModelSourceKind.OpenAiApi)throw new Exception("API mode");
                    Click(api,false);
                    if(local.IsChecked==true||api.IsChecked==true||
                       ((ModelExecutionPlan)typeof(MainWindow).GetMethod("ResolveModelExecutionPlan",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null)!).IsReady)
                        throw new Exception("Both ready participants can be turned off");
                    Click(local,true);Click(api,false);
                    if(pref.ModelSource!=ModelSourceKind.LocalGguf)throw new Exception("Local mode");
                    window.UpdateLayout();
                    if(api.Template.FindName("Thumb",api) is not System.Windows.Shapes.Ellipse inactiveThumb||
                        !ReferenceEquals(inactiveThumb.Fill,OrfenPalette.Get("IndicatorFillBrush666666")))throw new Exception("Inactive participation thumb must be neutral");
                    var history=Find<ToggleButton>("HistoryCheck");history.IsChecked=false;window.UpdateLayout();
                    if(history.Template.FindName("HistoryDot",history) is not System.Windows.Shapes.Ellipse dot||
                        !ReferenceEquals(dot.Fill,OrfenPalette.Get("NeutralDisabledBrush"))||
                        !ReferenceEquals(history.Foreground,OrfenPalette.Get("NeutralSecondaryBrush")))throw new Exception("History off indicator");
                    history.IsChecked=true;window.UpdateLayout();
                    if(!ReferenceEquals(dot.Fill,OrfenPalette.Get("NeutralActiveBrush"))||
                        !ReferenceEquals(history.Foreground,OrfenPalette.Get("NeutralActiveBrush")))throw new Exception("History on indicator");
                    if(Math.Abs(picker.ActualWidth-remote.ActualWidth)>1||Math.Abs(picker.ActualHeight-remote.ActualHeight)>1||!settings.IsVisible)
                        throw new Exception("Picker geometry");
                    var updateSourceUi=typeof(MainWindow).GetMethod("UpdateModelSourceUi",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    void SetApiReady(bool ready)
                    {
                        if(ready)server.ConnectCloudAsync(participantId:ModelParticipantCatalog.ApiParticipantId,model:"gpt-example",effort:null,maxTokens:0).GetAwaiter().GetResult();
                        else
                        {
                            server.DisconnectCloudAsync(ModelParticipantCatalog.ApiParticipantId).GetAwaiter().GetResult();
                            typeof(MainWindow).GetMethod("SetParticipantActive",BindingFlags.Instance|BindingFlags.NonPublic)!
                                .Invoke(window,new object[]{ModelParticipantCatalog.ApiParticipantId,false});
                        }
                        updateSourceUi.Invoke(window,null);
                    }
                    SetApiReady(false);
                    void CheckApiBorder(string resource)
                    {
                        updateSourceUi.Invoke(window,null);
                        if(!ReferenceEquals(remote.BorderBrush,OrfenPalette.Get(resource)))
                        {
                            var participant=ModelParticipantCatalog.Find(pref.Participants,ModelParticipantCatalog.ApiParticipantId);
                            bool participantReady=(bool)typeof(MainWindow).GetMethod("ParticipantReady",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,new object[]{ModelParticipantCatalog.ApiParticipantId})!;
                            throw new Exception($"API picker border does not match connection state: expected={resource}, actual={remote.BorderBrush}, runtime={server.CloudModelReference(ModelParticipantCatalog.ApiParticipantId)}, participantReady={participantReady}, saved={participant?.ModelReference}, active={participant?.IsActive}");
                        }
                    }
                    CheckApiBorder("TextBrush686868");
                    SetApiReady(true);
                    CheckApiBorder("ModelApiStandbyBorderBrush");
                    if(!ReferenceEquals(remote.Foreground,OrfenPalette.Get("ModelApiTextBrush")))throw new Exception("Connected API name color should indicate loaded source independently of chat participation");
                    Click(api,true);
                    CheckApiBorder("ModelApiBorderBrush");
                    if(!ReferenceEquals(remote.Foreground,OrfenPalette.Get("ModelApiTextBrush")))throw new Exception("API source name remains colored while participating");
                    SetApiReady(false);
                    CheckApiBorder("TextBrush686868");
                    if(!ReferenceEquals(remote.Foreground,OrfenPalette.Get("ModelMutedTextBrush")))throw new Exception("Disconnected API model text should be muted");
                    if(api.Template.FindName("Thumb",api) is not System.Windows.Shapes.Ellipse disconnectedApiDot||
                       !ReferenceEquals(disconnectedApiDot.Fill,OrfenPalette.Get("NeutralDisabledBrush"))||api.IsEnabled||api.IsChecked==true)
                        throw new Exception("Unavailable API participation must be disabled and neutral");
                    var localConnection=typeof(MainWindow).GetField("localLoadedPath",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    var localSelection=typeof(MainWindow).GetField("selectedModelPath",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    var oldSelection=localSelection.GetValue(window);string example=syntheticLocalPath;
                    localConnection.SetValue(window,example);localSelection.SetValue(window,example);updateSourceUi.Invoke(window,null);
                    if(!ReferenceEquals(picker.Foreground,OrfenPalette.Get("ModelLocalTextBrush"))||!ReferenceEquals(picker.BorderBrush,OrfenPalette.Get("ModelLocalBorderBrush")))throw new Exception("Participating local model uses its source color");
                    Click(local,false);updateSourceUi.Invoke(window,null);
                    if(!ReferenceEquals(picker.Foreground,OrfenPalette.Get("ModelLocalTextBrush"))||!ReferenceEquals(picker.BorderBrush,OrfenPalette.Get("ModelLocalStandbyBorderBrush")))throw new Exception("Loaded local model name color should remain independent from chat participation");
                    localConnection.SetValue(window,null);updateSourceUi.Invoke(window,null);
                    if(!ReferenceEquals(picker.Foreground,OrfenPalette.Get("ModelMutedTextBrush"))||!ReferenceEquals(picker.BorderBrush,OrfenPalette.Get("TextBrush686868")))throw new Exception("Unloaded local model should use muted text and a neutral border");
                    localSelection.SetValue(window,oldSelection);
                    var chatField=typeof(MainWindow).GetField("currentChat",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    var oldChat=chatField.GetValue(window);
                    string ggufKey=Path.Combine(AppContext.BaseDirectory,"synthetic-attribution.gguf");
                    var attributionChat=new ChatSession{Title="Attribution color fixture",Messages=[
                        new ChatMessage("user","user text"),
                        new ChatMessage("assistant","api reply"){ModelKey="openai:gpt-example",ModelName="gpt-example"},
                        new ChatMessage("assistant","local reply"){ModelKey=ggufKey,ModelName="Qwen"},
                        new ChatMessage("assistant","unknown reply"),
                        new ChatMessage("activity","progress"){AgentIteration=3,ModelKey="openai:gpt-example",ModelName="gpt-example"}]};
                    ChatStorage.Save(new ChatStore{CurrentChatId=attributionChat.Id,Chats=[attributionChat]});
                    chatField.SetValue(window,ChatStorage.Load().Chats.Single());
                    typeof(MainWindow).GetMethod("RenderCurrentChat",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
                    window.UpdateLayout();
                    var conversation=Find<RichTextBox>("ConversationBox");
                    var messageCards=conversation.Document.Blocks.OfType<System.Windows.Documents.BlockUIContainer>().ToArray();
                    TextBlock Author(int index)
                    {
                        var card=(Border)messageCards[index].Child;
                        var panel=(Grid)card.Child;
                        var header=(Grid)panel.Children[0];
                        return header.Children.OfType<TextBlock>().Single();
                    }
                    if(!ReferenceEquals(Author(0).Foreground,OrfenPalette.Get("ChatUserSenderBrush"))||
                       !ReferenceEquals(Author(1).Foreground,OrfenPalette.Get("ModelApiTextBrush"))||
                       !ReferenceEquals(Author(2).Foreground,OrfenPalette.Get("ModelLocalTextBrush"))||
                       !ReferenceEquals(Author(3).Foreground,OrfenPalette.Get("NeutralTextBrush")))
                        throw new Exception("Restored message author colors must follow each saved source; unknown source remains neutral");
                    var activityLabel=Author(4);
                    if(activityLabel.Inlines.Count!=2||activityLabel.Inlines.First().Foreground.ToString()!=OrfenPalette.Get("ModelApiTextBrush").ToString()||
                       activityLabel.Inlines.Last().Foreground.ToString()!=OrfenPalette.Get("NeutralSecondaryBrush").ToString())
                        throw new Exception("Agent iteration author is colored while its iteration marker stays neutral");
                    chatField.SetValue(window,oldChat);
                    typeof(MainWindow).GetMethod("RenderCurrentChat",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
                    var file=Path.Combine(AppContext.BaseDirectory,"synthetic-panel-model.gguf");
                    File.WriteAllText(file,"synthetic selection fixture");
                    try
                    {
                        LocalModelHistory.Remember(pref.LocalModelHistory,file);
                        typeof(MainWindow).GetMethod("RebuildLocalPicker",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
                        picker.SelectedIndex=2;
                        if(!string.Equals(pref.LastModelPath,file,StringComparison.OrdinalIgnoreCase))throw new Exception("History selection");
                    }
                    finally{File.Delete(file);}
                    var activityText=Find<TextBlock>("ActivityStatus");var activityDot=Find<System.Windows.Shapes.Ellipse>("ActivityStatusDot");
                    var activityBorder=Find<Border>("ActivityStatusBorder");
                    var setActivity=typeof(MainWindow).GetMethod("SetModelActivityStatus",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    void SetActivity(string source,string path,ModelActivityPhase phase,string? queuedSource=null,string? queuedPath=null)
                        =>setActivity.Invoke(window,new object?[]{source,path,phase,queuedSource,queuedPath,null,null,
                            ModelIdentity.FromPath(path).Name,queuedPath==null?null:ModelIdentity.FromPath(queuedPath).Name});
                    string savedLanguage=AppText.Language;
                    try
                    {
                        AppText.Language="ru";
                        SetActivity(ModelSourceKind.OpenAiApi,"gpt-example",ModelActivityPhase.PreparingContext,ModelSourceKind.LocalGguf,"C:\\models\\Qwen-Example.gguf");
                        if(activityText.Text!="gpt-example · Подготовка контекста · очередь Qwen-Example"||
                           !ReferenceEquals(activityDot.Fill,OrfenPalette.Get("MonitoringContextBrush"))||
                           !activityText.ToolTip!.ToString()!.Contains("gpt-example · Подготовка контекста")||
                           !activityText.ToolTip.ToString()!.Contains("Qwen-Example · Ожидает очереди"))
                            throw new Exception($"Context and queued model states must appear in the existing activity line and tooltip: status={activityText.Text}; tooltip={activityText.ToolTip}");
                        AppText.Language="en";
                        SetActivity(ModelSourceKind.OpenAiApi,"gpt-example",ModelActivityPhase.Generating);
                        if(activityText.Text!="gpt-example · Generating"||!ReferenceEquals(activityDot.Fill,OrfenPalette.Get("AgentGenerationPhaseBrush")))
                            throw new Exception("EN generation status must keep the existing generation color");
                        SetActivity(ModelSourceKind.LocalGguf,file,ModelActivityPhase.RunningTools);
                        if(!activityText.Text.EndsWith(" · Running tools",StringComparison.Ordinal)||!ReferenceEquals(activityDot.Fill,OrfenPalette.Get("DevelopmentHighlightBrush")))
                            throw new Exception("Tool execution status must use the existing development highlight");
                        SetActivity(ModelSourceKind.OpenAiApi,"gpt-example",ModelActivityPhase.Error);
                        if(!activityText.Text.EndsWith(" · Error",StringComparison.Ordinal)||!ReferenceEquals(activityDot.Fill,OrfenPalette.Get("StatusErrorBrush"))||
                           !ReferenceEquals(activityBorder.Background,OrfenPalette.Get("StatusErrorSurfaceBrush")))
                            throw new Exception("Request error status must retain the existing error surface and color");
                        var colors=new Dictionary<ModelActivityPhase,string>
                        {
                            [ModelActivityPhase.NotConnected]="NeutralDisabledBrush",[ModelActivityPhase.NotLoaded]="NeutralDisabledBrush",
                            [ModelActivityPhase.Connecting]="NeutralActiveBrush",[ModelActivityPhase.Loading]="NeutralActiveBrush",
                            [ModelActivityPhase.Disconnecting]="NeutralActiveBrush",[ModelActivityPhase.Unloading]="NeutralActiveBrush",
                            [ModelActivityPhase.Ready]="NeutralSecondaryBrush",[ModelActivityPhase.NotParticipating]="NeutralSecondaryBrush",
                            [ModelActivityPhase.Queued]="NeutralSecondaryBrush",[ModelActivityPhase.PreparingContext]="MonitoringContextBrush",
                            [ModelActivityPhase.Processing]="NeutralHeadingBrush",[ModelActivityPhase.Planning]="DevelopmentHighlightBrush",
                            [ModelActivityPhase.Thinking]="NeutralActiveBrush",[ModelActivityPhase.Generating]="AgentGenerationPhaseBrush",
                            [ModelActivityPhase.RunningTools]="DevelopmentHighlightBrush",[ModelActivityPhase.Stopping]="NeutralSecondaryBrush",
                            [ModelActivityPhase.Error]="StatusErrorBrush"
                        };
                        foreach(var (phase,brushKey) in colors)
                        {
                            SetActivity(ModelSourceKind.LocalGguf,file,phase);
                            if(!ReferenceEquals(activityDot.Fill,OrfenPalette.Get(brushKey)))throw new Exception($"Activity phase {phase} should use {brushKey}");
                        }
                    var development=(LaboratoryPanel)Find<LaboratoryPanel>("EmbeddedLaboratory");
                    AppText.Language="en";development.ApplyLanguage();
                    var copyMenuButton=(Button)development.FindName("CopyMenuButton")!;
                    var eventsButton=(Button)development.FindName("Events")!;
                    var summaryActions=(StackPanel)development.FindName("SummaryActions")!;
                    var copyMenu=copyMenuButton.ContextMenu;
                    if(!summaryActions.Children.Contains(copyMenuButton)||copyMenuButton.Width!=eventsButton.Width||
                       copyMenuButton.Height!=eventsButton.Height||copyMenu?.Items.Count!=4||copyMenuButton.Content?.ToString()!="Copy")
                        throw new Exception("Copy menu should be beside Events at the same size and retain all four copy actions");
                    copyMenuButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    if(copyMenu?.IsOpen!=true)throw new Exception("Copy button should still open its existing menu from the main task panel");
                    copyMenu.IsOpen=false;
                    var taskTitle=(TextBlock)development.FindName("TaskTitle")!;
                    if(development.FindName("StartedText") is not null)
                        throw new Exception("The task summary should not expose the removed start-time field");
                    var beginTask=typeof(LaboratoryPanel).GetMethod("BeginTask",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    var laboratory=(LaboratoryAgent)typeof(MainWindow).GetField("laboratory",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(window)!;
                    var feedPanel=new LaboratoryPanel();feedPanel.Initialize(laboratory);
                    string multilineTask="First line of the task\r\nSecond line with details\nThird line.";var groupedTask=Guid.NewGuid();
                    beginTask.Invoke(feedPanel,new object?[]{multilineTask,groupedTask});
                    var feedTitle=(TextBlock)feedPanel.FindName("TaskTitle")!;
                    if(feedTitle.TextWrapping!=TextWrapping.NoWrap||feedTitle.TextTrimming!=TextTrimming.CharacterEllipsis||feedTitle.Text.Contains('\n')||feedTitle.Text.Contains('\r')||
                       feedTitle.ToolTip?.ToString()!=multilineTask||feedTitle.Text!="First line of the task Second line with details Third line.")
                        throw new Exception("Task title should show a single-line normalized summary and retain the original text in its tooltip");
                    var feedWorkspace=laboratory.Workspace;var requestOne=Guid.NewGuid();var requestTwo=Guid.NewGuid();var requestThree=Guid.NewGuid();
                    feedWorkspace.RecordOperation(new LaboratoryOperation{RequestId=requestOne,TaskGroupId=groupedTask,ParticipantId="writer",ModelSource=ModelSourceKind.LocalGguf,Actor="Orfen",ModelName="writer-model",ModelKey="writer.gguf",Tool="write_file",Status="Succeeded",Target="first.txt",DiagnosticStage="tool_execution_result"});
                    var flowField=typeof(LaboratoryPanel).GetField("flow",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    var filesField=typeof(LaboratoryPanel).GetField("files",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    var issuesField=typeof(LaboratoryPanel).GetField("issues",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    int Count(FieldInfo field)=>((System.Collections.ICollection)field.GetValue(feedPanel)!).Count;
                    if(Count(flowField)!=1)throw new Exception("First participant action should appear in the shared task feed");
                    feedWorkspace.RecordOperation(new LaboratoryOperation{RequestId=requestTwo,TaskGroupId=groupedTask,ParticipantId="reviewer",ModelSource=ModelSourceKind.OpenAiApi,Actor="Orfen",ModelName="review-model",ModelKey="openai:review-model",Tool="read_file",Status="Failed",IsError=true,Target="first.txt",DiagnosticStage="tool_execution_result"});
                    if(Count(flowField)!=2||Count(filesField)!=1||Count(issuesField)!=1)
                        throw new Exception("A participant handoff must append activity and issues while keeping the files tab aggregated by path");
                    feedWorkspace.RecordOperation(new LaboratoryOperation{RequestId=requestThree,TaskGroupId=groupedTask,ParticipantId="local-reviewer-2",ModelSource=ModelSourceKind.LocalGguf,Actor="Orfen",ModelName="review-model-2",ModelKey="second.gguf",Tool="read_file",Status="Succeeded",Target="second.txt",DiagnosticStage="tool_execution_result"});
                    typeof(LaboratoryPanel).GetMethod("Refresh",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(feedPanel,new object[]{false});
                    if(Count(flowField)!=3||Count(filesField)!=2||Count(issuesField)!=1)
                        throw new Exception("Refreshing the unified task feed must not duplicate operations and must retain multiple same-source participants");
                    var feedRows=((System.Collections.IEnumerable)flowField.GetValue(feedPanel)!).Cast<object>().ToArray();
                    object RowProperty(object row,string property)=>row.GetType().GetProperty(property)!.GetValue(row)!;
                    if(RowProperty(feedRows[0],"Attribution").ToString()!="writer-model"||
                       !ReferenceEquals(RowProperty(feedRows[0],"AttributionBrush"),OrfenPalette.Get("ModelLocalTextBrush"))||
                       RowProperty(feedRows[1],"Attribution").ToString()!="review-model"||
                       !ReferenceEquals(RowProperty(feedRows[1],"AttributionBrush"),OrfenPalette.Get("ModelApiTextBrush"))||
                       !RowProperty(feedRows[2],"AttributionToolTip").ToString()!.Contains("local-reviewer-2",StringComparison.Ordinal))
                        throw new Exception("Task feed attribution should use model identity, participant identity and source colors");
                    var reopenedFeed=new LaboratoryPanel();reopenedFeed.Initialize(laboratory);
                    var reopenedFlow=(System.Collections.ICollection)typeof(LaboratoryPanel).GetField("flow",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(reopenedFeed)!;
                    if(reopenedFlow.Count!=3)
                        throw new Exception("A reopened development panel should restore the complete latest shared task group from workspace operations");
                    var taskModel=(TextBlock)development.FindName("TaskModel")!;
                    var taskClock=(TextBlock)development.FindName("Clock")!;
                    var taskPhase=(TextBlock)development.FindName("Phase")!;
                    var taskDot=development.FindName("TaskPhaseDot") as System.Windows.Shapes.Ellipse;
                    var nextPrefix=(TextBlock)development.FindName("NextPrefixText")!;
                    var nextModel=(TextBlock)development.FindName("NextModelText")!;
                    var step=(TextBlock)development.FindName("StepText")!;
                    AppText.Language="en";development.ApplyLanguage();
                    typeof(LaboratoryPanel).GetMethod("SetModelLoaded",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(development,new object[]{false});
                    if(taskPhase.Text!="Model not loaded"||taskDot is not null||
                       !ReferenceEquals(taskPhase.Foreground,OrfenPalette.Get("NeutralDisabledBrush")))
                        throw new Exception("Missing model should show a disabled phase label without a colored dot");
                    typeof(LaboratoryPanel).GetMethod("SetModelLoaded",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(development,new object[]{true});
                    if(taskPhase.Text!="Waiting for task"||taskDot is not null||
                       !ReferenceEquals(taskPhase.Foreground,OrfenPalette.Get("NeutralSecondaryBrush")))
                        throw new Exception("Idle task panel should show the loaded-model waiting label without a colored dot");
                    beginTask.Invoke(development,new object?[]{"Task panel fixture",Guid.NewGuid()});
                    SetActivity(ModelSourceKind.OpenAiApi,"gpt-example",ModelActivityPhase.Processing,ModelSourceKind.LocalGguf,file);
                    if(taskTitle.Text!="Task panel fixture"||taskModel.Text!="gpt-example"||
                       !ReferenceEquals(taskModel.Foreground,OrfenPalette.Get("ModelApiTextBrush"))||taskPhase.Text!="Processing"||
                       taskDot is not null||!ReferenceEquals(taskPhase.Foreground,OrfenPalette.Get("NeutralHeadingBrush"))||nextPrefix.Text!="Next →"||
                       nextModel.Text!="synthetic-panel-model"||!ReferenceEquals(nextModel.Foreground,OrfenPalette.Get("ModelLocalTextBrush"))||
                       step.Visibility!=Visibility.Collapsed||taskClock.Text!="—")
                        throw new Exception("API-to-GGUF task summary should separate current model, phase, next participant and timer");
                    SetActivity(ModelSourceKind.LocalGguf,file,ModelActivityPhase.Generating);
                    if(taskModel.Text!="synthetic-panel-model"||!ReferenceEquals(taskModel.Foreground,OrfenPalette.Get("ModelLocalTextBrush"))||
                       taskPhase.Text!="Generating"||taskDot is not null||!ReferenceEquals(taskPhase.Foreground,OrfenPalette.Get("AgentGenerationPhaseBrush"))||
                       nextPrefix.Visibility!=Visibility.Collapsed||step.Text!="Step —")
                        throw new Exception("GGUF generation without a queued participant should show the model source and step placeholder");
                    SetActivity(ModelSourceKind.LocalGguf,file,ModelActivityPhase.RunningTools,ModelSourceKind.OpenAiApi,"gpt-example");
                    if(taskModel.Text!="synthetic-panel-model"||nextModel.Text!="gpt-example"||
                       !ReferenceEquals(nextModel.Foreground,OrfenPalette.Get("ModelApiTextBrush"))||taskPhase.Text!="Running tools")
                        throw new Exception("GGUF-to-API task summary should color the queued API model independently");
                    SetActivity(ModelSourceKind.LocalGguf,file,ModelActivityPhase.Generating);
                    var metricType=typeof(MainWindow).Assembly.GetType("Orfen.TaskMetrics")!;
                    Type MetricList(string item)=>typeof(List<>).MakeGenericType(typeof(MainWindow).Assembly.GetType("Orfen."+item)!);
                    object EmptyMetrics(string item)=>Activator.CreateInstance(MetricList(item))!;
                    object MakeMetrics(string status,double duration,long currentStep)
                    {
                        var value=metricType.GetConstructors(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Single(x=>x.GetParameters().Length==14).Invoke(new object?[]{
                            Guid.NewGuid(),Guid.NewGuid(),"synthetic-panel-model",32768,DateTimeOffset.Now.AddMinutes(-1),duration,status,false,
                            EmptyMetrics("ModelMetric"),EmptyMetrics("ToolMetric"),EmptyMetrics("TimeMetric"),EmptyMetrics("ResourcePoint"),0,0L});
                        metricType.GetProperty("CurrentStep")!.SetValue(value,currentStep);
                        return value;
                    }
                    var metric=MakeMetrics("completed",154000d,2);
                    typeof(LaboratoryPanel).GetMethod("UpdateMetrics",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(development,new[]{metric});
                    if(!taskTitle.Text.Equals("Task panel fixture",StringComparison.Ordinal)||
                       taskClock.Text!="00:02:34"||
                       taskPhase.Text!="Cycle finished"||taskDot is not null||!ReferenceEquals(taskPhase.Foreground,OrfenPalette.Get("StatusSuccessBrush"))||
                       step.Text!="Step 2"||nextPrefix.Visibility!=Visibility.Collapsed)
                        throw new Exception("Completed task summary should freeze duration, keep the chat title and clear queued participants");
                    typeof(LaboratoryPanel).GetMethod("UpdateMetrics",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(development,new[]{MakeMetrics("cancelled",154000d,2)});
                    if(taskPhase.Text!="Cancelled"||taskDot is not null||!ReferenceEquals(taskPhase.Foreground,OrfenPalette.Get("NeutralSecondaryBrush")))
                        throw new Exception("Cancelled task should use the existing neutral stop color");
                    SetActivity(ModelSourceKind.OpenAiApi,"gpt-example",ModelActivityPhase.Error);
                    if(taskPhase.Text!="Error"||taskDot is not null||!ReferenceEquals(taskPhase.Foreground,OrfenPalette.Get("StatusErrorBrush")))
                        throw new Exception("Task panel should preserve the existing error color");
                    SetActivity(ModelSourceKind.LocalGguf,file,ModelActivityPhase.PreparingContext);
                    if(taskClock.Text!="—"||step.Text!="Step —"||taskPhase.Text!="Preparing context")
                        throw new Exception("A new model turn should clear prior timing and step values");
                    string longChat="Long task title "+new string('x',100),longModel=new string('q',100);
                    var responsive=new LaboratoryPanel();
                    var setChatTitle=typeof(LaboratoryPanel).GetMethod("SetCurrentChatTitle",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    var setModelActivity=typeof(LaboratoryPanel).GetMethod("SetModelActivity",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    setChatTitle.Invoke(responsive,new object?[]{longChat,Guid.NewGuid(),true});
                    setModelActivity.Invoke(responsive,new object?[]{ModelSourceKind.OpenAiApi,"openai:"+longModel,ModelActivityPhase.Processing,"NeutralHeadingBrush",ModelSourceKind.LocalGguf,Path.Combine(AppContext.BaseDirectory,longModel+".gguf")});
                    var responsiveTitle=(TextBlock)responsive.FindName("TaskTitle")!;
                    var responsiveTitleField=(Border)responsive.FindName("TaskTitleField")!;
                    var responsiveModel=(TextBlock)responsive.FindName("TaskModel")!;var responsiveClock=(TextBlock)responsive.FindName("Clock")!;
                    var responsivePhase=(TextBlock)responsive.FindName("Phase")!;var responsiveNext=(TextBlock)responsive.FindName("NextModelText")!;
                    var fields=new[]{"TaskTitleField","TaskModelField","ClockField","PhaseField","RunInfoField"}
                        .Select(name=>(Border)responsive.FindName(name)!).ToArray();
                    var leftFields=new[]{fields[1],fields[3]};var rightFields=new[]{fields[2],fields[4]};
                    if(fields.Any(field=>field.Background.ToString()!=OrfenPalette.Get("SurfaceBrush171720").ToString()||
                        field.BorderThickness!=new Thickness(0)||field.CornerRadius!=new CornerRadius(4)||field.Padding!=new Thickness(10,5,10,5)))
                        throw new Exception("Task summary values should use the shared quiet local field surface and 10×5 DIP padding");
                    void CaptureSummary(string name,double width)
                    {
                        var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(responsive);
                        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(width*dpi.DpiScaleX),
                            (int)Math.Ceiling(responsive.ActualHeight*dpi.DpiScaleY),96*dpi.DpiScaleX,96*dpi.DpiScaleY,
                            System.Windows.Media.PixelFormats.Pbgra32);
                        bitmap.Render(responsive);
                        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
                        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                        using var stream=File.Create(Path.Combine(AppContext.BaseDirectory,name));encoder.Save(stream);
                    }
                    void LayoutResponsive(double width)
                    {
                        responsive.Measure(new Size(width,800));responsive.Arrange(new Rect(0,0,width,responsive.DesiredSize.Height));responsive.UpdateLayout();
                    }
                    string layoutReport=Path.Combine(AppContext.BaseDirectory,"task-summary-layout.txt");
                    File.WriteAllText(layoutReport,"Width (DIP) | DetailsBorder height (DIP)\n");
                    AppText.Language="ru";responsive.ApplyLanguage();
                    typeof(LaboratoryPanel).GetMethod("SetModelLoaded",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(responsive,new object[]{false});
                    LayoutResponsive(360);CaptureSummary("task-summary-model-not-loaded-ru.png",360);
                    typeof(LaboratoryPanel).GetMethod("SetModelLoaded",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(responsive,new object[]{true});
                    LayoutResponsive(360);CaptureSummary("task-summary-waiting-ru.png",360);
                    AppText.Language="en";responsive.ApplyLanguage();
                    setChatTitle.Invoke(responsive,new object?[]{longChat,Guid.NewGuid(),true});
                    setModelActivity.Invoke(responsive,new object?[]{ModelSourceKind.OpenAiApi,"openai:"+longModel,ModelActivityPhase.Processing,"NeutralHeadingBrush",ModelSourceKind.LocalGguf,Path.Combine(AppContext.BaseDirectory,longModel+".gguf")});
                    if(responsiveTitle.TextTrimming!=TextTrimming.CharacterEllipsis||responsiveModel.TextTrimming!=TextTrimming.CharacterEllipsis||
                       responsiveNext.TextTrimming!=TextTrimming.CharacterEllipsis||responsiveTitle.ToolTip?.ToString()!=longChat||responsiveNext.ToolTip?.ToString()!=longModel)
                        throw new Exception("Long task and model names should trim visually while retaining full tooltips");
                    if(responsive.FindName("StartedText") is not null||responsive.FindName("StartedField") is not null)
                        throw new Exception("The task summary should not expose the removed start-time field");
                    foreach(double width in new[]{280d,360d,520d})
                    {
                        LayoutResponsive(width);
                        File.AppendAllText(layoutReport,$"{width:0} | {((FrameworkElement)responsive.FindName("DetailsBorder")!).ActualHeight:0.0}\n");
                        Rect Bounds(FrameworkElement element)=>new(element.TranslatePoint(new Point(),responsive),element.RenderSize);
                        if(Bounds(responsiveTitleField).Width<=Bounds(responsiveModel).Width||Bounds(responsiveModel).IntersectsWith(Bounds(responsiveClock))||
                           Bounds(responsivePhase).IntersectsWith(Bounds(responsiveNext))||responsiveClock.ActualWidth<80)
                            throw new Exception($"Task summary fields overlap or the timer is clipped at panel width {width}");
                        double rightX=Bounds(rightFields[0]).X,rightWidth=Bounds(rightFields[0]).Width;
                        if(rightFields.Skip(1).Any(field=>Math.Abs(Bounds(field).X-rightX)>0.5||Math.Abs(Bounds(field).Width-rightWidth)>0.5)||
                           leftFields.Skip(1).Any(field=>Math.Abs(Bounds(field).Width-Bounds(leftFields[0]).Width)>0.5)||
                           leftFields.Any(field=>Math.Abs((Bounds(field).Right+Bounds(rightFields[0]).Left)/2-Bounds(rightFields[0]).Left)>3.5))
                            throw new Exception($"Shared summary columns or consistent center gutter failed at panel width {width}");
                        if(rightFields.Any(field=>Bounds(field).Right-Bounds((FrameworkElement)field.Child).Right<8))
                            throw new Exception($"Right values should retain a visible inset from the panel edge at width {width}");
                        CaptureSummary($"task-summary-{(int)width}.png",width);
                    }
                    setModelActivity.Invoke(responsive,new object?[]{ModelSourceKind.LocalGguf,file,ModelActivityPhase.Generating,"AgentGenerationPhaseBrush",null,null});
                    LayoutResponsive(360);CaptureSummary("task-summary-generating-gguf-en.png",360);
                    setModelActivity.Invoke(responsive,new object?[]{ModelSourceKind.LocalGguf,file,ModelActivityPhase.RunningTools,"DevelopmentHighlightBrush",ModelSourceKind.OpenAiApi,"openai:gpt-example"});
                    LayoutResponsive(360);CaptureSummary("task-summary-tools-gguf-api-en.png",360);
                    setModelActivity.Invoke(responsive,new object?[]{ModelSourceKind.OpenAiApi,"openai:gpt-example",ModelActivityPhase.Processing,"NeutralHeadingBrush",ModelSourceKind.LocalGguf,file});
                    LayoutResponsive(360);CaptureSummary("task-summary-api-gguf-en.png",360);
                    typeof(LaboratoryPanel).GetMethod("UpdateMetrics",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(responsive,new[]{MakeMetrics("completed",154000d,2)});
                    LayoutResponsive(360);CaptureSummary("task-summary-completed-en.png",360);
                    setModelActivity.Invoke(responsive,new object?[]{ModelSourceKind.OpenAiApi,"openai:gpt-example",ModelActivityPhase.Error,"StatusErrorBrush",null,null});
                    LayoutResponsive(360);CaptureSummary("task-summary-error-en.png",360);
                    AppText.Language="ru";responsive.ApplyLanguage();
                    setModelActivity.Invoke(responsive,new object?[]{ModelSourceKind.OpenAiApi,"openai:gpt-example",ModelActivityPhase.Planning,"DevelopmentHighlightBrush",ModelSourceKind.LocalGguf,file});
                    LayoutResponsive(360);CaptureSummary("task-summary-planning-ru.png",360);
                    AppText.Language="en";responsive.ApplyLanguage();
                    typeof(LaboratoryPanel).GetMethod("SetCompact",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(responsive,new object[]{true});
                    LayoutResponsive(360);
                    if(((FrameworkElement)responsive.FindName("SummaryTop")!).Visibility!=Visibility.Collapsed||
                       ((FrameworkElement)responsive.FindName("ModelSummary")!).Visibility!=Visibility.Visible||
                       ((FrameworkElement)responsive.FindName("PhaseSummary")!).Visibility!=Visibility.Visible)
                        throw new Exception("Compact task summary should retain model, timer, phase and right-side status");
                    File.AppendAllText(layoutReport,$"Compact 360 | {((FrameworkElement)responsive.FindName("DetailsBorder")!).ActualHeight:0.0}\n");
                    CaptureSummary("task-summary-compact-360.png",360);
                    AppText.Language="ru";development.ApplyLanguage();
                    if(copyMenuButton.Content?.ToString()!="Копировать")throw new Exception("Copy menu button should localize with the development panel");
                    SetActivity(ModelSourceKind.OpenAiApi,"gpt-example",ModelActivityPhase.Planning,ModelSourceKind.LocalGguf,file);
                    if(taskPhase.Text!="Планирование"||nextPrefix.Text!="Далее →"||
                       !ReferenceEquals(taskModel.Foreground,OrfenPalette.Get("ModelApiTextBrush"))||
                       !ReferenceEquals(nextModel.Foreground,OrfenPalette.Get("ModelLocalTextBrush")))
                        throw new Exception("Russian task summary should localize labels and preserve per-source model colors");
                    AppText.Language=savedLanguage;development.ApplyLanguage();
                    }
                    finally{AppText.Language=savedLanguage;typeof(MainWindow).GetMethod("SetActivityStatus",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,new object?[]{AppText.StatusNoModel});}
                    File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"model-panel-ui-result.txt"),"PASS: modes, guard, picker geometry, local history selection, order, persistence, generation lock");
                    result=0;
                }
                catch(Exception error){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"model-panel-ui-error.txt"),error.ToString());}
                finally{window.Close();}
            }));
            window.Closed+=(_,_)=>{app.Shutdown();Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);};
            window.Show();Dispatcher.Run();
        });
        try
        {
            thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
            if(result!=0)return result;
            return 0;
        }
        finally{Environment.SetEnvironmentVariable("OPENAI_API_KEY",previousApiKey);}
    }
}
