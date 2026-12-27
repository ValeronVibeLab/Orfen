using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Orfen;

internal sealed record InputTokenCount(long Count,string Source);
internal sealed record ContextBudgetInfo(int Window,string WindowSource,int? GenerationBudget,int? ExcludedMessages,string? StopReason=null)
{
    public int? HistoryLimit {get;init;}
    public long? IncludedHistoryTokens {get;init;}
    public int? WorkingContextLimit {get;init;}
    public long? WorkingContextTokens {get;init;}
    public int? ExcludedWorkingBlocks {get;init;}
    public string? WorkingCountMethod {get;init;}
    public string? WorkingReductionReason {get;init;}
}

internal sealed record ServerTiming(int? Input,int? Output,int? Cached,int? Processed,double? PrefillMs,double? DecodeMs)
{
    public int? ReasoningTokens {get;init;}
    public int? CacheWriteTokens {get;init;}
    public int? OrdinaryInputTokens=>Input is int input && Cached is int cached &&
        CacheWriteTokens is int written && input>=cached+written?input-cached-written:null;
    internal static ServerTiming Parse(JsonElement root)
    {
        static int? I(JsonElement e,string k)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(k,out var v)&&v.TryGetInt32(out int n)?n:null;
        static double? D(JsonElement e,string k)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(k,out var v)&&v.TryGetDouble(out double n)?n:null;
        var usage=root.TryGetProperty("usage",out var u)?u:default;
        var timing=root.TryGetProperty("timings",out var t)?t:default;
        var details=usage.ValueKind==JsonValueKind.Object&&usage.TryGetProperty("prompt_tokens_details",out var d)?d:default;
        if(usage.ValueKind==JsonValueKind.Object && usage.TryGetProperty("input_tokens_details",out var inputDetails)) details=inputDetails;
        var outputDetails=usage.ValueKind==JsonValueKind.Object && usage.TryGetProperty("output_tokens_details",out var od)?od:default;
        var input=I(usage,"prompt_tokens")??I(usage,"input_tokens");
        var cached=I(timing,"cache_n")??I(details,"cached_tokens");
        var processed=I(timing,"prompt_n")??(I(usage,"input_tokens") is int total && cached is int hit && hit<=total ? total-hit : null);
        return new(input,I(usage,"completion_tokens")??I(usage,"output_tokens"),cached,processed,D(timing,"prompt_ms"),D(timing,"predicted_ms"))
            {ReasoningTokens=I(outputDetails,"reasoning_tokens"),CacheWriteTokens=I(details,"cache_write_tokens")};
    }
}
internal sealed record ContextComposition(int SystemChars,int ToolSchemaChars,int UserChars,int AssistantChars,int CallChars,int ResultChars,int MemoryChars,string Precision);
internal sealed record ModelMetric(Guid Id,string Phase,long Step,DateTimeOffset Start,double HttpMs,int Window,int? MaxTokens,ServerTiming? Timing,string? Snapshot,string? Error)
{
    public InputTokenCount? PreparedInput {get;init;}
    public ContextBudgetInfo? Budget {get;init;}
    public double? TimeToFirstTokenMs {get;init;}
    public int ToolCalls {get;init;}
    public ContextComposition? Composition {get;init;}
}
internal sealed record ToolMetric(Guid Id,string Name,string Target,DateTimeOffset Start,double ExecutionMs,double DeliveryMs,string Status,bool? Changed,int OriginalChars,int DeliveredChars,int? DeliveredTokens,bool Exact,bool Partial,string? Reason,int BudgetBefore,int BudgetAfter,bool Repeated)
{
    public DeliveryTokenAccounting? TokenAccounting {get;init;}
    public string? Arguments {get;init;}
    public double ApprovalMs {get;init;}
    public double DispatchMs {get;init;}
    public bool ExecutionExact {get;init;}
    public double? PreparationMs=>ExecutionExact?Math.Max(0,DispatchMs-ApprovalMs-ExecutionMs):null;
}
internal sealed record TimeMetric(string Name,DateTimeOffset Start,double Ms);
internal sealed record ResourcePoint(DateTimeOffset Time,long? Total,long? Available,long? ModelWorking,long? ModelPrivate,long? AppWorking,long? AppPrivate,double? SystemCpu,double? ModelCpu,double? AppCpu);
internal sealed record ContextPreparationMetrics(
    int ChatContextBuildCalls,double? ChatContextBuildMs,int ChatHistorySelectionCalls,double? ChatHistorySelectionMs,
    int WorkingContextSelectionCalls,double? WorkingContextSelectionMs,int WorkingContextSelectionFailures,
    int BudgetCalculationCalls,double? BudgetCalculationMs,int BudgetCalculationFailures,
    int ApplyTemplateCalls,double? ApplyTemplateMs,int ApplyTemplateFailures,
    int TokenizeCalls,double? TokenizeMs,int TokenizeFailures,
    int PreparedTokenCountMemoHits,int PreparedTokenCountMemoMisses,
    int ExactTokenCountResults,int EstimatedTokenCountResults)
{
    internal static ContextPreparationMetrics Empty=>new(0,null,0,null,0,null,0,0,null,0,0,null,0,0,null,0,0,0,0,0);
}
internal sealed class ContextPreparationAccumulator
{
    int chatBuildCalls,chatSelectionCalls,workingSelectionCalls,workingSelectionFailures,budgetCalls,budgetFailures;
    int applyCalls,applyFailures,tokenizeCalls,tokenizeFailures,memoHits,memoMisses,exactCounts,estimatedCounts;
    double chatBuildMs,chatSelectionMs,workingSelectionMs,budgetMs,applyMs,tokenizeMs;
    internal void ChatBuild(double milliseconds){chatBuildCalls++;chatBuildMs+=Math.Max(0,milliseconds);}
    internal void ChatSelection(double milliseconds){chatSelectionCalls++;chatSelectionMs+=Math.Max(0,milliseconds);}
    internal void WorkingSelection(double milliseconds,bool failed){workingSelectionCalls++;workingSelectionMs+=Math.Max(0,milliseconds);if(failed)workingSelectionFailures++;}
    internal void BudgetCalculation(double milliseconds,bool failed){budgetCalls++;budgetMs+=Math.Max(0,milliseconds);if(failed)budgetFailures++;}
    internal void Endpoint(string endpoint,double milliseconds,bool failed)
    {
        if(endpoint=="/apply-template"){applyCalls++;applyMs+=Math.Max(0,milliseconds);if(failed)applyFailures++;}
        else if(endpoint=="/tokenize"){tokenizeCalls++;tokenizeMs+=Math.Max(0,milliseconds);if(failed)tokenizeFailures++;}
    }
    internal void TokenCount(bool exact){if(exact)exactCounts++;else estimatedCounts++;}
    internal void MemoUse(bool hit){if(hit)memoHits++;else memoMisses++;}
    internal void Merge(ContextPreparationMetrics value)
    {
        chatBuildCalls+=value.ChatContextBuildCalls;chatBuildMs+=value.ChatContextBuildMs??0;
        chatSelectionCalls+=value.ChatHistorySelectionCalls;chatSelectionMs+=value.ChatHistorySelectionMs??0;
        workingSelectionCalls+=value.WorkingContextSelectionCalls;workingSelectionMs+=value.WorkingContextSelectionMs??0;workingSelectionFailures+=value.WorkingContextSelectionFailures;
        budgetCalls+=value.BudgetCalculationCalls;budgetMs+=value.BudgetCalculationMs??0;budgetFailures+=value.BudgetCalculationFailures;
        applyCalls+=value.ApplyTemplateCalls;applyMs+=value.ApplyTemplateMs??0;applyFailures+=value.ApplyTemplateFailures;
        tokenizeCalls+=value.TokenizeCalls;tokenizeMs+=value.TokenizeMs??0;tokenizeFailures+=value.TokenizeFailures;
        memoHits+=value.PreparedTokenCountMemoHits;memoMisses+=value.PreparedTokenCountMemoMisses;
        exactCounts+=value.ExactTokenCountResults;estimatedCounts+=value.EstimatedTokenCountResults;
    }
    internal ContextPreparationMetrics Snapshot()=>new(chatBuildCalls,chatBuildCalls>0?chatBuildMs:null,
        chatSelectionCalls,chatSelectionCalls>0?chatSelectionMs:null,workingSelectionCalls,workingSelectionCalls>0?workingSelectionMs:null,
        workingSelectionFailures,budgetCalls,budgetCalls>0?budgetMs:null,budgetFailures,applyCalls,applyCalls>0?applyMs:null,
        applyFailures,tokenizeCalls,tokenizeCalls>0?tokenizeMs:null,tokenizeFailures,memoHits,memoMisses,exactCounts,estimatedCounts);
}
internal sealed record SampledResourcePeaks(long? ModelWorkingBytes,long? ModelPrivateBytes,long? OrfenWorkingBytes,long? OrfenPrivateBytes,long? MinimumAvailableSystemBytes)
{
    internal static SampledResourcePeaks Empty=>new(null,null,null,null,null);
}
internal sealed class SampledResourcePeakAccumulator
{
    long? modelWorking,modelPrivate,orfenWorking,orfenPrivate,minimumAvailable;
    internal void Add(ResourcePoint point)
    {
        modelWorking=Max(modelWorking,point.ModelWorking);modelPrivate=Max(modelPrivate,point.ModelPrivate);
        orfenWorking=Max(orfenWorking,point.AppWorking);orfenPrivate=Max(orfenPrivate,point.AppPrivate);
        minimumAvailable=Min(minimumAvailable,point.Available);
    }
    internal SampledResourcePeaks Snapshot()=>new(modelWorking,modelPrivate,orfenWorking,orfenPrivate,minimumAvailable);
    static long? Max(long? current,long? value)=>value is long next?(current is long old?Math.Max(old,next):next):current;
    static long? Min(long? current,long? value)=>value is long next?(current is long old?Math.Min(old,next):next):current;
}
internal sealed record TaskMetrics(Guid ChatId,Guid TaskId,string Model,int Window,DateTimeOffset Start,double DurationMs,string Status,bool Detailed,
    List<ModelMetric> Models,List<ToolMetric> Tools,List<TimeMetric> Phases,List<ResourcePoint> Resources,int Dropped,long SnapshotBytes)
{
    /// <summary>Stable identity shared by every participant run in one development task.</summary>
    public Guid? TaskGroupId {get;init;}
    public string? ParticipantId {get;init;}
    public string? ModelKey {get;init;}
    public string? ModelSource {get;init;}
    public ContextPreparationMetrics ContextPreparation {get;init;}=ContextPreparationMetrics.Empty;
    public SampledResourcePeaks SampledResourcePeaks {get;init;}=SampledResourcePeaks.Empty;
    public ContextBudgetInfo? Budget {get;init;}
    public Guid? MonitoringSessionId {get;init;}
    public MonitoringModel? MonitoringModel {get;init;}
    public object? Configuration {get;init;}
    public long CurrentStep {get;init;}
    public double? CacheRateAll=>CacheRate();
    public double? CacheRateAfterFirst=>CacheRate(true);
    public int ToolGroups=>Models.Count(m=>m.ToolCalls>0);
    public int ToolCalls=>Models.Sum(m=>m.ToolCalls);
    public int ToolOperationCount {get;init;}
    public int ReadOperations {get;init;}
    public int ChangedOperations {get;init;}
    public int MemoryOperations {get;init;}
    public int FailedOperations {get;init;}
    public int CancelledOperations {get;init;}
    public int RepeatedOperations {get;init;}
    public int? InputSum=>Models.Count>0&&Models.All(m=>m.Timing?.Input!=null)?Models.Sum(m=>m.Timing!.Input!.Value):null;
    public int? CachedSum=>Models.Count>0&&Models.All(m=>m.Timing?.Cached!=null)?Models.Sum(m=>m.Timing!.Cached!.Value):null;
    public int? CacheWriteSum=>Models.Count>0&&Models.All(m=>m.Timing?.CacheWriteTokens!=null)?Models.Sum(m=>m.Timing!.CacheWriteTokens!.Value):null;
    public int? ReasoningSum=>Models.Count>0&&Models.All(m=>m.Timing?.ReasoningTokens!=null)?Models.Sum(m=>m.Timing!.ReasoningTokens!.Value):null;
    public int? OrdinaryInputSum=>Models.Count>0&&Models.All(m=>m.Timing?.OrdinaryInputTokens!=null)?Models.Sum(m=>m.Timing!.OrdinaryInputTokens!.Value):null;
    public int? OutputSum=>Models.Count>0&&Models.All(m=>m.Timing?.Output!=null)?Models.Sum(m=>m.Timing!.Output!.Value):null;
    public int? ProcessedSum=>Models.Count>0&&Models.All(m=>m.Timing?.Processed!=null)?Models.Sum(m=>m.Timing!.Processed!.Value):null;
    public int? LastInput=>Models.LastOrDefault()?.Timing?.Input;
    public int? PeakInput=>Models.Where(m=>m.Timing?.Input!=null).Select(m=>m.Timing!.Input).Max();
    public double? PrefillMs=>Models.Count>0&&Models.All(m=>m.Timing?.PrefillMs!=null)?Models.Sum(m=>m.Timing!.PrefillMs!.Value):null;
    public double? PrefillSpeed=>PrefillMs is >0&&ProcessedSum is int processed?processed*1000.0/PrefillMs:null;
    public double? DecodeMs=>Models.Count>0&&Models.All(m=>m.Timing?.DecodeMs!=null&&m.Timing.Output!=null)?Models.Sum(m=>m.Timing!.DecodeMs!.Value):null;
    public double? DecodeSpeed=>DecodeMs is >0&&OutputSum!=null?OutputSum*1000.0/DecodeMs:null;
    public double? RequestDurationMs=>Models.Count>0?Models.Sum(m=>m.HttpMs):null;
    public double? CacheRate(bool skipFirst=false)
    {
        var items=Models.Skip(skipFirst?1:0).ToArray();
        if(items.Length==0||items.Any(m=>m.Timing?.Cached==null||m.Timing.Processed==null))return null;
        long cached=items.Sum(m=>(long)m.Timing!.Cached!.Value),processed=items.Sum(m=>(long)m.Timing!.Processed!.Value);
        return cached+processed>0?100.0*cached/(cached+processed):null;
    }
}

internal sealed class TaskMonitor : IDisposable
{
    static readonly AsyncLocal<TaskMonitor?> CurrentSlot=new();
    static readonly AsyncLocal<string?> PhaseSlot=new();
    internal static TaskMonitor? Current=>CurrentSlot.Value;
    internal static string PhaseName=>PhaseSlot.Value??"work";
    internal static string DirectoryPath=>Path.Combine(OrfenData.ProfileRoot,"Diagnostics","TaskMetrics");
    const int MaxEvents=2048,MaxSamples=1800,MaxReports=100;
    const long MaxSnapshotBytes=64L*1024*1024,MaxGlobalSnapshotBytes=2L*1024*1024*1024;
    static readonly object quotaGate=new();
    static long? storedSnapshotBytes;
    internal static void ResetSnapshotQuota(){lock(quotaGate)storedSnapshotBytes=null;}
    readonly object gate=new();
    readonly TaskMonitor? previous;
    readonly Guid chat,task;
    readonly string model;
    readonly int window;
    readonly bool detailed;
    readonly DateTimeOffset start=DateTimeOffset.UtcNow;
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly List<ModelMetric> models=[];
    readonly List<ToolMetric> tools=[];
    readonly List<TimeMetric> phases=[];
    readonly List<ResourcePoint> resources=[];
    readonly HashSet<string> seen=new(StringComparer.Ordinal);
    readonly HashSet<Guid> importedPreparations=[];
    readonly ContextPreparationAccumulator preparation=new();
    readonly SampledResourcePeakAccumulator resourcePeaks=new();
    readonly Func<AgentResourceSample> sample;
    readonly Action<TaskMetrics>? notify;
    readonly object? configuration;
    readonly Guid? taskGroupId;
    readonly string? participantId,modelKey,modelSource;
    readonly (Guid? Id, MonitoringModel? Model) binding;
    double? firstTokenMs;
    ContextComposition? chatComposition;
    internal InputTokenCount? PreparedInput {get;private set;}
    internal ContextBudgetInfo? Budget {get;private set;}
    internal void SetBudget(ContextBudgetInfo budget)
    {
        Budget=budget;
        if(ContextInspector.Enabled)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,chat.ToString("N"),task.ToString("N"),"context-budget.json"),budget);
    }
    internal void StopBudget(string reason) { if(Budget is { } b)SetBudget(b with{StopReason=reason}); }
    internal void ChatPrepared(InputTokenCount input,int output)
    {
        SetPreparedInput(input);
        if(Budget is { } b)SetBudget(b with{GenerationBudget=output});
    }
    internal void SetPreparedInput(InputTokenCount? count)
    {
        PreparedInput=count;
        if(ContextInspector.Enabled&&count!=null)
            ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,chat.ToString("N"),task.ToString("N"),"prepared-input.json"),count);
    }
    internal void ImportPreparedContext(Guid preparationId,ContextPreparationMetrics metrics)
    {
        lock(gate)if(importedPreparations.Add(preparationId))preparation.Merge(metrics);
    }
    internal void PreparationEndpoint(string endpoint,double milliseconds,bool failed){lock(gate)preparation.Endpoint(endpoint,milliseconds,failed);}
    internal void BudgetCalculation(double milliseconds,bool failed){lock(gate)preparation.BudgetCalculation(milliseconds,failed);}
    internal void WorkingContextSelection(double milliseconds,bool failed){lock(gate)preparation.WorkingSelection(milliseconds,failed);}
    internal void TokenCount(bool exact){lock(gate)preparation.TokenCount(exact);}
    internal void PreparedTokenCountMemoUse(bool hit){lock(gate)preparation.MemoUse(hit);}
    internal void SetChatDetails(TimeSpan? value,IReadOnlyList<ChatMessage> messages)
    {
        firstTokenMs=value?.TotalMilliseconds;
        chatComposition=Compose(messages.Cast<object>().ToArray(),[]);
    }
    readonly CancellationTokenSource stop=new();
    readonly Task? sampling;
    long currentStep;
    int dropped,toolCount,readCount,changeCount,memoryCount,failedCount,repeatCount,cancelledCount;long snapshotBytes;bool finished;
    internal TaskMonitor(Guid chat,Guid task,string model,int window,bool detailed,Func<AgentResourceSample> sample,Action<TaskMetrics>? notify=null,object? configuration=null,Guid? taskGroupId=null,string? participantId=null,string? modelSource=null,string? modelKey=null)
    {
        this.configuration=configuration;this.chat=chat;this.task=task;this.model=model;this.window=window;this.detailed=detailed;this.sample=sample;this.notify=notify;
        this.taskGroupId=taskGroupId;this.participantId=participantId;this.modelSource=modelSource;this.modelKey=modelKey;
        previous=CurrentSlot.Value;CurrentSlot.Value=this;
        binding=MonitoringData.Binding();
        sampling=Task.Run(SampleLoop);
        MonitoringData.Observe(binding.Id,View("running"),false);
    }
    internal static IDisposable Phase(string phase)
    {
        var old=PhaseSlot.Value;PhaseSlot.Value=phase;return new Scope(()=>PhaseSlot.Value=old);
    }
    internal static IDisposable Span(string name)
    {
        var current=Current;
        if(current==null||!current.detailed)return new Scope(()=>{});
        var at=DateTimeOffset.UtcNow;var sw=Stopwatch.StartNew();
        return new Scope(()=>current.AddPhase(new(name,at,sw.Elapsed.TotalMilliseconds)));
    }
    sealed class Scope(Action end):IDisposable
    {
        Action? callback=end;
        public void Dispose()=>Interlocked.Exchange(ref callback,null)?.Invoke();
    }
    void AddPhase(TimeMetric p){lock(gate){if(phases.Count<MaxEvents)phases.Add(p);else dropped++;}}
    internal void Starting(long step)
    {
        TaskMetrics view;
        lock(gate){currentStep=step>0?step:models.Count+1;view=View("running");}
        MonitoringData.Observe(binding.Id,view,false);
        try{notify?.Invoke(view);}catch{}
    }
    internal void Model(ModelMetric m)
    {
        TaskMetrics view;
        lock(gate){if(models.Count<MaxEvents)models.Add(m with { TimeToFirstTokenMs=m.TimeToFirstTokenMs??firstTokenMs, Composition=m.Composition??chatComposition, PreparedInput=m.PreparedInput??PreparedInput, Budget=m.Budget??Budget, MaxTokens=m.MaxTokens??Budget?.GenerationBudget });else dropped++;view=View("running");}
        MonitoringData.Observe(binding.Id,view,false);
        try{notify?.Invoke(view);}catch{}
    }
    internal static ContextComposition Compose(IReadOnlyList<object> messages,IReadOnlyList<object> tools)
    {
        int system=0,user=0,assistant=0,calls=0,results=0,memory=0;
        foreach(var message in messages)
        {
            var e=JsonSerializer.SerializeToElement(message);
            string raw=e.GetRawText();
            string role=e.TryGetProperty("role",out var r)?r.GetString()??"":"";
            bool hasCalls=e.ValueKind==JsonValueKind.Object&&e.TryGetProperty("tool_calls",out _);
            string? content=e.ValueKind==JsonValueKind.Object&&e.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String?c.GetString():null;
            if(role=="system")system+=raw.Length;
            else if(content?.StartsWith("Рабочая память:",StringComparison.Ordinal)==true)memory+=raw.Length;
            else if(role=="tool")results+=raw.Length;
            else if(hasCalls)calls+=raw.Length;
            else if(role=="user")user+=raw.Length;
            else if(role=="assistant")assistant+=raw.Length;
        }
        return new(system,JsonSerializer.Serialize(tools).Length,user,assistant,calls,results,memory,"serialized JSON characters; not token counts");
    }
    internal void Tool(ToolMetric m,string arguments)
    {
        lock(gate)
        {
            toolCount++;
            if(m.Name is "read_file" or "read_lines" or "list_files" or "find_files" or "search_text" or "file_info" or "binary_info" or "compare_files")readCount++;
            if(m.Changed==true)changeCount++;
            if(m.Name is "memory_read" or "memory_write" or "history_search")memoryCount++;
            if(m.Status=="Cancelled")cancelledCount++;
            if(m.Status is "Failed" or "NotFound" or "Blocked" or "InvalidArguments" or "Denied" or "TestsFailed")failedCount++;
            bool repeat=!seen.Add(m.Name+"\n"+arguments);
            if(repeat)repeatCount++;
            if(seen.Count>MaxEvents)seen.Clear();
            if(tools.Count<MaxEvents)tools.Add(m with{Repeated=repeat,Arguments=detailed?SafeArguments(arguments):null});else dropped++;
        }
        TaskMetrics view;lock(gate)view=View("running");
        MonitoringData.Observe(binding.Id,view,false);
    }
    static string SafeArguments(string arguments)
    {
        try
        {
            var node=System.Text.Json.Nodes.JsonNode.Parse(arguments);
            if(node is System.Text.Json.Nodes.JsonObject obj)
                foreach(string key in new[]{"content","text","new_text","old_text","expected_text","code","script","arguments","command","value"})
                    if(obj.ContainsKey(key))obj[key]="[omitted]";
            var (clean,_)=ContextInspector.Sanitize(node);return clean?.ToJsonString()??"{}";
        }catch{return "[invalid JSON]";}
    }
    internal bool ReserveSnapshot(int bytes)
    {
        lock(gate)lock(quotaGate)
        {
            if(storedSnapshotBytes==null)
            {
                try{storedSnapshotBytes=Directory.Exists(ContextInspector.DirectoryPath)
                    ?new DirectoryInfo(ContextInspector.DirectoryPath).EnumerateFiles("*",SearchOption.AllDirectories).Sum(f=>f.Length):0;}
                catch{storedSnapshotBytes=MaxGlobalSnapshotBytes;}
            }
            if(bytes<0||snapshotBytes+bytes>MaxSnapshotBytes||storedSnapshotBytes+bytes>MaxGlobalSnapshotBytes){dropped++;return false;}
            snapshotBytes+=bytes;storedSnapshotBytes+=bytes;return true;
        }
    }
    TaskMetrics View(string status)=>new(chat,task,model,window,start,clock.Elapsed.TotalMilliseconds,status,detailed,[..models],[..tools],[..phases],[..resources],dropped,snapshotBytes){TaskGroupId=taskGroupId,ParticipantId=participantId,ModelSource=modelSource,ModelKey=modelKey,ContextPreparation=preparation.Snapshot(),SampledResourcePeaks=resourcePeaks.Snapshot(),Budget=Budget,MonitoringSessionId=binding.Id,MonitoringModel=binding.Model,Configuration=configuration,CurrentStep=currentStep,ToolOperationCount=toolCount,ReadOperations=readCount,ChangedOperations=changeCount,MemoryOperations=memoryCount,FailedOperations=failedCount,CancelledOperations=cancelledCount,RepeatedOperations=repeatCount};
    [StructLayout(LayoutKind.Sequential)]
    struct FileTime {public uint Low,High;public ulong Value=>((ulong)High<<32)|Low;}
    [DllImport("kernel32.dll")]
    static extern bool GetSystemTimes(out FileTime idle,out FileTime kernel,out FileTime user);
    internal static (ulong Idle,ulong Total)? SystemTimes()
    {
        try{if(OperatingSystem.IsWindows()&&GetSystemTimes(out var i,out var k,out var u))return(i.Value,k.Value+u.Value);}catch{}
        return null;
    }
    static double? ProcessRate(TimeSpan? old,TimeSpan? current,double seconds)
        =>old is { } a&&current is { } b&&seconds>0?Math.Clamp((b-a).TotalSeconds/seconds*100/Environment.ProcessorCount,0,100):null;
    async Task SampleLoop()
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(2));
        AgentResourceSample? prior=null;TimeSpan? priorApp=null;(ulong Idle,ulong Total)? priorSystem=null;
        try
        {
            do
            {
                try
                {
                    var m=sample();using var app=Process.GetCurrentProcess();app.Refresh();
                    var system=SystemTimes();var appCpu=app.TotalProcessorTime;
                    double seconds=prior==null?0:(m.Time-prior.Time).TotalSeconds;
                    double? systemCpu=system is { } cur&&priorSystem is { } prev&&cur.Total>prev.Total&&cur.Idle>=prev.Idle
                        ?Math.Clamp(100.0*(1.0-(double)(cur.Idle-prev.Idle)/(cur.Total-prev.Total)),0,100):null;
                    var point=new ResourcePoint(m.Time,m.TotalPhysicalBytes,m.AvailablePhysicalBytes,m.ModelWorkingSetBytes,m.ModelPrivateBytes,app.WorkingSet64,app.PrivateMemorySize64,
                        systemCpu,ProcessRate(prior?.ModelCpu,m.ModelCpu,seconds),ProcessRate(priorApp,appCpu,seconds));
                    prior=m;priorApp=appCpu;priorSystem=system;
                    lock(gate)
                    {
                        if(resources.Count<MaxSamples)resources.Add(point);else dropped++;
                        resourcePeaks.Add(point);
                    }
                    MonitoringData.RecordResource(binding.Id,point);
                }catch{}
            }while(await timer.WaitForNextTickAsync(stop.Token));
        }catch(OperationCanceledException){}
    }
    internal TaskMetrics Finish(string status)
    {
        if(finished){lock(gate)return View(status);}
        finished=true;stop.Cancel();
        try{sampling?.GetAwaiter().GetResult();}catch{}
        clock.Stop();TaskMetrics result;lock(gate)result=View(status);
        MonitoringData.Observe(binding.Id,result,true);
        try
        {
            string directory=detailed?DirectoryPath:BasicDirectoryPath;
            Directory.CreateDirectory(directory);
            string file=Path.Combine(directory,task.ToString("N")+".json"),tmp=file+".tmp";
            var (clean,_)=ContextInspector.Sanitize(result);
            File.WriteAllText(tmp,clean!.ToJsonString(ContextInspector.Options),new UTF8Encoding(false));File.Move(tmp,file,true);
            var files=new DirectoryInfo(directory).GetFiles("*.json").OrderByDescending(f=>f.LastWriteTimeUtc).ToArray();
            foreach(var old in files.Skip(MaxReports))try{old.Delete();}catch{}
        }catch(Exception e){LaboratoryDiagnostics.Log("task metrics save failed: "+e.GetType().Name);}
        try{notify?.Invoke(result);}catch{}
        return result;
    }
    public void Dispose(){if(!finished)Finish("interrupted");CurrentSlot.Value=previous;stop.Dispose();}
    internal static string BasicDirectoryPath=>Path.Combine(OrfenData.ProfileRoot,"Diagnostics","BasicTaskMetrics");
    internal static IReadOnlyList<TaskMetrics> Load()
    {
        var result=new List<TaskMetrics>();
        var files=new[]{DirectoryPath,BasicDirectoryPath}.Where(Directory.Exists)
            .SelectMany(d=>new DirectoryInfo(d).GetFiles("*.json")).OrderByDescending(f=>f.LastWriteTimeUtc).Take(MaxReports*2);
        foreach(var file in files)
            try{var node=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file.FullName));var data=node is System.Text.Json.Nodes.JsonObject obj&&obj.ContainsKey("data")?obj["data"]:node;var item=data?.Deserialize<TaskMetrics>();if(item!=null)result.Add(item);}catch{}
        return result;
    }
}
