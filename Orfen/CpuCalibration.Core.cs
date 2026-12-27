using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.IO;
using System.Linq;

namespace Orfen;

internal readonly record struct CpuThreadConfiguration(int Threads, int PromptThreads)
{
    internal static CpuThreadConfiguration From(ModelProfile profile) => new(profile.Threads, profile.PromptThreads);
    internal ModelProfile ApplyTo(ModelProfile profile)
    {
        var copy = profile.Copy();
        copy.Threads = Threads;
        copy.PromptThreads = PromptThreads;
        return copy;
    }
}

internal sealed record CpuProcessorCore(byte EfficiencyClass, IReadOnlyDictionary<ushort, ulong> GroupMasks);
internal sealed record CpuEfficiencyClassSnapshot(byte EfficiencyClass, int SystemPhysicalCores, int SystemLogicalProcessors,
    int? AvailablePhysicalCores, int? AvailableLogicalProcessors);
internal sealed record CpuTopologySnapshot(int EffectiveLogicalProcessors, int SystemLogicalProcessors,
    int SystemPhysicalCores, int? AvailablePhysicalCores, bool? SmtEnabled,
    IReadOnlyList<CpuEfficiencyClassSnapshot> EfficiencyClasses, bool IsReliable, bool AffinityRestricted,
    string Source, string? Limitation)
{
    internal bool IsHybrid => EfficiencyClasses.Count(x => x.SystemPhysicalCores > 0) > 1;
    internal CpuEfficiencyClassSnapshot? FastestClass => IsReliable
        ? EfficiencyClasses.Where(x => x.AvailablePhysicalCores.GetValueOrDefault() > 0)
            .OrderByDescending(x => x.EfficiencyClass).FirstOrDefault()
        : null;

    internal static CpuTopologySnapshot Fallback(int effectiveLogicalProcessors, string limitation) =>
        new(Math.Max(1, effectiveLogicalProcessors), 0, 0, null, null, [], false, false,
            "Environment.ProcessorCount", limitation);
}

internal static class CpuTopologyBuilder
{
    internal static CpuTopologySnapshot Build(IReadOnlyList<CpuProcessorCore> cores, int effectiveLogicalProcessors,
        IReadOnlyDictionary<ushort, ulong>? allowedMasks, bool mappingReliable, bool affinityRestricted, string source,
        string? limitation = null)
    {
        effectiveLogicalProcessors = Math.Max(1, effectiveLogicalProcessors);
        if (cores.Count == 0)
            return CpuTopologySnapshot.Fallback(effectiveLogicalProcessors, limitation ?? "CPU core topology is unavailable.");

        int systemLogical = cores.Sum(x => x.GroupMasks.Values.Sum(PopCount));
        var seenMasks = new Dictionary<ushort, ulong>();
        foreach (var core in cores)
            foreach (var pair in core.GroupMasks)
            {
                ulong overlap = seenMasks.GetValueOrDefault(pair.Key) & pair.Value;
                if (overlap != 0)
                    return CpuTopologySnapshot.Fallback(effectiveLogicalProcessors, "Processor-core masks overlap; topology is inconsistent.");
                seenMasks[pair.Key] = seenMasks.GetValueOrDefault(pair.Key) | pair.Value;
            }
        bool? smt = cores.Any(x => x.GroupMasks.Values.Any(mask => PopCount(mask) > 1));
        if (systemLogical <= 0)
            return CpuTopologySnapshot.Fallback(effectiveLogicalProcessors, "CPU core masks are empty or malformed.");

        if (!mappingReliable || allowedMasks is null)
            return new(effectiveLogicalProcessors, systemLogical, cores.Count, null, smt, [], false,
                affinityRestricted, source, limitation ?? "The process CPU restriction cannot be mapped to physical cores safely.");

        var classes = new Dictionary<byte, (int systemCores, int systemLogical, int? availableCores, int? availableLogical)>();
        int availableCores = 0, availableLogical = 0;
        foreach (var core in cores)
        {
            int coreSystemLogical = core.GroupMasks.Values.Sum(PopCount);
            int coreAvailableLogical = core.GroupMasks.Sum(pair =>
                allowedMasks.TryGetValue(pair.Key, out ulong allowed) ? PopCount(pair.Value & allowed) : 0);
            if (coreAvailableLogical > 0) availableCores++;
            availableLogical += coreAvailableLogical;
            var old = classes.GetValueOrDefault(core.EfficiencyClass, (0, 0, 0, 0));
            classes[core.EfficiencyClass] = (old.systemCores + 1, old.systemLogical + coreSystemLogical,
                old.availableCores + (coreAvailableLogical > 0 ? 1 : 0), old.availableLogical + coreAvailableLogical);
        }

        // Environment.ProcessorCount includes job limits. When a job limit cannot be
        // mapped to processor masks, do not pretend that class or physical counts are exact.
        if (availableLogical != effectiveLogicalProcessors)
            return new(effectiveLogicalProcessors, systemLogical, cores.Count, null, smt, [], false,
                affinityRestricted, source, "The mapped affinity mask disagrees with the effective processor count.");

        var snapshots = classes.OrderBy(x => x.Key).Select(x => new CpuEfficiencyClassSnapshot(x.Key,
            x.Value.systemCores, x.Value.systemLogical, x.Value.availableCores, x.Value.availableLogical)).ToArray();
        return new(effectiveLogicalProcessors, systemLogical, cores.Count, availableCores, smt,
            snapshots, true, affinityRestricted, source, limitation);
    }

    internal static int PopCount(ulong value) => System.Numerics.BitOperations.PopCount(value);
}

internal static class CpuTopologyReader
{
    const int RelationProcessorCore = 0;
    const int ErrorInsufficientBuffer = 122;

    [StructLayout(LayoutKind.Sequential)]
    struct GroupAffinity { public UIntPtr Mask; public ushort Group; public ushort Reserved0, Reserved1, Reserved2; }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint returnedLength);
    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetProcessGroupAffinity(IntPtr process, ref ushort groupCount, [Out] ushort[]? groups);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetProcessAffinityMask(IntPtr process, out UIntPtr processMask, out UIntPtr systemMask);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetThreadGroupAffinity(IntPtr thread, out GroupAffinity groupAffinity);

    internal static CpuTopologySnapshot ReadCurrent()
    {
        int effective = Environment.ProcessorCount;
        if (!OperatingSystem.IsWindows()) return CpuTopologySnapshot.Fallback(effective, "Windows topology APIs are unavailable.");
        if (IntPtr.Size != 8) return CpuTopologySnapshot.Fallback(effective, "The 32-bit process cannot safely map 64-bit processor-group masks.");
        try
        {
            var cores = ReadSystemCores();
            if (cores.Count == 0) return CpuTopologySnapshot.Fallback(effective, "Windows returned no processor-core records.");
            int systemLogical = cores.Sum(x => x.GroupMasks.Values.Sum(CpuTopologyBuilder.PopCount));
            if (!TryReadAllowedMasks(cores, effective, systemLogical, out var allowed, out bool restricted, out string? issue))
                return CpuTopologyBuilder.Build(cores, effective, null, false, restricted,
                    "GetLogicalProcessorInformationEx", issue);
            return CpuTopologyBuilder.Build(cores, effective, allowed, true, restricted,
                "GetLogicalProcessorInformationEx + process affinity", issue);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or
            ExternalException or InvalidDataException or OverflowException or ArgumentException)
        {
            return CpuTopologySnapshot.Fallback(effective, $"Topology query failed safely ({error.GetType().Name}).");
        }
    }

    internal static IReadOnlyList<CpuProcessorCore> ParseCoreRecords(byte[] buffer)
    {
        var result = new List<CpuProcessorCore>();
        int offset = 0;
        while (offset < buffer.Length)
        {
            if (buffer.Length - offset < 8) throw new InvalidDataException("Truncated topology record header.");
            uint relationship = BitConverter.ToUInt32(buffer, offset);
            uint size = BitConverter.ToUInt32(buffer, offset + 4);
            if (size < 8 || size > buffer.Length - offset) throw new InvalidDataException("Invalid topology record size.");
            if (relationship == RelationProcessorCore)
            {
                if (size < 32) throw new InvalidDataException("Truncated processor-core record.");
                byte efficiencyClass = buffer[offset + 9];
                ushort groupCount = BitConverter.ToUInt16(buffer, offset + 30);
                if (groupCount == 0 || 32L + groupCount * 16L > size)
                    throw new InvalidDataException("Invalid processor group count.");
                var masks = new Dictionary<ushort, ulong>();
                int groupOffset = offset + 32;
                for (int i = 0; i < groupCount; i++, groupOffset += 16)
                {
                    ulong mask = BitConverter.ToUInt64(buffer, groupOffset);
                    ushort group = BitConverter.ToUInt16(buffer, groupOffset + 8);
                    if (mask == 0 || masks.ContainsKey(group)) throw new InvalidDataException("Invalid processor group mask.");
                    masks.Add(group, mask);
                }
                result.Add(new(efficiencyClass, masks));
            }
            offset += checked((int)size);
        }
        return result;
    }

    static IReadOnlyList<CpuProcessorCore> ReadSystemCores()
    {
        uint length = 0;
        _ = GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref length);
        if (length == 0 || Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
            throw new InvalidDataException("Windows did not provide the processor topology buffer size.");
        if (length > 16 * 1024 * 1024) throw new InvalidDataException("Processor topology buffer is unexpectedly large.");
        IntPtr memory = Marshal.AllocHGlobal(checked((int)length));
        try
        {
            if (!GetLogicalProcessorInformationEx(RelationProcessorCore, memory, ref length))
                throw new ExternalException("Windows could not read processor topology.", Marshal.GetLastWin32Error());
            byte[] data = new byte[checked((int)length)];
            Marshal.Copy(memory, data, 0, data.Length);
            return ParseCoreRecords(data);
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    static bool TryReadAllowedMasks(IReadOnlyList<CpuProcessorCore> cores, int effective, int systemLogical,
        out IReadOnlyDictionary<ushort, ulong> allowed, out bool restricted, out string? limitation)
    {
        allowed = new Dictionary<ushort, ulong>(); restricted = false; limitation = null;
        var systemMasks = new Dictionary<ushort, ulong>();
        foreach (var core in cores)
            foreach (var pair in core.GroupMasks)
                systemMasks[pair.Key] = systemMasks.GetValueOrDefault(pair.Key) | pair.Value;

        ushort[] groups = new ushort[64];
        ushort count = (ushort)groups.Length;
        bool gotGroups = GetProcessGroupAffinity(GetCurrentProcess(), ref count, groups);
        if (!gotGroups || count == 0 || count > groups.Length)
        {
            if (effective == systemLogical) { allowed = systemMasks; return true; }
            limitation = "Process processor groups could not be read; effective count is lower than the system topology.";
            return false;
        }
        var processGroups = groups.Take(count).ToArray();
        if (processGroups.Any(group => !systemMasks.ContainsKey(group)))
        { limitation = "The process reports an unknown processor group."; return false; }

        if (processGroups.Length == 1 && GetProcessAffinityMask(GetCurrentProcess(), out var processMask, out var systemMask) &&
            GetThreadGroupAffinity(GetCurrentThread(), out var threadGroup) && threadGroup.Group == processGroups[0])
        {
            ulong p = processMask.ToUInt64(), s = systemMask.ToUInt64();
            if ((p & ~systemMasks[processGroups[0]]) != 0 || s == 0)
            { limitation = "The process affinity mask does not match the reported processor group."; return false; }
            var selected = new Dictionary<ushort, ulong> { [processGroups[0]] = p };
            int selectedCount = CpuTopologyBuilder.PopCount(p);
            restricted = p != systemMasks[processGroups[0]] || processGroups.Length != systemMasks.Count;
            if (selectedCount != effective)
            { limitation = "Affinity mask and job-limited effective processor count cannot be mapped exactly."; return false; }
            allowed = selected;
            return true;
        }

        if (processGroups.Length == systemMasks.Count && processGroups.All(systemMasks.ContainsKey) && effective == systemLogical)
        { allowed = systemMasks; return true; }

        limitation = "Multi-group affinity or job restrictions cannot be mapped to exact per-core availability.";
        restricted = true;
        return false;
    }
}

internal enum CpuCalibrationCandidateAxis { Current, Auto, PromptThreads, Threads, Joint }
internal sealed record CpuCalibrationCandidate(CpuThreadConfiguration Configuration, CpuCalibrationCandidateAxis Axis);

internal static class CpuCalibrationCandidatePlanner
{
    internal static IReadOnlyList<CpuCalibrationCandidate> Plan(ModelProfile current, CpuTopologySnapshot topology)
    {
        var candidates = new List<CpuCalibrationCandidate>();
        var baseline = CpuThreadConfiguration.From(current);
        int effective = Math.Max(1, topology.EffectiveLogicalProcessors);
        Add(baseline, CpuCalibrationCandidateAxis.Current);
        Add(new(0, 0), CpuCalibrationCandidateAxis.Auto);

        int physical = topology.AvailablePhysicalCores.GetValueOrDefault();
        var fastest = topology.FastestClass;
        IEnumerable<int> threads;
        IEnumerable<int> prompt;
        if (topology.IsReliable && physical > 0 && fastest is not null)
        {
            threads = topology.IsHybrid
                ? new[] { fastest.AvailablePhysicalCores.GetValueOrDefault(), physical, (physical + 1) / 2, effective }
                : new[] { physical, effective };
            prompt = topology.IsHybrid
                ? new[] { fastest.AvailableLogicalProcessors.GetValueOrDefault(), effective, physical, (physical + 1) / 2 }
                : new[] { (physical + 1) / 2, effective };
        }
        else
        {
            threads = new[] { (effective + 1) / 2, effective };
            prompt = new[] { (effective + 1) / 2, effective };
        }

        foreach (var value in DistinctValid(prompt, effective).Where(x => x != baseline.PromptThreads).Take(2))
            Add(new(baseline.Threads, value), CpuCalibrationCandidateAxis.PromptThreads);
        foreach (var value in DistinctValid(threads, effective).Where(x => x != baseline.Threads).Take(2))
            Add(new(value, baseline.PromptThreads), CpuCalibrationCandidateAxis.Threads);

        return candidates;

        void Add(CpuThreadConfiguration configuration, CpuCalibrationCandidateAxis axis)
        {
            if (configuration.Threads < 0 || configuration.Threads > effective ||
                configuration.PromptThreads < 0 || configuration.PromptThreads > effective) return;
            if (candidates.Any(x => x.Configuration == configuration)) return;
            if (candidates.Count >= 7) return;
            candidates.Add(new(configuration, axis));
        }
    }

    internal static CpuCalibrationCandidate? Joint(CpuCalibrationEvaluation evaluation, CpuThreadConfiguration current)
    {
        if (evaluation.PrefillWinner is not { } prefill || evaluation.DecodeWinner is not { } decode) return null;
        var combined = new CpuThreadConfiguration(decode.Configuration.Threads, prefill.Configuration.PromptThreads);
        if (combined == current || evaluation.MeasuredConfigurations.Contains(combined)) return null;
        return new(combined, CpuCalibrationCandidateAxis.Joint);
    }

    static IEnumerable<int> DistinctValid(IEnumerable<int> values, int maximum) => values
        .Where(x => x is > 0 && x <= maximum).Distinct();
}

internal sealed record CpuCalibrationSample(int PromptTokens, int OutputTokens, int? CachedTokens, int? ProcessedTokens,
    double? PrefillMilliseconds, double? DecodeMilliseconds, double? PrefillTokensPerSecond,
    double? DecodeTokensPerSecond, double? TimeToFirstTokenMilliseconds, double FullRequestMilliseconds,
    double? AverageCpuPercent, long? PeakWorkingSetBytes, long? MinimumAvailableRamBytes);
internal sealed record CpuCalibrationMeasurement(CpuThreadConfiguration Configuration, CpuCalibrationCandidateAxis Axis,
    IReadOnlyList<CpuCalibrationSample> Samples, DateTimeOffset StartedUtc, double ElapsedMilliseconds,
    bool Completed, string? FailureCode = null);
internal sealed record CpuCalibrationMetricSummary(double Median, double RelativeSpread);
internal sealed record CpuCalibrationMetricResult(CpuThreadConfiguration Configuration,
    CpuCalibrationMetricSummary Prefill, CpuCalibrationMetricSummary Decode,
    CpuCalibrationMetricSummary Ttft, CpuCalibrationMetricSummary FullRequest,
    CpuCalibrationMetricSummary Cpu, CpuCalibrationMetricSummary PeakRam,
    int PromptTokens, int OutputTokens);
internal sealed record CpuCalibrationEvaluation(CpuThreadConfiguration CurrentConfiguration,
    CpuCalibrationMetricResult? Baseline, CpuCalibrationMetricResult? PrefillWinner,
    CpuCalibrationMetricResult? DecodeWinner, CpuThreadConfiguration? Recommendation,
    bool RequiresJointConfirmation, bool HasSignificantImprovement, string Reason,
    IReadOnlyList<CpuThreadConfiguration> MeasuredConfigurations);

internal static class CpuCalibrationScorer
{
    internal const double MinimumSignificantImprovement = 0.05;
    internal static CpuCalibrationEvaluation Evaluate(IReadOnlyList<CpuCalibrationMeasurement> measurements,
        CpuThreadConfiguration current)
    {
        var summaries = measurements.Select(Summarize).Where(x => x is not null).Cast<CpuCalibrationMetricResult>().ToArray();
        var baseline = summaries.FirstOrDefault(x => x.Configuration == current);
        if (baseline is null)
            return new(current, null, null, null, null, false, false,
                "The current profile has no comparable completed measurement.", summaries.Select(x => x.Configuration).ToArray());

        CpuCalibrationMetricResult? Best(bool prefillAxis)
        {
            double Metric(CpuCalibrationMetricResult item) => prefillAxis ? item.Prefill.Median : item.Decode.Median;
            double Spread(CpuCalibrationMetricResult item) => prefillAxis ? item.Prefill.RelativeSpread : item.Decode.RelativeSpread;
            CpuCalibrationMetricResult? best = null;
            foreach (var candidate in summaries.Where(x => x.Configuration != current &&
                (prefillAxis ? x.Configuration.Threads == current.Threads : x.Configuration.PromptThreads == current.PromptThreads)))
            {
                if (candidate.PromptTokens != baseline.PromptTokens || candidate.OutputTokens != baseline.OutputTokens) continue;
                double b = Metric(baseline), c = Metric(candidate);
                if (!double.IsFinite(b) || !double.IsFinite(c) || b <= 0 || c <= b) continue;
                double gain = c / b - 1;
                double threshold = Math.Max(MinimumSignificantImprovement,
                    2 * Math.Max(Spread(baseline), Spread(candidate)));
                if (gain <= threshold) continue;
                if (best is null || c > Metric(best)) best = candidate;
            }
            return best;
        }

        var prefill = Best(true);
        var decode = Best(false);
        bool prefillChanged = prefill is not null && prefill.Configuration.PromptThreads != current.PromptThreads;
        bool decodeChanged = decode is not null && decode.Configuration.Threads != current.Threads;
        if (!prefillChanged) prefill = null;
        if (!decodeChanged) decode = null;
        bool joint = prefill is not null && decode is not null &&
            prefill.Configuration.PromptThreads != current.PromptThreads && decode.Configuration.Threads != current.Threads &&
            new CpuThreadConfiguration(decode.Configuration.Threads, prefill.Configuration.PromptThreads) is var jointConfiguration &&
            !summaries.Any(x => x.Configuration == jointConfiguration);

        CpuThreadConfiguration? recommendation;
        string reason;
        if (joint) { recommendation = null; reason = "The independently selected thread values require a joint confirmation measurement."; }
        else if (TryGetVerifiedAuto(summaries, baseline, current, out var automatic))
        { recommendation = automatic.Configuration; reason = "AUTO improved prefill and decode significantly in the jointly measured AUTO configuration."; }
        else if (prefill is not null && decode is not null)
        {
            var confirmedConfiguration = new CpuThreadConfiguration(decode.Configuration.Threads, prefill.Configuration.PromptThreads);
            var measured = summaries.FirstOrDefault(x => x.Configuration == confirmedConfiguration);
            if (measured is null || measured.PromptTokens != baseline.PromptTokens || measured.OutputTokens != baseline.OutputTokens ||
                !Significant(measured.Prefill.Median, baseline.Prefill.Median, measured.Prefill.RelativeSpread, baseline.Prefill.RelativeSpread) ||
                !Significant(measured.Decode.Median, baseline.Decode.Median, measured.Decode.RelativeSpread, baseline.Decode.RelativeSpread))
            { recommendation = null; joint = true; reason = "The combined thread values have not been jointly confirmed."; }
            else { recommendation = confirmedConfiguration; reason = "Both thread values improved significantly in a jointly measured configuration."; }
        }
        else if (prefill is not null) { recommendation = prefill.Configuration; reason = "PromptThreads improved prefill significantly; Threads remains at the measured current value."; }
        else if (decode is not null) { recommendation = decode.Configuration; reason = "Threads improved decode significantly; PromptThreads remains at the measured current value."; }
        else { recommendation = current; reason = "No stable, significant improvement over the current profile was measured."; }

        return new(current, baseline, prefill, decode, recommendation, joint,
            recommendation is { } rec && rec != current, reason, summaries.Select(x => x.Configuration).ToArray());
    }

    internal static CpuCalibrationMetricResult? SummarizeConfiguration(
        IReadOnlyList<CpuCalibrationMeasurement> measurements, CpuThreadConfiguration configuration) =>
        measurements.Where(x => x.Configuration == configuration).Select(Summarize)
            .FirstOrDefault(x => x is not null);

    internal static bool AreComparable(CpuCalibrationMetricResult? current, CpuCalibrationMetricResult? candidate) =>
        current is not null && candidate is not null && current.PromptTokens == candidate.PromptTokens &&
        current.OutputTokens == candidate.OutputTokens;

    internal static bool IsNoisy(IReadOnlyList<CpuCalibrationSample> samples)
    {
        var prefill = Summary(samples.Select(x => x.PrefillTokensPerSecond));
        var decode = Summary(samples.Select(x => x.DecodeTokensPerSecond));
        return prefill is { RelativeSpread: > MinimumSignificantImprovement } || decode is { RelativeSpread: > MinimumSignificantImprovement };
    }

    static CpuCalibrationMetricResult? Summarize(CpuCalibrationMeasurement measurement)
    {
        if (!measurement.Completed || measurement.Samples.Count < 2) return null;
        var samples = measurement.Samples;
        if (samples.Any(x => x.PromptTokens <= 0 || x.OutputTokens <= 0 || x.PrefillTokensPerSecond is not > 0 ||
            x.DecodeTokensPerSecond is not > 0 || x.TimeToFirstTokenMilliseconds is not > 0 || x.FullRequestMilliseconds <= 0)) return null;
        int prompts = samples[0].PromptTokens, outputs = samples[0].OutputTokens;
        if (samples.Any(x => x.PromptTokens != prompts || x.OutputTokens != outputs)) return null;
        var prefill = Summary(samples.Select(x => x.PrefillTokensPerSecond))!;
        var decode = Summary(samples.Select(x => x.DecodeTokensPerSecond))!;
        return new(measurement.Configuration, prefill, decode,
            Summary(samples.Select(x => x.TimeToFirstTokenMilliseconds))!, Summary(samples.Select(x => (double?)x.FullRequestMilliseconds))!,
            Summary(samples.Select(x => x.AverageCpuPercent)) ?? new(0, 0),
            Summary(samples.Select(x => x.PeakWorkingSetBytes is long bytes ? (double?)bytes : null)) ?? new(0, 0), prompts, outputs);
    }

    static CpuCalibrationMetricSummary? Summary(IEnumerable<double?> values)
    {
        var items = values.Where(x => x.HasValue && double.IsFinite(x.Value)).Select(x => x!.Value).Order().ToArray();
        if (items.Length == 0) return null;
        double median = Median(items);
        if (median <= 0) return null;
        double maxDeviation = items.Max(x => Math.Abs(x - median));
        return new(median, maxDeviation / median);
    }

    static double Median(double[] values) => values.Length % 2 == 1
        ? values[values.Length / 2]
        : (values[values.Length / 2 - 1] + values[values.Length / 2]) / 2;
    static bool TryGetVerifiedAuto(IReadOnlyList<CpuCalibrationMetricResult> summaries,
        CpuCalibrationMetricResult baseline, CpuThreadConfiguration current, out CpuCalibrationMetricResult automatic)
    {
        automatic = summaries.FirstOrDefault(x => x.Configuration == new CpuThreadConfiguration(0, 0))!;
        if (automatic is null || automatic.Configuration == current ||
            automatic.PromptTokens != baseline.PromptTokens || automatic.OutputTokens != baseline.OutputTokens) return false;
        return Significant(automatic.Prefill.Median, baseline.Prefill.Median, automatic.Prefill.RelativeSpread, baseline.Prefill.RelativeSpread) &&
            Significant(automatic.Decode.Median, baseline.Decode.Median, automatic.Decode.RelativeSpread, baseline.Decode.RelativeSpread);
    }
    static bool Significant(double candidate, double baseline, double candidateSpread, double baselineSpread) =>
        candidate > baseline && candidate / baseline - 1 > Math.Max(MinimumSignificantImprovement, 2 * Math.Max(candidateSpread, baselineSpread));
}

internal sealed record CpuCalibrationFingerprint(string CpuTopologyHash, int EffectiveProcessorCount,
    string ModelFingerprint, string ModelQuantization, string RuntimeSha256, string RuntimeBuild,
    int ContextSize, int BatchSize, int MicroBatchSize, string LoadMode,
    string? KvCacheTypeK=null,string? KvCacheTypeV=null,string? FlashAttentionMode=null)
{
    internal string CompositeKey => Hash(string.Join('|', CpuTopologyHash, EffectiveProcessorCount, ModelFingerprint,
        ModelQuantization, RuntimeSha256, RuntimeBuild, ContextSize, BatchSize, MicroBatchSize, LoadMode.ToLowerInvariant(),
        KvCacheTypeK?.ToLowerInvariant()??"legacy",KvCacheTypeV?.ToLowerInvariant()??"legacy",
        FlashAttentionMode?.ToLowerInvariant()??"legacy"));
    internal bool SameEnvironment(CpuCalibrationFingerprint other) =>
        string.Equals(CompositeKey, other.CompositeKey, StringComparison.OrdinalIgnoreCase);
    internal static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

internal enum CpuCalibrationFreshness { Current, Recheck, Outdated }
internal enum CpuCalibrationStatus { Completed, Partial, Cancelled, Failed, InsufficientMemory, Busy, RecoveryFailed }
internal sealed record CpuCalibrationStoredRecord(int SchemaVersion, string Key, DateTimeOffset UpdatedUtc,
    CpuCalibrationFingerprint Fingerprint, CpuThreadConfiguration CurrentConfiguration,
    IReadOnlyList<CpuCalibrationMeasurement> Measurements, CpuThreadConfiguration? Recommendation,
    CpuCalibrationStatus Status, string StopReason, bool NeedsJointConfirmation, string? FailureCode = null)
{
    internal CpuCalibrationFreshness Freshness(CpuCalibrationFingerprint current, DateTimeOffset now) =>
        !Fingerprint.SameEnvironment(current) ? CpuCalibrationFreshness.Outdated :
        now - UpdatedUtc > TimeSpan.FromDays(90) ? CpuCalibrationFreshness.Recheck : CpuCalibrationFreshness.Current;
}

internal sealed class CpuCalibrationStore
{
    readonly string path;
    readonly object gate = new();
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    internal CpuCalibrationStore() : this(Path.Combine(OrfenData.ProfileRoot, "cpu-calibrations.json")) { }
    internal CpuCalibrationStore(string path) => this.path = Path.GetFullPath(path);
    internal IReadOnlyList<CpuCalibrationStoredRecord> ReadAll()
    {
        lock (gate)
        {
            try { return JsonSerializer.Deserialize<List<CpuCalibrationStoredRecord>>(File.ReadAllText(path), Options) ?? []; }
            catch { return []; }
        }
    }
    internal CpuCalibrationStoredRecord? Find(CpuCalibrationFingerprint fingerprint) =>
        ReadAll().FirstOrDefault(x => string.Equals(x.Key, fingerprint.CompositeKey, StringComparison.OrdinalIgnoreCase));
    internal void Save(CpuCalibrationStoredRecord record)
    {
        lock (gate)
        {
            var existing = ReadAll();
            if (record.Status == CpuCalibrationStatus.Cancelled &&
                existing.Any(x => string.Equals(x.Key, record.Key, StringComparison.OrdinalIgnoreCase) &&
                    x.Status == CpuCalibrationStatus.Completed))
                return;
            var rows = existing.Where(x => !string.Equals(x.Key, record.Key, StringComparison.OrdinalIgnoreCase)).ToList();
            rows.Add(record);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(rows, Options), new UTF8Encoding(false));
                File.Move(temporary, path, true);
            }
            finally { try { File.Delete(temporary); } catch { } }
        }
    }
}
