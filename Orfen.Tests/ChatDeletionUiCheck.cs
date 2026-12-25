using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Orfen;

// Opt-in integration test. The portable marker confines all writes to the test output.
internal static class ChatDeletionUiCheck
{
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    internal static int Run(bool restore)
    {
        if(!OrfenData.IsPortable || !Path.GetFullPath(AppContext.BaseDirectory).StartsWith(
            Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("An isolated temporary portable output is required.");
        int result=1;
        var thread=new Thread(()=>
        {
            var app=new Orfen.App();app.InitializeComponent();app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            if(!restore)
            {
                var formatted=new ChatSession{Title="Formatted",Messages=[new("user","needle"),
                    new("assistant","## Answer\n\n```python\n  print('hello')\n```\n\n| A | B |\n|---|---|\n| 1 | 2 |") ]};
                var empty=new ChatSession{Title="Empty"};var keep=new ChatSession{Title="Keep",Messages=[new("user","needle persisted")]};
                ChatStorage.Save(new ChatStore{CurrentChatId=formatted.Id,Chats=[formatted,empty,keep]});
            }
            var window=new MainWindow{Title="Orfen · isolated deletion test",WindowState=WindowState.Normal,Width=1100,Height=760};
            object Field(string name)=>typeof(MainWindow).GetField(name,Private)!.GetValue(window)!;
            object? Call(string name,params object?[] args)=>typeof(MainWindow).GetMethod(name,Private)!.Invoke(window,args);
            void Assert(bool condition,string message){if(!condition)throw new Exception(message);}
            void ConfirmNext()
            {
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
                int ticks=0;timer.Tick+=(_,_)=>
                {
                    var dialog=app.Windows.OfType<Window>().FirstOrDefault(w=>w.Owner==window&&w.IsVisible);
                    if(dialog!=null){timer.Stop();dialog.DialogResult=true;}
                    else if(++ticks>100)timer.Stop();
                };timer.Start();
            }
            void Delete()
            {
                ConfirmNext();Call("DeleteChat_Click",window,new RoutedEventArgs());
            }
            void Select(string title)
            {
                var store=(ChatStore)Field("chatStore");
                var list=(ListBox)window.FindName("ChatList");
                list.SelectedItem=store.Chats.Single(c=>c.Title==title);
            }
            void Search()
            {
                bool searched=false;
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
                timer.Tick+=(_,_)=>
                {
                    var dialog=app.Windows.OfType<Window>().FirstOrDefault(w=>w.Owner==window&&w.IsVisible);
                    if(dialog==null)return;
                    timer.Stop();
                    T? Find<T>(DependencyObject node) where T:DependencyObject
                    {
                        if(node is T match)return match;
                        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)if(Find<T>(VisualTreeHelper.GetChild(node,i)) is { } child)return child;
                        return null;
                    }
                    var input=Find<TextBox>(dialog);if(input!=null){input.Text="needle";searched=true;}
                    dialog.Close();
                };timer.Start();Call("SearchConversation");timer.Stop();Assert(searched,"Search dialog was not exercised");
            }
            window.ContentRendered+=(_,_)=>window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>
            {
                try
                {
                    if(restore)
                    {
                        var store=(ChatStore)Field("chatStore");
                        Assert(store.Chats.Count==1&&store.Chats[0].Messages.Count==0,"Restart did not restore the last empty chat");
                    }
                    else
                    {
                        var store=(ChatStore)Field("chatStore");
                        var outer=(RichTextBox)window.FindName("ConversationBox");
                        outer.SelectAll();
                        var generation=new CancellationTokenSource();typeof(MainWindow).GetField("gen",Private)!.SetValue(window,generation);
                        Call("DeleteChat_Click",window,new RoutedEventArgs());Assert(store.Chats.Count==3,"Deleted during generation");
                        typeof(MainWindow).GetField("gen",Private)!.SetValue(window,null);generation.Dispose();
                        Delete();Assert(store.Chats.Count==2,"Formatted active chat not deleted");
                        Select("Keep");Search();Select("Empty");Delete();
                        Assert(store.Chats.Count==1,"Previously inactive empty chat not deleted");
                        for(int i=0;i<8;i++){Call("NewChat_Click",window,new RoutedEventArgs());Delete();Assert(store.Chats.Count==1,"Repeated deletion");}
                        Delete();Assert(store.Chats.Count==1&&store.Chats[0].Messages.Count==0,"Last chat not replaced");
                    }
                    File.WriteAllText(Path.Combine(AppContext.BaseDirectory,restore?"delete-restore-result.txt":"delete-ui-result.txt"),"PASS");result=0;
                }
                catch(Exception error)
                {File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"delete-ui-error.txt"),error.ToString());}
                finally{window.Close();app.Shutdown();Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);}
            }));
            window.Show();Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();return result;
    }
}
