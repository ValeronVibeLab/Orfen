using System.Diagnostics;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;
using TextMateSharp.Themes;
using Registry = TextMateSharp.Registry.Registry;

namespace Orfen;

internal enum CodeTokenKind { Default, Keyword, String, Number, Comment, Type, Tag }
internal readonly record struct CodeToken(int Start, int Length, CodeTokenKind Kind);

// TextMate works line by line. Keep its state inside a single code block and
// cache completed blocks so a streaming preview never retokenizes them.
internal static class ChatCodeHighlighter
{
    static readonly object Gate = new();
    static readonly Lazy<Registry> Registry = new(() => new Registry(new RegistryOptions(ThemeName.DarkPlus)));
    static readonly Dictionary<string, IGrammar?> Grammars = new(StringComparer.Ordinal);
    static readonly Dictionary<(string Language, string Code), CodeToken[]> Cache = new();
    static readonly Queue<(string Language, string Code)> CacheOrder = new();
    static int cacheChars;
    static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["py"]="python", ["python3"]="python", ["cs"]="csharp", ["c#"]="csharp",
        ["c++"]="cpp", ["cxx"]="cpp", ["cc"]="cpp", ["js"]="javascript",
        ["jsx"]="javascriptreact", ["ts"]="typescript", ["tsx"]="typescriptreact",
        ["htm"]="html", ["xaml"]="xml", ["ps"]="powershell", ["ps1"]="powershell",
        ["pwsh"]="powershell", ["sh"]="shellscript", ["bash"]="shellscript",
        ["shell"]="shellscript", ["yml"]="yaml",
        ["python"]="python", ["csharp"]="csharp", ["c"]="c", ["cpp"]="cpp",
        ["javascript"]="javascript", ["typescript"]="typescript", ["html"]="html",
        ["css"]="css", ["json"]="json", ["xml"]="xml", ["powershell"]="powershell",
        ["sql"]="sql", ["yaml"]="yaml"
    };

    internal static string? LanguageId(string? language) =>
        language != null && Aliases.TryGetValue(language.Trim(), out var id) ? id : null;

    internal static CodeToken[] Highlight(string code, string? language)
    {
        string? id = LanguageId(language);
        // Bound work on generated or pathological input. Plain text remains
        // selectable and copyable when highlighting is unavailable.
        if (id == null || code.Length == 0 || code.Length > 150_000) return [];
        lock (Gate)
        {
            var key = (id, code);
            if (Cache.TryGetValue(key, out var cached)) return cached;
            try
            {
                if (!Grammars.TryGetValue(id, out var grammar))
                {
                    var registry = Registry.Value;
                    var scope = registry.GetLocator() is RegistryOptions options
                        ? options.GetScopeByLanguageId(id) : null;
                    grammar = string.IsNullOrEmpty(scope) ? null : registry.LoadGrammar(scope);
                    Grammars[id] = grammar;
                }
                if (grammar == null) return [];
                var tokens = new List<CodeToken>();
                IStateStack? state = null;
                var elapsed = Stopwatch.StartNew();
                for (int start = 0, lines = 0; start < code.Length; lines++)
                {
                    int end = code.IndexOf('\n', start);
                    if (end < 0) end = code.Length;
                    int length = end - start;
                    if (length > 4096 || lines > 4000 || elapsed.ElapsedMilliseconds > 250) return [];
                    var line = code.AsMemory(start, length);
                    var result = grammar.TokenizeLine(new LineText(line), state, TimeSpan.FromMilliseconds(20));
                    state = result.RuleStack;
                    foreach (var token in result.Tokens)
                    {
                        int a = Math.Clamp(token.StartIndex, 0, length);
                        int b = Math.Clamp(token.EndIndex, a, length);
                        var kind = Classify(token.Scopes);
                        if (b <= a || kind == CodeTokenKind.Default) continue;
                        if (tokens.Count > 20_000) return [];
                        if (tokens.Count > 0 && tokens[^1].Kind == kind &&
                            tokens[^1].Start + tokens[^1].Length == start + a)
                            tokens[^1] = tokens[^1] with { Length = tokens[^1].Length + b - a };
                        else tokens.Add(new(start + a, b - a, kind));
                    }
                    start = end + 1;
                }
                var resultTokens = tokens.ToArray();
                while (CacheOrder.Count > 0 && (CacheOrder.Count >= 32 || cacheChars + code.Length > 250_000))
                {
                    var old = CacheOrder.Dequeue();
                    if (Cache.Remove(old)) cacheChars -= old.Code.Length;
                }
                Cache[key] = resultTokens; CacheOrder.Enqueue(key); cacheChars += code.Length;
                return resultTokens;
            }
            catch (Exception) { return []; }
        }
    }

    static CodeTokenKind Classify(List<string> scopes)
    {
        // The most specific scope wins, except string/comment scopes which
        // may contain punctuation and nested lexical scopes.
        for (int i = scopes.Count - 1; i >= 0; i--)
        {
            string s = scopes[i];
            if (s.StartsWith("comment", StringComparison.Ordinal)) return CodeTokenKind.Comment;
            if (s.StartsWith("string", StringComparison.Ordinal)) return CodeTokenKind.String;
            if (s.StartsWith("constant.numeric", StringComparison.Ordinal)) return CodeTokenKind.Number;
            if (s.StartsWith("keyword", StringComparison.Ordinal) || s.StartsWith("storage", StringComparison.Ordinal) ||
                s.StartsWith("constant.language", StringComparison.Ordinal)) return CodeTokenKind.Keyword;
            if (s.StartsWith("entity.name.type", StringComparison.Ordinal) || s.StartsWith("support.type", StringComparison.Ordinal) ||
                s.StartsWith("support.class", StringComparison.Ordinal)) return CodeTokenKind.Type;
            if (s.StartsWith("entity.name.tag", StringComparison.Ordinal) || s.StartsWith("entity.other.attribute", StringComparison.Ordinal))
                return CodeTokenKind.Tag;
        }
        return CodeTokenKind.Default;
    }
}
