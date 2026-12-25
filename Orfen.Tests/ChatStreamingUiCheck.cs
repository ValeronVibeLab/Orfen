using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Orfen;

// Opt-in interactive check. The marker must be beside the test executable,
// together with a portable-profile marker, so no user profile is accessed.
internal static class ChatStreamingUiCheck
{
    internal static void Run()
    {
        if(!OrfenData.IsPortable)throw new InvalidOperationException("An isolated portable profile is required.");
        Exception? error=null;
        var thread=new Thread(()=>
        {
            try { Show(); } catch(Exception ex){error=ex;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        if(error!=null)throw new Exception("Interactive Markdown check failed",error);
    }

    static void Show()
    {
        var app=new Orfen.App();app.InitializeComponent();
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        var window=new MainWindow {Title="Orfen M04 synthetic streaming check"};
        var add=typeof(MainWindow).GetMethod("AddMessage",BindingFlags.NonPublic|BindingFlags.Instance)
            ??throw new MissingMethodException("AddMessage");
        var scroll=typeof(MainWindow).GetMethod("QueueChatScroll",BindingFlags.NonPublic|BindingFlags.Instance)
            ??throw new MissingMethodException("QueueChatScroll");
        var font=(FontFamily)window.FindResource("ChatFont");
        var brush=OrfenPalette.Get("TextBrushC8C8C8");
        string unit="## Проверка потока / Streaming\n\nТекст с **жирным** и *курсивом*, [ссылка](https://example.org).\n\n"+
            "- Первый пункт\n  - Вложенный пункт\n\n> Цитата\n\n"+
            "```csharp\n  int answer = 42;\n  Console.WriteLine(answer);\n```\n\n"+
            "| Name | Value |\n| --- | ---: |\n| **Alpha** | 42 |\n\n";
        string source=string.Concat(Enumerable.Repeat(unit,45));
        int step=int.TryParse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"markdown-ui-test.enabled")),out int configured)
            ? Math.Clamp(configured,1,4096) : 8;
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(75)};
        var clock=Stopwatch.StartNew();
        int position=0,frames=0;
        ChatMessageBody? body=null;
        window.ContentRendered+=(_,_)=>
        {
            for(int i=0;i<8;i++)
                add.Invoke(window,new object?[]{"M04 · synthetic", $"### Previous {i+1}\n\nRead this earlier message while the answer streams.","#C5A2D8",false,null});
            body=(ChatMessageBody?)add.Invoke(window,new object?[]{"M04 · streaming","","#C5A2D8",false,null});
            timer.Start();
        };
        timer.Tick+=async (_,_)=>
        {
            if(body==null || body.HasActiveSelection)return;
            position=Math.Min(position+step,source.Length);frames++;
            body.UpdateStreaming(source[..position],font,brush);
            if(body.StreamError!=null)
            {
                timer.Stop();
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"markdown-ui-error.txt"),body.StreamError);
                return;
            }
            scroll.Invoke(window,new object?[]{null});
            if(position<source.Length)return;
            timer.Stop();int parses=body.StreamParseCount;long chars=body.StreamProcessedChars;
            if(!await body.FinishStreamingAsync(source,font,brush))
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"markdown-ui-error.txt"),"Finalization interrupted");
                return;
            }
            clock.Stop();
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"markdown-ui-result.txt"),
                $"Completed; frames={frames}; parserCalls={parses}; parsedChars={chars}; elapsedMs={clock.ElapsedMilliseconds}; sourceChars={source.Length}");
        };
        window.Closed+=(_,_)=>{timer.Stop();Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);};
        window.Show();Dispatcher.Run();app.Shutdown();
    }
}
