using System.Collections;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Orfen;

internal static class ParticipantUiCheck
{
    sealed class DelayedApiModelsHandler(bool fail=false):HttpMessageHandler
    {
        readonly TaskCompletionSource<bool> requestStarted=new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly TaskCompletionSource<bool> responseGate=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task RequestStarted=>requestStarted.Task;
        internal int RequestCount=>Volatile.Read(ref requestCount);
        int requestCount;
        internal void Release()=>responseGate.TrySetResult(true);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(request.Method!=HttpMethod.Get||request.RequestUri?.AbsolutePath!="/v1/models")throw new HttpRequestException("Unexpected synthetic API catalog request.");
            Interlocked.Increment(ref requestCount);requestStarted.TrySetResult(true);
            await responseGate.Task.WaitAsync(token);
            if(fail)return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable){Content=new StringContent("synthetic catalog error")};
            var data=Enumerable.Range(0,64).Select(i=>new{id=$"gpt-synthetic-{i:D2}"}).Append(new{id="gpt-synthetic-shared"});
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(System.Text.Json.JsonSerializer.Serialize(new{data}),Encoding.UTF8,"application/json")};
        }
    }

    internal static int CaptureHeader(string output)
    {
        if(!OrfenData.IsPortable||!Path.GetFullPath(AppContext.BaseDirectory).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Temporary portable output required.");
        int result=1;
        var thread=new Thread(()=>
        {
            var app=new Orfen.App();app.InitializeComponent();app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            var window=new MainWindow{Title="Orfen · participant header preview",WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,Width=1320,Height=760,ShowInTaskbar=false};
            window.ContentRendered+=(_,_)=>window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>
            {
                try
                {
                    var root=(FrameworkElement)window.FindName("ShellRoot")!;window.UpdateLayout();
                    var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(root);
                    var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth*dpi.DpiScaleX),
                        (int)Math.Ceiling(root.ActualHeight*dpi.DpiScaleY),96*dpi.DpiScaleX,96*dpi.DpiScaleY,System.Windows.Media.PixelFormats.Pbgra32);
                    bitmap.Render(root);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using var stream=File.Create(output);encoder.Save(stream);result=0;
                }
                catch(Exception error){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"participant-ui-error.txt"),error.ToString());}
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
        int result=1;string? previousApiKey=Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        Environment.SetEnvironmentVariable("OPENAI_API_KEY","participant-ui-synthetic-key");
        var thread=new Thread(()=>
        {
            var app=new Orfen.App();app.InitializeComponent();app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            var window=new MainWindow{Title="Orfen · isolated participant UI check",WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,Width=1440,Height=900,ShowInTaskbar=false};
            window.ContentRendered+=(_,_)=>window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(async()=>
            {
                try
                {
                    T Find<T>(string name) where T:class=>window.FindName(name) as T??throw new Exception("Missing "+name);
                    object Field(string name)=>typeof(MainWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(window)??throw new Exception("Missing field "+name);
                    object? Read(string name)=>typeof(MainWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(window);
                    void Set(string name,object? value)=>typeof(MainWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(window,value);
                    object Invoke(string name,params object?[] values)=>typeof(MainWindow).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,values)??new object();
                    var preferences=(AppPreferences)Field("appPreferences");var server=(HybridModelEngine)Field("server");
                    var catalogHandler=new DelayedApiModelsHandler();
                    server.UseDiagnosticCloudClient(new HttpClient(catalogHandler));
                    const string localPath="C:\\synthetic-participant-ui.gguf";
                    var cloudIds=new[]{ModelParticipantCatalog.ApiParticipantId,"openai-api:ui-two","openai-api:ui-three"};
                    var sharedModel="gpt-synthetic-shared";
                    ModelParticipantSettings CloudParticipant(int index)=>new(){ParticipantId=cloudIds[index],SourceKind=ModelSourceKind.OpenAiApi,
                        ModelReference="openai:"+sharedModel,OpenAiProfile=new(){MaxTokens=111+index},DisplayNameOverride=index==1?"Luna":"Lira"};
                    var local=new ModelParticipantSettings{ParticipantId=ModelParticipantCatalog.LocalParticipantId,SourceKind=ModelSourceKind.LocalGguf,ModelReference=localPath,DisplayNameOverride="Local"};
                    preferences.RetiredParticipantIds=[];
                    preferences.Participants=[CloudParticipant(0),local];
                    Set("selectedApiParticipantId",cloudIds[0]);Set("selectedModelPath",localPath);Set("localLoadedPath",localPath);
                    server.UseDiagnosticClient(new HttpClient(),32768,localPath);
                    foreach(var id in cloudIds)await server.ConnectCloudAsync(id,sharedModel,"low",100);

                    var add=Find<Button>("AddApiParticipantButton");var host=Find<StackPanel>("ParticipantRowsHost");var localToggle=Find<ToggleButton>("LocalParticipation");
                    var setActive=typeof(MainWindow).GetMethod("SetParticipantActive",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    var ready=typeof(MainWindow).GetMethod("ParticipantReady",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    var rows=(IDictionary)Field("apiParticipantRows");
                    for(int cloudCount=1;cloudCount<=3;cloudCount++)
                    {
                        preferences.Participants=[CloudParticipant(0),local];
                        for(int i=1;i<cloudCount;i++)preferences.Participants.Add(CloudParticipant(i));
                        setActive.Invoke(window,new object[]{ModelParticipantCatalog.LocalParticipantId,true});
                        for(int i=0;i<cloudCount;i++)setActive.Invoke(window,new object[]{cloudIds[i],true});
                        Invoke("UpdateModelSourceUi");window.UpdateLayout();
                        Check(host.Children.Count==cloudCount+1,$"Expected GGUF plus {cloudCount} cloud rows");
                        for(int position=0;position<preferences.Participants.Count;position++)
                        {
                            string actual=ReferenceEquals(host.Children[position],Find<Grid>("LocalParticipantRow"))?ModelParticipantCatalog.LocalParticipantId:
                                (string?)((FrameworkElement)host.Children[position]).Tag??"";
                            Check(actual==preferences.Participants[position].ParticipantId,$"Visual participant order must match saved order at {position}: UI={actual}, settings={preferences.Participants[position].ParticipantId}");
                        }
                        for(int i=0;i<cloudCount;i++)
                        {
                            var row=rows[cloudIds[i]]??throw new Exception("Missing cloud row "+cloudIds[i]);
                            var root=(Grid)Get(row,"Root");var model=(ComboBox)Get(row,"Model");var switcher=(ToggleButton)Get(row,"Participation");
                            var remove=(Button)Get(row,"Remove");var label=(TextBlock)Get(row,"Label");var power=(Button)Get(row,"Power");
                            int rowIndex=preferences.Participants.FindIndex(x=>x.ParticipantId==cloudIds[i]);
                            Check(rowIndex>=0&&ReferenceEquals(host.Children[rowIndex],root),$"Visual participant order must match saved order for {cloudIds[i]}");
                            Check((string?)model.SelectedItem==sharedModel,$"Cloud participant {i+1} did not retain the shared model");
                            string pickerText=ModelPickerPresentation.GetDisplayText(model);
                            Check(pickerText.Contains("gpt-synthetic-shared",StringComparison.Ordinal)&&pickerText.Contains(i==1?"Luna":"Lira",StringComparison.Ordinal),
                                "The closed API picker must show the resolved participant name and actual model without changing its selected model item.");
                            Check((bool)ready.Invoke(window,new object[]{cloudIds[i]})!,"Synthetic cloud runtime should be ready");
                            Check(switcher.IsEnabled&&switcher.IsChecked==true,"Ready participant participation state");
                            Check(remove.Visibility==(cloudIds[i]==ModelParticipantCatalog.ApiParticipantId?Visibility.Collapsed:Visibility.Visible),"Only additional API participants can be removed");
                            Check(remove.Foreground is SolidColorBrush removeBrush&&removeBrush.Color==Color.FromRgb(255,255,255),"The additional participant removal mark must use neutral white");
                            Check(label.Text== (i==1?"Luna":i==2?"Lira (2)":"Lira"),"The top participant row must show the same unique display name used by chat and settings.");
                            Check(power.Content?.ToString()==AppText.Pick("Отключить","Disconnect"),"Ready state must be visible on the participant power action");
                            Check(root.ColumnDefinitions.Count==4&&Find<Grid>("LocalParticipantRow").ColumnDefinitions.Count==4,"GGUF and API rows must reserve identical columns");
                            Check(Math.Abs(root.ColumnDefinitions[0].ActualWidth-Find<Grid>("LocalParticipantRow").ColumnDefinitions[0].ActualWidth)<1.1,"Participant identity columns must align");
                            Check(Math.Abs(root.ColumnDefinitions[3].ActualWidth-Find<Grid>("LocalParticipantRow").ColumnDefinitions[3].ActualWidth)<1.1,"Delete slot must be reserved consistently for GGUF and API");
                            Check(Math.Abs(model.ActualWidth-Find<ComboBox>("ModelSelectionPanel").ActualWidth)<1.1,"GGUF and API model pickers must have equal width");
                            Check(Math.Abs(power.ActualWidth-Find<Button>("LoadButton").ActualWidth)<1.1,"GGUF and API power buttons must have equal width");
                            Check(Math.Abs(switcher.ActualWidth-localToggle.ActualWidth)<1.1,"GGUF and API participation switches must have equal width");
                            Check(Math.Abs(((Button)Get(row,"Up")).ActualHeight-Find<Button>("LocalUpButton").ActualHeight)<1.1&&Math.Abs(((Button)Get(row,"Down")).ActualHeight-Find<Button>("LocalDownButton").ActualHeight)<1.1,"GGUF and API queue arrows must have equal hit-box height");
                        }
                        Check((bool)ready.Invoke(window,new object[]{ModelParticipantCatalog.LocalParticipantId})!,"GGUF remains ready beside cloud participants");
                        string localPickerText=ModelPickerPresentation.GetDisplayText(Find<ComboBox>("ModelSelectionPanel"));
                        Check(localPickerText.Contains("Local",StringComparison.Ordinal)&&localPickerText.Contains("synthetic-participant-ui",StringComparison.Ordinal),
                            "The GGUF picker must show its participant name and the actual model name.");
                        if(cloudCount==3)
                        {
                            var sameModelLabels=cloudIds.Select(id=>ModelPickerPresentation.GetDisplayText((ComboBox)Get(rows[id]! ,"Model"))).ToArray();
                            Check(sameModelLabels.Distinct(StringComparer.OrdinalIgnoreCase).Count()==3,
                                "Equal custom participant names must remain distinguishable in the main selector.");
                        }
                    }

                    var localRow=Find<Grid>("LocalParticipantRow");
                    var localSwitchPoint=localToggle.TransformToAncestor(localRow).Transform(new Point(0,0));
                    foreach(var id in cloudIds)
                    {
                        var row=rows[id]!;var root=(Grid)Get(row,"Root");var switcher=(ToggleButton)Get(row,"Participation");
                        var point=switcher.TransformToAncestor(root).Transform(new Point(0,0));
                        Check(Math.Abs(point.X-localSwitchPoint.X)<1.1&&Math.Abs(point.Y-localSwitchPoint.Y)<1.1,"Participation switch positions must match across rows");
                        Check(Math.Abs(((Button)Get(row,"Up")).ActualWidth-Find<Button>("LocalUpButton").ActualWidth)<1.1&&Math.Abs(((Button)Get(row,"Down")).ActualWidth-Find<Button>("LocalDownButton").ActualWidth)<1.1,"GGUF and API queue arrows must have equal width");
                    }
                    var originalLanguage=AppText.Language;
                    try
                    {
                        foreach(var language in new[]{"ru","en"})
                        foreach(var width in new[]{1280d,1600d})
                        {
                            AppText.Language=language;window.Width=width;Invoke("UpdateModelSourceUi");window.UpdateLayout();
                            foreach(var id in cloudIds)
                            {
                                var row=rows[id]!;var root=(Grid)Get(row,"Root");var model=(ComboBox)Get(row,"Model");
                                Check(Math.Abs(model.ActualWidth-Find<ComboBox>("ModelSelectionPanel").ActualWidth)<1.1,"GGUF/API picker widths must remain aligned after resize and localization");
                                string expectedName=Array.IndexOf(cloudIds,id) switch{1=>"Luna",2=>"Lira (2)",_=>"Lira"};
                                Check(((TextBlock)Get(row,"Label")).Text==expectedName,"Participant display names must remain readable in RU/EN layouts");
                                Check(root.ActualWidth>0,"Participant row must remain laid out at resized width");
                            }
                        }
                    }
                    finally{AppText.Language=originalLanguage;window.Width=1440;Invoke("UpdateModelSourceUi");window.UpdateLayout();}

                    int participantCountBeforeAdd=preferences.Participants.Count;
                    add.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));window.UpdateLayout();
                    var addedParticipant=preferences.Participants.Last();
                    Check(preferences.Participants.Count==participantCountBeforeAdd+1&&addedParticipant.SourceKind==ModelSourceKind.OpenAiApi,
                        "Add API action must append a cloud participant");
                    Check(!preferences.RetiredParticipantIds.Contains(addedParticipant.ParticipantId,StringComparer.OrdinalIgnoreCase),
                        "A newly added participant must receive an available stable ID");
                    Check(rows.Contains(addedParticipant.ParticipantId)&&((Button)Get(rows[addedParticipant.ParticipantId]! ,"Remove")).Visibility==Visibility.Visible,
                        "A newly added API row must expose its reserved removal action");
                    Check(preferences.RemoveOpenAiParticipant(addedParticipant.ParticipantId),"The added API participant must be removable through the participant store");
                    Invoke("UpdateModelSourceUi");window.UpdateLayout();
                    Check(!rows.Contains(addedParticipant.ParticipantId)&&preferences.RetiredParticipantIds.Contains(addedParticipant.ParticipantId,StringComparer.OrdinalIgnoreCase),
                        "Removed participant IDs must retire and disappear from the visible row collection");

                    var secondRoot=(Grid)Get(rows[cloudIds[1]]!,"Root");
                    secondRoot.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent});
                    Invoke("ModelSettings_Click",Find<Button>("ModelSettingsButton"),new RoutedEventArgs());window.UpdateLayout();
                    Check((string?)Field("settingsApiParticipantId")==cloudIds[1],"Existing main settings button must open the selected cloud participant profile");
                    var settingsTabs=((Grid)Find<Border>("ChatAreaBorder").Child).Children.OfType<TabControl>().First();
                    Check(settingsTabs.Items.OfType<TabItem>().Last().Header?.ToString()?.Contains("API 2",StringComparison.Ordinal)==true,"Selected participant must be identified in the existing settings tab");
                    var localPanel=(ControlPanelView)Field("localSettingsPanel");
                    settingsTabs.SelectedIndex=0;window.UpdateLayout();
                    var interactionTab=FindVisualChildren<TabItem>(settingsTabs).FirstOrDefault(item=>item.Header?.ToString()==AppText.Pick("Взаимодействие","Interaction"));
                    Check(interactionTab!=null,"Participant names must be available on the existing Interaction tab.");
                    ((TabControl)interactionTab!.Parent).SelectedItem=interactionTab;window.UpdateLayout();
                    var nameEditor=FindVisualChildren<TextBox>(settingsTabs).SingleOrDefault(box=>string.Equals(box.Tag as string,cloudIds[0],StringComparison.OrdinalIgnoreCase));
                    Check(nameEditor!=null&&nameEditor.Text=="Lira"&&nameEditor.IsEnabled,"Interaction settings must expose the saved participant name override.");
                    nameEditor!.Focus();Keyboard.Focus(nameEditor);nameEditor.Text="Nora draft";nameEditor.Select(2,3);
                    var sameParticipantSnapshot=(IReadOnlyList<InteractionParticipantPanelInfo>)Invoke("ReadInteractionParticipants");
                    for(int refresh=0;refresh<5;refresh++)Invoke("RefreshInteractionParticipants");
                    window.UpdateLayout();
                    Check(ReferenceEquals(nameEditor,FindVisualChildren<TextBox>(settingsTabs).Single(box=>string.Equals(box.Tag as string,cloudIds[0],StringComparison.OrdinalIgnoreCase)))&&
                          ReferenceEquals(Keyboard.FocusedElement,nameEditor)&&nameEditor.Text=="Nora draft"&&nameEditor.SelectionStart==2&&nameEditor.SelectionLength==3,
                        "Unchanged periodic participant refreshes must not rebuild the focused name editor or disturb its draft and selection.");
                    var changedParticipantSnapshot=sameParticipantSnapshot.Select(item=>item.ParticipantId==cloudIds[0]?item with{Connected=!item.Connected}:item).ToArray();
                    localPanel.UpdateInteractionParticipants(changedParticipantSnapshot);
                    ((ControlPanelView)Field("apiSettingsPanel")).UpdateInteractionParticipants(changedParticipantSnapshot);
                    await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
                    nameEditor=FindVisualChildren<TextBox>(settingsTabs).Single(box=>string.Equals(box.Tag as string,cloudIds[0],StringComparison.OrdinalIgnoreCase));
                    Check(ReferenceEquals(Keyboard.FocusedElement,nameEditor)&&nameEditor.Text=="Nora draft"&&nameEditor.SelectionStart==2&&nameEditor.SelectionLength==3,
                        "A state-changing participant refresh must preserve the active name draft, keyboard focus and selection.");
                    nameEditor.Text="Nora";
                    Keyboard.ClearFocus();
                    nameEditor.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,0,nameEditor,null){RoutedEvent=Keyboard.LostKeyboardFocusEvent});
                    Check(ModelParticipantCatalog.Find(preferences.Participants,cloudIds[0])?.DisplayNameOverride=="Nora","Editing a name must save the participant override.");
                    nameEditor=FindVisualChildren<TextBox>(settingsTabs).Single(box=>string.Equals(box.Tag as string,cloudIds[0],StringComparison.OrdinalIgnoreCase));
                    var resetEditor=(Grid)nameEditor.Parent;
                    var resetName=resetEditor.Children.OfType<Button>().Single();
                    Check(resetName.IsEnabled,"A custom participant name must expose the reset-to-automatic action.");
                    resetName.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Check(ModelParticipantCatalog.Find(preferences.Participants,cloudIds[0])?.DisplayNameOverride==null,"Reset must remove only the user override and restore automatic naming.");
                    Invoke("CloseSettingsView");window.UpdateLayout();

                    var disconnectPrimary=(Task<bool>)typeof(MainWindow).GetMethod("DisconnectApiParticipantAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,new object[]{cloudIds[0],false})!;
                    Check(await disconnectPrimary,"Primary cloud participant should disconnect for the picker test");
                    var firstRow=rows[cloudIds[0]]!;var picker=(ComboBox)Get(firstRow,"Model");
                    Check(Math.Abs(((Button)Get(firstRow,"Power")).ActualWidth-Find<Button>("LoadButton").ActualWidth)<1.1,"API and GGUF power buttons must stay aligned in disconnected state");
                    picker.IsDropDownOpen=true;window.UpdateLayout();
                    await catalogHandler.RequestStarted.WaitAsync(TimeSpan.FromSeconds(5));
                    Check(picker.IsDropDownOpen,"API model picker must remain open while the delayed catalog request is running");
                    catalogHandler.Release();
                    for(int i=0;i<100&&picker.Items.Count<60;i++){await Task.Delay(20);window.UpdateLayout();}
                    Check(picker.IsDropDownOpen&&picker.Items.Count>=60,"Catalog completion must populate the open picker without closing it");
                    var popup=(Popup?)picker.Template.FindName("PART_Popup",picker);
                    var scroll=popup?.Child is DependencyObject popupChild?FindVisualChild<ScrollViewer>(popupChild):null;
                    Check(scroll is not null&&scroll.ScrollableHeight>0,"Long API model catalog must expose a scrollable popup");
                    scroll!.ScrollToEnd();await Task.Delay(30);window.UpdateLayout();
                    Check(picker.IsDropDownOpen,"Scrolling the API model list must not close its popup");
                    picker.SelectedItem="gpt-synthetic-63";window.UpdateLayout();
                    Check(OpenAiModelForTest(preferences,cloudIds[0])=="gpt-synthetic-63","Selecting a model after scrolling must persist to the owning participant");
                    picker.IsDropDownOpen=true;await Task.Delay(50);window.UpdateLayout();
                    Check(catalogHandler.RequestCount==1&&picker.IsDropDownOpen,"Reopening a fresh catalog must not refetch or cycle the popup");
                    picker.IsDropDownOpen=false;

                    Set("apiModelCatalogUpdatedUtc",DateTimeOffset.MinValue);Set("apiModelCatalogRetryAfterUtc",DateTimeOffset.MinValue);
                    var failingCatalog=new DelayedApiModelsHandler(fail:true);server.UseDiagnosticCloudClient(new HttpClient(failingCatalog));
                    picker.IsDropDownOpen=true;window.UpdateLayout();await failingCatalog.RequestStarted.WaitAsync(TimeSpan.FromSeconds(5));
                    failingCatalog.Release();
                    for(int i=0;i<100&&Read("apiModelCatalogError") is null;i++){await Task.Delay(20);window.UpdateLayout();}
                    Check(picker.IsDropDownOpen&&Read("apiModelCatalogError") is string,"Catalog errors must be reported without closing the picker");
                    picker.IsDropDownOpen=false;picker.IsDropDownOpen=true;await Task.Delay(50);window.UpdateLayout();
                    Check(failingCatalog.RequestCount==1&&picker.IsDropDownOpen,"Repeated opening after a catalog error must not trigger an immediate request loop");
                    picker.IsDropDownOpen=false;
                    await server.ConnectCloudAsync(cloudIds[0],"gpt-synthetic-63","low",100);
                    setActive.Invoke(window,new object[]{cloudIds[0],true});Invoke("UpdateModelSourceUi");

                    preferences.SetOpenAiProfile(cloudIds[0],new(){MaxTokens=111,ReasoningEffort="low"});
                    preferences.SetOpenAiProfile(cloudIds[1],new(){MaxTokens=222,ReasoningEffort="medium"});
                    Check(preferences.GetOpenAiProfile(cloudIds[0]).MaxTokens!=preferences.GetOpenAiProfile(cloudIds[1]).MaxTokens,"Same model must keep independent generation profiles");
                    var primarySettings=ModelParticipantCatalog.Find(preferences.Participants,cloudIds[0])!;
                    var secondSettings=ModelParticipantCatalog.Find(preferences.Participants,cloudIds[1])!;
                    var localSettings=ModelParticipantCatalog.Find(preferences.Participants,ModelParticipantCatalog.LocalParticipantId)!;
                    var message=new ChatMessage("assistant","authored before participant removal"){ParticipantId=cloudIds[2],ModelKey="openai:"+sharedModel,ModelName=sharedModel};
                    var chat=(ChatSession)Field("currentChat");chat.Messages.Add(message);
                    Check(preferences.RemoveOpenAiParticipant(cloudIds[2]),"Additional participant should be removable");
                    Check(chat.Messages.Contains(message),"Removing participant must preserve messages and authorship");

                    preferences.Participants=[primarySettings with{IsActive=true},localSettings with{IsActive=true},secondSettings with{IsActive=true}];
                    Invoke("UpdateModelOrderUi");
                    var moveUp=(Button)Get(rows[cloudIds[1]]!,"Up");moveUp.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Check(preferences.Participants[1].ParticipantId==cloudIds[1]&&((Grid)host.Children[1]).Tag as string==cloudIds[1],"Reorder must update persisted and visible order");
                    using(var cancellation=new CancellationTokenSource())
                    {
                        Set("gen",cancellation);Invoke("UpdateModelOrderUi");
                        Check(!add.IsEnabled&&rows.Values.Cast<object>().All(row=>!((Button)Get(row,"Up")).IsEnabled&&!((Button)Get(row,"Remove")).IsEnabled),"Participant composition/order controls must lock during generation");
                        Invoke("SaveParticipantDisplayName",cloudIds[0],"Must not apply during generation");
                        Check(ModelParticipantCatalog.Find(preferences.Participants,cloudIds[0])?.DisplayNameOverride==null,
                            "Participant names must remain immutable during active generation.");
                        Set("gen",null);Invoke("UpdateModelOrderUi");
                    }
                    preferences.Save();var reloaded=AppPreferences.Load();
                    Check(reloaded.Participants.Select(x=>x.ParticipantId).SequenceEqual(preferences.Participants.Select(x=>x.ParticipantId)),"Participant order must persist");
                    Check(reloaded.Participants.All(participant=>participant.AutomaticDisplayName==preferences.Participants.Single(saved=>saved.ParticipantId==participant.ParticipantId).AutomaticDisplayName),
                        "Automatic participant display names must persist across profile reloads.");
                    Check(reloaded.GetOpenAiProfile(cloudIds[0]).MaxTokens==111&&reloaded.GetOpenAiProfile(cloudIds[1]).MaxTokens==222,"Per-participant profiles must persist independently");

                    var disconnect=(Task<bool>)typeof(MainWindow).GetMethod("DisconnectApiParticipantAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,new object[]{cloudIds[1],false})!;
                    Check(await disconnect,"Synthetic disconnect should finish");
                    Check(!(bool)ready.Invoke(window,new object[]{cloudIds[1]})!&&(bool)ready.Invoke(window,new object[]{cloudIds[0]})!,"Disconnecting one cloud participant must not affect another");
                    var errors=(IDictionary)Field("apiParticipantErrors");errors[cloudIds[1]]="synthetic isolated failure";Invoke("UpdateModelSourceUi");window.UpdateLayout();
                    var errorRow=rows[cloudIds[1]]!;var errorPower=(Button)Get(errorRow,"Power");
                    Check(errorPower.Content?.ToString()==AppText.Pick("Повторить","Retry")&&errorPower.ToolTip?.ToString()?.Contains("synthetic isolated failure",StringComparison.Ordinal)==true,"Connection errors must be visible on their participant row");
                    Check((bool)ready.Invoke(window,new object[]{cloudIds[0]})!,"A participant error must not change another cloud runtime");
                    File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"participant-ui-result.txt"),"PASS: stable delayed API catalog popup, error/reopen handling, equal GGUF/API geometry, participant-specific settings access, 1-3 cloud rows, independent profiles/runtime, order, locking, persistence, error isolation, and retained authorship");
                    Console.WriteLine("PASS participant UI: delayed catalog open/scroll/select, errors, RU/EN layout, 1/2/3 cloud + GGUF");result=0;
                }
                catch(Exception error){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"participant-ui-error.txt"),error.ToString());Console.WriteLine(error);}
                finally{window.Close();app.Shutdown();Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);}
            }));
            window.Show();Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        Environment.SetEnvironmentVariable("OPENAI_API_KEY",previousApiKey);return result;

        static object Get(object item,string name)=>item.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)?.GetValue(item)
            ??item.GetType().GetProperty(name,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)?.GetValue(item)
            ??throw new Exception("Missing row member "+name);
        static string OpenAiModelForTest(AppPreferences preferences,string participantId)
        {
            var reference=ModelParticipantCatalog.Find(preferences.Participants,participantId)?.ModelReference??string.Empty;
            return reference.StartsWith("openai:",StringComparison.OrdinalIgnoreCase)?reference[7..]:reference;
        }
        static T? FindVisualChild<T>(DependencyObject root) where T:DependencyObject
        {
            if(root is T match)return match;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                if(FindVisualChild<T>(VisualTreeHelper.GetChild(root,i)) is{} child)return child;
            return null;
        }
        static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var child=VisualTreeHelper.GetChild(root,i);
                if(child is T match)yield return match;
                foreach(var nested in FindVisualChildren<T>(child))yield return nested;
            }
        }
        static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    }
}
