using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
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
    internal static ContextComponent ReadLatestRequest()
    {
        try
        {
            if(!Directory.Exists(DirectoryPath))return new("snapshot",null,"No diagnostic snapshot");
            var file=Directory.EnumerateFiles(DirectoryPath,"request.json",SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc).ThenByDescending(p=>p,StringComparer.Ordinal).FirstOrDefault();
            if(file==null)return new("snapshot",null,"No diagnostic snapshot");
            using var json=JsonDocument.Parse(File.ReadAllText(file));
            var data=json.RootElement.GetProperty("data");
            if(data.TryGetProperty("utf8_body",out var body)&&body.ValueKind==JsonValueKind.String)
                return new("snapshot",body.GetString());
            if(data.TryGetProperty("json",out var redacted)&&redacted.ValueKind is not JsonValueKind.Null)
                return new("snapshot",redacted.GetRawText());
            return new("snapshot",null,"Snapshot body unavailable");
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
        {return new("snapshot",null,"Diagnostic snapshot unavailable");}
    }
    public static void Clear() { if(Directory.Exists(DirectoryPath)) Directory.Delete(DirectoryPath,true); TaskMonitor.ResetSnapshotQuota(); }
    // Keep diagnostic JSON readable in the log while still serializing valid JSON.
    // Sanitize() is applied before the same options are used for persisted/live events.
    internal static readonly JsonSerializerOptions Options=new(){WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    internal static string SerializeReadableJson(JsonNode? node)
    {
        using var document=JsonDocument.Parse(node?.ToJsonString()??"null");
        static object? Convert(JsonElement item)=>item.ValueKind switch
        {
            JsonValueKind.Object=>item.EnumerateObject().ToDictionary(p=>p.Name,p=>Convert(p.Value)),
            JsonValueKind.Array=>item.EnumerateArray().Select(Convert).ToArray(),
            JsonValueKind.String=>item.GetString(),
            JsonValueKind.Number=>item.TryGetInt64(out long integer)?integer:item.TryGetDecimal(out decimal number)?number:item.GetDouble(),
            JsonValueKind.True=>true,
            JsonValueKind.False=>false,
            _=>null
        };
        string json=JsonSerializer.Serialize(Convert(document.RootElement),Options);
        // System.Text.Json intentionally escapes supplementary-plane characters even
        // with UnsafeRelaxedJsonEscaping. Decode only genuine JSON surrogate-pair escapes.
        return Regex.Replace(json,@"(?<!\\)\\u([dD][89aAbB][0-9a-fA-F]{2})\\u([dD][cCdDeEfF][0-9a-fA-F]{2})",match=>
        {
            char high=(char)System.Convert.ToInt32(match.Groups[1].Value,16);
            char low=(char)System.Convert.ToInt32(match.Groups[2].Value,16);
            return char.ConvertFromUtf32(char.ConvertToUtf32(high,low));
        });
    }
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
                if(Regex.IsMatch(pair.Key,@"(?i)^(authorization|api[_-]?key|access[_-]?token|password|secret|client[_-]?secret|encrypted_content)$")) { obj[pair.Key]="[REDACTED]"; masked=true; }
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
            try { var parsed=JsonNode.Parse(s);if(parsed is JsonObject){var (clean,masked)=Sanitize(parsed);if(masked)return SerializeReadableJson(clean);} } catch(JsonException){}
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
    public void PreparedInput(InputTokenCount count)=>ContextInspector.Save(Path.Combine(folder,"prepared-input.json"),count);
    public void Blocks(object diagnostics)=>ContextInspector.Save(Path.Combine(folder,"context-blocks.json"),diagnostics);
    public void Budget(ContextBudgetInfo budget)=>ContextInspector.Save(Path.Combine(folder,"context-budget.json"),budget);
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

// Logical block estimates are diagnostic only. They are not API usage or a tokenizer result.
internal sealed class ContextBlockDiagnostics
{
    string? previousTools;
    string[] previousMessages=[];
    bool previousRegistryTail;
    static string Fingerprint(object value)=>Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    static long Estimate(IEnumerable<object> values)
    {
        var items=new JsonArray();
        foreach(var value in values)
        {
            var node=JsonSerializer.SerializeToNode(value);
            if(node is JsonObject obj&&obj.ContainsKey("role"))
                foreach(var item in OpenAiApiEngine.ResponsesInput(new[]{value}))items.Add(item?.DeepClone());
            else items.Add(node);
        }
        return Math.Max(0,OpenAiApiEngine.EstimateResponsesTokens(items,new JsonArray()).Count
            -OpenAiApiEngine.EstimateResponsesTokens(new JsonArray(),new JsonArray()).Count);
    }
    internal object Capture(IReadOnlyList<object> messages,IReadOnlyList<object> tools,
        int limit,long? workingTokens,string method,int excluded,int partialResults,
        string registry)
    {
        var groups=new Dictionary<string,List<object>>();
        foreach(var name in new[]{"system","tools","user","assistant","calls","results"})groups[name]=[];
        for(int i=0;i<messages.Count;i++)
        {
            var message=messages[i];
            var node=JsonSerializer.SerializeToElement(message);
            string role=node.TryGetProperty("role",out var r)?r.GetString()??"":"";
            bool calls=node.TryGetProperty("tool_calls",out _);
            string category=role=="system"?"system":role=="tool"?"results":calls?"calls":
                role=="assistant"?"assistant":"user";
            if(i==messages.Count-1&&!string.IsNullOrEmpty(registry)&&role=="user"&&
                node.TryGetProperty("content",out var content)&&content.ValueKind==JsonValueKind.String&&content.GetString()==registry)continue;
            groups[category].Add(message);
        }
        groups["tools"].AddRange(tools);
        var hashes=messages.Select(Fingerprint).ToArray();
        string toolHash=Fingerprint(tools);
        bool toolsChanged=previousTools!=null&&previousTools!=toolHash;
        int common=0;
        while(common<hashes.Length&&common<previousMessages.Length&&hashes[common]==previousMessages[common])common++;
        string reason=previousTools==null?"first-request":toolsChanged?"tool-schemas-changed":
            previousRegistryTail && common==previousMessages.Length-1 && common<hashes.Length?"previous-registry-tail-changed":
            common<Math.Min(hashes.Length,previousMessages.Length)?"message-changed-or-removed":
            hashes.Length<previousMessages.Length?"transcript-shortened":"previous-prefix-preserved";
        previousTools=toolHash;previousMessages=hashes;previousRegistryTail=!string.IsNullOrEmpty(registry);
        long TextEstimate(string text)=>text.Length==0?0:Estimate(new object[]{new{role="user",content=text}});
        return new{block_estimates=groups.ToDictionary(p=>p.Key,p=>Estimate(p.Value)),
            registry_estimate=TextEstimate(registry),
            precision="standalone text estimates; not actual API usage or an exact tokenizer count",
            working_limit=limit,working_tokens=workingTokens,working_count_method=method,
            excluded_working_blocks=excluded,partial_results_so_far=partialResults,
            prefix=new{unchanged_logical_messages=common,tool_schemas_changed=toolsChanged,reason,
                note="Logical message comparison; provider wire formatting and actual cache hits may differ"}};
    }
}
