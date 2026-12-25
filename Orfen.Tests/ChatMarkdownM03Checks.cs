using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Interop;
using Markdig.Syntax;
using Orfen;

internal static class ChatMarkdownM03Checks
{
    internal static void Run()
    {
        Exception? error=null;
        var thread=new Thread(()=>{try{CheckAll();}catch(Exception ex){error=ex;}});
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        if(error!=null)throw new Exception("M03: "+error,error);
    }

    static void CheckAll()
    {
        static void Check(bool value,string label){if(!value)throw new Exception(label);}
        static FlowDocument Render(string value)=>ChatMarkdownRenderer.RenderCore(value,new FontFamily("Segoe UI"),Brushes.White);
        const string fenced="\u0060\u0060\u0060csharp\r\n  alpha  \r\n\tbeta\r\n\u0060\u0060\u0060";
        var parsed=ChatMarkdownParser.Parse(fenced);
        var code=parsed.OfType<CodeBlock>().Single();
        var content=ChatMarkdownRenderer.CodeContent(code);
        Check(content=="  alpha  \r\n\tbeta\r\n", "Code differs: "+System.Text.Json.JsonSerializer.Serialize(content));
        Check(Render(fenced).Blocks.OfType<BlockUIContainer>().Any(), "Code block missing");
        var inline=(Paragraph)Render("Text \u0060x  y\u0060 end").Blocks.FirstBlock!;
        Check(inline.Inlines.OfType<Run>().Any(r=>r.Text=="x  y"&&r.FontFamily.Source.Contains("Consolas")), "Inline code");
        const string table="| Left | Center | Right |\n| :--- | :---: | ---: |\n| **bold** | middle | end |";
        var doc=Render(table);
        var container=doc.Blocks.OfType<BlockUIContainer>().Single();
        var scroll=(ScrollViewer)container.Child;
        var grid=(Grid)scroll.Content;
        Check(grid.ColumnDefinitions.Count==3 && grid.RowDefinitions.Count==2,$"Table dimensions {grid.ColumnDefinitions.Count}x{grid.RowDefinitions.Count}");
        var cells=grid.Children.OfType<Border>().Where(b=>b.Child is TextBlock).Select(b=>(TextBlock)b.Child).ToArray();
        Check(cells.Any(t=>t.TextAlignment==TextAlignment.Center)&&cells.Any(t=>t.TextAlignment==TextAlignment.Right),"Alignment");
        Check(cells.SelectMany(t=>t.Inlines.OfType<Span>()).Any(s=>s.FontWeight==FontWeights.Bold),"Cell formatting");
        var wide=Render("|"+string.Join("|",Enumerable.Repeat("x",20))+"|\n|"+string.Join("|",Enumerable.Repeat("---",20))+"|\n|"+string.Join("|",Enumerable.Repeat("long text",20))+"|");
        Check(wide.Blocks.OfType<BlockUIContainer>().Any(),"Wide table");
        Check(ChatLinkPolicy.Classify("https://example.org/a")?.Kind==ChatLinkKind.Web,"HTTPS");
        Check(ChatLinkPolicy.Classify("http://example.org")?.Kind==ChatLinkKind.Web,"HTTP");
        string drive="C"+":";
        Check(ChatLinkPolicy.Classify(drive+@"\Users\Example\file.txt")?.Kind==ChatLinkKind.DirectoryOrFile,"Windows path");
        Check(ChatLinkPolicy.Classify("file:///"+drive+"/Example/file.txt")?.Kind==ChatLinkKind.DirectoryOrFile,"File URI");
        Check(ChatLinkPolicy.Classify(drive+"/Example/My%20file.txt")?.Destination==drive+@"\Example\My file.txt","Encoded path");
        foreach(var bad in new[]{"javascript:alert(1)","data:text/plain,x","cmd:foo",@"\\server\share",drive+@"\file.txt:stream","file://server/share"})
            Check(ChatLinkPolicy.Classify(bad)==null,"Unsafe target: "+bad);
        var links=(Paragraph)Render("[site](https://example.org) and https://example.net").Blocks.FirstBlock!;
        Check(links.Inlines.OfType<Hyperlink>().Count()==2,"Links missing");
        var local=(Paragraph)Render("[file]("+drive+"/Example/My%20file.txt)").Blocks.FirstBlock!;
        Check(local.Inlines.OfType<Hyperlink>().Single().ToolTip?.ToString()==drive+@"\Example\My file.txt","Local link destination");
        var codeLink=(Paragraph)Render("\u0060https://example.org\u0060").Blocks.FirstBlock!;
        Check(!codeLink.Inlines.OfType<Hyperlink>().Any(),"Code became link");
        foreach(var partial in new[]{"\u0060\u0060\u0060cs\n  unfinished","[unfinished](https://","| a | b |\n|---|","**unfinished"})
        {
            var partialDoc=Render(partial);
            Check(partialDoc.Blocks.Count>0,"Incomplete");
        }
        var old=new ChatMessage("assistant",table+"\n\n"+fenced);
        _=Render(old.content);
        Check(old.content==table+"\n\n"+fenced,"History changed");
        CheckInteractiveMessage();
    }

    static void CheckInteractiveMessage()
    {
        // Use the same read-only message control as the real chat, including a WPF host.
        var body=new ChatMessageBody { MaxWidth=600 };
        using var host=new HwndSource(new HwndSourceParameters("Orfen message regression")
        { Width=620, Height=400, WindowStyle=unchecked((int)0x80000000) });
        host.RootVisual=body;
        const string sample="[link](https://example.org)\n\n\u0060\u0060\u0060cs\n  int x = 1;\n\u0060\u0060\u0060";
        body.SetFormatted(sample,new FontFamily("Segoe UI"),Brushes.White);
        body.Measure(new Size(600,400));
        body.Arrange(new Rect(0,0,600,400));
        body.UpdateLayout();
        var paragraph=(Paragraph)body.Document.Blocks.FirstBlock!;
        var link=paragraph.Inlines.OfType<Hyperlink>().Single();
        var block=body.Document.Blocks.OfType<BlockUIContainer>().Single();
        var panel=(Grid)((Border)block.Child).Child;
        var copy=panel.Children.OfType<DockPanel>().SelectMany(p=>p.Children.OfType<Button>()).Single();
        var code=panel.Children.OfType<TextBox>().FirstOrDefault() ??
            ((Grid)panel.Children[1]).Children.OfType<TextBox>().Single();
        if(!body.IsReadOnly || !body.IsDocumentEnabled || !body.IsEnabled ||
           !link.IsEnabled || !copy.IsEnabled || !code.IsReadOnly || body.CopyText!=sample)
            throw new Exception("Read-only chat must enable document interactions without enabling editing.");
        body.IsDocumentEnabled=false;
        if(link.IsEnabled || copy.IsEnabled)
            throw new Exception("Expected disabled document to reproduce the original failure.");
    }
}
