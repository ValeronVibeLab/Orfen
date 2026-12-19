using System.Text.RegularExpressions;
namespace Orfen;

public sealed class LaboratoryActionMonitor
{
    string? previousFingerprint;
    int consecutiveRepeats;
    string? lastFailure;
    int failureRepeats;
    static readonly Regex ExceptionLine=new(@"^\s*(?:[\w.]+(?:Error|Exception)|[\w.]*ModuleNotFoundError):[^\r\n]*",
        RegexOptions.Multiline|RegexOptions.CultureInvariant);
    static readonly Regex ErrorLine=new(@"^\s*(?:ERROR:|error\[[^\]]+\]:|fatal error|error:)[^\r\n]*",
        RegexOptions.Multiline|RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static string? PrimaryError(string text)
    {
        // Traceback exceptions take precedence over package-manager hints.
        var exceptions=ExceptionLine.Matches(text).Select(m=>m.Value.Trim()).ToArray();
        if(exceptions.Length>0)return exceptions[^1];
        var errors=ErrorLine.Matches(text).Select(m=>m.Value.Trim()).ToArray();
        return errors.Length>0?errors[0]:null;
    }
    public static string? FailureEvidence(string stderr,bool failed,int? exitCode)
    {
        if(string.IsNullOrWhiteSpace(stderr))return null;
        string? primary=PrimaryError(stderr);
        if(!failed&&exitCode==0&&primary==null)return null;
        var fallback=string.Join("\n",stderr.Split('\n').Select(x=>x.Trim())
            .Where(x=>x.Length>0&&!x.StartsWith("hint:",StringComparison.OrdinalIgnoreCase)).TakeLast(3));
        string detail=primary??fallback;
        if(detail.Length==0)return null;
        if(detail.Length>600)detail=detail[..600];
        return (exitCode==0?"Process returned 0 but stderr reports an error; verify the script's exit handling. ":"")+detail;
    }
    public long TotalActions {get;private set;}
    public int UnproductiveRepeats {get;private set;}
    public string? Observe(string tool,string arguments,string result,bool isError)
    {
        TotalActions++;UnproductiveRepeats=0;
        if(tool is "process_status" or "process_output" or "process_stdin")return null;
        string? causeWarning=null;
        if(isError)
        {
            string cause=PrimaryError(result)??result.Split('\n',StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim()??"unknown error";
            cause=Regex.Replace(cause,@"\b[A-Z]:\\\S+","<path>",RegexOptions.IgnoreCase).ToLowerInvariant();
            if(cause.Length>240)cause=cause[..240];
            string key=tool+"\n"+cause;
            if(key==lastFailure)failureRepeats++;
            else {lastFailure=key;failureRepeats=1;}
            UnproductiveRepeats=failureRepeats;
            if(UnproductiveRepeats==3||UnproductiveRepeats>3&&UnproductiveRepeats%10==0)
                causeWarning=$"Repeated failure in {tool}: {cause}. Change the approach before retrying.";
        }
        else
        {
            lastFailure=null;failureRepeats=0;
            if(tool is not ("read_file" or "read_lines" or "list_files" or "search_text"))
            {previousFingerprint=null;consecutiveRepeats=0;return null;}
        }
        var fingerprint=$"{tool}\n{arguments}\n{result}";
        if(string.Equals(fingerprint,previousFingerprint,StringComparison.Ordinal))consecutiveRepeats++;
        else{previousFingerprint=fingerprint;consecutiveRepeats=1;}
        UnproductiveRepeats=Math.Max(UnproductiveRepeats,consecutiveRepeats);
        if(causeWarning!=null)return causeWarning;
        if(consecutiveRepeats==3||consecutiveRepeats>3&&consecutiveRepeats%10==0)
            return $"Repeated identical {tool} result (consecutive={consecutiveRepeats}). Check whether repeating is useful.";
        return null;
    }
}
