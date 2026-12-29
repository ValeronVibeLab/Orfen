using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Threading;
using System.Windows.Input;
using Button = System.Windows.Controls.Button;
using MenuItem = System.Windows.Controls.MenuItem;
using ContextMenu = System.Windows.Controls.ContextMenu;
using static Orfen.AppText;

namespace Orfen;

public partial class MainWindow
{
    bool compact, powerBusy, reflow, showCopy, measured;
    static Visibility ShowIf(bool value)=>value?Visibility.Visible:Visibility.Collapsed;
    void LocalizeWorkspace()
    {

        More.Content=Pick("Ещё","More");
        CompactMode.Content=Pick("Режим разработки","Dev mode");
        ChatPage.Header=Pick("Переписка","Chat");
        TaskPage.Header=Pick("Задача","Task");




        AutomationProperties.SetName(ModelSelectionPanel,Pick("Локальная модель","Local model"));
        ModelSelectionPanel.Cursor=System.Windows.Input.Cursors.Hand;
        RefreshAccess();
    }
    void RefreshAccess()
    {
        if(laboratory==null)return;
        CompactMode.IsChecked=laboratory.Enabled;
        Folder.Content=System.IO.Path.GetFileName(laboratoryWorkspace.RootPath);
        Folder.ToolTip=laboratoryWorkspace.RootPath;
        Access.Content=(laboratoryWorkspace.RestrictToWorkspace?Pick("В папке","Folder only"):Pick("Вне папки","Outside"))+
            (laboratory.FullAccessEnabled?Pick(" · Автозапуск"," · Auto-run"):Pick(" · С запросом"," · Ask"));
        Access.Foreground=OrfenPalette.Get(laboratory.FullAccessEnabled||!laboratoryWorkspace.RestrictToWorkspace?"TextBrushFF9AA3":"TextBrushA8DFC0");
    }
    void LayoutChanged(object sender,SizeChangedEventArgs e){UpdateWorkspace();QueueSettingsSnapshotRefresh();}
    void PageChanged(object sender,SelectionChangedEventArgs e)=>UpdateWorkspace();
    void SplitDone(object sender,System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if(!compact)windowPlacement.MainSplitRatio=ChatContentColumn.ActualWidth/(ChatContentColumn.ActualWidth+LaboratoryContentColumn.ActualWidth);
        UpdateWorkspace();
        RefreshSettingsSnapshot();
    }
    void UpdateWorkspace()
    {
        if(reflow||EmbeddedLaboratory==null||ShellRoot.ActualWidth<1||MainContentGrid.ActualWidth<1)return;
        reflow=true;
        try
        {
            double viewport=ActualWidth>0?Math.Min(ActualWidth,ShellRoot.ActualWidth):ShellRoot.ActualWidth;
            double width=Math.Floor(viewport-2*UiLayout.MainInset);
            if(ActualHeight<640)PromptBox.MaxHeight=64;
            compact=width<UiLayout.SplitThreshold;
            var usable=width-UiLayout.ColumnGrip;
            var ratio=windowPlacement.MainSplitRatio;
            if(!double.IsFinite(ratio)||ratio<=0)ratio=.75;
            var left=compact?width:Math.Clamp(Math.Round(usable*ratio),UiLayout.MinLeft,usable-UiLayout.MinRight);
            ChatContentColumn.MinWidth=compact?0:UiLayout.MinLeft;
            LaboratoryContentColumn.MinWidth=compact?0:UiLayout.MinRight;
            GripColumn.Width=new GridLength(compact?0:UiLayout.ColumnGrip);
            ChatContentColumn.Width=new GridLength(compact?1:left,GridUnitType.Star);
            LaboratoryContentColumn.Width=compact?new GridLength(0):new GridLength(usable-left,GridUnitType.Star);
            Grip.Visibility=ShowIf(!compact);Utilities.Visibility=Visibility.Visible;
            More.Visibility=CompactNav.Visibility=ShowIf(compact);
            Grid.SetColumn(EmbeddedLaboratory,compact?0:2);
            Grid.SetRow(EmbeddedLaboratory,compact?2:0);
            Grid.SetRowSpan(EmbeddedLaboratory,compact?1:4);
            var task=compact&&Page.SelectedIndex==1;
            EmbeddedLaboratory.Visibility=ShowIf(!compact||task);
            EmbeddedLaboratory.SetCompact(compact);
            ChatRowGrid.Visibility=ShowIf(!task);
            showCopy=left>=UiLayout.CopyThreshold+(measured&&!showCopy?8:0);
            measured=true;
            ChatSidebar.Width=UiLayout.ChatRailWidth;
            if(EmbeddedLaboratory.Raw.IsVisible&&compact&&!task)EmbeddedLaboratory.CloseEvents();
            ChatSidebar.Visibility=ShowIf(windowPlacement.SidebarVisible);
            ChatSidebarToggle.Visibility=Visibility.Visible;
            ChatSidebarToggle.Content=windowPlacement.SidebarVisible?"‹":"›";
            ChatSidebarToggle.ToolTip=windowPlacement.SidebarVisible?Pick("Скрыть список чатов","Hide chat list"):Pick("Показать список чатов","Show chat list");
            CopyChatButton.Visibility=ShowIf(showCopy);
            RefreshAccess();
            UpdateStop();
        }
        finally{reflow=false;}
    }
    void SwitchMode(object sender,RoutedEventArgs e){EmbeddedLaboratory.ToolsModeToggle.IsChecked=CompactMode.IsChecked;RefreshAccess();}
    static void Add(ContextMenu menu,object title,Action action,bool enabled=true)
    {
        var item=new MenuItem{Header=title,IsEnabled=enabled,MinHeight=32};
        item.Click+=(_,_)=>action();menu.Items.Add(item);
    }
    static void Open(Button anchor,ContextMenu menu)
    {
        menu.PlacementTarget=anchor;
        menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen=true;
    }
    static void Link(ContextMenu menu,Button button){var name=System.Windows.Automation.AutomationProperties.GetName(button);Add(menu,string.IsNullOrEmpty(name)?button.Content:name,()=>{if(button.IsEnabled)button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));},button.IsEnabled);}
    void ShowAccess(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu();
        foreach(var toggle in new[]{EmbeddedLaboratory.RestrictWorkspaceCheckBox,EmbeddedLaboratory.FullAccessToggle})
        {
            var item=new MenuItem{Header=toggle.Content,IsCheckable=true,IsChecked=toggle.IsChecked==true,IsEnabled=toggle.IsEnabled};
            item.Click+=(_,_)=>{if(toggle.IsEnabled)toggle.IsChecked=item.IsChecked;RefreshAccess();};
            menu.Items.Add(item);
        }
        Link(menu,EmbeddedLaboratory.ChooseWorkspaceButton);
        Link(menu,EmbeddedLaboratory.OpenProjectFolderButton);
        menu.Closed+=(_,_)=>Dispatcher.BeginInvoke(new Action(RefreshAccess));
        Open((Button)sender,menu);
    }
    void ShowMore(object sender,RoutedEventArgs e)
    {
        var m=new ContextMenu();
        foreach(var participant in appPreferences.Participants)
        {
            var item=new MenuItem{Header=participant.ParticipantId==ModelParticipantCatalog.LocalParticipantId?"Local GGUF":
                AppText.Pick($"{ApiParticipantLabel(participant.ParticipantId)} · {OpenAiModelFor(participant.ParticipantId)}",$"{ApiParticipantLabel(participant.ParticipantId)} · {OpenAiModelFor(participant.ParticipantId)}"),
                Tag=participant.ParticipantId,IsCheckable=true,IsChecked=participant.IsActive,IsEnabled=ParticipantReady(participant.ParticipantId)&&ParticipantsCanBeEdited()};
            item.Click+=(_,_)=>
            {
                if(item.Tag is not string id)return;
                var toggle=id==ModelParticipantCatalog.LocalParticipantId?LocalParticipation:
                    apiParticipantRows.TryGetValue(id,out var row)?row.Participation:null;
                if(toggle is null)return;toggle.IsChecked=item.IsChecked;Participation_Click(toggle,new RoutedEventArgs());
            };
            m.Items.Add(item);
        }
        m.Items.Add(new Separator());
        foreach(var b in new[]{ModelSettingsButton,EmbeddedLaboratory.MonitoringButton,EmbeddedLaboratory.OpenContextFolderButton})Link(m,b);
        Open(More,m);
    }
    void ChatSidebarToggle_Click(object sender,RoutedEventArgs e)
    {
        windowPlacement.SidebarVisible=!windowPlacement.SidebarVisible;
        UpdateWorkspace();
        RefreshSettingsSnapshot();
    }
    void ModelInfo(object sender,MouseButtonEventArgs e)
    {
        if(gen!=null||powerBusy||VoiceConversation)return;

        string name=IsOpenAiSource()?SelectedOpenAiModel():(loadedModelPath??selectedModelPath??Pick("Модель не выбрана","No model selected"));
        string details=IsOpenAiSource()
            ? Pick("Источник: OpenAI API","Source: OpenAI API")+"\n"+(loadedModelPath!=null?Pick("Подключено","Connected"):Pick("Не подключено","Not connected"))
            : ContextStatusText.Text+"\n"+(ContextStatusBadge.ToolTip?.ToString()??"");
        OrfenDialog.Show(this,Pick("Состояние модели","Model status"),name,details,OrfenDialogKind.Information);
    }
    void SetPowerBusy(bool value)
    {
        if(cpuCalibrationUiBusy||server.IsCpuCalibrationActive)return;
        powerBusy=value;
        if(value&&powerCloud is bool cloud)
            SetParticipantActive(cloud?powerParticipantId??selectedApiParticipantId:ModelParticipantCatalog.LocalParticipantId,false);
        UpdateModelOrderUi();
        LanguageToggleButton.IsEnabled=!value&&!cpuCalibrationUiBusy;
        PromptBox.IsEnabled=!value&&!cpuCalibrationUiBusy&&!server.IsCpuCalibrationActive&&ResolveModelExecutionPlan().IsReady;
        ToolTipService.SetShowOnDisabled(ModelSettingsButton,true);
        ModelSettingsButton.IsEnabled=!value;
        if(value)
        {
            LoadButton.IsEnabled=SendButton.IsEnabled=false;
            LocalParticipation.IsEnabled=ModelSelectionPanel.IsEnabled=false;
            foreach(var row in apiParticipantRows.Values)
                row.Power.IsEnabled=row.Participation.IsEnabled=row.Model.IsEnabled=row.Remove.IsEnabled=row.Up.IsEnabled=row.Down.IsEnabled=false;
            AddApiParticipantButton.IsEnabled=false;
            RefreshRecipients();
            SetVoiceReady(false);
            var source=powerCloud==true?ModelSourceKind.OpenAiApi:ModelSourceKind.LocalGguf;
            var participantId=source==ModelSourceKind.OpenAiApi?powerParticipantId??selectedApiParticipantId:ModelParticipantCatalog.LocalParticipantId;
            var path=source==ModelSourceKind.OpenAiApi?server.CloudModelReference(participantId)??"openai:"+OpenAiModelFor(participantId):selectedModelPath??localLoadedPath??string.Empty;
            var isLoaded=source==ModelSourceKind.OpenAiApi?server.IsCloudParticipantReady(participantId):localLoadedPath!=null;
            SetModelActivityStatus(source,path,isLoaded
                ?source==ModelSourceKind.OpenAiApi?ModelActivityPhase.Disconnecting:ModelActivityPhase.Unloading
                :source==ModelSourceKind.OpenAiApi?ModelActivityPhase.Connecting:ModelActivityPhase.Loading,participantId:participantId);
        }
        else
        {
            powerCloud=null;powerParticipantId=null;
            var target=ResolveModelExecutionPlan().Targets.FirstOrDefault();
            if(target is null)SelectModelTransport(false);else SelectModelTransport(target.Source==ModelSourceKind.OpenAiApi,target.ParticipantId);
            SetLoadedModel(loadedModelPath);RefreshSend();SetVoiceReady(ResolveModelExecutionPlan().IsReady);
            if(!activityError)SetActivityStatus(IdleStatus());
        }
    }
    void RefreshSend()
    {
        if(VoiceConversation||VoiceRecording||powerBusy||cpuCalibrationUiBusy||server.IsCpuCalibrationActive)return;
        SendButton.IsEnabled=ResolveModelExecutionPlan().IsReady&&(gen==null||laboratorySupplements!=null)&&!string.IsNullOrWhiteSpace(PromptBox.Text);
    }
    void UpdateStop()
    {
        bool task=laboratorySupplements!=null&&gen!=null;
        StopButton.Tag=task?"Task":null;
        StopButton.Content=task?Pick("Остановить задачу","Stop task"):Pick("Остановить ответ","Stop response");
        StopButton.IsEnabled=gen!=null||PlaybackActive;
    }
    (ulong Idle,ulong Total)? lastSystem;
    Guid? footerSpeedSession;
    double? footerSpeedMaximum;
    static void SetFooterScale(System.Windows.Controls.ProgressBar scale,double? value,string colorKey)
    {
        bool known=value is double n&&double.IsFinite(n);
        scale.Value=known?Math.Clamp(value!.Value,0,scale.Maximum):0;
        scale.Opacity=known?1:0.35;
        scale.Foreground=OrfenPalette.Get(known?colorKey:"NeutralDisabledBrush");
    }
    void StartStatus()
    {
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(_,_)=>TickStatus();
        Closed+=(_,_)=>timer.Stop();
        timer.Start();TickStatus();RefreshSend();
        ModelSelectionPanel.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)ModelInfo(this,null!);};
        PromptBox.PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.E||Keyboard.Modifiers!=ModifierKeys.Control)return;
            PromptBox.MaxHeight=PromptBox.MaxHeight>64?64:ActualHeight>=640?160:64;
            e.Handled=true;
        };
        PromptBox.ToolTip=Pick("Shift+Enter — новая строка · Ctrl+E — развернуть ввод","Shift+Enter: new line · Ctrl+E: expand editor");
    }
    void SetFooterMetric(TextBlock block,string label,string value,string unit,string colorKey)
    {
        block.Inlines.Clear();
        block.Inlines.Add(new System.Windows.Documents.Run(label){Foreground=OrfenPalette.Get("NeutralTextBrush")});
        block.Inlines.Add(new System.Windows.Documents.Run(value){Foreground=OrfenPalette.Get(value.Trim()!="—"?colorKey:"NeutralSecondaryBrush")});
        if(unit.Length>0)block.Inlines.Add(new System.Windows.Documents.Run(unit){Foreground=OrfenPalette.Get("NeutralTextBrush")});
    }
    void TickStatus()
    {
        if(RefreshRecipients())SetLoadedModel(loadedModelPath);
        var m=AgentResourceSample.Capture(null);
        var ramValue=m.TotalPhysicalBytes is long total&&m.AvailablePhysicalBytes is long free
            ?$"{(total-free)/1073741824d:F1} / {total/1073741824d:F1}":"—";
        SetFooterMetric(Ram,"RAM  ",ramValue,ramValue=="—"?"":" GiB","MonitoringRamBrush");
        var sample=TaskMonitor.SystemTimes();
        double? cpuPercent=lastSystem is {} a&&sample is {} b&&b.Total>a.Total&&b.Idle>=a.Idle
            ?Math.Clamp(100*(1d-(double)(b.Idle-a.Idle)/(b.Total-a.Total)),0,100):null;
        SetFooterMetric(Cpu,"CPU  ",cpuPercent is double cpu?$"{cpu:F1}":"—",cpuPercent.HasValue?"%":"","MonitoringCpuBrush");
        SetFooterScale(CpuScale,cpuPercent,"MonitoringCpuBrush");
        SetFooterScale(RamScale,m.TotalPhysicalBytes is long capacity&&capacity>0&&m.AvailablePhysicalBytes is long available
            ?100d*(capacity-available)/capacity:null,"MonitoringRamBrush");
        lastSystem=sample;
        EmbeddedLaboratory.ClockTick();
        var metric=laboratory.LastMetrics;
        if(metric?.ChatId!=currentChat?.Id)metric=null;
        var last=currentChat?.Measurements.LastOrDefault();
        if(metric!=null&&metric.Status!="running"&&last!=null&&last.RecordedAt.ToUniversalTime()>metric.Start.UtcDateTime.AddMilliseconds(metric.DurationMs+1000))metric=null;
        bool api=IsOpenAiSource();
        Budget.Visibility=ShowIf(!api);
        string budgetLabel,budgetValue;
        if(metric==null)
        {
            budgetLabel=last==null?"":Pick("Последний ","Last ");
            budgetValue=last==null?"—":(last.ContextTokens?.ToString("N0")??"—")+" / "+(last.ContextWindow>0?last.ContextWindow.ToString("N0"):"—");
        }
        else
        {
            budgetLabel=metric.Status=="running"?Pick("Вход ","Input "):Pick("Последний ","Last ");
            budgetValue=(metric.LastInput?.ToString("N0")??"—")+" / "+metric.Window.ToString("N0");
        }
        SetFooterMetric(Budget,budgetLabel,budgetValue,"","MonitoringContextBrush");
        double? rate=metric?.DecodeSpeed;
        if(metric==null&&last?.OutputTokens is int count&&(last.DecodeSeconds??last.GenerationSeconds) is double elapsed&&elapsed>0)
            rate=count/elapsed;
        Speed.ToolTip=metric?.Status=="running"?Pick("Текущая задача","Current task"):Pick("Последнее измерение","Last measurement");
        SetFooterMetric(Speed,"",rate is double speed?$"{speed:F1}":"—"," tok/s","MonitoringSpeedBrush");
        var sessionId=MonitoringData.Binding().Id;
        if(sessionId!=footerSpeedSession){footerSpeedSession=sessionId;footerSpeedMaximum=null;}
        if(sessionId.HasValue)
        {
            void ObserveSpeed(double? v)
            {
                if(v is double n&&double.IsFinite(n)&&n>=0)footerSpeedMaximum=Math.Max(footerSpeedMaximum??0,n);
            }
            if(metric!=null)
                foreach(var request in metric.Models)ObserveSpeed(MonitoringData.Request(request).DecodeTokensPerSecond.Value);
            ObserveSpeed(rate);
        }
        SpeedScale.Maximum=footerSpeedMaximum is > 0?footerSpeedMaximum.Value:1;
        SetFooterScale(SpeedScale,sessionId.HasValue&&footerSpeedMaximum is > 0?rate:null,"MonitoringSpeedBrush");
        int? input=metric!=null?metric.LastInput:last?.ContextTokens;
        int? window=metric?.Window??last?.ContextWindow;
        SetFooterScale(ContextScale,input.HasValue&&window is > 0?100d*input.Value/window.Value:null,"MonitoringContextBrush");
        Step.Text=Pick("Шаг ","Step ")+(metric?.CurrentStep.ToString()??"—");
    }
}
