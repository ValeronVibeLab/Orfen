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
        RefreshOpenAiModelsButton.Content=Pick("Обновить","Refresh");

        OpenAiModeHint.SetBinding(ToolTipProperty,new System.Windows.Data.Binding("Text"){Source=OpenAiModeHint});
        AutomationProperties.SetName(ModelSourceBox,ModelSourceLabel.Text);
        ModelSelectionPanel.Focusable=true;AutomationProperties.SetName(ModelSelectionPanel,Pick("Контекст и рассуждение","Context and reasoning"));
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
    void LayoutChanged(object sender,SizeChangedEventArgs e)=>UpdateWorkspace();
    void PageChanged(object sender,SelectionChangedEventArgs e)=>UpdateWorkspace();
    void SplitDone(object sender,System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if(!compact)windowPlacement.MainSplitRatio=ChatContentColumn.ActualWidth/(ChatContentColumn.ActualWidth+LaboratoryContentColumn.ActualWidth);
        UpdateWorkspace();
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
            Grip.Visibility=Utilities.Visibility=ShowIf(!compact);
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
        for(int i=0;i<ModelSourceBox.Items.Count;i++)
        {
            int index=i;
            Add(m,(index==ModelSourceBox.SelectedIndex?"✓  ":"")+(i==0?"GGUF":"OpenAI API"),()=>{if(ModelSourceBox.IsEnabled)ModelSourceBox.SelectedIndex=index;},ModelSourceBox.IsEnabled);
        }
        foreach(var b in new[]{ResponseProcessingButton,InstructionsButton,EmbeddedLaboratory.MonitoringButton,EmbeddedLaboratory.ContextSettingsButton,EmbeddedLaboratory.OpenContextFolderButton})Link(m,b);LinkVoiceMenu(m);
        if(loadedModelPath!=null&&!IsOpenAiSource())Add(m,Pick("Контекст и рассуждение","Context and reasoning"),()=>ModelInfo(this,null!));
        Open(More,m);
    }
    void ChatSidebarToggle_Click(object sender,RoutedEventArgs e)
    {
        windowPlacement.SidebarVisible=!windowPlacement.SidebarVisible;
        UpdateWorkspace();
    }
    void ModelInfo(object sender,MouseButtonEventArgs e)
    {
        if(loadedModelPath==null)return;
        if(IsOpenAiSource())
        {
            var model=SelectedOpenAiModel();
            if(!OpenAiApiEngine.SupportsReasoningEffort(model)||gen!=null||VoiceConversation||powerBusy)return;
            var cloudMenu=new ContextMenu();
            var heading=new MenuItem{Header=Pick("Глубина рассуждений","Reasoning effort")};
            foreach(var effort in new string?[]{null,"low","medium","high"})
            {
                var option=new MenuItem{Header=effort??Pick("По умолчанию","Default"),IsCheckable=true,IsChecked=server.CloudReasoningEffort==effort};
                option.Click+=(_,_)=>{
                    if(gen!=null||VoiceConversation||powerBusy||SelectedOpenAiModel()!=model)return;
                    server.SetCloudReasoningEffort(effort);
                    appPreferences.OpenAiReasoningEfforts??=new();
                    if(effort==null)appPreferences.OpenAiReasoningEfforts.Remove(model);
                    else appPreferences.OpenAiReasoningEfforts[model]=effort;
                    SavePreferences();
                };
                heading.Items.Add(option);
            }
            cloudMenu.Items.Add(heading);cloudMenu.PlacementTarget=ModelSelectionPanel;cloudMenu.IsOpen=true;
            return;
        }
        var path=loadedModelPath;
        var menu=new ContextMenu();
        Add(menu,ContextStatusText.Text,()=>OrfenDialog.Show(this,Title,ModelPathBox.Text,ContextStatusBadge.ToolTip?.ToString()??"",OrfenDialogKind.Information));
        var item=new MenuItem{Header=Pick("Режим рассуждения","Reasoning mode")+" · "+server.ThinkingSupport,
            IsEnabled=server.SupportsThinking&&gen==null&&!VoiceConversation&&!powerBusy,IsCheckable=true,IsChecked=server.SupportsThinking&&modelProfiles.Get(path).ThinkingEnabled};
        item.Click+=(_,_)=>{
            if(loadedModelPath!=path||gen!=null||powerBusy||!server.SupportsThinking)return;
            var profile=modelProfiles.Get(path).Copy();profile.ThinkingEnabled=item.IsChecked;
            try{modelProfiles.Set(path,profile);server.UpdateGenerationSettings(profile);}
            catch(Exception ex){OrfenDialog.Show(this,Title,Pick("Ошибка профиля","Profile error"),ex.Message,OrfenDialogKind.Error);}
        };
        menu.Items.Add(item);menu.PlacementTarget=ModelSelectionPanel;menu.IsOpen=true;
    }
    void SetPowerBusy(bool value)
    {
        powerBusy=value;
        bool edit=!value&&loadedModelPath==null;
        LanguageToggleButton.IsEnabled=!value;
        PromptBox.IsEnabled=!value&&loadedModelPath!=null;
        ToolTipService.SetShowOnDisabled(ModelSettingsButton,true);
        ModelSettingsButton.ToolTip=loadedModelPath!=null?Pick("Сначала выгрузите модель. Рассуждение — по нажатию на имя модели.","Unload first. Click the model name for reasoning."):null;
        BrowseModelButton.IsEnabled=ModelSourceBox.IsEnabled=RefreshOpenAiModelsButton.IsEnabled=OpenAiModelBox.IsEnabled=edit;
        ModelSettingsButton.IsEnabled=edit&&selectedModelPath!=null;
        if(value)
        {
            LoadButton.IsEnabled=SendButton.IsEnabled=false;SetVoiceReady(false);
            SetActivityStatus(loadedModelPath==null?Pick("Загрузка…","Loading…"):Pick("Выгрузка…","Unloading…"));
        }
        else {UpdateModelSourceUi();RefreshSend();SetActivityStatus(loadedModelPath==null?AppText.StatusNoModel:IdleStatus());}
    }
    void RefreshSend()
    {
        if(VoiceConversation||VoiceRecording||powerBusy)return;
        SendButton.IsEnabled=loadedModelPath!=null&&(gen==null||laboratorySupplements!=null)&&!string.IsNullOrWhiteSpace(PromptBox.Text);
    }
    void UpdateStop()
    {
        bool task=laboratorySupplements!=null&&gen!=null;
        StopButton.Tag=task?"Task":null;
        StopButton.Content=task?Pick("■  Остановить задачу","■  Stop task"):Pick("■  Остановить ответ","■  Stop response");
        StopButton.IsEnabled=gen!=null||PlaybackActive;
    }
    (ulong Idle,ulong Total)? lastSystem;
    Guid? footerSpeedSession;
    double? footerSpeedMaximum;
    static void TintFooterPart(System.Windows.Controls.TextBlock block,int start,int length,string resource)
    {
        string text=block.Text;
        if(start<0||length<=0||start+length>text.Length)return;
        block.Inlines.Clear();
        block.Inlines.Add(new System.Windows.Documents.Run(text[..start]));
        block.Inlines.Add(new System.Windows.Documents.Run(text.Substring(start,length)){Foreground=OrfenPalette.Get(resource)});
        block.Inlines.Add(new System.Windows.Documents.Run(text[(start+length)..]));
    }
    static void SetFooterScale(System.Windows.Controls.ProgressBar scale,double? value)
    {
        bool known=value is double n&&double.IsFinite(n);
        scale.Value=known?Math.Clamp(value!.Value,0,scale.Maximum):0;
        scale.Opacity=known?1:0.35;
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
    void TickStatus()
    {
        var m=AgentResourceSample.Capture(null);
        Ram.Text=m.TotalPhysicalBytes is long total&&m.AvailablePhysicalBytes is long free
            ?$"RAM  {(total-free)/1073741824d:F1} / {total/1073741824d:F1} GiB":"RAM  —";
        var sample=TaskMonitor.SystemTimes();
        double? cpuPercent=lastSystem is {} a&&sample is {} b&&b.Total>a.Total&&b.Idle>=a.Idle
            ?Math.Clamp(100*(1d-(double)(b.Idle-a.Idle)/(b.Total-a.Total)),0,100):null;
        Cpu.Text=cpuPercent is double cpu?$"CPU  {cpu:F1}%":"CPU  —";
        TintFooterPart(Ram,0,3,"MonitoringRamBrush");
        TintFooterPart(Cpu,0,3,"MonitoringCpuBrush");
        SetFooterScale(CpuScale,cpuPercent);
        SetFooterScale(RamScale,m.TotalPhysicalBytes is long capacity&&capacity>0&&m.AvailablePhysicalBytes is long available
            ?100d*(capacity-available)/capacity:null);
        lastSystem=sample;
        EmbeddedLaboratory.ClockTick();
        var metric=laboratory.LastMetrics;
        if(metric?.ChatId!=currentChat?.Id)metric=null;
        var last=currentChat?.Measurements.LastOrDefault();
        if(metric!=null&&metric.Status!="running"&&last!=null&&last.RecordedAt.ToUniversalTime()>metric.Start.UtcDateTime.AddMilliseconds(metric.DurationMs+1000))metric=null;
        bool api=IsOpenAiSource();
        Budget.Visibility=ShowIf(!api);
        Budget.Text=metric==null
            ?last==null?"—":Pick("Последний ","Last ")+(last.ContextTokens?.ToString("N0")??"—")+" / "+(last.ContextWindow>0?last.ContextWindow.ToString("N0"):"—")
            :(metric.Status=="running"?Pick("Вход ","Input "):Pick("Последний ","Last "))+ (metric.LastInput?.ToString("N0")??"—")+" / "+metric.Window.ToString("N0");
        double? rate=metric?.DecodeSpeed;
        if(metric==null&&last?.OutputTokens is int count&&(last.DecodeSeconds??last.GenerationSeconds) is double elapsed&&elapsed>0)
            rate=count/elapsed;
        Speed.ToolTip=metric?.Status=="running"?Pick("Текущая задача","Current task"):Pick("Последнее измерение","Last measurement");
        Speed.Text=rate is double speed?$"{speed:F1} tok/s":"— tok/s";
        if(Budget.Text.IndexOf(' ') is int space&&space>0)
            TintFooterPart(Budget,0,space,"MonitoringContextBrush");
        if(Speed.Text.EndsWith("tok/s",StringComparison.Ordinal))
            TintFooterPart(Speed,Speed.Text.Length-5,5,"MonitoringSpeedBrush");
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
        SetFooterScale(SpeedScale,sessionId.HasValue&&footerSpeedMaximum is > 0?rate:null);
        int? input=metric!=null?metric.LastInput:last?.ContextTokens;
        int? window=metric?.Window??last?.ContextWindow;
        SetFooterScale(ContextScale,input.HasValue&&window is > 0?100d*input.Value/window.Value:null);
        Step.Text=Pick("Шаг ","Step ")+(metric?.CurrentStep.ToString()??"—");
    }
}
