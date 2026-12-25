using System.Threading;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Orfen;

internal static class ChatMarkdownChecks
{
    internal static void Run()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { CheckDocuments(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Exception("Markdown rendering checks failed: " + error, error);
    }

    static void CheckDocuments()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
        static FlowDocument Render(string text) => ChatMarkdownRenderer.Render(text, new FontFamily("Segoe UI"), Brushes.White);
        static string Text(FlowDocument doc) => new TextRange(doc.ContentStart, doc.ContentEnd).Text;
        const string source = "# Заголовок\n\n**Жирный** и *курсив*, ~~старый~~.\n\n> Цитата\n\n1. Первый\n   - Вложенный\n2. Второй\n\n---";
        var doc = ChatMarkdownRenderer.RenderCore(source, new FontFamily("Segoe UI"), Brushes.White);
        var text = Text(doc);
        Check(text.Contains("Заголовок") && text.Contains("Вложенный") && text.Contains("Цитата"), "Content lost");
        Check(doc.Blocks.FirstBlock is Paragraph { FontSize: 20 }, "Heading style");
        var bold = ((Paragraph)doc.Blocks.FirstBlock!.NextBlock!).Inlines.OfType<Span>().FirstOrDefault();
        Check(bold?.FontWeight == FontWeights.Bold, "Bold style");
        var combined = Render("***оба***");
        var combinedText = new TextRange(combined.ContentStart, combined.ContentEnd);
        var format = combined.ContentStart;
        bool combinedStyle = false;
        while (format != null && format.CompareTo(combined.ContentEnd) < 0)
        {
            if (format.GetAdjacentElement(LogicalDirection.Forward) is Run run && run.Text == "оба")
                combinedStyle = run.FontWeight == FontWeights.Bold && run.FontStyle == FontStyles.Italic;
            format = format.GetNextContextPosition(LogicalDirection.Forward);
        }
        Check(combinedStyle, "Combined emphasis");
        Check(doc.Blocks.OfType<System.Windows.Documents.List>().Any(), "List missing");
        Check(doc.Blocks.OfType<Section>().Any(), "Quote missing");
        Check(doc.Blocks.OfType<Paragraph>().Any(p => p.BorderThickness.Bottom == 1), "Rule missing");
        Check(Text(Render("**незакончено")).Contains("незакончено"), "Incomplete Markdown lost");
        Check(Text(Render("")).Trim().Length == 0, "Empty document");
        Check(Text(Render(new string('я', 100000))).Contains(new string('я', 1000)), "Long text lost");
        const string unsupported = "\u0060\u0060\u0060csharp\nvar x = 1;\n\u0060\u0060\u0060\n\n[ссылка](https://example.org)\n\n| A | B |\n|---|---|\n| 1 | 2 |";
        var formatted = Render(unsupported);
        Check(formatted.Blocks.OfType<BlockUIContainer>().Count() == 2 &&
            Text(formatted).Contains("ссылка"), "Formatted content lost");
        Check(Text(Render("<script>alert(1)</script>")).Contains("alert(1)"), "HTML content lost");
        Check(source.StartsWith("# Заголовок"), "Source changed");
        var prefs = new ResponseProcessingPreferences { RemoveEmoji = false };
        Check(ResponseTextNormalizer.ForMarkdownDisplay("**Текст** 😀", prefs) == "**Текст** 😀", "Source changed by display preparation");
        var legacy = new ChatMessage("assistant", "**Текст**");
        Check(Text(Render(legacy.content)).Contains("Текст") && legacy.content == "**Текст**", "Legacy message changed");
    }
}
