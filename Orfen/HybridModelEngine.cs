using System.Text.Json.Nodes;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Orfen;

public sealed partial class HybridModelEngine : ICpuCalibrationRuntimeHost
{
    readonly LlamaServer local;
    HttpClient cloudHttp;
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,CloudParticipantRuntime> cloudRuntimes=new(StringComparer.OrdinalIgnoreCase);
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,ContextState> cloudContextStates=new(StringComparer.OrdinalIgnoreCase);
    readonly string runtimeDirectoryPath;
    readonly SemaphoreSlim localRuntimeGate=new(1,1);
    volatile bool cpuCalibrationActive;
    string selectedTransport=ModelSourceKind.LocalGguf;
    string selectedCloudParticipantId=ModelParticipantCatalog.ApiParticipantId;
    bool useCloud=>selectedTransport==ModelSourceKind.OpenAiApi;
    OpenAiApiEngine cloud=>CloudRuntime(selectedCloudParticipantId).Engine;
    string? cloudName=>CloudRuntime(selectedCloudParticipantId).Model;
    Guid? cloudSession=>CloudRuntime(selectedCloudParticipantId).Session;

    sealed class CloudParticipantRuntime(OpenAiApiEngine engine)
    {
        internal readonly OpenAiApiEngine Engine=engine;
        internal readonly SemaphoreSlim Gate=new(1,1);
        internal string? Model;
        internal Guid? Session;
    }

    CloudParticipantRuntime CloudRuntime(string participantId)
    {
        if(string.IsNullOrWhiteSpace(participantId)||string.Equals(participantId,ModelParticipantCatalog.LocalParticipantId,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A non-empty OpenAI API participant ID is required.",nameof(participantId));
        return cloudRuntimes.GetOrAdd(participantId,id=>
        {
            var engine=new OpenAiApiEngine(cloudHttp);
            engine.StatusChanged+=(s,e)=>StatusChanged?.Invoke(this,e);
            return new(engine);
        });
    }
    internal void SelectTransport(string source)
    {
        EnsureNotCalibrating();
        var next=ModelSourceKind.Normalize(source);
        if(next==ModelSourceKind.OpenAiApi)selectedCloudParticipantId=ModelParticipantCatalog.ApiParticipantId;
        if(next==selectedTransport){MonitoringData.Activate(useCloud?cloudSession:localSession);return;}
        selectedTransport=next;
        MonitoringData.Activate(useCloud?cloudSession:localSession);
    }
    public event EventHandler<string>? StatusChanged;
    public HybridModelEngine():this(null,null){}
    public HybridModelEngine(string? runtimeDirectory):this(runtimeDirectory,null){}
    internal HybridModelEngine(string? runtimeDirectory,HttpClient? cloudClient)
    {
        runtimeDirectoryPath=runtimeDirectory??AppContext.BaseDirectory;local=new LlamaServer(runtimeDirectoryPath);
        cloudHttp=cloudClient??new HttpClient{Timeout=Timeout.InfiniteTimeSpan};
        local.StatusChanged+=(s,e)=>StatusChanged?.Invoke(this,e);
    }
    internal AgentResourceSample ResourceSample()=>useCloud?AgentResourceSample.Capture(null):local.ResourceSample();
    internal void UseDiagnosticClient(HttpClient client,int contextSize=131072,string? model=null)
    {
        local.UseDiagnosticClient(client,contextSize);
        if(model!=null)
        {
            localName=model;
            localSession=MonitoringData.Loading("llama-server",model,local.ResourceSample,activate:!useCloud);
            MonitoringData.Ready(localSession.Value);
        }
    }
    internal void UseDiagnosticCloudClient(HttpClient client)
    {
        cloudHttp=client;
        foreach(var runtime in cloudRuntimes.Values)runtime.Engine.UseDiagnosticClient(client);
    }
    public ThinkingSupport ThinkingSupport=>useCloud?ThinkingSupport.Unknown:local.ThinkingSupport; public bool SupportsThinking=>ThinkingSupport==ThinkingSupport.Supported; public bool SupportsSystemRole=>useCloud||local.SupportsSystemRole; public bool SupportsTools=>useCloud||local.SupportsTools; public int ContextSize=>useCloud?cloud.ContextSize:local.ContextSize; public bool IsCloud=>useCloud; internal string ProviderName=>useCloud?"OpenAI API":"llama-server";
    internal string? ActiveModelKey=>useCloud
        ?(cloudName==null?null:ModelIdentity.FromPath("openai:"+cloudName).Key)
        :(localName==null?null:ModelIdentity.FromPath(localName).Key); internal string? CloudReasoningEffort=>cloud.ReasoningEffort;
    internal string SelectedParticipantId=>useCloud?selectedCloudParticipantId:ModelParticipantCatalog.LocalParticipantId;
    internal void SetCloudReasoningEffort(string? effort)=>SetCloudReasoningEffort(selectedCloudParticipantId,effort);
    internal void SetCloudReasoningEffort(string participantId,string? effort)=>CloudRuntime(participantId).Engine.SetReasoningEffort(effort);
    internal void SetCloudMaxTokens(int value)=>SetCloudMaxTokens(selectedCloudParticipantId,value);
    internal void SetCloudMaxTokens(string participantId,int value)=>CloudRuntime(participantId).Engine.MaxTokens=Math.Max(0,value);
    internal bool IsLocalReady=>localName!=null&&local.IsRuntimeReady;
    internal bool IsCloudReady=>IsCloudParticipantReady(selectedCloudParticipantId);
    internal bool IsCloudParticipantReady(string participantId)
        =>cloudRuntimes.TryGetValue(participantId,out var runtime)&&runtime.Model!=null&&runtime.Engine.IsConfigured;
    internal string? CloudModelReference(string participantId)
        =>IsCloudParticipantReady(participantId)&&cloudRuntimes.TryGetValue(participantId,out var runtime)?"openai:"+runtime.Model:null;
    internal string? CloudModel(string participantId)
        =>IsCloudParticipantReady(participantId)&&cloudRuntimes.TryGetValue(participantId,out var runtime)?runtime.Model:null;
    internal int CloudMaxTokens=>cloud.MaxTokens;
    internal int MinimumOutput=>LaboratoryGenerationBudget.Minimum(useCloud?cloud.MaxTokens:local.ActiveMaxTokens);
    internal ModelProfile? ActiveLocalProfile=>useCloud?null:local.ActiveProfile;
    internal bool? ReportedLocalSystemRole=>useCloud?null:local.ReportedSystemRole;
    internal bool? ReportedLocalTools=>useCloud?null:local.ReportedTools;
    public async Task<string?> TryAttachExistingAsync()
    {
        await localRuntimeGate.WaitAsync();
        try
        {
            if(cpuCalibrationActive)throw new InvalidOperationException("CPU calibration is holding the local runtime.");
            var path=await local.TryAttachExistingAsync();
            if(path!=null)
            {
                localName=path;
                var id=MonitoringData.Loading("llama-server",path,local.ResourceSample,activate:!useCloud);localSession=id;MonitoringData.Ready(id);
            }
            return path;
        }
        finally{localRuntimeGate.Release();}
    }
    public Task StartAsync(string model,ModelProfile? profile=null)
    {
        return ConnectLocalAsync(model,profile);
    }
    public Task StartOpenAiAsync(string model,string? effort=null)
    {
        EnsureNotCalibrating();
        SelectTransport(ModelSourceKind.OpenAiApi);
        return ConnectCloudAsync(model,effort);
    }
    Guid? localSession;
    string? localName;
    internal async Task ConnectLocalAsync(string model,ModelProfile? profile=null)
    {
        await localRuntimeGate.WaitAsync();
        try
        {
            if(cpuCalibrationActive)throw new InvalidOperationException("CPU calibration is holding the local runtime.");
            SelectTransport(ModelSourceKind.LocalGguf);
            await ConnectLocalCoreAsync(model,profile);
        }
        finally{localRuntimeGate.Release();}
    }
    async Task ConnectLocalCoreAsync(string model,ModelProfile? profile=null)
    {
        Guid? id=MonitoringData.Loading("llama-server",model,local.ResourceSample,activate:!useCloud);
        try
        {
            await local.StartAsync(model,profile);localName=model;localSession=id;
            if(id is Guid active)MonitoringData.Ready(active);
        }
        catch { if(id is Guid failed)MonitoringData.Unloaded(failed);throw; }
    }
    internal async Task ConnectCloudAsync(string model,string? effort=null)
        =>await ConnectCloudAsync(ModelParticipantCatalog.ApiParticipantId,model,effort,0).ConfigureAwait(true);
    internal async Task ConnectCloudAsync(string participantId,string model,string? effort=null,int maxTokens=0)
    {
        EnsureNotCalibrating();
        var runtime=CloudRuntime(participantId);
        await runtime.Gate.WaitAsync().ConfigureAwait(true);
        try
        {
            Guid? id=MonitoringData.Loading("OpenAI API",model,()=>AgentResourceSample.Capture(null),activate:useCloud&&
                string.Equals(selectedCloudParticipantId,participantId,StringComparison.OrdinalIgnoreCase));
            try
            {
                await runtime.Engine.StartAsync(model,effort).ConfigureAwait(true);
                runtime.Engine.MaxTokens=Math.Max(0,maxTokens);
                if(runtime.Session is Guid previous)MonitoringData.Unloaded(previous);
                runtime.Model=model;runtime.Session=id;
                if(id is Guid active)MonitoringData.Ready(active);
            }
            catch { if(id is Guid failed)MonitoringData.Unloaded(failed);throw; }
        }
        finally{runtime.Gate.Release();}
    }
    internal async Task DisconnectLocalAsync()
    {
        await localRuntimeGate.WaitAsync();
        try
        {
            if(cpuCalibrationActive)throw new InvalidOperationException("CPU calibration is holding the local runtime.");
            await DisconnectLocalCoreAsync();
        }
        finally{localRuntimeGate.Release();}
    }
    async Task DisconnectLocalCoreAsync()
    {try { await local.StopAsync(); } finally { if(localSession is Guid id)MonitoringData.Unloaded(id);localSession=null;localName=null; }}
    internal Task DisconnectCloudAsync()=>DisconnectCloudAsync(ModelParticipantCatalog.ApiParticipantId);
    internal async Task DisconnectCloudAsync(string participantId)
    {
        if(!cloudRuntimes.TryGetValue(participantId,out var runtime))return;
        await runtime.Gate.WaitAsync().ConfigureAwait(true);
        try
        {
            try { await runtime.Engine.StopAsync().ConfigureAwait(true); }
            finally
            {
                if(runtime.Session is Guid id)MonitoringData.Unloaded(id);
                runtime.Session=null;runtime.Model=null;
            }
        }
        finally{runtime.Gate.Release();}
    }
    public Task StopAsync()=>useCloud?DisconnectCloudAsync():DisconnectLocalAsync();
    internal async Task StopAllAsync()
    {
        try
        {
            foreach(var participantId in cloudRuntimes.Keys.ToArray())
                try{await DisconnectCloudAsync(participantId).ConfigureAwait(true);}
                catch(Exception error){AppDiagnostics.Log($"cloud participant shutdown failed: participant={participantId}, error={error.GetType().Name}");}
        }
        finally { await DisconnectLocalAsync(); MonitoringData.Unloaded(); }
    }

    internal void SelectParticipant(string participantId,string source)
    {
        EnsureNotCalibrating();
        if(string.Equals(source,ModelSourceKind.LocalGguf,StringComparison.OrdinalIgnoreCase))
        {
            if(!string.Equals(participantId,ModelParticipantCatalog.LocalParticipantId,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unsupported local participant '{participantId}'.");
            selectedTransport=ModelSourceKind.LocalGguf;
        }
        else if(string.Equals(source,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase))
        {
            _=CloudRuntime(participantId);
            selectedTransport=ModelSourceKind.OpenAiApi;
            selectedCloudParticipantId=participantId;
        }
        else throw new InvalidOperationException($"Unsupported model source '{source}'.");
        MonitoringData.Activate(useCloud?cloudSession:localSession);
    }
    internal void UpdateLocalGenerationSettings(ModelProfile profile){EnsureNotCalibrating();local.UpdateGenerationSettings(profile);}
    public void UpdateGenerationSettings(ModelProfile profile){EnsureNotCalibrating();if(!useCloud)local.UpdateGenerationSettings(profile);}
    internal int ApiWorkingContextLimit {get;set;}=AppPreferences.FactoryApiWorkingContextLimit;
    internal int GgufWorkingContextLimit {get;set;}=32768;
    internal int WorkingContextLimit=>Math.Max(1,useCloud?ApiWorkingContextLimit:GgufWorkingContextLimit);
    sealed class ContextState
    {
        internal long? WorkingTokens,HistoryTokens;
        internal int? ExcludedWorking,ExcludedHistory,ExcludedChat;
        internal string CountMethod="unknown";
        internal string? ReductionReason;
        internal IReadOnlyList<ChatMessage>? SelectedChat;
    }
    readonly object historyWindowLock=new();
    readonly Dictionary<(Guid Chat,string Participant,string Scope,string Model),HistoryWindowCursor> historyWindows=new();
    internal HistoryWindowCursor HistoryWindow(Guid? chatId,string? participantId,string scope,string? modelKey)
    {
        if(chatId is not Guid id)return new();
        var key=(id,participantId??string.Empty,scope,(modelKey??string.Empty).ToUpperInvariant());
        lock(historyWindowLock)
        {
            if(!historyWindows.TryGetValue(key,out var cursor))historyWindows[key]=cursor=new();
            return cursor;
        }
    }
    internal void ResetHistoryWindows(Guid chatId)
    {lock(historyWindowLock)foreach(var pair in historyWindows.Where(x=>x.Key.Chat==chatId))pair.Value.Reset();}
    internal void ForgetHistoryWindows(Guid chatId)
    {lock(historyWindowLock)foreach(var key in historyWindows.Keys.Where(x=>x.Chat==chatId).ToArray())historyWindows.Remove(key);}
    readonly ContextState localState=new();
    ContextState Context=>useCloud?cloudContextStates.GetOrAdd(selectedCloudParticipantId,_=>new ContextState()):localState;
    long? workingTokens {get=>Context.WorkingTokens;set=>Context.WorkingTokens=value;}
    int? excludedWorkingBlocks {get=>Context.ExcludedWorking;set=>Context.ExcludedWorking=value;}
    internal long? LastWorkingTokens=>workingTokens;
    internal int? ExcludedWorkingBlocks=>excludedWorkingBlocks;
    internal void WorkingStatistics(long tokens,int excluded){workingTokens=tokens;excludedWorkingBlocks=excluded;if(tokens==0)WorkingCountMethod="empty";}
    internal void ResetWorkingStatistics(){workingTokens=null;excludedWorkingBlocks=null;}
    internal string WorkingCountMethod {get=>Context.CountMethod;private set=>Context.CountMethod=value;}
    internal string? WorkingReductionReason {get=>Context.ReductionReason;private set=>Context.ReductionReason=value;}
    internal async Task<long> CountAgentWorkingAsync(IReadOnlyList<object> items,IReadOnlyList<object> prefix,IReadOnlyList<object> tools,CancellationToken token)
    {
        if(!useCloud)
        {
            if(items.Count==0){WorkingCountMethod="empty";return 0;}
            var options=new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
            var measured=await local.CountDeliveryTokensAsync(JsonSerializer.Serialize(items,options),token);
            WorkingCountMethod=measured.Exact?"local_tokenizer":"estimated_utf8";return measured.Count;
        }
        if(!cloud.IsResponses)
        {
            WorkingCountMethod=useCloud?"existing_estimate":"local_tokenizer";
            return await CountWorkingTokensAsync(items,token);
        }
        var result=await cloud.CountWorkingAsync(items,prefix,tools,WorkingContextLimit,token);
        WorkingCountMethod=result.Method;
        return result.Count;
    }
    internal void WorkingReason(int excluded)=>WorkingReductionReason=excluded>0?"working-limit-or-context-window":null;
    internal Task<long> CountWorkingTokensAsync(IReadOnlyList<object> messages,CancellationToken token)
        =>useCloud?Task.FromResult(cloud.EstimateWorkingTokens(messages)):CountLocalWorkingAsync(messages,token);
    async Task<long> CountLocalWorkingAsync(IReadOnlyList<object> messages,CancellationToken token)
    {
        if(messages.Count==0)return 0;
        var options=new JsonSerializerOptions {Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
        return (await local.CountDeliveryTokensAsync(JsonSerializer.Serialize(messages,options),token)).Count;
    }
    internal bool LocalFullHistory {get;set;}
    internal int HistoryTokenLimit {get;set;}=8192;
    internal int? EffectiveHistoryLimit=>!useCloud&&LocalFullHistory?null:Math.Max(1,HistoryTokenLimit);
    internal long? IncludedHistoryTokens {get=>Context.HistoryTokens;private set=>Context.HistoryTokens=value;}
    internal int? ExcludedHistory {get=>Context.ExcludedHistory;private set=>Context.ExcludedHistory=value;}
    internal void HistoryStatistics(long tokens,int excluded){IncludedHistoryTokens=tokens;ExcludedHistory=excluded;}
    internal void ResetHistoryStatistics(){IncludedHistoryTokens=null;ExcludedHistory=null;}
    IReadOnlyList<ChatMessage>? selectedChat {get=>Context.SelectedChat;set=>Context.SelectedChat=value;}
    int? excludedChat {get=>Context.ExcludedChat;set=>Context.ExcludedChat=value;}
    internal string WindowSource=>useCloud?(cloud.Capabilities.IsConfirmed?"openai_catalog":"orfen_estimate"):
        (local.ActiveProfile.AutomaticContext?"gguf_auto":"gguf_manual");
    int ManualOutput=>useCloud?cloud.MaxTokens:local.ActiveMaxTokens;
    void Budget(int? output,int? excluded=null,string? reason=null)
        =>TaskMonitor.Current?.SetBudget(new(ContextSize,WindowSource,output,excluded??ExcludedHistory,reason)
            {HistoryLimit=EffectiveHistoryLimit,IncludedHistoryTokens=IncludedHistoryTokens,
            WorkingContextLimit=workingTokens.HasValue?WorkingContextLimit:null,WorkingContextTokens=workingTokens,
            ExcludedWorkingBlocks=excludedWorkingBlocks,WorkingCountMethod=WorkingCountMethod,
            WorkingReductionReason=WorkingReductionReason});
    public async Task<IReadOnlyList<ChatMessage>> BuildContextAsync(IReadOnlyList<ChatMessage> m,bool h,string c,string i,CancellationToken t,string? participantInstructions=null,
        Guid? chatId=null,string? participantId=null)
    {
        EnsureNotCalibrating();
        IncludedHistoryTokens=null;ExcludedHistory=null;ResetWorkingStatistics();
        var cursor=HistoryWindow(chatId,participantId,"chat",ActiveModelKey);
        string revision=$"{ActiveModelKey}|{ContextSize}|{MinimumOutput}|{(useCloud?cloud.ReasoningEffort:System.Text.Json.JsonSerializer.Serialize(local.ActiveProfile))}";
        var selected=useCloud?await cloud.BuildContextAsync(m,h,c,i,t,EffectiveHistoryLimit,HistoryStatistics,participantInstructions,cursor,revision):
            await local.BuildContextAsync(m,h,c,i,t,EffectiveHistoryLimit,HistoryStatistics,participantInstructions,cursor,revision);
        var included=new HashSet<ChatMessage>(selected,ReferenceEqualityComparer.Instance);
        excludedChat=m.Count(x=>x.role is not ("system" or "activity")&&!included.Contains(x));
        selectedChat=selected;
        return selected;
    }
    public async Task<ChatResult> ChatAsync(IReadOnlyList<ChatMessage> m,bool? thinking,Action<string> content,Action<bool>? state,CancellationToken t)
    {
        EnsureNotCalibrating();
        var clock=System.Diagnostics.Stopwatch.StartNew();
        var at=DateTimeOffset.UtcNow;
        var previousLogModel=LiveApplicationEvents.Model.Value;
        LiveApplicationEvents.Model.Value=useCloud?cloudName:localName==null?null:Path.GetFileName(localName);
        var output=new StringBuilder();
        var liveText=new LiveApplicationEvents.TextStream("Response");
        LiveApplicationEvents.Data("Request",new{participant_id=useCloud?selectedCloudParticipantId:ModelParticipantCatalog.LocalParticipantId,transport=ProviderName,thinking,context_window=ContextSize,reasoning_effort=useCloud?cloud.ReasoningEffort:null,max_tokens=useCloud?cloud.MaxTokens:local.ActiveMaxTokens,messages=m});
        try
        {
            int? excluded=ReferenceEquals(m,selectedChat)?excludedChat:null;
            Budget(null,excluded);
            void Receive(string text){output.Append(text);liveText.Append(text);content(text);}
            var result=useCloud?await cloud.ChatAsync(m,Receive,t,state):await local.ChatAsync(m,thinking,Receive,state,t);
            LiveApplicationEvents.Data("Usage",new{result.FinishReason,result.PromptTokens,result.CompletionTokens,result.Timing,elapsed_ms=clock.Elapsed.TotalMilliseconds});
            TaskMonitor.Current?.SetPreparedInput(result.PreparedInput);
            if(result.PreparedInput is { } input)
                Budget(LaboratoryGenerationBudget.Output(ContextSize,input.Count,useCloud?LaboratoryGenerationBudget.CloudReserve:LaboratoryGenerationBudget.LocalChatReserve,
                    useCloud?cloud.Capabilities.MaximumOutput:null,ManualOutput),excluded,result.FinishReason=="length"?"generation-limit":null);
            TaskMonitor.Current?.SetChatDetails(result.TimeToFirstToken,m);
            return result;
        }
        catch(Exception error)
        {
            LiveApplicationEvents.Add(error is OperationCanceledException?"Cancelled":"Error",error.GetType().Name+": "+error.Message,"ERROR");
            if(error is LaboratoryContextLimitException)TaskMonitor.Current?.StopBudget("context-limit");
            TaskMonitor.Current?.Model(new(Guid.NewGuid(),"chat",0,at,clock.Elapsed.TotalMilliseconds,
                ContextSize,null,null,null,error is OperationCanceledException?"Cancelled":error.GetType().Name));
            throw;
        }
        finally{liveText.Flush();LiveApplicationEvents.Model.Value=previousLogModel;}
    }
    internal async Task<ToolChatResult> ToolChatAsync(IReadOnlyList<object> m,IReadOnlyList<object> tools,bool required,CancellationToken t,int? max=null,ContextSnapshot? snapshot=null)
    {
        EnsureNotCalibrating();
        var previousLogModel=LiveApplicationEvents.Model.Value;
        LiveApplicationEvents.Model.Value=useCloud?cloudName:localName==null?null:Path.GetFileName(localName);
        LiveApplicationEvents.Data("Request",new{transport=ProviderName,context_window=ContextSize,reasoning_effort=useCloud?cloud.ReasoningEffort:null,messages=m,tools,required,max});
        var monitor=TaskMonitor.Current;
        if(monitor?.PreparedInput is { } prepared)snapshot?.PreparedInput(prepared);
        if(monitor?.Budget is { } budget)snapshot?.Budget(budget);
        monitor?.Starting(snapshot?.Step??0);
        var id=Guid.NewGuid();var at=DateTimeOffset.UtcNow;var clock=System.Diagnostics.Stopwatch.StartNew();
        ToolChatResult? result=null;string? error=null;
        try{result=useCloud?await cloud.ToolChatAsync(m,tools,required,t,max,snapshot):await local.ToolChatAsync(m,tools,required,t,max,snapshot);
            if(result.Message.ValueKind==JsonValueKind.Object&&result.Message.TryGetProperty("reasoning_content",out var reasoning)&&reasoning.ValueKind==JsonValueKind.String)
                LiveApplicationEvents.Add("Reasoning",reasoning.GetString());
            if(result.Message.ValueKind==JsonValueKind.Object&&result.Message.TryGetProperty("_responses_output",out var items)&&items.ValueKind==JsonValueKind.Array)
                foreach(var item in items.EnumerateArray())
                    if(item.ValueKind==JsonValueKind.Object&&item.TryGetProperty("type",out var type)&&type.ValueKind==JsonValueKind.String&&type.GetString()=="reasoning")
                        foreach(var field in new[]{"summary","content"})
                            if(item.TryGetProperty(field,out var parts)&&parts.ValueKind==JsonValueKind.Array)
                                foreach(var part in parts.EnumerateArray())
                                    if(part.ValueKind==JsonValueKind.Object&&part.TryGetProperty("text",out var text)&&text.ValueKind==JsonValueKind.String)
                                        LiveApplicationEvents.Add("Reasoning",text.GetString());
            LiveApplicationEvents.Data("Response",new{content=result.Content,tool_calls=result.ToolCalls,result.FinishReason,result.PromptTokens,result.CompletionTokens,result.Timing,elapsed_ms=clock.Elapsed.TotalMilliseconds});return result;}
        catch(Exception e){error=e.GetType().Name;LiveApplicationEvents.Add(e is OperationCanceledException?"Cancelled":"Error",error+": "+e.Message,"ERROR");throw;}
        finally
        {
            if(result?.FinishReason=="length")monitor?.StopBudget("generation-limit");
            try{monitor?.Model(new(id,TaskMonitor.PhaseName,snapshot?.Step??0,at,snapshot?.HttpMilliseconds??result?.HttpMilliseconds??clock.Elapsed.TotalMilliseconds,ContextSize,max,
                result?.Timing??(result==null?null:new ServerTiming(result.PromptTokens,result.CompletionTokens,null,null,null,null)),snapshot?.Folder,error)
                {ToolCalls=result?.ToolCalls.Count??0,Composition=TaskMonitor.Compose(m,tools)});}catch{}
            LiveApplicationEvents.Model.Value=previousLogModel;
        }
    }
    public int GetLaboratoryMaxTokens(IReadOnlyList<object> m,IReadOnlyList<object> tools)=>useCloud?cloud.GetLaboratoryMaxTokens(m,tools):local.GetLaboratoryMaxTokens(m,tools);
    internal bool UsesResponses=>useCloud&&cloud.IsResponses;
    internal Task<(int Count,bool Exact)> CountDeliveryTokensAsync(string text,CancellationToken token)
        =>useCloud?Task.FromResult((UsesResponses?TextTokenEstimate.Count(text):System.Text.Encoding.UTF8.GetByteCount(text),false)):local.CountDeliveryTokensAsync(text,token);
    internal async Task<int> GetFullHistoryBudgetAsync(IReadOnlyList<object> m,IReadOnlyList<object> tools,CancellationToken token,bool delivery=false)
    {
        int result=useCloud?await cloud.GetFullHistoryBudgetAsync(m,tools,token,delivery):await local.GetFullHistoryBudgetAsync(m,tools,token,delivery);
        if(!delivery)Budget(result,reason:result<MinimumOutput?"context-limit":null);
        return result;
    }
    public Task<IReadOnlyList<string>> ListOpenAiModelsAsync(CancellationToken token)=>cloud.ListModelsAsync(token);
}

public sealed record OpenAiModelContext(int? MaximumContext, int? MaximumOutput, int WorkingContext, string? Source)
{
    public bool IsConfirmed => MaximumContext.HasValue;
}

// Exact IDs only. Unknown variants must not inherit another model's limits.
public static class OpenAiModelContextCatalog
{
    const int EstimatedContext = 128_000;
    static readonly Dictionary<string, OpenAiModelContext> Models = Create();

    static Dictionary<string, OpenAiModelContext> Create()
    {
        var models = new Dictionary<string, OpenAiModelContext>(StringComparer.OrdinalIgnoreCase);
        void Add(string id, int context, int output, params string[] snapshots)
        {
            var entry = new OpenAiModelContext(context, output, context,
                "https://developers.openai.com/api/docs/models/" + id);
            models.Add(id, entry);
            foreach (var snapshot in snapshots) models.Add(snapshot, entry);
        }
        Add("gpt-6-sol", 1_050_000, 128_000);
        Add("gpt-5.2", 400_000, 128_000, "gpt-5.2-2025-12-11");
        Add("gpt-5.1", 400_000, 128_000, "gpt-5.1-2025-11-13");
        Add("gpt-5", 400_000, 128_000, "gpt-5-2025-08-07");
        Add("gpt-5-mini", 400_000, 128_000, "gpt-5-mini-2025-08-07");
        Add("gpt-4.1", 1_047_576, 32_768, "gpt-4.1-2025-04-14");
        Add("gpt-4.1-mini", 1_047_576, 32_768, "gpt-4.1-mini-2025-04-14");
        Add("gpt-4o", 128_000, 16_384);
        return models;
    }

    public static OpenAiModelContext Resolve(string? id) =>
        id != null && Models.TryGetValue(id.Trim(), out var model)
            ? model : new(null, null, EstimatedContext, null);
}

sealed partial class OpenAiApiEngine
{
    const string Endpoint="https://api.openai.com/v1/chat/completions"; HttpClient http; string? model;
    internal OpenAiApiEngine(HttpClient? client=null){http=client??new HttpClient{Timeout=Timeout.InfiniteTimeSpan};}
    internal void UseDiagnosticClient(HttpClient client)=>http=client;
    internal int MaxTokens {get;set;}
    internal string? ReasoningEffort {get;private set;}
    // Chat Completions supports reasoning_effort on these reasoning model families.
    // Unknown IDs use the API default until their capabilities are verified.
    internal static bool SupportsReasoningEffort(string? id)=>id!=null&&System.Text.RegularExpressions.Regex.IsMatch(id,
        @"^(?:gpt-[56](?:\.\d+)?(?:-(?:mini|nano|sol|terra|astra|luna))?|o1|o3(?:-mini)?|o4-mini)(?:-\d{4}-\d{2}-\d{2})?$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    internal void SetReasoningEffort(string? effort)=>ReasoningEffort=SupportsReasoningEffort(model)&&effort is "low" or "medium" or "high"?effort:null;
    internal OpenAiModelContext Capabilities=>OpenAiModelContextCatalog.Resolve(model);
    public event EventHandler<string>? StatusChanged; public int ContextSize=>Capabilities.WorkingContext; internal bool IsConfigured=>!string.IsNullOrWhiteSpace(model)&&!string.IsNullOrWhiteSpace(ApiKey); static string? ApiKey=>Environment.GetEnvironmentVariable("OPENAI_API_KEY");
    public Task StartAsync(string id,string? effort=null){ResetResponsesBudget();if(string.IsNullOrWhiteSpace(ApiKey))throw new InvalidOperationException("Не задана переменная среды OPENAI_API_KEY.");if(string.IsNullOrWhiteSpace(id))throw new InvalidOperationException("Укажите идентификатор модели OpenAI.");model=id.Trim();SetReasoningEffort(effort);StatusChanged?.Invoke(this,"OpenAI API готов");return Task.CompletedTask;}
    public Task StopAsync(){ResetResponsesBudget();model=null;ReasoningEffort=null;StatusChanged?.Invoke(this,AppText.EngineNotLoaded);return Task.CompletedTask;}
    public async Task<IReadOnlyList<ChatMessage>> BuildContextAsync(IReadOnlyList<ChatMessage> saved,bool history,string common,string chat,CancellationToken token,
        int? historyLimit=null,Action<long,int>? historyStats=null,string? participantInstructions=null,
        HistoryWindowCursor? window=null,string? selectionRevision=null)
    {
        var text=InstructionComposer.Compose(common,chat,participantInstructions);
        var instructions=string.IsNullOrWhiteSpace(text)?Array.Empty<ChatMessage>():new[]{new ChatMessage("system",text)};
        JsonArray Wire(IReadOnlyList<ChatMessage> messages)=>UseResponses
            ? ResponsesInput(messages.Cast<object>().ToArray())
            : ArrayNode(messages.Select(m=>new{role=m.role,content=m.content}));
        Task<long> Count(IReadOnlyList<ChatMessage> messages,CancellationToken _)
        {
            var input=Wire(messages);
            if(!UseResponses)return Task.FromResult(EstimateChatInput(input,new JsonArray()).Count);
            lock(responsesBudgetLock)
                return Task.FromResult(EstimateResponsesInput(input,new JsonArray(),lastResponsesInput,lastResponsesTools,
                    lastResponsesInputTokens,lastResponsesReasoningTokens));
        }
        async Task<long?> Verify(IReadOnlyList<ChatMessage> messages,CancellationToken ct)
            =>UseResponses?await TryCountResponsesAsync(Wire(messages),new JsonArray(),ct):null;
        return await ChatHistorySelection.SelectAsync(saved,history,instructions,ContextSize,
            LaboratoryGenerationBudget.CloudReserve,MaxTokens,Count,token,UseResponses?Verify:null,historyLimit,historyStats,window,selectionRevision);
    }
    public async Task<ChatResult> ChatAsync(IReadOnlyList<ChatMessage> messages,Action<string> contentToken,CancellationToken token,Action<bool>? reasoningState=null)
    {
        if(UseResponses)return await ResponsesChatAsync(messages,contentToken,token,reasoningState);
        var reasoningLog=new LiveApplicationEvents.TextStream("Reasoning");var clock=System.Diagnostics.Stopwatch.StartNew();TimeSpan? first=null;
        bool has=false,hadReasoning=false,reasoningActive=false;string? finish=null;int? prompt=null,completion=null;
        var request=new Dictionary<string,object?>{{"model",RequireModel()},{"messages",messages.Select(m=>new{role=m.role,content=m.content})},{"stream",true},{"stream_options",new{include_usage=true}}};
        var prepared=EstimateChatInput(ArrayNode(request["messages"]),new System.Text.Json.Nodes.JsonArray());
        request["max_completion_tokens"]=LaboratoryGenerationBudget.Require(LaboratoryGenerationBudget.Output(ContextSize,prepared.Count,LaboratoryGenerationBudget.CloudReserve,Capabilities.MaximumOutput,MaxTokens),MaxTokens);
        TaskMonitor.Current?.ChatPrepared(prepared,(int)request["max_completion_tokens"]!);
        using var response=await SendAsync(request,token,HttpCompletionOption.ResponseHeadersRead);
        await using var stream=await response.Content.ReadAsStreamAsync(token);using var reader=new StreamReader(stream);
        while(await reader.ReadLineAsync(token) is { } line)
        {
            if(!line.StartsWith("data: "))continue;var data=line[6..];if(data=="[DONE]")break;
            using var json=JsonDocument.Parse(data);ReadUsage(json.RootElement,ref prompt,ref completion);
            if(!json.RootElement.TryGetProperty("choices",out var choices)||choices.GetArrayLength()==0)continue;
            var choice=choices[0];
            if(choice.TryGetProperty("delta",out var reasoningDelta)&&reasoningDelta.TryGetProperty("reasoning_content",out var reasoningValue)&&reasoningValue.ValueKind==JsonValueKind.String&&!string.IsNullOrEmpty(reasoningValue.GetString()))
            {if(!hadReasoning){hadReasoning=true;reasoningActive=true;reasoningState?.Invoke(true);}reasoningLog.Append(reasoningValue.GetString());}
            if(choice.TryGetProperty("finish_reason",out var reason)&&reason.ValueKind==JsonValueKind.String)finish=reason.GetString();
            if(choice.TryGetProperty("delta",out var delta)&&delta.TryGetProperty("content",out var content)&&content.ValueKind==JsonValueKind.String)
            {var text=content.GetString();if(!string.IsNullOrEmpty(text)){if(reasoningActive){reasoningState?.Invoke(false);reasoningActive=false;}first??=clock.Elapsed;has=true;contentToken(text);}}
        }
        reasoningLog.Flush();RememberChatInput(request,prompt);
        return new ChatResult(has,hadReasoning,finish,prompt,completion,first,first is { } at?clock.Elapsed-at:null){PreparedInput=prepared};
    }
    public async Task<ToolChatResult> ToolChatAsync(IReadOnlyList<object> messages,IReadOnlyList<object> tools,bool required,CancellationToken token,int? maxTokens,ContextSnapshot? snapshot=null){if(UseResponses) return await ResponsesToolsAsync(messages,tools,required,token,maxTokens,snapshot);var request=new Dictionary<string,object?>{{"model",RequireModel()},{"messages",ChatCompletionsMessages(messages)},{"tools",tools},{"tool_choice",required?"required":"auto"},{"parallel_tool_calls",false},{"stream",false},{"max_completion_tokens",LaboratoryGenerationBudget.Require(LaboratoryGenerationBudget.Output(int.MaxValue,0,0,Capabilities.MaximumOutput,Math.Min(maxTokens??await GetFullHistoryBudgetAsync(messages,tools,token),MaxTokens>0?MaxTokens:int.MaxValue)),maxTokens is > 0 ? (MaxTokens>0?Math.Min(maxTokens.Value,MaxTokens):maxTokens.Value) : MaxTokens)}};if(tools.Count==0){request.Remove("tools");request.Remove("tool_choice");request.Remove("parallel_tool_calls");}using var response=await SendAsync(request,token,HttpCompletionOption.ResponseContentRead,snapshot);using var json=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));var root=json.RootElement;var choice=root.GetProperty("choices")[0];var message=choice.GetProperty("message");var content=message.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String?c.GetString()??string.Empty:string.Empty;var finish=choice.TryGetProperty("finish_reason",out var f)&&f.ValueKind==JsonValueKind.String?f.GetString():null;int? prompt=null,completion=null;ReadUsage(root,ref prompt,ref completion);RememberChatInput(request,prompt);var calls=new List<ToolCall>();string? incompleteName=null;if(message.TryGetProperty("tool_calls",out var list)&&list.ValueKind==JsonValueKind.Array)foreach(var call in list.EnumerateArray()){var function=call.GetProperty("function");var name=function.GetProperty("name").GetString()??string.Empty;if(finish=="length"){incompleteName=name;continue;}var raw=function.GetProperty("arguments").GetString()??"{}";var args=ToolArgumentDiagnostics.Parse(name,list.GetArrayLength(),raw,finish,prompt,completion,maxTokens??0);calls.Add(new ToolCall(call.GetProperty("id").GetString()??Guid.NewGuid().ToString("N"),name,args));}return new ToolChatResult(content,calls,message.Clone(),finish,prompt,completion){IncompleteToolName=incompleteName};}
    public int GetLaboratoryMaxTokens(IReadOnlyList<object> m,IReadOnlyList<object> tools)=>GetFullHistoryBudget(m,tools);
    internal int GetFullHistoryBudget(IReadOnlyList<object> m,IReadOnlyList<object> tools)
    {
        if(UseResponses) return GetResponsesBudget(m,tools);
        // No exact server tokenizer is exposed by this API. Use a deliberately
        // conservative UTF-8 byte upper estimate plus protocol overhead.
        var bytes=System.Text.Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(new{messages=m,tools}));
        return LaboratoryGenerationBudget.Output(ContextSize,bytes,LaboratoryGenerationBudget.CloudReserve,Capabilities.MaximumOutput,MaxTokens);
    }
    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken token){if(string.IsNullOrWhiteSpace(ApiKey))throw new InvalidOperationException("Не задана переменная среды OPENAI_API_KEY.");using var request=new HttpRequestMessage(HttpMethod.Get,"https://api.openai.com/v1/models");request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",ApiKey);using var response=await http.SendAsync(request,token);if(!response.IsSuccessStatusCode){var details=await response.Content.ReadAsStringAsync(token);throw new HttpRequestException($"OpenAI API вернул {(int)response.StatusCode}: {details}");}using var json=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));return json.RootElement.GetProperty("data").EnumerateArray().Select(x=>x.GetProperty("id").GetString()??string.Empty).Where(x=>x.StartsWith("gpt-",StringComparison.OrdinalIgnoreCase)).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray();}
    async Task<HttpResponseMessage> SendAsync(Dictionary<string,object?> request,CancellationToken token,HttpCompletionOption option=HttpCompletionOption.ResponseContentRead,ContextSnapshot? snapshot=null){
        if(SupportsReasoningEffort(model)&&ReasoningEffort!=null)request["reasoning_effort"]=ReasoningEffort;if(string.IsNullOrWhiteSpace(ApiKey))throw new InvalidOperationException("Не задана переменная среды OPENAI_API_KEY.");using var message=new HttpRequestMessage(HttpMethod.Post,Endpoint);message.Headers.Authorization=new AuthenticationHeaderValue("Bearer",ApiKey);var response=snapshot==null?await SendStreaming():await ContextInspector.SendAsync(http,message,request,snapshot,token);async Task<HttpResponseMessage> SendStreaming(){message.Content=JsonContent.Create(request);return await http.SendAsync(message,option,token);}if(!response.IsSuccessStatusCode){var details=await response.Content.ReadAsStringAsync(token);if(details.Length>1000)details=details[..1000]+"…";response.Dispose();throw new HttpRequestException($"OpenAI API вернул {(int)response.StatusCode}: {details}");}return response;}
    string RequireModel()=>model??throw new InvalidOperationException("OpenAI API не подключён."); static void ReadUsage(JsonElement root,ref int? prompt,ref int? completion){if(root.TryGetProperty("usage",out var usage)&&usage.ValueKind==JsonValueKind.Object){if(usage.TryGetProperty("prompt_tokens",out var p)&&p.TryGetInt32(out var pv))prompt=pv;if(usage.TryGetProperty("completion_tokens",out var c)&&c.TryGetInt32(out var cv))completion=cv;}}
}
