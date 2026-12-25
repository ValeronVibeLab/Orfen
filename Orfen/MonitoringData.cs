using System.Diagnostics;
using System.IO;

namespace Orfen;

internal enum MeasurementQuality { Reported, Estimated, Unavailable }
internal readonly record struct Measurement(double? Value, MeasurementQuality Quality)
{
    internal static Measurement Reported(double? value) => new(value, value.HasValue ? MeasurementQuality.Reported : MeasurementQuality.Unavailable);
    internal static Measurement Estimated(double? value) => new(value, value.HasValue ? MeasurementQuality.Estimated : MeasurementQuality.Unavailable);
}

internal enum MonitoringState { Unloaded, Loading, Ready, Generating, AgentTask }
internal sealed record MonitoringModel(string Source, string Name, string? Size, string? Quantization, long? FileBytes);
internal sealed record MonitoringTotals(int Requests, int ToolOperations, int Errors, int Cancellations, int Repeats,
    double? InputTokens, double? OutputTokens, double? PrefillMs = null, double? DecodeMs = null,
    double? CachedTokens = null, double? ProcessedTokens = null, double? RequestDurationMs = null, double? ReasoningTokens = null)
{
    internal Measurement PrefillSpeed => Measurement.Reported(PrefillMs is > 0 && ProcessedTokens.HasValue ? ProcessedTokens * 1000 / PrefillMs : null);
    internal Measurement DecodeSpeed => Measurement.Reported(DecodeMs is > 0 && OutputTokens.HasValue ? OutputTokens * 1000 / DecodeMs : null);
    internal Measurement CacheReuse => Measurement.Reported(CachedTokens.HasValue && ProcessedTokens.HasValue && CachedTokens + ProcessedTokens > 0
        ? 100 * CachedTokens / (CachedTokens + ProcessedTokens) : null);
}
internal sealed record MonitoringRequest(ModelMetric Metric, Measurement PrefillTokensPerSecond,
    Measurement DecodeTokensPerSecond, Measurement TimeToFirstTokenMs, Measurement ContextFillPercent);
internal sealed record MonitoringView(Guid? SessionId, DateTimeOffset? SessionStart, MonitoringState State,
    MonitoringModel? Model, ResourcePoint? Resources, IReadOnlyList<ResourcePoint> ResourceHistory,
    TaskMetrics? CurrentOrLastTask, TaskMetrics? CurrentOrLastAgentTask, MonitoringRequest? CurrentOrLastRequest,
    MonitoringTotals Session, IReadOnlyList<MonitoringRequest> Requests);
internal sealed record MonitoringArchiveItem(Guid ChatId, Guid TaskId, MonitoringModel? Model, TaskMetrics Report,
    IReadOnlyList<MonitoringRequest> Requests);

internal sealed record OverviewSection(MonitoringState State, MonitoringModel? Model, ResourcePoint? Resources,
    MonitoringTotals Session, TaskMetrics? AgentTask);
internal sealed record PerformanceSection(Measurement PrefillTokensPerSecond, Measurement DecodeTokensPerSecond,
    Measurement TimeToFirstTokenMs, Measurement RequestDurationMs, int? InputTokens, int? OutputTokens);
internal sealed record ContextSection(int? Window, int? Input, int? Cached, int? Processed,
    Measurement FillPercent, Measurement CacheReusePercent, ContextComposition? Composition);
internal sealed record DiagnosticsSection(IReadOnlyList<TimeMetric> Phases, IReadOnlyList<ToolMetric> Tools,
    IReadOnlyList<ModelMetric> Requests, int? Dropped);
internal sealed record MonitoringSections(OverviewSection Overview, PerformanceSection Performance,
    ContextSection Context, DiagnosticsSection Diagnostics);

// Read-only snapshots for presentation. Sampling of tasks remains in TaskMonitor;
// idle resource readings are taken on demand by the consumer.
internal static class MonitoringData
{
    static readonly object gate = new();
    sealed class SessionState
    {
        internal Guid? Id;
        internal DateTimeOffset? Started;
        internal MonitoringModel? Model;
        internal MonitoringState State;
        internal Func<AgentResourceSample>? Sample;
        internal readonly Queue<ResourcePoint> History=new();
        internal readonly Dictionary<Guid,TaskMetrics> Active=new();
        internal readonly HashSet<Guid> Completed=new();
        internal readonly Queue<Guid> CompletedOrder=new();
        internal TaskMetrics? Last,LastAgent;
        internal MonitoringTotals Totals=Empty();
        internal (DateTimeOffset Time,TimeSpan Cpu,TimeSpan? ModelCpu,ulong Idle,ulong Total)? Previous;
    }
    static readonly Dictionary<Guid,SessionState> sessions=new();
    static SessionState current=new();
    static Guid? session=>current.Id;
    static DateTimeOffset? started=>current.Started;
    static MonitoringModel? model=>current.Model;
    static MonitoringState state {get=>current.State;set=>current.State=value;}
    static Func<AgentResourceSample>? sample=>current.Sample;
    static Queue<ResourcePoint> history=>current.History;
    static Dictionary<Guid,TaskMetrics> active=>current.Active;
    static HashSet<Guid> completed=>current.Completed;
    static Queue<Guid> completedOrder=>current.CompletedOrder;
    static TaskMetrics? last {get=>current.Last;set=>current.Last=value;}
    static TaskMetrics? lastAgent {get=>current.LastAgent;set=>current.LastAgent=value;}
    static MonitoringTotals totals {get=>current.Totals;set=>current.Totals=value;}
    static (DateTimeOffset Time,TimeSpan Cpu,TimeSpan? ModelCpu,ulong Idle,ulong Total)? previous
        {get=>current.Previous;set=>current.Previous=value;}
    const int HistoryLimit = 120, CompletedLimit = 4096;
    static MonitoringTotals Empty() => new(0, 0, 0, 0, 0, null, null);

    internal static Guid Loading(string source, string name, Func<AgentResourceSample> sampler,bool activate=true)
    {
        long? bytes = null;
        if (source == "llama-server")
            try { bytes = new FileInfo(name).Length; } catch (IOException) {} catch (UnauthorizedAccessException) {}
        var identity = ModelIdentity.FromPath(source == "OpenAI API" ? "openai:" + name : name);
        lock (gate)
        {
            var id=Guid.NewGuid();
            var created=new SessionState{Id=id,Started=DateTimeOffset.UtcNow,Model=new(source,identity.Name,identity.Size,identity.Quantization,bytes),
                State=MonitoringState.Loading,Sample=sampler};
            sessions[id]=created;
            if(activate)current=created;
            return id;
        }
    }

    internal static void Activate(Guid? id)
    {
        lock(gate)current=id is Guid key&&sessions.TryGetValue(key,out var found)?found:new();
    }
    internal static void Ready(Guid id) { lock(gate)if(sessions.TryGetValue(id,out var found))found.State=MonitoringState.Ready; }
    internal static void Unloaded(Guid? id=null)
    {
        lock(gate)
        {
            if(id is Guid key)
            {
                sessions.Remove(key);
                if(current.Id==key)current=new();
            }
            else {sessions.Clear();current=new();}
        }
    }
    internal static (Guid? Id, MonitoringModel? Model) Binding()
    { lock (gate) return (session, model); }

    static double? AddKnown(double? a, double? b, bool first) => first ? b : a.HasValue && b.HasValue ? a + b : null;
    static MonitoringTotals Add(MonitoringTotals a, TaskMetrics b)
    {
        int count = b.Models.Count;
        double? SumTiming(Func<ServerTiming, double?> select)
        {
            var values = b.Models.Select(m => m.Timing == null ? null : select(m.Timing)).ToArray();
            return values.Length > 0 && values.All(v => v.HasValue) ? values.Sum(v => v!.Value) : null;
        }
        double? Merge(double? old, double? next) => count == 0 ? old : AddKnown(old, next, a.Requests == 0);
        return new(a.Requests + count, a.ToolOperations + b.ToolOperationCount,
            a.Errors + b.FailedOperations + b.Models.Count(m => m.Error != null && m.Error != "Cancelled"),
            a.Cancellations + b.CancelledOperations + b.Models.Count(m => m.Error == "Cancelled") + (b.Status == "cancelled" ? 1 : 0),
            a.Repeats + b.RepeatedOperations,
            count == 0 ? a.InputTokens : AddKnown(a.InputTokens, b.InputSum, a.Requests == 0),
            count == 0 ? a.OutputTokens : AddKnown(a.OutputTokens, b.OutputSum, a.Requests == 0),
            Merge(a.PrefillMs, SumTiming(t => t.PrefillMs)), Merge(a.DecodeMs, SumTiming(t => t.DecodeMs)),
            Merge(a.CachedTokens, SumTiming(t => t.Cached)), Merge(a.ProcessedTokens, SumTiming(t => t.Processed)),
            Merge(a.RequestDurationMs, count > 0 ? b.Models.Sum(m => m.HttpMs) : null),
            Merge(a.ReasoningTokens, SumTiming(t => t.ReasoningTokens)));
    }

    internal static void Observe(Guid? id, TaskMetrics task, bool finished)
    {
        lock(gate)
        {
            if(id is not Guid key||!sessions.TryGetValue(key,out var sessionState)||sessionState.Completed.Contains(task.TaskId))return;
            sessionState.Last=task;
            if(task.Configuration!=null)sessionState.LastAgent=task;
            if(finished)
            {
                sessionState.Active.Remove(task.TaskId);
                sessionState.Totals=Add(sessionState.Totals,task);
                sessionState.Completed.Add(task.TaskId);sessionState.CompletedOrder.Enqueue(task.TaskId);
                if(sessionState.CompletedOrder.Count>CompletedLimit)sessionState.Completed.Remove(sessionState.CompletedOrder.Dequeue());
            }
            else
            {
                sessionState.Active[task.TaskId]=task;
                if(sessionState.Active.Count>32)sessionState.Active.Remove(sessionState.Active.Keys.First());
            }
            sessionState.State=sessionState.Active.Count==0?MonitoringState.Ready:
                sessionState.Active.Values.Any(t=>t.Configuration!=null)?MonitoringState.AgentTask:MonitoringState.Generating;
        }
    }

    internal static void RecordResource(Guid? id, ResourcePoint point)
    {
        lock(gate)
        {
            if(id is not Guid key||!sessions.TryGetValue(key,out var sessionState))return;
            var queue=sessionState.History;
            if(queue.Count!=0&&point.Time<=queue.Last().Time)return;
            queue.Enqueue(point);
            if(queue.Count>HistoryLimit)queue.Dequeue();
            sessionState.Previous=null;
        }
    }

    internal static MonitoringRequest Request(ModelMetric m)
    {
        var t = m.Timing;
        double? prefill = t?.Processed is int n && t.PrefillMs is > 0 ? n * 1000.0 / t.PrefillMs : null;
        double? decode = t?.Output is int o && t.DecodeMs is > 0 ? o * 1000.0 / t.DecodeMs : null;
        double? fill = t?.Input is int input && m.Window > 0 ? 100.0 * input / m.Window : null;
        return new(m, Measurement.Reported(prefill), Measurement.Reported(decode),
            Measurement.Reported(m.TimeToFirstTokenMs), Measurement.Estimated(fill));
    }

    static ResourcePoint? ReadResources()
    {
        // Reuse recent task samples; idle readings are taken at most every two seconds.
        if (history.Count != 0 && (DateTimeOffset.UtcNow - history.Last().Time).TotalSeconds < 2)
            return history.Last();
        try
        {
            var s = sample?.Invoke() ?? AgentResourceSample.Capture(null);
            using var app = Process.GetCurrentProcess();
            var cpu = app.TotalProcessorTime;
            var system = TaskMonitor.SystemTimes();
            double? sysCpu = null, appCpu = null, modelCpu = null;
            if (previous is { } p && (s.Time - p.Time).TotalSeconds is > 0 and var seconds)
            {
                appCpu = Math.Clamp((cpu - p.Cpu).TotalSeconds / seconds * 100 / Environment.ProcessorCount, 0, 100);
                if (s.ModelCpu is { } mc && p.ModelCpu is { } old)
                    modelCpu = Math.Clamp((mc - old).TotalSeconds / seconds * 100 / Environment.ProcessorCount, 0, 100);
                if (system is { } st && st.Total > p.Total && st.Idle >= p.Idle)
                    sysCpu = Math.Clamp(100 * (1 - (double)(st.Idle - p.Idle) / (st.Total - p.Total)), 0, 100);
            }
            var point = new ResourcePoint(s.Time, s.TotalPhysicalBytes, s.AvailablePhysicalBytes,
                s.ModelWorkingSetBytes, s.ModelPrivateBytes, app.WorkingSet64, app.PrivateMemorySize64,
                sysCpu, modelCpu, appCpu);
            if (history.Count == 0 || (s.Time - history.Last().Time).TotalSeconds >= 2)
            {
                previous = (s.Time, cpu, s.ModelCpu, system?.Idle ?? 0, system?.Total ?? 0);
                history.Enqueue(point);
                if (history.Count > HistoryLimit) history.Dequeue();
            }
            return point;
        }
        catch (InvalidOperationException) { return null; }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    internal static MonitoringView Live()
    {
        lock (gate)
        {
            var resources = ReadResources();
            var sum = totals;
            foreach (var task in active.Values) sum = Add(sum, task);
            var requests = last?.Models.Select(Request).ToArray() ?? [];
            return new(session, started, state, model, resources, history.ToArray(), last, lastAgent,
                requests.LastOrDefault(), sum, requests);
        }
    }

    internal static MonitoringSections Sections(MonitoringModel? model, MonitoringState state,
        ResourcePoint? resources, MonitoringTotals sessionTotals, TaskMetrics? task, ModelMetric? request,
        TaskMetrics? agentTask)
    {
        var view = request == null ? null : Request(request);
        var timing = request?.Timing;
        double? reuse = timing?.Cached is int cached && timing.Processed is int processed && cached + (long)processed > 0
            ? 100.0 * cached / (cached + (long)processed) : null;
        return new(
            new(state, model, resources, sessionTotals, agentTask),
            new(view?.PrefillTokensPerSecond ?? Measurement.Reported(null), view?.DecodeTokensPerSecond ?? Measurement.Reported(null),
                view?.TimeToFirstTokenMs ?? Measurement.Reported(null), Measurement.Reported(request?.HttpMs), timing?.Input, timing?.Output),
            new(request?.Window, timing?.Input, timing?.Cached, timing?.Processed,
                view?.ContextFillPercent ?? Measurement.Estimated(null), Measurement.Reported(reuse), request?.Composition),
            new(task?.Phases.ToArray() ?? [], task?.Tools.ToArray() ?? [], task?.Models.ToArray() ?? [], task?.Dropped));
    }

    internal static Task<IReadOnlyList<MonitoringArchiveItem>> ArchiveAsync(Guid? chatId = null, Guid? taskId = null,
        Guid? requestId = null, CancellationToken cancellation = default)
        => Task.Run(() => { cancellation.ThrowIfCancellationRequested(); return Archive(chatId, taskId, requestId); }, cancellation);

    static IReadOnlyList<MonitoringArchiveItem> Archive(Guid? chatId, Guid? taskId, Guid? requestId)
        => TaskMonitor.Load().Where(t => (!chatId.HasValue || t.ChatId == chatId) && (!taskId.HasValue || t.TaskId == taskId))
            .Where(t => !requestId.HasValue || t.Models.Any(m => m.Id == requestId))
            .Select(t => new MonitoringArchiveItem(t.ChatId, t.TaskId, t.MonitoringModel, t,
                t.Models.Where(m => !requestId.HasValue || m.Id == requestId).Select(Request).ToArray())).ToArray();
}
