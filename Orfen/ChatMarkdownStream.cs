using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Data;
using Markdig.Syntax;
using Block = System.Windows.Documents.Block;
using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;
using WpfList = System.Windows.Documents.List;

namespace Orfen;

// Tracks natural content height separately from the one-line spacer. The
// content panel remains unconstrained, so SizeChanged continues to report
// real shrinkage even while a small amount of space is retained.
internal sealed class ChatStreamHeightReservation
{
    const double Epsilon=0.5;
    double? width,height,retainedHeight;
    internal double ReservedDip { get; private set; }

    internal double Observe(double naturalWidth,double naturalHeight,double lineHeight)
    {
        if(!double.IsFinite(naturalWidth)||!double.IsFinite(naturalHeight)||naturalWidth<0||naturalHeight<0)
            return ReservedDip;
        lineHeight=Math.Max(0,lineHeight);
        if(width is null||height is null||Math.Abs(naturalWidth-width.Value)>Epsilon)
        {
            Reset();width=naturalWidth;height=naturalHeight;
            return ReservedDip;
        }

        double delta=naturalHeight-height.Value;
        if(delta< -Epsilon)
        {
            if(-delta>lineHeight+Epsilon)
            {
                ReservedDip=0;retainedHeight=naturalHeight;
            }
            else
            {
                retainedHeight=Math.Max(retainedHeight??height.Value,height.Value+ReservedDip);
                ReservedDip=Math.Min(lineHeight,Math.Max(0,retainedHeight.Value-naturalHeight));
            }
        }
        else if(delta>Epsilon&&retainedHeight.HasValue)
        {
            ReservedDip=Math.Min(lineHeight,Math.Max(0,retainedHeight.Value-naturalHeight));
            if(ReservedDip<=Epsilon){ReservedDip=0;retainedHeight=naturalHeight;}
        }
        height=naturalHeight;
        return ReservedDip;
    }

    internal void Reset(double? naturalWidth=null,double? naturalHeight=null)
    {
        ReservedDip=0;retainedHeight=null;width=naturalWidth;height=naturalHeight;
    }
}

// A lightweight WPF preview keeps the RichTextBox's document structure fixed
// while streaming. The final message always uses the normal document renderer.
internal sealed class ChatMarkdownStream
{
    readonly FrameworkElement host;
    readonly Brush foreground;
    readonly FontFamily font;
    readonly StackPanel panel=new();
    readonly StackPanel contentPanel=new();
    readonly FrameworkElement reserveSpacer=new(){Height=0,IsHitTestVisible=false,Focusable=false};
    readonly ChatStreamHeightReservation heightReservation=new();
    readonly List<FrameworkElement> tail=[];
    string previous="";
    int committed, pendingChars, pendingUpdates;
    TextBlock? pendingText;
    ChatMarkdownElements.CodeState? openCode;
    int codeContentStart, fenceLength;
    char fenceChar;

    internal FlowDocument Document { get; }
    internal int ParseCount { get; private set; }
    internal long ProcessedChars { get; private set; }
    internal long BlockBuildCount { get; private set; }
    internal string? LastError { get; private set; }
    internal double HeightReserveDip=>heightReservation.ReservedDip;

    internal ChatMarkdownStream(FontFamily font, Brush foreground, FrameworkElement host)
    {
        this.host=host; this.foreground=foreground; this.font=font;
        Document=ChatMarkdownRenderer.CreateDocument(font,foreground);
        BindingOperations.SetBinding(panel,FrameworkElement.MaxWidthProperty,
            new System.Windows.Data.Binding(nameof(FrameworkElement.MaxWidth)){Source=host,FallbackValue=600d});
        panel.Children.Add(contentPanel);panel.Children.Add(reserveSpacer);
        contentPanel.SizeChanged+=ContentPanel_SizeChanged;
        Document.Blocks.Add(new BlockUIContainer(panel){Margin=new Thickness(0)});
    }

    void ContentPanel_SizeChanged(object sender,SizeChangedEventArgs e)
    {
        // The inner panel excludes the spacer and continues reporting natural
        // content height while the outer panel holds at most one line.
        reserveSpacer.Height=heightReservation.Observe(e.NewSize.Width,e.NewSize.Height,UiLayout.Chat.LineHeight);
    }

    internal void ClearHeightReserve()
    {
        heightReservation.Reset(contentPanel.ActualWidth,contentPanel.ActualHeight);
        reserveSpacer.Height=0;
    }

    internal void Update(string source)
    {
        if(source==previous)return;
        if(source.Length<committed || !source.StartsWith(previous,StringComparison.Ordinal))
        {
            contentPanel.Children.Clear(); tail.Clear(); committed=0; previous="";
            pendingText=null; openCode=null; pendingChars=0; pendingUpdates=0;
        }
        bool codeNeedsReparse=openCode!=null &&
            (source.AsSpan(previous.Length).Contains('\r') ||
             (source.AsSpan(previous.Length).IndexOf(fenceChar)>=0 &&
              HasClosingFence(source,Math.Max(codeContentStart,previous.LastIndexOf('\n')+1))));
        if(openCode!=null && !codeNeedsReparse)
        {
            openCode.Append(source[previous.Length..]); previous=source; return;
        }
        // Show raw new characters immediately and format the changing tail in
        // small batches. Completed blocks remain in the visual tree.
        if(!codeNeedsReparse && tail.Count>0 && pendingChars+source.Length-previous.Length<128 && pendingUpdates<3)
        {
            pendingText??=tail.LastOrDefault() as TextBlock;
            if(pendingText==null)
            {
                pendingText=NewText(); contentPanel.Children.Add(pendingText); tail.Add(pendingText);
            }
            pendingText.Inlines.Add(new Run(source[previous.Length..]));
            pendingChars+=source.Length-previous.Length; pendingUpdates++;
            previous=source; return;
        }
        pendingText=null; pendingChars=0; pendingUpdates=0; openCode=null;
        foreach(var element in tail)contentPanel.Children.Remove(element);
        tail.Clear();
        string suffix=source[committed..];
        try
        {
            ParseCount++; ProcessedChars+=suffix.Length;
            var parsed=ChatMarkdownParser.Parse(suffix).ToArray();
            foreach(var item in parsed)
            {
                var block=ChatMarkdownRenderer.RenderBlock(item,suffix,foreground,host,streamingPreview:true);
                var element=Present(block);
                contentPanel.Children.Add(element); tail.Add(element); BlockBuildCount++;
            }
            int keep=0, boundary=0;
            for(int i=1;i<parsed.Length;i++)
            {
                int start=parsed[i].Span.Start;
                if(start<=0 || start>suffix.Length)continue;
                int lineStart=suffix.LastIndexOf('\n',start-1)+1;
                if(!BlankLineBefore(suffix,lineStart) || ContainsPotentialReference(suffix.AsSpan(0,lineStart)))continue;
                keep=i; boundary=lineStart;
            }
            if(keep>0){tail.RemoveRange(0,keep); committed+=boundary;}
            if(tail.Count==1 && parsed.Length==keep+1 &&
               parsed[keep] is FencedCodeBlock fence && fence.IndentCount==0 &&
               fence.ClosingFencedCharCount==0 && fence.Span.Start==boundary &&
               !suffix.Contains('\r') && tail[0] is Border { Tag: ChatMarkdownElements.CodeState state })
            {
                int newline=source.IndexOf('\n',committed);
                if(newline>=0 && ChatMarkdownRenderer.CodeContent(fence)==source[(newline+1)..])
                {
                    openCode=state; codeContentStart=newline+1;
                    fenceChar=fence.FencedChar; fenceLength=fence.OpeningFencedCharCount;
                }
            }
        }
        catch(Exception error)
        {
            LastError=error.ToString();
            contentPanel.Children.Clear(); tail.Clear(); committed=0;
            var fallback=NewText(); fallback.Text=source; contentPanel.Children.Add(fallback); tail.Add(fallback);
        }
        previous=source;
    }

    TextBlock NewText()=>new(){FontFamily=font,FontSize=UiTypography.AuxiliaryTitle,
        Foreground=foreground,TextWrapping=TextWrapping.Wrap,LineHeight=UiLayout.Chat.LineHeight};
    static Thickness Margin(Thickness value)=>new(
        double.IsNaN(value.Left)?0:value.Left,double.IsNaN(value.Top)?0:value.Top,
        double.IsNaN(value.Right)?0:value.Right,double.IsNaN(value.Bottom)?0:value.Bottom);

    FrameworkElement Present(Block block,Brush? inheritedForeground=null)
    {
        switch(block)
        {
            case Paragraph paragraph:
                var text=NewText();
                if(inheritedForeground!=null)text.Foreground=inheritedForeground;
                text.Margin=Margin(paragraph.Margin);
                if(paragraph.ReadLocalValue(TextElement.FontSizeProperty)!=DependencyProperty.UnsetValue)
                {text.FontSize=paragraph.FontSize;text.LineHeight=double.NaN;}
                if(paragraph.ReadLocalValue(TextElement.FontWeightProperty)!=DependencyProperty.UnsetValue)
                    text.FontWeight=paragraph.FontWeight;
                if(paragraph.BorderThickness.Bottom>0)
                    return new Border{BorderBrush=paragraph.BorderBrush,BorderThickness=paragraph.BorderThickness,Margin=Margin(paragraph.Margin)};
                while(paragraph.Inlines.FirstInline is { } inline)
                {paragraph.Inlines.Remove(inline); text.Inlines.Add(inline);}
                return text;
            case BlockUIContainer ui when ui.Child is FrameworkElement child:
                ui.Child=null; child.Margin=Margin(ui.Margin); return child;
            case Section section:
                var sectionPanel=new StackPanel{Margin=Margin(section.Margin)};
                var sectionForeground=section.ReadLocalValue(TextElement.ForegroundProperty)!=DependencyProperty.UnsetValue?section.Foreground:inheritedForeground;
                foreach(var inner in section.Blocks.ToArray())sectionPanel.Children.Add(Present(inner,sectionForeground));
                if(section.BorderThickness.Left>0)
                    return new Border{BorderBrush=section.BorderBrush,BorderThickness=section.BorderThickness,
                        Padding=section.Padding,Margin=sectionPanel.Margin,Child=ClearMargin(sectionPanel)};
                return sectionPanel;
            case WpfList list:
                var items=new StackPanel{Margin=Margin(list.Margin)}; int number=list.StartIndex;
                foreach(var item in list.ListItems.ToArray())
                {
                    var row=new DockPanel();
                    var marker=NewText(); marker.Text=list.MarkerStyle==TextMarkerStyle.Decimal?$"{number++}.":"•";
                    marker.Width=22; DockPanel.SetDock(marker,Dock.Left); row.Children.Add(marker);
                    var content=new StackPanel();
                    foreach(var inner in item.Blocks.ToArray())content.Children.Add(Present(inner,inheritedForeground));
                    row.Children.Add(content); items.Children.Add(row);
                }
                return items;
            default:
                var fallback=NewText(); fallback.Text=new TextRange(block.ContentStart,block.ContentEnd).Text;
                return fallback;
        }
    }

    static FrameworkElement ClearMargin(FrameworkElement element){element.Margin=new Thickness(0);return element;}

    static bool BlankLineBefore(string source,int start)
    {
        if(start<2)return false;
        int end=start-1, begin=source.LastIndexOf('\n',end-1)+1;
        for(int i=begin;i<end;i++)if(source[i] is not (' ' or '\t' or '\r'))return false;
        return true;
    }
    static bool ContainsPotentialReference(ReadOnlySpan<char> source)
    {
        // Inline links have their destination already. Reference links can
        // depend on a definition that arrives later, so retain that tail.
        for(int i=0;i<source.Length;i++)
        {
            if(source[i]!='[')continue;
            int close=source[(i+1)..].IndexOf(']');
            if(close<0)return true;
            close+=i+1;
            if(source[(i+1)..close].Contains('[') || close+1>=source.Length || source[close+1]!='(')
                return true;
            int end=source[(close+2)..].IndexOf(')');
            if(end<0 || source[(close+2)..(close+2+end)].Contains('\n'))return true;
            i=close+2+end;
        }
        return false;
    }
    bool HasClosingFence(string source,int start)
    {
        while(start<source.Length)
        {
            int end=source.IndexOf('\n',start); if(end<0)end=source.Length;
            int i=start; while(i<end && i-start<3 && source[i]==' ')i++;
            int marker=i; while(i<end && source[i]==fenceChar)i++;
            if(i-marker>=fenceLength)
            {
                while(i<end && source[i] is ' ' or '\t' or '\r')i++;
                if(i==end)return true;
            }
            start=end+1;
        }
        return false;
    }
    internal void RecordFullRender(int sourceLength){ParseCount++;ProcessedChars+=sourceLength;}
}
