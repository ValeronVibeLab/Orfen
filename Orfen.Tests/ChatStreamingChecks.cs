using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using System.Reflection;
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
        RunFrameDiagnostic();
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
        var plain=new ChatMessageBody();
        const string plainSource="A plain streamed response must grow once without replacing its earlier text.";
        for(int i=1;i<=plainSource.Length;i++)plain.UpdatePlainStreaming(plainSource[..i],font,brush);
        if(DocumentText(plain.Document).TrimEnd('\r','\n')!=plainSource||plain.CopyText!=plainSource)
            throw new Exception("Plain streaming duplicated or lost visible/copied text.");
        var stable=new ChatMessageBody();
        stable.UpdateStreaming("First completed block\n\nSecond",font,brush);
        var committedBlock=stable.Document.Blocks.FirstBlock;
        var buildsBefore=stable.StreamBlockBuildCount;
        stable.UpdateStreaming("First completed block\n\nSecond continues",font,brush);
        if(!ReferenceEquals(committedBlock,stable.Document.Blocks.FirstBlock)||stable.StreamBlockBuildCount!=buildsBefore)
            throw new Exception("A completed Markdown block was rebuilt while its following paragraph streamed.");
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
        var cancelled=new ChatMessageBody();cancelled.UpdateStreaming("Temporary text",font,brush);
        cancelled.SetPlain("Temporary text");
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
        }
        finally{SynchronizationContext.SetSynchronizationContext(oldContext);}
    }

    static void RunFrameDiagnostic()
    {
        string[] samples=[
            "A streamed sentence whose words must remain in order while the answer grows.",
            "Русский поток: слова должны оставаться на месте и появляться ровно один раз.",
            "# Header\n\nParagraph with **bold** and [link](https://example.org).\n\n- first\n- second\n\n```csharp\nint n = 1;\n```\n\n| A | B |\n| --- | --- |\n| x | y |"
        ];
        foreach(var sample in samples)
        {
            var body=new ChatMessageBody{Width=620};
            using var host=new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("Stream frame diagnostic")
                {Width=660,Height=440,WindowStyle=unchecked((int)0x80000000)});
            var root=new ScrollViewer{Width=640,Height=400,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=body};
            host.RootVisual=root;
            var font=new FontFamily("Segoe UI");var brush=Brushes.White;
            int updates=0,visibleRevisions=0,visibleMismatches=0;long blockBuilds=0;
            string prior="";
            int step=sample.Length<200?1:8;
            for(int i=Math.Min(step,sample.Length);;i=Math.Min(i+step,sample.Length))
            {
                body.UpdateStreaming(sample[..i],font,brush);root.UpdateLayout();
                updates++;blockBuilds=Math.Max(blockBuilds,(long)(typeof(ChatMessageBody).GetProperty("StreamBlockBuildCount",BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(body)??0L));
                var now=VisibleText(body);
                if(prior.Length>0&&!now.StartsWith(prior,StringComparison.Ordinal))visibleRevisions++;
                if(sample==samples[0]||sample==samples[1])
                    if(!now.TrimEnd('\r','\n').Equals(sample[..i],StringComparison.Ordinal))visibleMismatches++;
                prior=now;
                if(i==sample.Length)break;
            }
            double streamExtent=InnerScroll(body)?.ExtentHeight??body.ActualHeight;
            body.SetFormatted(sample,font,brush);root.UpdateLayout();
            double finalExtent=InnerScroll(body)?.ExtentHeight??body.ActualHeight;
            if(sample==samples[0]||sample==samples[1])
            {
                if(visibleMismatches!=0||visibleRevisions!=0)throw new Exception($"Plain streaming text changed or duplicated across frames: mismatches={visibleMismatches}, revisions={visibleRevisions}.");
                if(blockBuilds>updates/8)throw new Exception($"Plain streaming tail was rebuilt too often: builds={blockBuilds}, frames={updates}.");
            }
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{kind="markdown-frame-diagnostic",sourceChars=sample.Length,updates,blockBuilds,visibleRevisions,visibleMismatches,streamExtentDip=Math.Round(streamExtent,1),finalExtentDip=Math.Round(finalExtent,1),extentDeltaDip=Math.Round(finalExtent-streamExtent,1)}));
        }
        string resizeSource="A long wrapped paragraph that changes width while it streams, followed by a list.\n\n- first\n- second\n\n";
        foreach(double width in new[]{420d,620d,880d})
        {
            var body=new ChatMessageBody{Width=420};
            using var host=new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("Stream width diagnostic")
                {Width=460,Height=440,WindowStyle=unchecked((int)0x80000000)});
            var root=new ScrollViewer{Width=440,Height=400,Content=body};host.RootVisual=root;
            var font=new FontFamily("Segoe UI");var brush=Brushes.White;
            int halfway=resizeSource.Length/2;
            for(int i=17;i<halfway;i+=17)body.UpdateStreaming(resizeSource[..i],font,brush);
            body.UpdateStreaming(resizeSource[..halfway],font,brush);
            body.Width=width;root.Width=width+20;root.UpdateLayout();
            for(int i=halfway+17;i<resizeSource.Length;i+=17)body.UpdateStreaming(resizeSource[..i],font,brush);
            body.UpdateStreaming(resizeSource,font,brush);root.UpdateLayout();
            double streamExtent=InnerScroll(body)?.ExtentHeight??body.ActualHeight;
            body.SetFormatted(resizeSource,font,brush);root.UpdateLayout();
            double finalExtent=InnerScroll(body)?.ExtentHeight??body.ActualHeight;
            if(Math.Abs(finalExtent-streamExtent)>1.0)throw new Exception($"Streaming/final height differs at width {width}: {finalExtent-streamExtent:F1} DIP.");
        }
        string unit="## Проверка потока / Streaming\n\nТекст с **жирным** и *курсивом*, [ссылка](https://example.org).\n\n"+
            "- Первый пункт\n  - Вложенный пункт\n\n> Цитата\n\n```csharp\n  int answer = 42;\n  Console.WriteLine(answer);\n```\n\n"+
            "| Name | Value |\n| --- | ---: |\n| **Alpha** | 42 |\n\n";
        var stress=string.Concat(Enumerable.Repeat(unit,45));
        var stressBody=new ChatMessageBody{Width=620};
        using(var host=new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("Long Markdown stream diagnostic")
            {Width=660,Height=440,WindowStyle=unchecked((int)0x80000000)}))
        {
            var root=new ScrollViewer{Width=640,Height=400,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=stressBody};host.RootVisual=root;
            var font=new FontFamily("Segoe UI");var brush=Brushes.White;int updates=0;long builds=0;
            const int step=256;
            for(int i=step;i<stress.Length;i+=step){stressBody.UpdateStreaming(stress[..i],font,brush);updates++;builds=Math.Max(builds,stressBody.StreamBlockBuildCount);}
            stressBody.UpdateStreaming(stress,font,brush);updates++;builds=Math.Max(builds,stressBody.StreamBlockBuildCount);root.UpdateLayout();
            double streamExtent=InnerScroll(stressBody)?.ExtentHeight??stressBody.ActualHeight;
            stressBody.SetFormatted(stress,font,brush);root.UpdateLayout();double finalExtent=InnerScroll(stressBody)?.ExtentHeight??stressBody.ActualHeight;
            if(Math.Abs(finalExtent-streamExtent)>1.0)throw new Exception($"Streaming/final Markdown height differs by {finalExtent-streamExtent:F1} DIP.");
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{kind="markdown-long-frame-diagnostic",sourceChars=stress.Length,updates,blockBuilds=builds,streamExtentDip=Math.Round(streamExtent,1),finalExtentDip=Math.Round(finalExtent,1),extentDeltaDip=Math.Round(finalExtent-streamExtent,1)}));
        }
    }

    static string VisibleText(DependencyObject root)
    {
        if(root is ChatMessageBody body)return DocumentText(body.Document);
        if(root is TextBox box)return box.Text;
        if(root is TextBlock block)return string.Concat(block.Inlines.Select(InlineText));
        if(root is Border border&&border.Child!=null)return VisibleText(border.Child);
        if(root is Panel panel)return string.Join("",panel.Children.Cast<UIElement>().Select(VisibleText));
        if(root is ScrollViewer scroll&&scroll.Content is DependencyObject content)return VisibleText(content);
        return "";
    }

    static string DocumentText(FlowDocument document)=>string.Join("",document.Blocks.Cast<Block>().Select(block=>block is BlockUIContainer ui&&ui.Child is DependencyObject child?VisibleText(child):new TextRange(block.ContentStart,block.ContentEnd).Text));

    static string InlineText(Inline inline)=>inline switch
    {
        Run run=>run.Text,
        Span span=>string.Concat(span.Inlines.Select(InlineText)),
        LineBreak=>"\n",
        _=>inline.ToString()??""
    };

    static ScrollViewer? InnerScroll(DependencyObject root)
    {
        if(root is ScrollViewer viewer&&viewer!=LogicalTreeHelper.GetParent(root))return viewer;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {var result=InnerScroll(VisualTreeHelper.GetChild(root,i));if(result!=null)return result;}
        return null;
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
