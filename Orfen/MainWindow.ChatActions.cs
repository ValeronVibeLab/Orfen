using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using ListBox = System.Windows.Controls.ListBox;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;

namespace Orfen;

public partial class MainWindow
{
    readonly Dictionary<Guid,Border> messageCards=new();
    readonly Dictionary<ChatMessageBody,Border> cardForBody=new();
    readonly Dictionary<ChatMessageBody,Guid> bodyIds=new();
    void BindMessageCard(ChatMessageBody body,Guid id)
    {
        if(cardForBody.TryGetValue(body,out var card)){messageCards[id]=card;bodyIds[body]=id;}
    }
    bool CanChangeMessages()=>gen==null&&!VoiceConversation&&ChatMessageActions.CanMutate(currentChat,false,
        interactionPolicy.UseAgent(laboratory.Enabled),sendToBoth,
        laboratory.ArchiveRoot??Path.Combine(OrfenData.ProfileRoot,"Laboratory","ModularAgent"));
    bool CanGenerateFrom(ChatMessage message)=>CanChangeMessages()&&ResolveModelExecutionPlan().IsReady&&
        currentChat.Messages.LastOrDefault()?.Id==message.Id&&message.role=="user";
    void AttachMessageActions(ChatMessageBody body,ContextMenu menu,bool fromUser)
    {
        menu.Items.Add(new Separator());
        var edit=new MenuItem{Header=AppText.Pick("Редактировать","Edit")};
        var regenerate=new MenuItem{Header=AppText.Pick("Повторить ответ","Regenerate response")};
        var generate=new MenuItem{Header=AppText.Pick("Сформировать ответ","Generate response")};
        var delete=new MenuItem{Header=AppText.Pick("Удалить сообщение","Delete message")};
        menu.Items.Add(edit);menu.Items.Add(regenerate);menu.Items.Add(generate);menu.Items.Add(delete);
        AddConversationActions(menu);
        Guid? Id()=>bodyIds.TryGetValue(body,out var id)?id:null;
        menu.Opened+=(_,_ )=>
        {
            var id=Id();int i=id.HasValue?ChatMessageActions.Index(currentChat,id.Value):-1;
            bool allowed=i>=0&&CanChangeMessages();
            edit.Visibility=fromUser?Visibility.Visible:Visibility.Collapsed;
            edit.IsEnabled=allowed&&currentChat.Messages[i].role=="user";
            regenerate.Visibility=fromUser?Visibility.Collapsed:Visibility.Visible;
            regenerate.IsEnabled=allowed&&i>0&&currentChat.Messages[i].role=="assistant"&&currentChat.Messages[i-1].role=="user"&&ResolveModelExecutionPlan().IsReady;
            generate.Visibility=fromUser?Visibility.Visible:Visibility.Collapsed;
            generate.IsEnabled=allowed&&CanGenerateFrom(currentChat.Messages[i]);
            delete.IsEnabled=allowed;
        };
        edit.Click+=(_,_)=>{if(Id() is Guid id)EditMessage(id);};
        delete.Click+=(_,_)=>{if(Id() is Guid id)DeleteMessage(id);};
        regenerate.Click+=async (_,_)=>{if(Id() is Guid id)await RegenerateMessage(id);};
        generate.Click+=async (_,_)=>{if(Id() is Guid id){int i=ChatMessageActions.Index(currentChat,id);if(i>=0&&CanGenerateFrom(currentChat.Messages[i]))await SendMessageAsync(currentChat.Messages[i]);}};
    }
    bool ConfirmHistoryChange(string message)=>OrfenDialog.Confirm(this,AppText.Pick("История чата","Chat history"),
        AppText.Pick("Изменить историю?","Change chat history?"),message,AppText.Pick("Продолжить","Continue"));
    void RefreshChangedHistory(){server.ResetHistoryWindows(currentChat.Id);SaveChats();RefreshChatList();RenderCurrentChat();}
    void EditMessage(Guid id)
    {
        if(!CanChangeMessages())return;
        int i=ChatMessageActions.Index(currentChat,id);if(i<0||currentChat.Messages[i].role!="user")return;
        var original=currentChat.Messages[i].content;
        string? text=EditMessageText(original);
        if(string.IsNullOrWhiteSpace(text)||text==original)return;
        int following=currentChat.Messages.Count-i-1;
        if(following>0&&!ConfirmHistoryChange(AppText.Pick($"Последующие сообщения ({following}) будут удалены, поскольку они зависят от исходного текста.",
            $"The following {following} messages will be removed because they depend on the original text.")))return;
        ChatMessageActions.Edit(currentChat,id,text);RefreshChangedHistory();
    }
    void DeleteMessage(Guid id)
    {
        if(!CanChangeMessages())return;
        int i=ChatMessageActions.Index(currentChat,id);if(i<0)return;
        int count=currentChat.Messages.Count-i;
        if(!ConfirmHistoryChange(AppText.Pick($"Будет удалено сообщений: {count}. Последующие сообщения также удаляются для согласованности истории.",
            $"Messages to remove: {count}. Following messages are also removed to keep history consistent.")))return;
        ChatMessageActions.Delete(currentChat,id);RefreshChangedHistory();
    }
    async Task RegenerateMessage(Guid id)
    {
        if(!CanChangeMessages()||!ResolveModelExecutionPlan().IsReady)return;
        int i=ChatMessageActions.Index(currentChat,id);
        if(i<1||currentChat.Messages[i].role!="assistant"||currentChat.Messages[i-1].role!="user")return;
        int count=currentChat.Messages.Count-i;
        if(!ConfirmHistoryChange(AppText.Pick($"Ответ и последующие сообщения ({count}) будут заменены новым ответом.",
            $"The response and following messages ({count}) will be replaced by a new response.")))return;
        var prompt=ChatMessageActions.PrepareRegeneration(currentChat,id);
        RefreshChangedHistory();await SendMessageAsync(prompt);
    }
    string? EditMessageText(string initial)
    {
        var window=new Window{Title=AppText.Pick("Редактировать сообщение","Edit message"),Owner=this,Width=540,Height=300,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=OrfenPalette.Get("SurfaceBrush17171E"),
            Foreground=OrfenPalette.Get("TextBrushC8C8C8"),ShowInTaskbar=false,Resources=CreateDialogResources()};
        WindowPlacementSettings.AttachAuxiliary(window,"edit-message");
        var grid=new Grid{Margin=UiLayout.DialogPadding};grid.RowDefinitions.Add(new RowDefinition());grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var input=new TextBox{Text=initial,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};grid.Children.Add(input);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0)};
        var cancel=new Button{Content=AppText.Pick("Отмена","Cancel"),MinWidth=80,Style=(Style)FindResource("QuietButton")};
        var save=new Button{Content=AppText.Pick("Сохранить","Save"),MinWidth=90,Margin=new Thickness(8,0,0,0),Style=(Style)FindResource("QuietButton")};
        cancel.Click+=(_,_)=>window.DialogResult=false;save.Click+=(_,_)=>{if(!string.IsNullOrWhiteSpace(input.Text))window.DialogResult=true;};
        buttons.Children.Add(cancel);buttons.Children.Add(save);Grid.SetRow(buttons,1);grid.Children.Add(buttons);window.Content=grid;
        OrfenAuxiliaryTheme.Apply(window);window.Loaded+=(_,_)=>{input.Focus();input.SelectAll();};
        WindowPlacementSettings.FitWindowToMonitor(window,0.90,0.85);
        return window.ShowDialog()==true?input.Text:null;
    }
    void AddConversationActions(ContextMenu menu)
    {
        menu.Items.Add(new Separator());
        var search=new MenuItem{Header=AppText.Pick("Поиск по диалогу","Search conversation")};
        var export=new MenuItem{Header=AppText.Pick("Экспорт Markdown…","Export Markdown…")};
        search.Click+=(_,_)=>SearchConversation();export.Click+=(_,_)=>ExportConversation();
        menu.Items.Add(search);menu.Items.Add(export);
        menu.Opened+=(_,_)=>search.IsEnabled=export.IsEnabled=gen==null&&currentChat.Messages.Count>0;
    }
    void SearchConversation()
    {
        if(gen!=null)return;
        // Recreate card references for older and agent-generated messages as well.
        RenderCurrentChat();
        var window=new Window{Title=AppText.Pick("Поиск по диалогу","Search conversation"),Owner=this,Width=480,Height=340,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=OrfenPalette.Get("SurfaceBrush17171E"),
            Foreground=OrfenPalette.Get("TextBrushC8C8C8"),ShowInTaskbar=false,Resources=CreateDialogResources()};
        WindowPlacementSettings.AttachAuxiliary(window,"search-conversation");
        var grid=new Grid{Margin=UiLayout.DialogPadding};grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});grid.RowDefinitions.Add(new RowDefinition());
        var input=new TextBox{Margin=new Thickness(0,0,0,8)};grid.Children.Add(input);
        var results=new ListBox();Grid.SetRow(results,1);grid.Children.Add(results);
        Guid[] ids=[];
        void Refresh()
        {
            var matches=ChatMessageActions.Search(currentChat,input.Text);ids=matches.Select(m=>m.Id).ToArray();
            results.ItemsSource=matches.Select(m=>(m.role=="user"?AppText.UserSender:ChatAttribution.Label(m))+" · "+
                m.content.Replace('\n',' ').Replace('\r',' ')[..Math.Min(120,m.content.Length)]).ToArray();
        }
        input.TextChanged+=(_,_)=>Refresh();
        void Go(){int i=results.SelectedIndex;if(i<0||i>=ids.Length)return;var id=ids[i];window.Close();
            if(messageCards.TryGetValue(id,out var card)){card.BringIntoView();card.Focus();}}
        results.MouseDoubleClick+=(_,_)=>Go();results.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter){Go();e.Handled=true;}};
        input.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Down&&results.Items.Count>0){results.SelectedIndex=0;results.Focus();e.Handled=true;}};
        window.Content=grid;OrfenAuxiliaryTheme.Apply(window);window.Loaded+=(_,_)=>input.Focus();
        WindowPlacementSettings.FitWindowToMonitor(window,0.90,0.85);window.ShowDialog();
    }
    void ExportConversation()
    {
        if(gen!=null)return;
        var dialog=new Microsoft.Win32.SaveFileDialog{Filter="Markdown (*.md)|*.md",DefaultExt=".md",AddExtension=true,FileName="Orfen-chat.md"};
        if(dialog.ShowDialog(this)!=true)return;
        try{File.WriteAllText(dialog.FileName,ChatMessageActions.ExportMarkdown(currentChat),new UTF8Encoding(false));}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException)
        {OrfenDialog.Show(this,AppText.Pick("Ошибка","Error"),AppText.Pick("Не удалось экспортировать диалог","Could not export conversation"),ex.Message,OrfenDialogKind.Error);}
    }
}
