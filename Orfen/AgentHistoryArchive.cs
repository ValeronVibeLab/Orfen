using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Orfen;

public sealed class AgentHistoryArchive
{
    internal const string RegistryHeader="Operation registry (id action object params count result)\n";
    sealed record Operation(int Number,string Tool,JsonElement Arguments,string Result,string? Outcome=null);
    int cycleStart;
    readonly List<Operation> operations=[];
    readonly List<string> history=[];
    readonly string directory;
    readonly bool persist;
    static readonly JsonSerializerOptions JsonOptions=new(){Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public string DirectoryPath=>directory;
    public string MemoryFilePath=>Path.Combine(directory,"memory-current.json");
    public string MemoryRevisionsPath=>Path.Combine(directory,"memory-revisions.jsonl");
    public void SaveMemoryDocument(string document)
    {
        Directory.CreateDirectory(directory);
        var temporary=MemoryFilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using var parsed=JsonDocument.Parse(document);
            File.WriteAllText(temporary,document,new UTF8Encoding(false));
            // Publish the current document only after its revision has been recorded.
            File.AppendAllText(MemoryRevisionsPath,JsonSerializer.Serialize(new{saved_utc=DateTimeOffset.UtcNow,document=parsed.RootElement},JsonOptions)+Environment.NewLine,new UTF8Encoding(false));
            File.Move(temporary,MemoryFilePath,true);
        }
        finally { if(File.Exists(temporary))File.Delete(temporary); }
    }
    public AgentHistoryArchive(string root,Guid id,bool persist=true)
    {
        this.persist=persist;directory=Path.Combine(root,id.ToString("N"));if(persist)Directory.CreateDirectory(directory);
    }
    public void Record(string kind,object data)
    {
        using var span=TaskMonitor.Span("archive");
        string entry=JsonSerializer.Serialize(new{sequence=history.Count+1,kind,data},JsonOptions);
        if(persist)File.AppendAllText(Path.Combine(directory,"history.jsonl"),entry+Environment.NewLine,new UTF8Encoding(false));
        history.Add(entry);
        if(kind=="tool-result")
        {
            var item=JsonSerializer.SerializeToElement(data);
            string? tool=item.GetProperty("Name").GetString();
            if(tool!=null&&tool is not ("history_search" or "memory_read" or "memory_write" or "task_manage"))
                operations.Add(new(operations.Count+1,tool,item.GetProperty("arguments").Clone(),
                    item.GetProperty("result").GetProperty("Text").GetString()??string.Empty,
                    item.GetProperty("result").TryGetProperty("Outcome",out var outcome)&&outcome.TryGetInt32(out int code)&&
                    Enum.IsDefined(typeof(LaboratoryToolOutcome),code)?((LaboratoryToolOutcome)code).ToString():
                    item.GetProperty("result").TryGetProperty("IsError",out var error)&&error.ValueKind==JsonValueKind.True?"Failed":"Completed"));
        }
    }
    public sealed record DialogueHistory(List<object> Messages,List<bool> Outcomes);
    // Only archives explicitly linked to this chat and its persisted user message are eligible.
    public static DialogueHistory RestoreDialogue(string root,Guid chatId,IReadOnlyList<ChatMessage> source)
    {
        var result=new List<object>();var outcomes=new List<bool>();var included=new HashSet<Guid>();
        foreach(var message in source)
        {
            if(message.role is "system" or "activity" || included.Contains(message.Id))continue;
            result.Add(new {message.role,message.content});
            if(message.role!="user")continue;
            string file=Path.Combine(root,message.Id.ToString("N"),"history.jsonl");
            if(!File.Exists(file))continue;
            try
            {
                var entries=File.ReadLines(file).Where(line=>line.Contains("\"kind\":\"dialogue-",StringComparison.Ordinal))
                    .Select(line=>JsonDocument.Parse(line)).ToList();
                try
                {
                    bool linked=entries.Any(d=>d.RootElement.GetProperty("kind").GetString()=="dialogue-link" &&
                        d.RootElement.GetProperty("data").TryGetProperty("chatId",out var c)&&c.GetGuid()==chatId &&
                        d.RootElement.GetProperty("data").GetProperty("messageId").GetGuid()==message.Id);
                    if(!linked)continue;
                    JsonElement? assistant=null;var replies=new List<(string Id,JsonElement Message,bool Success)>();
                    void Flush()
                    {
                        if(assistant is not { } a||replies.Count==0)return;
                        var node=JsonNode.Parse(a.GetRawText())!.AsObject();
                        if(node["tool_calls"] is not JsonArray calls)return;
                        var ids=replies.Select(r=>r.Id).ToHashSet();
                        for(int i=calls.Count-1;i>=0;i--)
                            if(!ids.Contains(calls[i]?["id"]?.GetValue<string>()??""))calls.RemoveAt(i);
                        if(calls.Count==0)return;
                        var retained=calls.Select(c=>c?["id"]?.GetValue<string>()).Where(id=>id!=null).ToHashSet();
                        // Responses replays this array in preference to tool_calls. Keep both
                        // representations aligned when execution stopped partway through a group.
                        if(node["_responses_output"] is JsonArray output)
                            for(int i=output.Count-1;i>=0;i--)
                                if(output[i] is JsonObject item && item["type"]?.GetValue<string>()=="function_call" &&
                                   !retained.Contains(item["call_id"]?.GetValue<string>()))output.RemoveAt(i);
                        result.Add(node);
                        var deliveredIds=new HashSet<string>();
                        foreach(var reply in replies)
                        {
                            if(!retained.Contains(reply.Id)||!deliveredIds.Add(reply.Id))continue;
                            result.Add(reply.Message);
                            var call=calls.First(c=>c?["id"]?.GetValue<string>()==reply.Id);
                            string? name=call?["function"]?["name"]?.GetValue<string>();
                            if(name is not ("history_search" or "memory_read" or "memory_write" or "task_manage"))outcomes.Add(reply.Success);
                        }
                    }
                    foreach(var doc in entries)
                    {
                        var e=doc.RootElement;var kind=e.GetProperty("kind").GetString();var data=e.GetProperty("data");
                        if(kind=="dialogue-assistant"){Flush();assistant=data.Clone();replies.Clear();}
                        else if(kind=="dialogue-tool"&&assistant!=null)
                            replies.Add((data.GetProperty("id").GetString()!,data.GetProperty("message").Clone(),data.GetProperty("success").GetBoolean()));
                        else if(kind=="dialogue-supplement")
                        {
                            Flush();assistant=null;replies.Clear();
                            var id=data.GetProperty("id").GetGuid();included.Add(id);
                            result.Add(new {role="user",content=data.GetProperty("content").GetString()});
                        }
                    }
                    Flush();
                }
                finally{foreach(var d in entries)d.Dispose();}
            }
            catch(Exception e) when(e is IOException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            {throw new IOException("Cannot restore full history for task "+message.Id+".",e);}
        }
        return new(result,outcomes);
    }
    // Compact projection of the current cycle. The operation archive remains untouched.
    internal string OperationRegistry()
    {
        static string Quote(string value)=>JsonSerializer.Serialize(value,JsonOptions);
        static string Compact(string value,int max)=>value.Length<=max?value:value[..max]+"…";
        static string Normalize(string value)
        {
            try{return Path.GetFullPath(value,Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!,"workspace")).Replace('\\','/').ToUpperInvariant();}
            catch{return value.Replace('\\','/');}
        }
        var entries=new Dictionary<string,(int Id,string Tool,string Object,string Parameters,int Count,string Result)>(StringComparer.Ordinal);
        foreach(var op in operations.Skip(cycleStart))
        {
            var args=op.Arguments;
            string target="";
            string[] targets=["path","source_path","left_path","executable","command","query","action"];
            string? targetKey=null;
            foreach(string k in targets)
                if(args.ValueKind==JsonValueKind.Object&&args.TryGetProperty(k,out var v))
                {target=v.ToString();targetKey=k;break;}
            bool path=targetKey is "path" or "source_path" or "left_path";
            // Include only parameters that change the meaning of the operation.
            string[] significant=["start_line","end_line","count","offset","limit","depth","pattern","query",
                "destination_path","right_path","arguments","working_directory","cwd","stream","offset_chars","max_chars","action","topic"];
            var parameters=new SortedDictionary<string,string>(StringComparer.Ordinal);
            if(args.ValueKind==JsonValueKind.Object)
                foreach(string k in significant)
                    if(k!=targetKey&&args.TryGetProperty(k,out var v))parameters[k]=v.GetRawText();
            string paramText=JsonSerializer.Serialize(parameters,JsonOptions);
            string signature=parameters.Count==0?"":Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                Encoding.UTF8.GetBytes(paramText)))[..12];
            string key=op.Tool+"\0"+(path?Normalize(target):target)+"\0"+signature;
            string outcome=op.Outcome??(op.Result.StartsWith("ERROR:",StringComparison.OrdinalIgnoreCase)?"Failed":"Completed");
            int count=entries.TryGetValue(key,out var prior)?prior.Count+1:1;
            entries[key]=(op.Number,op.Tool,target,signature,count,outcome);
        }
        const string header=RegistryHeader;
        var lines=entries.Values.OrderByDescending(e=>e.Id).Take(50).Select(e=>
            $"{e.Id} {e.Tool} {Quote(Compact(e.Object,140))} {Quote(e.Parameters)} {e.Count} {Quote(Compact(e.Result,60))}\n").ToList();
        return header+string.Concat(lines);
    }
    internal async Task<string> BoundedOperationRegistryAsync(
        Func<string,CancellationToken,Task<long>> count,CancellationToken token)
    {
        string registry=OperationRegistry();
        var lines=registry.Split('\n',StringSplitOptions.RemoveEmptyEntries);
        if(lines.Length==0)return "";
        string Build(int n)=>string.Join("\n",lines.Take(n+1))+"\n";
        int low=0,high=lines.Length-1,best=0;
        while(low<=high)
        {
            token.ThrowIfCancellationRequested();
            int mid=low+(high-low)/2;
            if(await count(Build(mid),token)<=1024){best=mid;low=mid+1;}
            else high=mid-1;
        }
        string selected=Build(best);
        return await count(selected,token)<=1024?selected:"";
    }
    public void SeedOperations(IEnumerable<object> messages)
    {
        var calls=new Dictionary<string,(string Name,JsonElement Arguments)>();
        foreach(var message in messages)
        {
            var m=JsonSerializer.SerializeToElement(message);
            if(m.TryGetProperty("tool_calls",out var list)&&list.ValueKind==JsonValueKind.Array)
                foreach(var call in list.EnumerateArray())
                {
                    var fn=call.GetProperty("function");var raw=fn.GetProperty("arguments").GetString()??"{}";
                    using var args=JsonDocument.Parse(raw);
                    calls[call.GetProperty("id").GetString()!]=(fn.GetProperty("name").GetString()!,args.RootElement.Clone());
                }
            if(!m.TryGetProperty("role",out var role)||role.GetString()!="tool")continue;
            if(calls.TryGetValue(m.GetProperty("tool_call_id").GetString()!,out var callInfo)&&
               callInfo.Name is not ("history_search" or "memory_read" or "memory_write" or "task_manage"))
                operations.Add(new(operations.Count+1,callInfo.Name,callInfo.Arguments,m.GetProperty("content").GetString()??""));
        }
        cycleStart=operations.Count;
    }
    public static object ReadableAssistantMessage(JsonElement message)
    {
        var node=JsonNode.Parse(message.GetRawText())!;
        if(node["tool_calls"] is JsonArray calls)
            foreach(var call in calls)
                if(call?["function"] is JsonObject function&&function["arguments"] is JsonValue value&&value.TryGetValue<string>(out var raw))
                    try{function["arguments"]=JsonSerializer.Serialize(JsonNode.Parse(raw),JsonOptions);}catch(JsonException){}
        return node;
    }
    public string Execute(string name,JsonElement args)
    {
        string? Value(string key)=>args.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        if(name=="history_search")
        {
            string? query=Value("query");
            int Number(string key,int fallback,int min,int max)=>args.TryGetProperty(key,out var v)&&v.TryGetInt32(out int n)?Math.Clamp(n,min,max):fallback;
            bool recent=args.TryGetProperty("recent",out var flag)&&flag.ValueKind==JsonValueKind.True;
            int limit=Number("limit",5,1,20),neighbors=Number("neighbors",1,0,3);
            bool direct=args.TryGetProperty("operation",out var opNumber);
            if(!direct&&!recent&&string.IsNullOrWhiteSpace(query))return "ERROR: provide query, recent=true or operation";
            if(query?.Length>1000)return "ERROR: query is too long";
            IEnumerable<Operation> selected;
            if(direct)
            {
                if(!opNumber.TryGetInt32(out int number)||number<1||number>operations.Count)return "ERROR: unknown operation number";
                selected=new[]{operations[number-1]};
            }
            else if(recent)selected=operations.TakeLast(limit).Reverse();
            else
            {
                var matches=operations.Where(op=>op.Tool.Contains(query!,StringComparison.OrdinalIgnoreCase)
                    ||JsonSerializer.Serialize(op.Arguments,JsonOptions).Contains(query!,StringComparison.OrdinalIgnoreCase)
                    ||op.Result.Contains(query!,StringComparison.OrdinalIgnoreCase)).Reverse().Take(limit).ToArray();
                var numbers=new HashSet<int>();
                foreach(var match in matches)
                    for(int n=Math.Max(1,match.Number-neighbors);n<=Math.Min(operations.Count,match.Number+neighbors);n++)numbers.Add(n);
                var matchNumbers=matches.Select(op=>op.Number).ToHashSet();
                selected=operations.Where(op=>matchNumbers.Contains(op.Number)).Reverse()
                    .Concat(operations.Where(op=>numbers.Contains(op.Number)&&!matchNumbers.Contains(op.Number)).Reverse()).Take(20);
            }
            var selectedOperations=selected.ToArray();

            var output=new List<object>();
            foreach(var op in selectedOperations)
            {
                int offset=direct?Number("offset",0,0,int.MaxValue):0;
                if(offset>op.Result.Length)return "ERROR: offset exceeds result length";
                int length=direct?Number("length",op.Result.Length,1,int.MaxValue):op.Result.Length;
                int end=offset+(int)Math.Min((long)length,op.Result.Length-offset);
                string text=op.Result[offset..end];
                object result=offset==0&&end==op.Result.Length?text:
                    new{text,complete=false,offset,total_chars=op.Result.Length,next_offset=end<op.Result.Length?(int?)end:null,
                        retrieval=new{operation=op.Number}};
                output.Add(new{number=op.Number,tool=op.Tool,arguments=op.Arguments,result});
            }
            return JsonSerializer.Serialize(output,JsonOptions);
        }
        return "ERROR: unknown memory tool";
    }
    public static bool Handles(string name)=>name=="history_search";
    public static object Definition()=>new{type="function",function=new{name="history_search",description="Поиск рабочих операций по ключевым словам, получение последних операций через recent или полной операции по номеру.",parameters=new{type="object",properties=new{query=new{type="string"},recent=new{type="boolean"},neighbors=new{type="integer"},limit=new{type="integer"},operation=new{type="integer"},offset=new{type="integer"},length=new{type="integer"},scope=new{type="string",@enum=new[]{"messages","operations"}},message_start=new{type="integer"}},additionalProperties=false}}};
}
