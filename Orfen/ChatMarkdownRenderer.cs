using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using FontFamily = System.Windows.Media.FontFamily;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using WpfList = System.Windows.Documents.List;

namespace Orfen;

// Parsing is independent of the WPF presentation and never executes embedded content.
internal static class ChatMarkdownParser
{
    static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseEmphasisExtras(Markdig.Extensions.EmphasisExtras.EmphasisExtraOptions.Strikethrough)
        .UsePipeTables()
        .UseAutoLinks()
        .DisableHtml()
        .Build();

    internal static MarkdownDocument Parse(string source) => Markdown.Parse(source, Pipeline);
    internal static string PlainText(string source)
    {
        try { return Markdown.ToPlainText(source, Pipeline).TrimEnd('\r', '\n'); }
        catch (Exception) { return source; }
    }
}

internal static class ChatMarkdownRenderer
{
    internal static FlowDocument Render(string source, FontFamily font, Brush foreground, FrameworkElement? host = null)
    {
        try
        {
            return RenderCore(source, font, foreground, host);
        }
        catch (Exception)
        {
            // A malformed or unsupported message must remain readable.
            var document = CreateDocument(font, foreground);
            document.Blocks.Add(new Paragraph(new Run(source)) { Margin = new Thickness(0) });
            return document;
        }
    }

    internal static FlowDocument RenderCore(string source, FontFamily font, Brush foreground, FrameworkElement? host = null)
    {
        var parsed = ChatMarkdownParser.Parse(source);
        var document = CreateDocument(font, foreground);
        foreach (var block in parsed)
            document.Blocks.Add(RenderBlock(block, source, foreground, host));
        if (document.Blocks.Count == 0) document.Blocks.Add(new Paragraph());
        return document;
    }

    internal static FlowDocument CreateDocument(FontFamily font, Brush foreground) => new()
    {
        FontFamily = font, FontSize = UiTypography.AuxiliaryTitle,
        Foreground = foreground, PagePadding = new Thickness(0),
        ColumnWidth = double.PositiveInfinity, LineHeight = UiLayout.Chat.LineHeight
    };

    internal static System.Windows.Documents.Block RenderBlock(Markdig.Syntax.Block block, string source, Brush foreground, FrameworkElement? host, bool streamingPreview = false)
    {
        switch (block)
        {
            case HeadingBlock heading:
                var title = new Paragraph
                {
                    FontSize = heading.Level switch { 1 => 20, 2 => 19, 3 => 18, _ => 17 },
                    FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, UiLayout.Chat.Inset, 0, UiLayout.Chat.Gap)
                };
                AddInlines(title.Inlines, heading.Inline, source);
                return title;
            case ParagraphBlock paragraph:
                var p = new Paragraph { Margin = new Thickness(0, 0, 0, UiLayout.Chat.Gap) };
                AddInlines(p.Inlines, paragraph.Inline, source);
                return p;
            case Markdig.Syntax.ListBlock list:
                var items = new WpfList
                {
                    MarkerStyle = list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                    Margin = new Thickness(0, 0, 0, UiLayout.Chat.Gap), Padding = new Thickness(UiLayout.Chat.LargeGap, 0, 0, 0)
                };
                if (list.IsOrdered && int.TryParse(list.OrderedStart, out var start) && start > 0)
                    items.StartIndex = start;
                foreach (var child in list)
                {
                    var item = new ListItem { Margin = new Thickness(0) };
                    if (child is ContainerBlock container)
                        foreach (var inner in container) item.Blocks.Add(RenderBlock(inner, source, foreground, host, streamingPreview));
                    else item.Blocks.Add(new Paragraph(new Run(Slice(child, source))));
                    if (item.Blocks.Count == 0) item.Blocks.Add(new Paragraph());
                    items.ListItems.Add(item);
                }
                return items;
            case QuoteBlock quote:
                var section = new Section
                {
                    Margin = new Thickness(0, UiLayout.Chat.Small, 0, UiLayout.Chat.Gap),
                    Padding = new Thickness(UiLayout.Chat.Gap, 0, 0, 0),
                    BorderThickness = new Thickness(1, 0, 0, 0),
                    BorderBrush = ChatMarkdownElements.ColorBrush("BorderBrush383643"),
                    Foreground = ChatMarkdownElements.ColorBrush("TextBrush9EA8AC")
                };
                foreach (var inner in quote) section.Blocks.Add(RenderBlock(inner, source, foreground, host, streamingPreview));
                return section;
            case CodeBlock code:
                return ChatMarkdownElements.Code(CodeContent(code), (code as FencedCodeBlock)?.Info?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(), host,
                    !streamingPreview || code is not FencedCodeBlock fence || fence.ClosingFencedCharCount > 0);
            case Markdig.Extensions.Tables.Table table:
                return ChatMarkdownElements.Table(table, source, host);
            case ThematicBreakBlock:
                return new Paragraph
                {
                    BorderBrush = ChatMarkdownElements.ColorBrush("BorderBrush383643"), BorderThickness = new Thickness(0, 0, 0, 1),
                    Margin = new Thickness(0, UiLayout.Chat.Gap, 0, UiLayout.Chat.Gap)
                };
            default:
                // Preserve code fences, tables and any unsupported block verbatim.
                return new Paragraph(new Run(Slice(block, source))) { Margin = new Thickness(0, 0, 0, UiLayout.Chat.Gap) };
        }
    }

    internal static void AddInlines(InlineCollection target, ContainerInline? sourceInlines, string source)
    {
        if (sourceInlines == null) return;
        for (var inline = sourceInlines.FirstChild; inline != null; inline = inline.NextSibling)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    target.Add(new Run(literal.Content.ToString()));
                    break;
                case HtmlEntityInline entity:
                    target.Add(new Run(entity.Transcoded.ToString()));
                    break;
                case LineBreakInline:
                    target.Add(new LineBreak());
                    break;
                case EmphasisInline emphasis:
                    var span = new Span();
                    if (emphasis.DelimiterChar == '~') span.TextDecorations = TextDecorations.Strikethrough;
                    else if (emphasis.DelimiterCount >= 2) span.FontWeight = FontWeights.Bold;
                    else span.FontStyle = FontStyles.Italic;
                    AddInlines(span.Inlines, emphasis, source);
                    target.Add(span);
                    break;
                case CodeInline code:
                    target.Add(new Run(code.Content) { FontFamily = new FontFamily("Consolas"),
                        Background = ChatMarkdownElements.ColorBrush("SurfaceBrush18181F") });
                    break;
                case LinkInline link when !link.IsImage && ChatLinkPolicy.Classify(link.Url) is { } destination:
                    var hyperlink = ChatMarkdownElements.Link(link.Url!, destination);
                    AddInlines(hyperlink.Inlines, link, source);
                    target.Add(hyperlink);
                    break;
                case AutolinkInline auto when !auto.IsEmail && ChatLinkPolicy.Classify(auto.Url) is { } autoTarget:
                    var autoLink = ChatMarkdownElements.Link(auto.Url, autoTarget);
                    autoLink.Inlines.Add(new Run(auto.Url));
                    target.Add(autoLink);
                    break;
                default:
                    target.Add(new Run(Slice(inline, source)));
                    break;
            }
        }
    }

    internal static string CodeContent(CodeBlock code)
    {
        var text = new System.Text.StringBuilder();
        foreach (Markdig.Helpers.StringLine line in code.Lines)
        {
            text.Append(line.Slice.ToString());
            text.Append(line.NewLine switch
            {
                Markdig.Helpers.NewLine.CarriageReturn => "\r",
                Markdig.Helpers.NewLine.LineFeed => "\n",
                Markdig.Helpers.NewLine.CarriageReturnLineFeed => "\r\n",
                _ => string.Empty
            });
        }
        return text.ToString();
    }

    internal static string Slice(MarkdownObject node, string source)
    {
        var span = node.Span;
        return span.Start >= 0 && span.End >= span.Start && span.End < source.Length
            ? source.Substring(span.Start, span.End - span.Start + 1) : string.Empty;
    }
}
