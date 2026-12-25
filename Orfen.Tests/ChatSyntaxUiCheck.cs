using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Orfen;

// Explicit opt-in; run only from an isolated temporary portable output.
internal static class ChatSyntaxUiCheck
{
    internal static void Run()
    {
        if(!OrfenData.IsPortable || !Path.GetFullPath(AppContext.BaseDirectory).StartsWith(
            Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Temporary portable output required.");
        var thread=new Thread(Show);
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
    }

    static void Show()
    {
        var app=new Orfen.App();app.InitializeComponent();
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        var window=new MainWindow {Title="Orfen · M05 syntax demonstration",WindowState=WindowState.Normal,Width=1400,Height=900};
        var add=typeof(MainWindow).GetMethod("AddMessage",BindingFlags.NonPublic|BindingFlags.Instance)!;
        const string source="## Подсветка синтаксиса / Syntax highlighting\n\n"+
            "```python\n# Пример Python\ndef greet(name: str) -> str:\n    return f\"Hello, {name}!\"\n\nprint(greet(\"Orfen\"))\n```\n\n"+
            "```csharp\n// C# example\npublic static int Add(int a, int b) => a + b;\nConsole.WriteLine(Add(20, 22));\n```\n\n"+
            "```powershell\n# PowerShell example\nGet-Process | Where-Object { $_.CPU -gt 10 }\n```";
        bool shown=false;
        window.ContentRendered+=(_,_)=>
        {
            if(shown)return;
            shown=true;
            try
            {
                var body=(ChatMessageBody)add.Invoke(window,new object?[]{"M05 · synthetic",source,"#C5A2D8",false,null})!;
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"syntax-ui-ready.txt"),"Rendered");
                var timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(2)};
                timer.Tick+=(_,_)=>
                {
                    timer.Stop();
                    try
                    {
                        var conversation=window.FindName("ConversationBox") as System.Windows.Controls.RichTextBox;
                        conversation?.ScrollToEnd();
                        window.UpdateLayout();
                        string output=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"syntax-ui-test.enabled")).Trim();
                        if(output.Length==0)return;
                        var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
                        bitmap.Render(window);
                        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using var stream=File.Create(output);encoder.Save(stream);
                        var codeBlock=body.Document.Blocks.OfType<BlockUIContainer>().First();
                        var codePanel=(Grid)((Border)codeBlock.Child).Child;
                        var copy=codePanel.Children.OfType<DockPanel>().SelectMany(p=>p.Children.OfType<Button>()).Single();
                        copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        const string expected="# Пример Python\ndef greet(name: str) -> str:\n    return f\"Hello, {name}!\"\n\nprint(greet(\"Orfen\"))\n";
                        if(Clipboard.GetText()!=expected)throw new Exception("Code clipboard differs");
                        var menu=body.ContextMenu!;
                        ((MenuItem)menu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        if(Clipboard.GetText()!=body.CopyPlainText)throw new Exception("Plain clipboard differs");
                        ((MenuItem)menu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        if(Clipboard.GetText()!=source)throw new Exception("Markdown clipboard differs");
                        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"syntax-ui-interactions.txt"),
                            "Real chat controls: code, plain text and original Markdown click handlers and clipboard verified.");
                    }
                    catch(Exception error){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"syntax-ui-error.txt"),error.ToString());}
                };
                timer.Start();
            }
            catch(Exception error)
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"syntax-ui-error.txt"),error.ToString());
                window.Close();
            }
        };
        window.Closed+=(_,_)=>Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
        window.Show();Dispatcher.Run();app.Shutdown();
    }
}
