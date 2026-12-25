using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Orfen;

// Render the real chat window with synthetic, portable-profile data only.
internal static class ChatVisualUiCheck
{
    internal static int Run(string output)
    {
        if(!OrfenData.IsPortable || !Path.GetFullPath(AppContext.BaseDirectory).StartsWith(
            Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Temporary portable output required.");
        output=Path.GetFullPath(output);
        if(!Directory.Exists(output))throw new DirectoryNotFoundException(output);
        int result=1;
        var thread=new Thread(()=>
        {
            var app=new Orfen.App();app.InitializeComponent();app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            var saved=new ChatSession{Title="Visual sample",Messages=[new("user","Покажи пример форматирования / Show a Markdown example.")]};
            ChatStorage.Save(new ChatStore{CurrentChatId=saved.Id,Chats=[saved]});
            var window=new MainWindow{Title="Orfen · Markdown visual check",WindowState=WindowState.Normal,Width=1450,Height=900};
            var add=typeof(MainWindow).GetMethod("AddMessage",BindingFlags.Instance|BindingFlags.NonPublic)!;
            const string sample="# Заголовок / Heading 1\n\n"+
                "Обычный текст, **жирный**, *курсив*, ***оба*** и ~~зачёркивание~~. Emoji 🙂 и `inline code`. [Ссылка](https://example.com).\n\n"+
                "## Подзаголовок / Heading 2\n\n### Heading 3\n\n#### Heading 4\n\n##### Heading 5\n\n###### Heading 6\n\n"+
                "> Цитата с продолжением.\n> Quoted text with a second line.\n\n---\n\n"+
                "- Первый пункт\n  - Вложенный пункт\n- Второй пункт\n\n1. First item\n2. Second item\n\n"+
                "| Название | Center | Right |\n|:---|:---:|---:|\n| **Alpha** | *текст* | 12 |\n| Beta | `x + 1` | 34 |\n| Gamma | [link](https://example.org) | 56 |\n\n"+
                "```python\n# Пример Python\ndef greet(name):\n    return f'Hello, {name}!'\n\nprint(greet('Orfen'))\n```\n\n"+
                "```csharp\n// C# example\npublic static int Add(int a, int b) => a + b;\n```\n\n"+
                "```text\nProgress  ████████░░  80%\nA ─── B ─── C\n```\n\n"+
                "[HTTPS](https://example.com) · https://example.org\n";
            window.ContentRendered+=async (_,_)=>
            {
                try
                {
                    add.Invoke(window,new object?[]{"Orfen · synthetic",sample,"#C5A2D8",false,"16 tok/s",null});
                    var box=(RichTextBox)window.FindName("ConversationBox");
                    var scroll=(ScrollViewer)box.Template.FindName("PART_ContentHost",box);
                    typeof(MainWindow).GetField("followChat",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(window,false);
                    await Task.Delay(500);window.UpdateLayout();
                    for(int i=0;i<3;i++)
                    {
                        scroll.ScrollToVerticalOffset(i==2?scroll.ScrollableHeight:scroll.ScrollableHeight*i/2);
                        await Task.Delay(250);window.UpdateLayout();
                        var dpi=VisualTreeHelper.GetDpi(window);
                        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth*dpi.DpiScaleX),
                            (int)Math.Ceiling(window.ActualHeight*dpi.DpiScaleY),96*dpi.DpiScaleX,96*dpi.DpiScaleY,PixelFormats.Pbgra32);
                        bitmap.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using var stream=File.Create(Path.Combine(output,$"METAMORPH-M06.2.2-{i+1:00}.png"));encoder.Save(stream);
                    }
                    window.Width=1100;window.Height=720;await Task.Delay(250);window.UpdateLayout();
                    var jump=(Button)window.FindName("ChatJumpToEnd");
                    if(jump.Visibility==Visibility.Visible && Grid.GetRow(jump)!=1)throw new Exception("Jump button overlaps chat");
                    result=0;
                }
                catch(Exception error){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"chat-visual-error.txt"),error.ToString());}
                finally{window.Close();app.Shutdown();Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);}
            };
            window.Show();Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();return result;
    }
}
