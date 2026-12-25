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
        if(gen!=null||powerBusy||VoiceConversation||sender is not System.Windows.Controls.Button {Tag:string source})return;
        if(!ModelExecutionOrder.Move(appPreferences.ModelOrder,source,direction))return;
        SavePreferences();UpdateModelOrderUi();
    }
    void UpdateModelOrderUi()
    {
        if(LocalOrderControls==null||ApiOrderControls==null)return;
        appPreferences.ModelOrder=ModelExecutionOrder.Normalize(appPreferences.ModelOrder,ModelExecutionOrder.CurrentModels);
        var local=appPreferences.ModelOrder.IndexOf(ModelSourceKind.LocalGguf)*2;
        var api=appPreferences.ModelOrder.IndexOf(ModelSourceKind.OpenAiApi)*2;
        Grid.SetRow(LocalOrderControls,local);Grid.SetRow(LocalParticipation,local);
        Grid.SetRow(ModelSelectionPanel,local);Grid.SetRow(LoadButton,local);
        Grid.SetRow(ApiOrderControls,api);Grid.SetRow(ApiParticipation,api);
        Grid.SetRow(OpenAiModelBox,api);Grid.SetRow(ApiPowerButton,api);
        bool unlocked=gen==null&&!powerBusy&&!VoiceConversation;
        LocalUpButton.IsEnabled=unlocked&&local>0;
        LocalDownButton.IsEnabled=unlocked&&local<2*(appPreferences.ModelOrder.Count-1);
        ApiUpButton.IsEnabled=unlocked&&api>0;
        ApiDownButton.IsEnabled=unlocked&&api<2*(appPreferences.ModelOrder.Count-1);
        foreach(var (button,up) in new[]{(LocalUpButton,true),(LocalDownButton,false),(ApiUpButton,true),(ApiDownButton,false)})
            button.ToolTip=up?AppText.Pick("Поднять модель в очереди","Move model up"):AppText.Pick("Опустить модель в очереди","Move model down");
    }
    (string Source,string Path)[] OrderedChatTargets()
    {
        var active=sendToBoth?ModelExecutionOrder.CurrentModels:
            [ModelSourceKind.Normalize(appPreferences.ModelSource)];
        return ModelExecutionOrder.Participants(appPreferences.ModelOrder,active)
            .Select(source=>(Source:source,Path:source==ModelSourceKind.OpenAiApi?cloudLoadedPath!:localLoadedPath!)).ToArray();
    }
    sealed record LocalPickerChoice(string? Path,string Title)
    {
        public override string ToString()=>Title;
    }
    bool updatingLocalList;
    void UpdateParticipationStyle()
    {
        LocalParticipation.Tag=OrfenPalette.Get("ModelLocalTextBrush");
        ApiParticipation.Tag=OrfenPalette.Get("ModelApiTextBrush");
        LocalParticipation.ToolTip=AppText.Pick("Участие в чате: Local GGUF","Chat participation: Local GGUF");
        ApiParticipation.ToolTip=AppText.Pick("Участие в чате: OpenAI API","Chat participation: OpenAI API");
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
            if(choices.Count>0)ModelSelectionPanel.Items.Add(new Separator());
            foreach(var choice in choices)
            {
                var item=new ComboBoxItem{Content=choice.Title,Tag=choice,ToolTip=choice.Path};
                ModelSelectionPanel.Items.Add(item);
                if(string.Equals(choice.Path,selected,StringComparison.OrdinalIgnoreCase))ModelSelectionPanel.SelectedItem=item;
            }
        }
        finally{updatingLocalList=false;}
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
        SetModelPowerState(localLoadedPath!=null,!powerBusy&&gen==null&&(localLoadedPath!=null||selectedModelPath!=null));
    }
}

