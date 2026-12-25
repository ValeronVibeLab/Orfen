using System.IO;

namespace Orfen;

internal static class DiagnosticLogPaths
{
    static readonly string? TestRoot=ResolveTestRoot();
    static string? ResolveTestRoot()
    {
        var configured=Environment.GetEnvironmentVariable("ORFEN_TEST_LOG_DIRECTORY");
        if(!string.IsNullOrWhiteSpace(configured))return configured;
        var entry=System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name;
        return entry?.EndsWith(".Tests",StringComparison.OrdinalIgnoreCase)==true
            ?Path.Combine(Path.GetTempPath(),"Orfen-test-logs",Environment.ProcessId.ToString()):null;
    }
    internal static string? TestDirectory=>TestRoot;
}

internal static class DiagnosticLevels
{
    static readonly System.Text.RegularExpressions.Regex Prefix=new(@"^\[(TRACE|DEBUG|INFO|WARN|ERROR)\]\s*",System.Text.RegularExpressions.RegexOptions.Compiled|System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    internal static string Parse(ref string message)
    {
        var match=Prefix.Match(message);
        if(match.Success){message=message[match.Length..];return match.Groups[1].Value.ToUpperInvariant();}
        return Infer(message);
    }
    internal static string Infer(string message)
    {
        // Legacy records have no level. Classify the event description before its parameters.
        var heading=message.Split(new[]{':',';','\n'},2)[0];
        if(System.Text.RegularExpressions.Regex.IsMatch(heading,@"(?i)\b(failed|failure|fatal|error|exception|denied)\b"))return "ERROR";
        if(heading.StartsWith("filesystem traversal excluded",StringComparison.OrdinalIgnoreCase))return "TRACE";
        if(System.Text.RegularExpressions.Regex.IsMatch(heading,@"(?i)\b(warning|warn|timeout|unavailable|cancelled|canceled|excluded)\b"))return "WARN";
        if(heading.StartsWith("context preparation",StringComparison.OrdinalIgnoreCase))return "DEBUG";
        return "INFO";
    }
}

static class AppDiagnostics
{
    static readonly object Gate = new();
    const string FileName = "orfen-app.log";
    static string PathName => Path.Combine(DiagnosticLogPaths.TestDirectory??Path.GetTempPath(),FileName);
    internal static string LogPath => PathName;

    public static void Log(string message,string? level=null)
    {
        lock (Gate)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);File.AppendAllText(PathName, $"{DateTime.Now:O} [{level??DiagnosticLevels.Infer(message)}] {message}{Environment.NewLine}"); }
            catch { }
        }
    }
}
