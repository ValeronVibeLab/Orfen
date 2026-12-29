using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Orfen;

public static class ModelPickerPresentation
{
    public static readonly DependencyProperty KindProperty=DependencyProperty.RegisterAttached(
        "Kind",typeof(string),typeof(ModelPickerPresentation),new PropertyMetadata(""));
    public static void SetKind(DependencyObject target,string value)=>target.SetValue(KindProperty,value);
    public static string GetKind(DependencyObject target)=>(string)target.GetValue(KindProperty);
    public static readonly DependencyProperty DisplayTextProperty=DependencyProperty.RegisterAttached(
        "DisplayText",typeof(string),typeof(ModelPickerPresentation),new PropertyMetadata(string.Empty));
    public static void SetDisplayText(DependencyObject target,string? value)=>target.SetValue(DisplayTextProperty,value??string.Empty);
    public static string GetDisplayText(DependencyObject target)=>(string)target.GetValue(DisplayTextProperty);
}

public sealed record LocalModelHistoryEntry(string Name,string Path);

internal static class LocalModelHistory
{
    internal static string? FullPath(string? path)
    {
        if(string.IsNullOrWhiteSpace(path))return null;
        try{return Path.GetFullPath(path);}
        catch(Exception e) when(e is ArgumentException or NotSupportedException or PathTooLongException){return null;}
    }
    internal static void Remember(List<LocalModelHistoryEntry> history,string path)
    {
        var full=FullPath(path);
        if(full==null)return;
        history.RemoveAll(x=>string.Equals(FullPath(x.Path),full,StringComparison.OrdinalIgnoreCase));
        history.Insert(0,new(Path.GetFileNameWithoutExtension(full),full));
    }
}

public partial class MainWindow
{
    void ModelOrderUp_Click(object sender,RoutedEventArgs e)=>MoveModel(sender,-1);
    void ModelOrderDown_Click(object sender,RoutedEventArgs e)=>MoveModel(sender,1);
    void MoveModel(object sender,int direction)
    {
        if(gen!=null||powerBusy||VoiceConversation||cpuCalibrationUiBusy||server.IsCpuCalibrationActive||sender is not System.Windows.Controls.Button {Tag:string participantId})return;
        if(!ModelParticipantCatalog.Move(appPreferences.Participants,participantId,direction))return;
        SavePreferences();UpdateModelOrderUi();
    }
    void UpdateModelOrderUi()
    {
        if(ParticipantRowsHost==null)return;
        UpdateParticipantRows();
        bool unlocked=gen==null&&!powerBusy&&!VoiceConversation&&!settingsVisible&&!cpuCalibrationUiBusy&&!server.IsCpuCalibrationActive;
        int localIndex=appPreferences.Participants.FindIndex(x=>x.ParticipantId==ModelParticipantCatalog.LocalParticipantId);
        LocalUpButton.IsEnabled=unlocked&&localIndex>0;
        LocalDownButton.IsEnabled=unlocked&&localIndex>=0&&localIndex<appPreferences.Participants.Count-1;
        LocalUpButton.ToolTip=AppText.Pick("Поднять модель в очереди","Move model up");
        LocalDownButton.ToolTip=AppText.Pick("Опустить модель в очереди","Move model down");
        RefreshInteractionParticipants();
    }
    ModelExecutionPlan ResolveModelExecutionPlan()
        =>ResolveModelExecutionPlanForChat(true);
    ModelExecutionPlan ResolveModelExecutionPlanForChat(bool allowMultipleOpenAiParticipants)
        =>ModelParticipantResolver.Resolve(appPreferences.Participants,RuntimeReference,allowMultipleOpenAiParticipants);
    string PreferredParticipantTransport()=>ResolveModelExecutionPlan().Targets.FirstOrDefault()?.Source??ModelSourceKind.LocalGguf;
    sealed record LocalPickerChoice(string? Path,string Title)
    {
        public override string ToString()=>Title;
    }
    bool updatingLocalList;
    void UpdateParticipationStyle()
    {
        LocalParticipation.Tag=OrfenPalette.Get("ModelLocalTextBrush");
        LocalParticipation.ToolTip=ParticipantReady(ModelParticipantCatalog.LocalParticipantId)
            ?AppText.Pick("Участие готовой модели Local GGUF в чате","Include the ready Local GGUF model in chat")
            :AppText.Pick("Загрузите выбранную модель, чтобы включить участие в чате","Load the selected model to enable chat participation");
        foreach(var (id,row) in apiParticipantRows)
        {
            row.Participation.Tag=OrfenPalette.Get("ModelApiTextBrush");
            row.Participation.ToolTip=ParticipantReady(id)
                ?AppText.Pick("Участие подключённой облачной модели в чате","Include this connected cloud model in chat")
                :AppText.Pick("Подключите выбранную модель, чтобы включить участие в чате","Connect the selected model to enable chat participation");
        }
    }
    void RememberLocalModel(string path)=>LocalModelHistory.Remember(appPreferences.LocalModelHistory,path);
    void RebuildLocalPicker()
    {
        if(ModelSelectionPanel==null)return;
        updatingLocalList=true;
        try
        {
            var selected=LocalModelHistory.FullPath(selectedModelPath??localLoadedPath);
            ModelSelectionPanel.Items.Clear();
            ModelSelectionPanel.Items.Add(new LocalPickerChoice(null,AppText.Pick("Открыть файл GGUF…","Open GGUF file…")));
            var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var choices=new List<LocalPickerChoice>();
            foreach(var entry in appPreferences.LocalModelHistory)
            {
                var full=LocalModelHistory.FullPath(entry.Path);
                if(full!=null&&paths.Add(full))choices.Add(new(full,entry.Name));
            }
            if(selected!=null&&paths.Add(selected))choices.Add(new(selected,Path.GetFileNameWithoutExtension(selected)));
            if(choices.Count>0)ModelSelectionPanel.Items.Add(new Separator());
            foreach(var choice in choices)
            {
                var item=new ComboBoxItem{Content=choice.Title,Tag=choice,ToolTip=choice.Path};
                ModelSelectionPanel.Items.Add(item);
                if(string.Equals(choice.Path,selected,StringComparison.OrdinalIgnoreCase))ModelSelectionPanel.SelectedItem=item;
            }
        }
        finally{updatingLocalList=false;}
        UpdateLocalPickerDisplayText();
    }

    void UpdateLocalPickerDisplayText()
    {
        if(ModelSelectionPanel==null)return;
        string? path=ModelSelectionPanel.SelectedItem switch
        {
            ComboBoxItem{Tag:LocalPickerChoice choice}=>choice.Path,
            LocalPickerChoice choice=>choice.Path,
            _=>null
        };
        if(string.IsNullOrWhiteSpace(path))
        {
            ModelPickerPresentation.SetDisplayText(ModelSelectionPanel,string.Empty);
            return;
        }
        string modelName=ModelIdentity.FromPath(path).Name;
        string displayName=ReadInteractionParticipants().FirstOrDefault(x=>x.ParticipantId==ModelParticipantCatalog.LocalParticipantId)?.DisplayName??modelName;
        ModelPickerPresentation.SetDisplayText(ModelSelectionPanel,ChatAttribution.ParticipantDisplayLabel(displayName,modelName));
    }
    void LocalPicker_Opened(object? sender,EventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(()=>
        {
            if(ModelSelectionPanel.ItemContainerGenerator.ContainerFromIndex(0) is ComboBoxItem browseItem)
                browseItem.Background=OrfenPalette.Get("SurfaceBrush101016");
        }),System.Windows.Threading.DispatcherPriority.Loaded);
    }
    void LocalPicker_SelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(cpuCalibrationUiBusy||server.IsCpuCalibrationActive)return;
        if(updatingLocalList||ModelSelectionPanel==null)return;
        if(ModelSelectionPanel.SelectedItem is LocalPickerChoice {Path:null})
        {
            Dispatcher.BeginInvoke(new Action(()=>Browse_Click(this,new RoutedEventArgs())));
            return;
        }
        if(ModelSelectionPanel.SelectedItem is not ComboBoxItem {Tag:LocalPickerChoice choice}||choice.Path==null)return;
        if(!File.Exists(choice.Path))
        {
            OrfenDialog.Show(this,AppText.Pick("Локальная модель","Local model"),AppText.Pick("Файл не найден","File not found"),choice.Path,OrfenDialogKind.Warning);
            RebuildLocalPicker();
            return;
        }
        selectedModelPath=choice.Path;
        appPreferences.LastModelPath=choice.Path;
        if(!suppressPreferenceSave)SavePreferences();
        ModelSelectionPanel.ToolTip=choice.Path;
        UpdateLocalPickerDisplayText();
        RefreshInteractionParticipants();
        UpdateModelSourceUi();
    }
}

