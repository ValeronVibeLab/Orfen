using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Markdig.Syntax;
using Block = System.Windows.Documents.Block;
using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;

namespace Orfen;

// Streaming and final messages share the same WPF document blocks. Completed
// Markdown blocks stay in the document; only the unfinished tail is reparsed
// when a new Markdown boundary can change its meaning.
internal sealed class ChatMarkdownStream
{
    readonly FrameworkElement host;
    readonly Brush foreground;
    readonly FontFamily font;
    readonly List<Block> tail=[];
    string previous="";
    int committed;
    Paragraph? pendingParagraph;
    Run? pendingRun;
    ChatMarkdownElements.CodeState? openCode;
    int codeContentStart,fenceLength;
    char fenceChar;

    internal FlowDocument Document { get; }
    internal int ParseCount { get; private set; }
    internal long ProcessedChars { get; private set; }
    internal long BlockBuildCount { get; private set; }
    internal string? LastError { get; private set; }

    internal ChatMarkdownStream(FontFamily font,Brush foreground,FrameworkElement host)
    {
        this.host=host;this.foreground=foreground;this.font=font;
        Document=ChatMarkdownRenderer.CreateDocument(font,foreground);
    }

    internal void Update(string source)
    {
        if(source==previous)return;
        if(source.Length<committed||!source.StartsWith(previous,StringComparison.Ordinal))
        {
            Document.Blocks.Clear();tail.Clear();committed=0;previous="";
            pendingParagraph=null;pendingRun=null;openCode=null;
        }

        var delta=source.AsSpan(previous.Length);
        bool codeNeedsReparse=openCode!=null&&
            (delta.Contains('\r')||(delta.IndexOf(fenceChar)>=0&&
             HasClosingFence(source,Math.Max(codeContentStart,previous.LastIndexOf('\n')+1))));
        if(openCode!=null&&!codeNeedsReparse)
        {
            openCode.Append(source[previous.Length..]);previous=source;return;
        }

        // Most token batches contain ordinary text. Append directly to the
        // mutable paragraph instead of detaching and rebuilding the whole tail
        // every few display ticks. Syntax and block delimiters still trigger a
        // canonical parse so Markdown formatting remains live.
        if(!codeNeedsReparse&&!ContainsMarkdownBoundary(delta))
        {
            AppendLiteral(delta.ToString());previous=source;return;
        }

        pendingParagraph=null;pendingRun=null;openCode=null;
        foreach(var block in tail)Document.Blocks.Remove(block);
        tail.Clear();
        string suffix=source[committed..];
        try
        {
            ParseCount++;ProcessedChars+=suffix.Length;
            var parsed=ChatMarkdownParser.Parse(suffix).ToArray();
            foreach(var item in parsed)
            {
                var block=ChatMarkdownRenderer.RenderBlock(item,suffix,foreground,host,streamingPreview:true);
                Document.Blocks.Add(block);tail.Add(block);BlockBuildCount++;
            }
            int keep=0,boundary=0;
            for(int i=1;i<parsed.Length;i++)
            {
                int start=parsed[i].Span.Start;
                if(start<=0||start>suffix.Length)continue;
                int lineStart=suffix.LastIndexOf('\n',start-1)+1;
                if(!BlankLineBefore(suffix,lineStart)||ContainsPotentialReference(suffix.AsSpan(0,lineStart)))continue;
                keep=i;boundary=lineStart;
            }
            if(keep>0){tail.RemoveRange(0,keep);committed+=boundary;}
            if(tail.Count>0&&parsed.Length>keep&&parsed[^1] is ParagraphBlock)
                pendingParagraph=Document.Blocks.LastBlock as Paragraph;

            if(tail.Count==1&&parsed.Length==keep+1&&
               parsed[keep] is FencedCodeBlock fence&&fence.IndentCount==0&&
               fence.ClosingFencedCharCount==0&&fence.Span.Start==boundary&&
               !suffix.Contains('\r')&&tail[0] is BlockUIContainer{Child:Border{Tag:ChatMarkdownElements.CodeState state}})
            {
                int newline=source.IndexOf('\n',committed);
                if(newline>=0&&ChatMarkdownRenderer.CodeContent(fence)==source[(newline+1)..])
                {
                    openCode=state;codeContentStart=newline+1;
                    fenceChar=fence.FencedChar;fenceLength=fence.OpeningFencedCharCount;
                }
            }
        }
        catch(Exception error)
        {
            LastError=error.ToString();Document.Blocks.Clear();tail.Clear();committed=0;
            var fallback=new Paragraph(new Run(source)){Margin=new Thickness(0)};
            Document.Blocks.Add(fallback);tail.Add(fallback);pendingParagraph=fallback;
        }
        previous=source;
    }

    void AppendLiteral(string delta)
    {
        if(delta.Length==0)return;
        pendingParagraph??=tail.LastOrDefault() as Paragraph;
        if(pendingParagraph==null)
        {
            pendingParagraph=new Paragraph{Margin=new Thickness(0,0,0,UiLayout.Chat.Gap)};
            Document.Blocks.Add(pendingParagraph);tail.Add(pendingParagraph);
        }
        if(pendingRun==null||pendingRun.Parent!=pendingParagraph)
        {
            pendingRun=new Run();pendingParagraph.Inlines.Add(pendingRun);
        }
        pendingRun.Text+=delta;
    }

    static bool ContainsMarkdownBoundary(ReadOnlySpan<char> delta)
    {
        foreach(char c in delta)
            if(c is '\r' or '\n' or '`' or '*' or '_' or '~' or '[' or ']' or '(' or ')' or
               '!' or '<' or '>' or '\\')return true;
        return false;
    }

    static bool BlankLineBefore(string source,int start)
    {
        if(start<2)return false;
        int end=start-1,begin=source.LastIndexOf('\n',end-1)+1;
        for(int i=begin;i<end;i++)if(source[i] is not (' ' or '\t' or '\r'))return false;
        return true;
    }

    static bool ContainsPotentialReference(ReadOnlySpan<char> source)
    {
        for(int i=0;i<source.Length;i++)
        {
            if(source[i]!='[')continue;
            int close=source[(i+1)..].IndexOf(']');if(close<0)return true;
            close+=i+1;
            if(source[(i+1)..close].Contains('[')||close+1>=source.Length||source[close+1]!='(')return true;
            int end=source[(close+2)..].IndexOf(')');
            if(end<0||source[(close+2)..(close+2+end)].Contains('\n'))return true;
            i=close+2+end;
        }
        return false;
    }

    bool HasClosingFence(string source,int start)
    {
        while(start<source.Length)
        {
            int end=source.IndexOf('\n',start);if(end<0)end=source.Length;
            int i=start;while(i<end&&i-start<3&&source[i]==' ')i++;
            int marker=i;while(i<end&&source[i]==fenceChar)i++;
            if(i-marker>=fenceLength)
            {
                while(i<end&&source[i] is ' ' or '\t' or '\r')i++;
                if(i==end)return true;
            }
            start=end+1;
        }
        return false;
    }

    internal void RecordFullRender(int sourceLength){ParseCount++;ProcessedChars+=sourceLength;}
}
