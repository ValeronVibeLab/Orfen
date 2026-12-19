using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Orfen;

// Diagnostic data never enters the model conversation. Capture failures must not stop a task.
public static class ContextInspector
{
    public static bool Enabled { get; set; }
    internal static string? TestDirectory { get; set; }
    public static string DirectoryPath => TestDirectory??Path.Combine(OrfenData.ProfileRoot,"Diagnostics","ContextInspector");
    public static void Clear() { if(Directory.Exists(DirectoryPath)) Directory.Delete(DirectoryPath,true); TaskMonitor.ResetSnapshotQuota(); }
    internal static readonly JsonSerializerOptions Options=new(){WriteIndented=true};
    static readonly Regex Credentials=new(@"(?i)\b(?:sk-[a-z0-9_-]{12,}|Bearer\s+[a-z0-9._~+/-]{8,}=*)",RegexOptions.Compiled);
    static readonly Regex Assignments=new(@"(?i)(\b(?:OPENAI_API_KEY|API_KEY|ACCESS_TOKEN|PASSWORD|SECRET)\s*[=:]\s*[""']?)[^\s""',;]+",RegexOptions.Compiled);
    internal static (JsonNode? Node,bool Masked) Sanitize(object? value)
    {
        var node=value is JsonNode n?n.DeepClone():JsonSerializer.SerializeToNode(value);
        bool masked=false;
        void Visit(JsonNode? item)
        {
            if(item is JsonObject obj) foreach(var pair in obj.ToArray())
            {
                if(Regex.IsMatch(pair.Key,@"(?i)^(authorization|api[_-]?key|access[_-]?token|password|secret|client[_-]?secret)$")) { obj[pair.Key]="[REDACTED]"; masked=true; }
                else Visit(pair.Value);
            }
            else if(item is JsonArray arr) for(int i=0;i<arr.Count;i++)
            {
                if(arr[i] is JsonValue v && v.TryGetValue<string>(out var s)) {var clean=Clean(s);if(clean!=s){arr[i]=clean;masked=true;}} else Visit(arr[i]);
            }
            if(item is JsonObject o) foreach(var pair in o.ToArray()) if(pair.Value is JsonValue v && v.TryGetValue<string>(out var s)) {var clean=Clean(s);if(clean!=s){o[pair.Key]=clean;masked=true;}}
        }
        Visit(node);return(node,masked);
    }
    static string Clean(string s)
    {
        var key=Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if(!string.IsNullOrEmpty(key))s=s.Replace(key,"[REDACTED]",StringComparison.Ordinal);
        // Tool arguments are frequently JSON encoded inside a JSON string.
        if(s.TrimStart().StartsWith('{'))
        {
            try { var parsed=JsonNode.Parse(s);if(parsed is JsonObject){var (clean,masked)=Sanitize(parsed);if(masked)return clean!.ToJsonString();} } catch(JsonException){}
        }
        return Assignments.Replace(Credentials.Replace(s,"[REDACTED]"),"$1[REDACTED]");
    }
    internal static long TotalSaveMilliseconds;
    internal static long SaveCount;
    internal static void Save(string path,object value)
    {
        using var span=TaskMonitor.Span("inspector-write");
        var saveClock=System.Diagnostics.Stopwatch.StartNew();
        try { var (node,masked)=Sanitize(value);
            string json=JsonSerializer.Serialize(new{secrets_masked=masked,data=node},Options);
            if(TaskMonitor.Current is { } monitor&&!monitor.ReserveSnapshot(Encoding.UTF8.GetByteCount(json)))return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path,json,new UTF8Encoding(false)); }
        catch(Exception e){LaboratoryDiagnostics.Log("Context Inspector save failed: "+e.GetType().Name);}
        finally{Interlocked.Add(ref TotalSaveMilliseconds,saveClock.ElapsedMilliseconds);Interlocked.Increment(ref SaveCount);}
    }
    internal static async Task<HttpResponseMessage> SendAsync(HttpClient client,HttpRequestMessage request,object body,ContextSnapshot? snapshot,CancellationToken token)
    {
        // Serialize once. These exact UTF-8 bytes are sent and recorded.
        var bytes=JsonSerializer.SerializeToUtf8Bytes(body,body.GetType(),new JsonSerializerOptions(JsonSerializerDefaults.Web));
        request.Content=new ByteArrayContent(bytes);request.Content.Headers.ContentType=new MediaTypeHeaderValue("application/json");
        snapshot?.Request(bytes);
        var clock=System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var response=await client.SendAsync(request,HttpCompletionOption.ResponseContentRead,token);
            if(snapshot!=null) snapshot.HttpMilliseconds=clock.Elapsed.TotalMilliseconds;
            if(snapshot!=null) snapshot.Response(await response.Content.ReadAsByteArrayAsync(token),(int)response.StatusCode,clock.ElapsedMilliseconds);
            return response;
        }
        catch(Exception e){snapshot?.Failure(e.GetType().Name,clock.ElapsedMilliseconds);throw;}
    }
}

internal sealed class ContextSnapshot
{
    readonly string folder; readonly object history; readonly object changes;
    internal string Folder=>folder;
    internal long Step {get;}
    internal double? HttpMilliseconds {get;set;}
    public ContextSnapshot(Guid session,Guid request,Guid turn,long step,object history,object changes,string? root=null)
    {
        Step=step;folder=Path.Combine(root??ContextInspector.DirectoryPath,session.ToString("N"),request.ToString("N"),$"{step:D5}-{turn:N}");this.history=history;this.changes=changes;
        ContextInspector.Save(Path.Combine(folder,"history.json"),new{session,request,turn,step,history,changes});
    }
    public void Request(byte[] bytes)=>SaveBody("request.json",bytes);
    public void Response(byte[] bytes,int status,long elapsed)
    {
        SaveBody("response.json",bytes);
        JsonNode? root=null;try{root=JsonNode.Parse(bytes);}catch{}
        ContextInspector.Save(Path.Combine(folder,"transport.json"),new{http_status=status,elapsed_ms=elapsed,usage=root?["usage"],timings=root?["timings"],tokens_cached=root?["tokens_cached"],cache_n=(root?["timings"] as JsonObject)?["cache_n"],prompt_n=(root?["timings"] as JsonObject)?["prompt_n"],prompt_ms=(root?["timings"] as JsonObject)?["prompt_ms"],inspector_save_count=Interlocked.Read(ref ContextInspector.SaveCount),inspector_save_ms=Interlocked.Read(ref ContextInspector.TotalSaveMilliseconds),metric_note="Server-reported fields; null means unavailable. Elapsed includes HTTP round trip."});
    }
    public void Failure(string type,long elapsed)=>ContextInspector.Save(Path.Combine(folder,"transport.json"),new{error_type=type,elapsed_ms=elapsed});
    void SaveBody(string file,byte[] bytes)
    {
        try { var node=JsonNode.Parse(bytes);var (_,masked)=ContextInspector.Sanitize(node);ContextInspector.Save(Path.Combine(folder,file),new{utf8_body=masked?null:Encoding.UTF8.GetString(bytes),json=node,original_sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),byte_length=bytes.Length}); }
        catch { ContextInspector.Save(Path.Combine(folder,file),new{unavailable="Non-JSON body omitted to avoid recording credentials",byte_length=bytes.Length}); }
    }
}

internal sealed class ContextLineage
{
    readonly Dictionary<object,Guid> ids=new(ReferenceEqualityComparer.Instance);
    readonly List<object> previous=[];
    readonly List<object> events=[];
    Guid Id(object message) { if(!ids.TryGetValue(message,out var id)) ids[message]=id=Guid.NewGuid();return id; }
    public void Removed(object message,string reason,object? replacement=null)
    {
        if(!previous.Any(p=>ReferenceEquals(p,message)))previous.Add(message);
        events.Add(new {message_id=Id(message),reason,replacement_id=replacement==null?(Guid?)null:Id(replacement)});
    }
    public object Capture(IReadOnlyList<object> current)
    {
        var active=current.Select(m=>new {message_id=Id(m),message=m}).ToArray();
        foreach(var m in current) if(!previous.Any(p=>ReferenceEquals(p,m)))previous.Add(m);
        return new {before_compaction=previous.Select(m=>new{message_id=Id(m),message=m}).ToArray(),after_compaction=active,changes=events.ToArray(),
            note="Before is the accumulated agent conversation before agent-turn compaction; initial history selection is recorded separately."};
    }
}
