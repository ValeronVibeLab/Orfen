using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Orfen;

public sealed class HybridModelEngine
{
    readonly LlamaServer local; readonly OpenAiApiEngine cloud=new(); bool useCloud;
    public event EventHandler<string>? StatusChanged;
    public HybridModelEngine():this(null){}
    public HybridModelEngine(string? runtimeDirectory){local=new LlamaServer(runtimeDirectory);local.StatusChanged+=(s,e)=>StatusChanged?.Invoke(this,e);cloud.StatusChanged+=(s,e)=>StatusChanged?.Invoke(this,e);}
    internal AgentResourceSample ResourceSample()=>useCloud?AgentResourceSample.Capture(null):local.ResourceSample();
    internal void UseDiagnosticClient(HttpClient client,int contextSize=131072)=>local.UseDiagnosticClient(client,contextSize);
    public ThinkingSupport ThinkingSupport=>useCloud?ThinkingSupport.Unknown:local.ThinkingSupport; public bool SupportsThinking=>ThinkingSupport==ThinkingSupport.Supported; public bool SupportsSystemRole=>useCloud||local.SupportsSystemRole; public bool SupportsTools=>useCloud||local.SupportsTools; public int ContextSize=>useCloud?cloud.ContextSize:local.ContextSize; public bool IsCloud=>useCloud; internal string ProviderName=>useCloud?"OpenAI API":"llama-server"; internal string? CloudReasoningEffort=>cloud.ReasoningEffort; internal void SetCloudReasoningEffort(string? effort)=>cloud.SetReasoningEffort(effort);
    internal ModelProfile? ActiveLocalProfile=>useCloud?null:local.ActiveProfile;
    public async Task<string?> TryAttachExistingAsync()
    {
        var path=await local.TryAttachExistingAsync();
        if(path!=null){useCloud=false;var id=MonitoringData.Loading("llama-server",path,ResourceSample);MonitoringData.Ready(id);}
        return path;
    }
    public async Task StartAsync(string model,ModelProfile? profile=null)
    {
        useCloud=false;var id=MonitoringData.Loading("llama-server",model,ResourceSample);
        try{await local.StartAsync(model,profile);MonitoringData.Ready(id);}catch{MonitoringData.Unloaded(id);throw;}
    }
    public async Task StartOpenAiAsync(string model,string? effort=null)
    {
        useCloud=true;var id=MonitoringData.Loading("OpenAI API",model,ResourceSample);
        try{await cloud.StartAsync(model,effort);MonitoringData.Ready(id);}catch{MonitoringData.Unloaded(id);throw;}
    }
    public async Task StopAsync()
    {
        MonitoringData.Unloaded();
        if(useCloud)await cloud.StopAsync();else await local.StopAsync();
    } public void UpdateGenerationSettings(ModelProfile profile){if(!useCloud)local.UpdateGenerationSettings(profile);}
    public Task<IReadOnlyList<ChatMessage>> BuildContextAsync(IReadOnlyList<ChatMessage> m,bool h,string c,string i,CancellationToken t)=>useCloud?cloud.BuildContextAsync(m,h,c,i,t):local.BuildContextAsync(m,h,c,i,t);
    public async Task<ChatResult> ChatAsync(IReadOnlyList<ChatMessage> m,bool thinking,Action<string> content,Action<bool>? state,CancellationToken t)
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();
        var at=DateTimeOffset.UtcNow;
        try
        {
            var result=useCloud?await cloud.ChatAsync(m,content,t):await local.ChatAsync(m,thinking,content,state,t);
            TaskMonitor.Current?.SetChatDetails(result.TimeToFirstToken,m);
            return result;
        }
        catch(Exception error)
        {
            TaskMonitor.Current?.Model(new(Guid.NewGuid(),"chat",0,at,clock.Elapsed.TotalMilliseconds,
                ContextSize,null,null,null,error is OperationCanceledException?"Cancelled":error.GetType().Name));
            throw;
        }
    }
    internal async Task<ToolChatResult> ToolChatAsync(IReadOnlyList<object> m,IReadOnlyList<object> tools,bool required,CancellationToken t,int? max=null,ContextSnapshot? snapshot=null)
    {
        var monitor=TaskMonitor.Current;
        if(monitor==null)return useCloud?await cloud.ToolChatAsync(m,tools,required,t,max,snapshot):await local.ToolChatAsync(m,tools,required,t,max,snapshot);
        monitor.Starting(snapshot?.Step??0);
        var id=Guid.NewGuid();var at=DateTimeOffset.UtcNow;var clock=System.Diagnostics.Stopwatch.StartNew();
        ToolChatResult? result=null;string? error=null;
        try{return result=useCloud?await cloud.ToolChatAsync(m,tools,required,t,max,snapshot):await local.ToolChatAsync(m,tools,required,t,max,snapshot);}
        catch(Exception e){error=e.GetType().Name;throw;}
        finally
        {
            try{monitor.Model(new(id,TaskMonitor.PhaseName,snapshot?.Step??0,at,snapshot?.HttpMilliseconds??result?.HttpMilliseconds??clock.Elapsed.TotalMilliseconds,ContextSize,max,
                result?.Timing??(result==null?null:new ServerTiming(result.PromptTokens,result.CompletionTokens,null,null,null,null)),snapshot?.Folder,error)
                {ToolCalls=result?.ToolCalls.Count??0,Composition=TaskMonitor.Compose(m,tools)});}catch{}
        }
    }
    public int GetLaboratoryMaxTokens(IReadOnlyList<object> m,IReadOnlyList<object> tools)=>useCloud?cloud.GetLaboratoryMaxTokens(m,tools):local.GetLaboratoryMaxTokens(m,tools);
    internal Task<(int Count,bool Exact)> CountDeliveryTokensAsync(string text,CancellationToken token)
        =>useCloud?Task.FromResult((System.Text.Encoding.UTF8.GetByteCount(text),false)):local.CountDeliveryTokensAsync(text,token);
    internal Task<int> GetFullHistoryBudgetAsync(IReadOnlyList<object> m,IReadOnlyList<object> tools,CancellationToken token,bool delivery=false)
        =>useCloud?Task.FromResult(cloud.GetFullHistoryBudget(m,tools)):local.GetFullHistoryBudgetAsync(m,tools,token,delivery);
    public Task<IReadOnlyList<string>> ListOpenAiModelsAsync(CancellationToken token)=>cloud.ListModelsAsync(token);
}

sealed class OpenAiApiEngine
{
    const string Endpoint="https://api.openai.com/v1/chat/completions"; readonly HttpClient http; string? model;
    internal OpenAiApiEngine(HttpClient? client=null){http=client??new HttpClient{Timeout=Timeout.InfiniteTimeSpan};}
    internal string? ReasoningEffort {get;private set;}
    // Chat Completions supports reasoning_effort on these reasoning model families.
    // Unknown IDs use the API default until their capabilities are verified.
    internal static bool SupportsReasoningEffort(string? id)=>id!=null&&System.Text.RegularExpressions.Regex.IsMatch(id,
        @"^(?:gpt-5(?:\.\d+)?(?:-(?:mini|nano))?|o1|o3(?:-mini)?|o4-mini)(?:-\d{4}-\d{2}-\d{2})?$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    internal void SetReasoningEffort(string? effort)=>ReasoningEffort=SupportsReasoningEffort(model)&&effort is "low" or "medium" or "high"?effort:null;
    public event EventHandler<string>? StatusChanged; public int ContextSize=>128_000; static string? ApiKey=>Environment.GetEnvironmentVariable("OPENAI_API_KEY");
    public Task StartAsync(string id,string? effort=null){if(string.IsNullOrWhiteSpace(ApiKey))throw new InvalidOperationException("Не задана переменная среды OPENAI_API_KEY.");if(string.IsNullOrWhiteSpace(id))throw new InvalidOperationException("Укажите идентификатор модели OpenAI.");model=id.Trim();SetReasoningEffort(effort);StatusChanged?.Invoke(this,"OpenAI API готов");return Task.CompletedTask;}
    public Task StopAsync(){model=null;ReasoningEffort=null;StatusChanged?.Invoke(this,AppText.EngineNotLoaded);return Task.CompletedTask;}
    public Task<IReadOnlyList<ChatMessage>> BuildContextAsync(IReadOnlyList<ChatMessage> saved,bool history,string common,string chat,CancellationToken token){var result=new List<ChatMessage>();var instructions=InstructionComposer.Compose(common,chat);if(!string.IsNullOrWhiteSpace(instructions))result.Add(new ChatMessage("system",instructions));var candidates=history?saved.Where(m=>m.role!="activity").ToArray():saved.LastOrDefault(x=>x.role=="user") is { } latest?[latest]:[];const int limit=240_000;var chars=result.Sum(x=>x.content.Length);foreach(var item in candidates.Reverse()){if(chars+item.content.Length>limit&&result.Count>0)break;result.Insert(result.Count>0&&result[0].role=="system"?1:0,item);chars+=item.content.Length;}return Task.FromResult<IReadOnlyList<ChatMessage>>(result);}
    public async Task<ChatResult> ChatAsync(IReadOnlyList<ChatMessage> messages,Action<string> contentToken,CancellationToken token){var clock=System.Diagnostics.Stopwatch.StartNew();TimeSpan? first=null;var has=false;string? finish=null;int? prompt=null,completion=null;var request=new Dictionary<string,object?>{{"model",RequireModel()},{"messages",messages.Select(m=>new{role=m.role,content=m.content})},{"stream",true},{"stream_options",new{include_usage=true}}};using var response=await SendAsync(request,token,HttpCompletionOption.ResponseHeadersRead);await using var stream=await response.Content.ReadAsStreamAsync(token);using var reader=new StreamReader(stream);while(await reader.ReadLineAsync(token) is { } line){if(!line.StartsWith("data: "))continue;var data=line[6..];if(data=="[DONE]")break;using var json=JsonDocument.Parse(data);ReadUsage(json.RootElement,ref prompt,ref completion);if(!json.RootElement.TryGetProperty("choices",out var choices)||choices.GetArrayLength()==0)continue;var choice=choices[0];if(choice.TryGetProperty("finish_reason",out var reason)&&reason.ValueKind==JsonValueKind.String)finish=reason.GetString();if(choice.TryGetProperty("delta",out var delta)&&delta.TryGetProperty("content",out var content)&&content.ValueKind==JsonValueKind.String){var text=content.GetString();if(!string.IsNullOrEmpty(text)){first??=clock.Elapsed;has=true;contentToken(text);}}}return new ChatResult(has,false,finish,prompt,completion,first,first is { } at?clock.Elapsed-at:null);}
    public async Task<ToolChatResult> ToolChatAsync(IReadOnlyList<object> messages,IReadOnlyList<object> tools,bool required,CancellationToken token,int? maxTokens,ContextSnapshot? snapshot=null){var request=new Dictionary<string,object?>{{"model",RequireModel()},{"messages",messages},{"tools",tools},{"tool_choice",required?"required":"auto"},{"parallel_tool_calls",false},{"stream",false},{"max_completion_tokens",maxTokens??32768}};if(tools.Count==0){request.Remove("tools");request.Remove("tool_choice");request.Remove("parallel_tool_calls");}using var response=await SendAsync(request,token,HttpCompletionOption.ResponseContentRead,snapshot);using var json=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));var root=json.RootElement;var choice=root.GetProperty("choices")[0];var message=choice.GetProperty("message");var content=message.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String?c.GetString()??string.Empty:string.Empty;var finish=choice.TryGetProperty("finish_reason",out var f)&&f.ValueKind==JsonValueKind.String?f.GetString():null;int? prompt=null,completion=null;ReadUsage(root,ref prompt,ref completion);var calls=new List<ToolCall>();if(message.TryGetProperty("tool_calls",out var list)&&list.ValueKind==JsonValueKind.Array)foreach(var call in list.EnumerateArray()){var function=call.GetProperty("function");var name=function.GetProperty("name").GetString()??string.Empty;var raw=function.GetProperty("arguments").GetString()??"{}";using var args=JsonDocument.Parse(raw);calls.Add(new ToolCall(call.GetProperty("id").GetString()??Guid.NewGuid().ToString("N"),name,args.RootElement.Clone()));}return new ToolChatResult(content,calls,message.Clone(),finish,prompt,completion);}
    public int GetLaboratoryMaxTokens(IReadOnlyList<object> m,IReadOnlyList<object> tools)=>32768;
    internal int GetFullHistoryBudget(IReadOnlyList<object> m,IReadOnlyList<object> tools)
    {
        // No exact server tokenizer is exposed by this API. Use a deliberately
        // conservative UTF-8 byte upper estimate plus protocol overhead.
        var bytes=System.Text.Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(new{messages=m,tools}));
        return (int)Math.Clamp((long)ContextSize-bytes-4096,0,LaboratoryGenerationBudget.PreferredMaxTokens);
    }
    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken token){if(string.IsNullOrWhiteSpace(ApiKey))throw new InvalidOperationException("Не задана переменная среды OPENAI_API_KEY.");using var request=new HttpRequestMessage(HttpMethod.Get,"https://api.openai.com/v1/models");request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",ApiKey);using var response=await http.SendAsync(request,token);if(!response.IsSuccessStatusCode){var details=await response.Content.ReadAsStringAsync(token);throw new HttpRequestException($"OpenAI API вернул {(int)response.StatusCode}: {details}");}using var json=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));return json.RootElement.GetProperty("data").EnumerateArray().Select(x=>x.GetProperty("id").GetString()??string.Empty).Where(x=>x.StartsWith("gpt-",StringComparison.OrdinalIgnoreCase)).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray();}
    async Task<HttpResponseMessage> SendAsync(Dictionary<string,object?> request,CancellationToken token,HttpCompletionOption option=HttpCompletionOption.ResponseContentRead,ContextSnapshot? snapshot=null){
        if(SupportsReasoningEffort(model)&&ReasoningEffort!=null)request["reasoning_effort"]=ReasoningEffort;if(string.IsNullOrWhiteSpace(ApiKey))throw new InvalidOperationException("Не задана переменная среды OPENAI_API_KEY.");using var message=new HttpRequestMessage(HttpMethod.Post,Endpoint);message.Headers.Authorization=new AuthenticationHeaderValue("Bearer",ApiKey);var response=snapshot==null?await SendStreaming():await ContextInspector.SendAsync(http,message,request,snapshot,token);async Task<HttpResponseMessage> SendStreaming(){message.Content=JsonContent.Create(request);return await http.SendAsync(message,option,token);}if(!response.IsSuccessStatusCode){var details=await response.Content.ReadAsStringAsync(token);if(details.Length>1000)details=details[..1000]+"…";response.Dispose();throw new HttpRequestException($"OpenAI API вернул {(int)response.StatusCode}: {details}");}return response;}
    string RequireModel()=>model??throw new InvalidOperationException("OpenAI API не подключён."); static void ReadUsage(JsonElement root,ref int? prompt,ref int? completion){if(root.TryGetProperty("usage",out var usage)&&usage.ValueKind==JsonValueKind.Object){if(usage.TryGetProperty("prompt_tokens",out var p)&&p.TryGetInt32(out var pv))prompt=pv;if(usage.TryGetProperty("completion_tokens",out var c)&&c.TryGetInt32(out var cv))completion=cv;}}
}
