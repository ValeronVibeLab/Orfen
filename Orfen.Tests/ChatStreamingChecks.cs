using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Orfen;

internal static class ChatStreamingChecks
{
    internal static void Run()
    {
        Exception? error=null;
        var thread=new Thread(()=>{try{CheckAll();}catch(Exception ex){error=ex;}});
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        if(error!=null)throw new Exception("Markdown streaming: "+error,error);
    }

    static void CheckAll()
    {
        CheckHeightReservation();
        string fence=new string((char)96,3);
        string[] samples=[
            "# Заголовок\n\n**Жирный** и *курсив*\n\n- Один\n  - Два\n\n> Цитата\n\nКонец.",
            "[Ссылка][ref]\n\nТекст\n\n[ref]: https://example.org\n",
            "До кода\n\n"+fence+"csharp\n  int x = 1;\n  x++;\n"+fence+"\n\nПосле.",
            "| A | B |\n| --- | ---: |\n| **один** | 2 |\n| три | 4 |\n\nКонец.",
            "Текст "+new string('я',1800)+"\n\n"+fence+"txt\n"+new string('x',1600),
            "### Незакончено\n\n**текст [адрес](https://",
            "**Жирный** простой текст без знаков",
            "_слово_ продолжение текста, далее"
        ];
        var font=new FontFamily("Segoe UI");var brush=Brushes.White;
        foreach(var sample in samples)
        foreach(int step in sample.Length<200 ? new[]{1,17,256} : new[]{128,512,1024})
        {
            var body=new ChatMessageBody();
            for(int n=Math.Min(step,sample.Length);;n=Math.Min(n+step,sample.Length))
            {
                body.UpdateStreaming(sample[..n],font,brush);
                if(body.StreamError!=null)throw new Exception(body.StreamError);
                if(n==sample.Length)break;
            }
            body.SetFormatted(sample,font,brush);
            var expected=ChatMarkdownRenderer.Render(sample,font,brush);
            if(Signature(body.Document)!=Signature(expected) || body.CopyText!=sample)
                throw new Exception($"Final document differs, step {step}, sample {sample[..Math.Min(24,sample.Length)]}");
        }
        var codeBody=new ChatMessageBody();
        codeBody.UpdateStreaming(fence+"cs\n",font,brush);
        for(int i=1;i<=100;i++)codeBody.UpdateStreaming(fence+"cs\n"+new string('x',i),font,brush);
        if(codeBody.StreamParseCount>3)throw new Exception("Open code fence was repeatedly parsed.");
        codeBody.UpdateStreaming(fence+"cs\n"+new string('x',100)+"\n"+fence,font,brush);
        codeBody.SetFormatted(fence+"cs\n"+new string('x',100)+"\n"+fence,font,brush);
        var closed=new ChatMessageBody();
        string afterFence=fence+"cs\nx\n"+fence+"\n\nOutside marker";
        for(int i=1;i<=afterFence.Length;i++)
        {
            closed.UpdateStreaming(afterFence[..i],font,brush);
            if(closed.StreamError!=null)throw new Exception(closed.StreamError);
        }
        foreach(var container in closed.Document.Blocks.OfType<BlockUIContainer>())
            if(container.Child is DependencyObject child && FindCodeText(child).Any(t=>t.Contains("Outside marker")))
                throw new Exception("Text after a closing fence entered the code block.");
        var changing=new ChatMessageBody();
        changing.UpdateStreaming("First\n\nSecond",font,brush);
        changing.UpdateStreaming("Changed\n\nSecond",font,brush);
        changing.SetFormatted("Changed\n\nSecond",font,brush);
        if(Signature(changing.Document)!=Signature(ChatMarkdownRenderer.Render("Changed\n\nSecond",font,brush)))
            throw new Exception("Changed prefix was retained.");
        if(changing.StreamHeightReserveDip!=0)throw new Exception("Formatting completion retained streaming height.");
        var cancelled=new ChatMessageBody();cancelled.UpdateStreaming("Temporary text",font,brush);
        cancelled.SetPlain("Temporary text");
        if(cancelled.StreamHeightReserveDip!=0)throw new Exception("Cancellation retained streaming height.");
        var dispatcher=Dispatcher.CurrentDispatcher;
        var oldContext=SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        try
        {
            var asyncBody=new ChatMessageBody();
            asyncBody.UpdateStreaming("# First\n\n**one** and two",font,brush);
            const string final="# First\n\n**one** and two";
            if(!AwaitOnDispatcher(asyncBody.FinishStreamingAsync(final,font,brush)) ||
               Signature(asyncBody.Document)!=Signature(ChatMarkdownRenderer.Render(final,font,brush)) ||
               asyncBody.CopyText!=final)throw new Exception("Asynchronous final document differs.");
            if(asyncBody.StreamHeightReserveDip!=0)throw new Exception("Async completion retained streaming height.");
        }
        finally{SynchronizationContext.SetSynchronizationContext(oldContext);}
    }

    static void CheckHeightReservation()
    {
        const double line=24,width=420;
        static void Equal(double expected,double actual,string label)
        {
            if(Math.Abs(expected-actual)>0.01)throw new Exception($"Height reserve {label}: expected {expected}, got {actual}.");
        }
        var gradual=new ChatStreamHeightReservation();
        Equal(0,gradual.Observe(width,5*line,line),"5 lines");
        Equal(0,gradual.Observe(width,6*line,line),"6 lines");
        Equal(line,gradual.Observe(width,5*line,line),"6 to 5 lines");
        Equal(0,gradual.Observe(width,6*line,line),"reserved line consumed");
        Equal(0,gradual.Observe(width,7*line,line),"7 lines");

        var restructure=new ChatStreamHeightReservation();
        restructure.Observe(width,6*line,line);
        Equal(line,restructure.Observe(width,5*line,line),"restructure reserve");
        Equal(0,restructure.Observe(width,3*line,line),"large restructure clears reserve");

        var bounded=new ChatStreamHeightReservation();
        bounded.Observe(width,6*line,line);
        Equal(line/2,bounded.Observe(width,5.5*line,line),"small shrink");
        Equal(line,bounded.Observe(width,5*line,line),"cumulative shrink cap");
        Equal(0,bounded.Observe(width+80,7*line,line),"width change clears reserve");

        var lifecycle=new ChatStreamHeightReservation();
        lifecycle.Observe(width,6*line,line);
        Equal(line,lifecycle.Observe(width,5*line,line),"lifecycle reserve");
        lifecycle.Reset();Equal(0,lifecycle.ReservedDip,"completion/cancellation reset");
    }

    static bool AwaitOnDispatcher(Task<bool> task)
    {
        if(!task.IsCompleted)
        {
            var dispatcher=Dispatcher.CurrentDispatcher;var frame=new DispatcherFrame();
            task.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)));
            Dispatcher.PushFrame(frame);
        }
        return task.GetAwaiter().GetResult();
    }

    static IEnumerable<string> FindCodeText(DependencyObject node)
    {
        if(node is System.Windows.Controls.TextBox box){yield return box.Text;yield break;}
        foreach(var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            foreach(var text in FindCodeText(child))yield return text;
    }

    static string Signature(FlowDocument doc)
    {
        var parts=new List<string>();
        foreach(var block in doc.Blocks)
        {
            parts.Add(block.GetType().Name+":"+new TextRange(block.ContentStart,block.ContentEnd).Text);
            if(block is BlockUIContainer ui)parts.Add(VisualText(ui.Child));
        }
        return string.Join("\n",parts);
    }

    static string VisualText(DependencyObject item)
    {
        if(item is TextBox box)return box.Text.Replace("\r\n","\n");
        if(item is TextBlock text)return text.Text;
        if(item is Border border && border.Child!=null)return VisualText(border.Child);
        if(item is ScrollViewer scroll && scroll.Content is DependencyObject content)return VisualText(content);
        if(item is Panel panel)return string.Join("|",panel.Children.Cast<UIElement>().Select(x=>VisualText(x)));
        return "";
    }
}
