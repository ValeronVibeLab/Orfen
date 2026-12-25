using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Orfen;

public static class ResponseTextNormalizer
{
    static readonly Regex ImageLink = new(@"!\[([^\]]*)\]\([^\r\n)]*\)", RegexOptions.Compiled);
    static readonly Regex Link = new(@"\[([^\]]+)\]\([^\r\n)]*\)", RegexOptions.Compiled);
    static readonly Regex ReferenceLink = new(@"\[([^\]]+)\]\s*\[[^\]]*\]", RegexOptions.Compiled);
    static readonly Regex HtmlTag = new(@"</?[A-Za-z][^>]*>", RegexOptions.Compiled);
    static readonly Regex Heading = new(@"^\s{0,3}#{1,6}\s+", RegexOptions.Compiled);
    static readonly Regex Quote = new(@"^\s{0,3}>\s?", RegexOptions.Compiled);
    static readonly Regex Bullet = new(@"^\s{0,3}[-+*]\s+", RegexOptions.Compiled);
    static readonly Regex Task = new(@"^\s*\[[ xX]\]\s+", RegexOptions.Compiled);
    static readonly Regex HorizontalRule = new(@"^\s{0,3}((\*\s*){3,}|(-\s*){3,}|(_\s*){3,})$", RegexOptions.Compiled);
    static readonly Regex StrongAsterisk = new(@"(?<!\*)\*\*(?=\S)(.+?)(?<=\S)\*\*(?!\*)", RegexOptions.Compiled);
    static readonly Regex StrongUnderscore = new(@"(?<!\w)__(?=\S)(.+?)(?<=\S)__(?!\w)", RegexOptions.Compiled);
    static readonly Regex Strike = new(@"~~(?=\S)(.+?)(?<=\S)~~", RegexOptions.Compiled);
    static readonly Regex EmphasisAsterisk = new(@"(?<![\w*])\*(?=\S)(.+?)(?<=\S)\*(?![\w*])", RegexOptions.Compiled);
    static readonly Regex EmphasisUnderscore = new(@"(?<![\w_])_(?=\S)(.+?)(?<=\S)_(?![\w_])", RegexOptions.Compiled);
    static readonly Regex IncompleteOpeningFormatting = new(@"(?:^|(?<=\s))(\*\*|__|~~|\*|_)(?=\S)", RegexOptions.Compiled);
    static readonly Regex MarkdownEscape = new(@"\\([\\`*_{}\[\]()#+\-.!>|~])", RegexOptions.Compiled);
    static readonly Regex TrailingHeading = new(@"\s+#+\s*$", RegexOptions.Compiled);
    static readonly Regex FencedCode = new(@"(?ms)^[ \t]*(?<f>```|~~~)[^\n]*\n(?<code>.*?)(?:^[ \t]*\k<f>[^\n]*(?:\n|$)|\z)", RegexOptions.Compiled);
    static readonly Regex InlineCode = new(@"(`+)(.+?)\1", RegexOptions.Compiled);

    public static string ForDisplay(string source, ResponseProcessingPreferences settings)
    {
        if (string.IsNullOrEmpty(source)) return string.Empty;
        var protectedCode = new List<string>();
        var prepared = ProtectDisplayCode(source, protectedCode, settings.RemoveMarkdown);
        var value = settings.RemoveMarkdown ? RemoveMarkdown(prepared) : prepared;
        if (settings.RemoveEmoji) value = RemoveEmojiAndDecorations(value);
        value = TidyDisplayWhitespace(value);
        for (var i = 0; i < protectedCode.Count; i++) value = value.Replace($"\uE100C{i}\uE101", protectedCode[i], StringComparison.Ordinal);
        return value;
    }

    // Keep Markdown and whitespace intact for the visual parser.
    public static string ForMarkdownDisplay(string source, ResponseProcessingPreferences settings)
    {
        if (!settings.RemoveEmoji || string.IsNullOrEmpty(source)) return source;
        // Most streamed text contains no characters removed by the emoji filter.
        // Avoid allocating regex matches and copies for that common case.
        bool needsProcessing=false;
        foreach(char c in source)
            if(c=='\r' || c=='\u200D' || c=='\u20E3' || c=='\uFE0E' || c=='\uFE0F' ||
               (c>='\u2600' && c<='\u27BF') || char.IsSurrogate(c))
            { needsProcessing=true; break; }
        if(!needsProcessing)return source;
        var protectedCode = new List<string>();
        var prepared = ProtectDisplayCode(source, protectedCode, false);
        var value = RemoveEmojiAndDecorations(prepared);
        for (var i = 0; i < protectedCode.Count; i++)
            value = value.Replace($"\uE100C{i}\uE101", protectedCode[i], StringComparison.Ordinal);
        return value;
    }

    internal static string RemoveMarkdown(string source)
    {
        var normalized = source.Replace("\r\n", "\n").Replace('\r', '\n');
        var result = new StringBuilder(normalized.Length);
        var inFence = false;
        foreach (var originalLine in normalized.Split('\n'))
        {
            var trimmed = originalLine.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                inFence = !inFence;
                if (result.Length > 0 && result[^1] != '\n') result.AppendLine();
                continue;
            }
            if (inFence)
            {
                result.Append(originalLine).Append('\n');
                continue;
            }
            var line = originalLine;
            if (HorizontalRule.IsMatch(line)) { result.AppendLine(); continue; }
            line = Heading.Replace(line, string.Empty);
            line = Quote.Replace(line, string.Empty);
            line = Bullet.Replace(line, string.Empty);
            line = Task.Replace(line, string.Empty);
            line = TrailingHeading.Replace(line, string.Empty);
            line = RemoveInlineMarkdown(line);
            result.Append(line).Append('\n');
        }
        if (result.Length > 0) result.Length--;
        return result.ToString();
    }

    static string ProtectDisplayCode(string source, List<string> protectedCode,bool removeMarkdown)
    {
        var normalized=source.Replace("\r\n","\n").Replace('\r','\n');
        normalized=FencedCode.Replace(normalized,match=>Store(removeMarkdown?match.Groups["code"].Value.TrimEnd('\n'):match.Value,protectedCode));
        normalized=InlineCode.Replace(normalized,match=>Store(removeMarkdown?match.Groups[2].Value:match.Value,protectedCode));
        return normalized;
    }

    static string Store(string value,List<string> protectedCode)
    {
        var token=$"\uE100C{protectedCode.Count}\uE101";
        protectedCode.Add(value);
        return token;
    }

    static string RemoveInlineMarkdown(string line)
    {
        var protectedCode = new List<string>();
        line = Regex.Replace(line, @"(`+)(.+?)\1", match =>
        {
            protectedCode.Add(match.Groups[2].Value);
            return $"\uE000{protectedCode.Count - 1}\uE001";
        });
        line = ImageLink.Replace(line, "$1");
        line = Link.Replace(line, "$1");
        line = ReferenceLink.Replace(line, "$1");
        line = HtmlTag.Replace(line, string.Empty);
        line = StrongAsterisk.Replace(line, "$1");
        line = StrongUnderscore.Replace(line, "$1");
        line = Strike.Replace(line, "$1");
        line = EmphasisAsterisk.Replace(line, "$1");
        line = EmphasisUnderscore.Replace(line, "$1");
        line = IncompleteOpeningFormatting.Replace(line, string.Empty);
        line = MarkdownEscape.Replace(line, "$1");
        line = line.Replace("`", string.Empty, StringComparison.Ordinal);
        for (var i = 0; i < protectedCode.Count; i++) line = line.Replace($"\uE000{i}\uE001", protectedCode[i], StringComparison.Ordinal);
        return line;
    }

    internal static string RemoveEmojiAndDecorations(string source)
    {
        var result = new StringBuilder(source.Length);
        foreach (var rune in source.EnumerateRunes())
            if (!IsEmojiOrDecoration(rune.Value)) result.Append(rune.ToString());
        return result.ToString();
    }

    static bool IsEmojiOrDecoration(int value) =>
        value is 0x200D or 0x20E3 or 0xFE0E or 0xFE0F ||
        value is >= 0x1F1E6 and <= 0x1F1FF ||
        value is >= 0x1F3FB and <= 0x1F3FF ||
        value is >= 0x1F000 and <= 0x1FAFF ||
        value is >= 0x2600 and <= 0x27BF ||
        value is >= 0xE0000 and <= 0xE007F;

    static string TidyDisplayWhitespace(string value)
    {
        value = Regex.Replace(value, @"[\t ]+\n", "\n");
        value = Regex.Replace(value, @"\n{3,}", "\n\n");
        return value.Trim();
    }
}
