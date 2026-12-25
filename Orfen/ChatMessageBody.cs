using System.Windows.Documents;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Diagnostics;
using FontFamily = System.Windows.Media.FontFamily;
using Brush = System.Windows.Media.Brush;

namespace Orfen;

internal sealed class ChatMessageBody : Emoji.Wpf.RichTextBox
{
    string? formattedCopy;
    string? originalSource;
    ChatMarkdownStream? streaming;
    ChatMarkdownStream? lastStream;
    FlowDocument? plainStreamDocument;
    Paragraph? plainStreamParagraph;
    Run? plainStreamRun;
    string plainStreamSource="";
    string streamSource="";
    FontFamily? streamFont;
    Brush? streamBrush;
    TextPointer? selectionAnchor;
    int documentVersion;
    Task<bool>? pendingFinish;
    internal bool IsStreaming => streaming!=null;
    internal string? AuthorLabel {get;set;}
    internal int StreamParseCount => (streaming??lastStream)?.ParseCount ?? 0;
    internal long StreamProcessedChars => (streaming??lastStream)?.ProcessedChars ?? 0;
    internal long StreamBlockBuildCount => (streaming??lastStream)?.BlockBuildCount ?? 0;
    internal string? StreamError => (streaming??lastStream)?.LastError;
    internal bool HasActiveSelection => selectionAnchor!=null || !Selection.IsEmpty ||
        (IsKeyboardFocusWithin && System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox box && box.SelectionLength>0);

    public ChatMessageBody()
    {
        // Read-only documents can still host clickable links and code-copy buttons.
        IsReadOnly = true;
        IsUndoEnabled = false;
        IsDocumentEnabled = true;
        PreviewMouseLeftButtonDown+=BeginPreviewSelection;
        PreviewMouseMove+=(_,e)=>
        {
            if(selectionAnchor==null || e.LeftButton!=MouseButtonState.Pressed)return;
            var end=GetPositionFromPoint(e.GetPosition(this),true);
            if(end!=null)Selection.Select(selectionAnchor,end);
        };
        PreviewMouseLeftButtonUp+=(_,_)=>EndPreviewSelection();
        LostMouseCapture+=(_,_)=>{selectionAnchor=null;};
    }

    void EndPreviewSelection()
    {
        if(selectionAnchor==null)return;
        selectionAnchor=null;
        if(IsMouseCaptured)ReleaseMouseCapture();
    }

    void BeginPreviewSelection(object sender,MouseButtonEventArgs e)
    {
        if(streaming==null || streamFont==null || streamBrush==null)return;
        // Embedded links, code text boxes and copy buttons keep their own input.
        for(DependencyObject? item=e.OriginalSource as DependencyObject;item!=null && item!=this;)
        {
            if(item is Hyperlink or System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.TextBox)return;
            item=item is FrameworkContentElement content ? content.Parent :
                item is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(item) : null;
        }
        var point=e.GetPosition(this);
        SetFormatted(streamSource,streamFont,streamBrush);
        UpdateLayout(); Focus();
        selectionAnchor=GetPositionFromPoint(point,true);
        if(selectionAnchor==null)return;
        Selection.Select(selectionAnchor,selectionAnchor);
        CaptureMouse(); e.Handled=true;
    }

    internal string CopyMarkdown => originalSource ?? formattedCopy ?? Text;
    internal string CopyText => CopyMarkdown;
    internal string CopyPlainText => ChatMarkdownParser.PlainText(CopyMarkdown);
    internal void SetOriginalSource(string source) => originalSource=source;

    internal void SetPlain(string text)
    {
        originalSource=text;
        documentVersion++;
        streaming=null;lastStream=null;plainStreamDocument=null;plainStreamParagraph=null;plainStreamRun=null;plainStreamSource="";
        if (formattedCopy != null) Text = string.Empty;
        formattedCopy = null;
        Text = text;
    }

    internal void SetFormatted(string source, FontFamily font, Brush foreground)
    {
        originalSource=source;
        documentVersion++;
        plainStreamDocument=null;plainStreamParagraph=null;plainStreamRun=null;plainStreamSource="";
        if(streaming is { } current)
        {
            streaming=null; lastStream=current;
            current.RecordFullRender(source.Length);
        }
        var document = ChatMarkdownRenderer.Render(source, font, foreground, this);
        // Embedded code and table controls are absent from WPF TextRange.Text.
        // Copy the original message so their contents remain available.
        formattedCopy = source;
        Document = document;
    }

    // Build the final document in short UI-thread batches. Parsing is pure
    // Markdig work and can run off the dispatcher.
    internal Task<bool> FinishStreamingAsync(string source,FontFamily font,Brush foreground)
    {
        if(pendingFinish is {IsCompleted:false})return pendingFinish;
        return pendingFinish=FinishStreamingCoreAsync(source,font,foreground);
    }

    async Task<bool> FinishStreamingCoreAsync(string source,FontFamily font,Brush foreground)
    {
        if(streaming==null){SetFormatted(source,font,foreground);return true;}
        int version=++documentVersion;
        try
        {
            var parsed=await Task.Run(()=>ChatMarkdownParser.Parse(source).ToArray());
            if(version!=documentVersion || HasActiveSelection)return false;
            var document=ChatMarkdownRenderer.CreateDocument(font,foreground);
            var batch=Stopwatch.StartNew();
            foreach(var block in parsed)
            {
                document.Blocks.Add(ChatMarkdownRenderer.RenderBlock(block,source,foreground,this));
                if(batch.ElapsedMilliseconds<8)continue;
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
                if(version!=documentVersion || HasActiveSelection)return false;
                batch.Restart();
            }
            if(document.Blocks.Count==0)document.Blocks.Add(new Paragraph());
            if(version!=documentVersion || HasActiveSelection)return false;
            lastStream=streaming;streaming=null;
            lastStream?.RecordFullRender(source.Length);
            formattedCopy=source;Document=document;
            return true;
        }
        catch(Exception)
        {
            if(version!=documentVersion || HasActiveSelection)return false;
            SetFormatted(source,font,foreground);
            return true;
        }
    }

    internal void UpdateStreaming(string source, FontFamily font, Brush foreground)
    {
        originalSource=source;
        documentVersion++;
        plainStreamDocument=null;plainStreamParagraph=null;plainStreamRun=null;plainStreamSource="";
        if(streaming==null)
        {
            lastStream=null;
            streaming=new ChatMarkdownStream(font,foreground,this);
            Document=streaming.Document;
        }
        streaming.Update(source);
        streamSource=source; streamFont=font; streamBrush=foreground;
        formattedCopy=source;
    }

    // The non-Markdown display path also receives cumulative snapshots. Keep
    // one live WPF run and append only its new suffix instead of replacing the
    // whole RichTextBox document on each 75 ms display flush.
    internal void UpdatePlainStreaming(string source,FontFamily font,Brush foreground)
    {
        originalSource=source;formattedCopy=source;documentVersion++;
        if(plainStreamDocument==null||!source.StartsWith(plainStreamSource,StringComparison.Ordinal))
        {
            streaming=null;lastStream=null;
            plainStreamDocument=ChatMarkdownRenderer.CreateDocument(font,foreground);
            plainStreamParagraph=new Paragraph{Margin=new Thickness(0)};
            plainStreamRun=new Run(source);plainStreamParagraph.Inlines.Add(plainStreamRun);
            plainStreamDocument.Blocks.Add(plainStreamParagraph);Document=plainStreamDocument;
        }
        else if(source.Length>plainStreamSource.Length)
        {
            if(plainStreamRun==null||plainStreamParagraph==null)
            {
                plainStreamParagraph=new Paragraph{Margin=new Thickness(0)};
                plainStreamRun=new Run();plainStreamParagraph.Inlines.Add(plainStreamRun);
                plainStreamDocument.Blocks.Add(plainStreamParagraph);
            }
            plainStreamRun.Text+=source[plainStreamSource.Length..];
        }
        plainStreamSource=source;
    }
}
