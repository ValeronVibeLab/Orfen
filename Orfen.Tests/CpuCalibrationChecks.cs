using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Orfen;

static class CpuCalibrationChecks
{
    internal static void Run()
    {
        TopologyChecks();
        KvCacheSettingsChecks();
        CandidateChecks();
        ScoringChecks();
        RequestCreationChecks();
        ReplacingRuntimeStopsTrackedProcess().GetAwaiter().GetResult();
        PersistenceChecks();
        CoordinatorChecks().GetAwaiter().GetResult();
        Console.WriteLine("Adaptive CPU calibration checks passed.");
    }

    static void KvCacheSettingsChecks()
    {
        var legacy=JsonSerializer.Deserialize<ModelProfile>("{\"ProfileVersion\":2,\"ContextSize\":32768,\"BatchSize\":2048}")!;
        Check(legacy.KvCacheTypeK=="f16"&&legacy.KvCacheTypeV=="f16"&&legacy.FlashAttentionMode=="auto",
            "legacy profiles without KV fields retain F16/F16 and runtime auto Flash Attention");
        var q8=legacy.Copy();q8.KvCacheTypeK=q8.KvCacheTypeV="q8_0";
        Check(q8.Validate()==null&&q8.Copy().KvCacheTypeK=="q8_0"&&q8.Copy().KvCacheTypeV=="q8_0"&&q8.FlashAttentionMode=="on",
            "Q8 profile validates, copies and selects Flash Attention ON");
        var restored=JsonSerializer.Deserialize<ModelProfile>(JsonSerializer.Serialize(q8))!;
        Check(restored.KvCacheTypeK=="q8_0"&&restored.KvCacheTypeV=="q8_0","Q8 profile settings survive JSON round-trip");
        var factory=new ModelProfile();
        Check(factory.KvCacheTypeK=="f16"&&factory.KvCacheTypeV=="f16","factory/reset profile defaults remain F16/F16");
        Check(!legacy.SameLoadSettings(q8),"changing KV format requires a runtime reload");
        var runtimeStandard=LlamaServer.BuildProfileArguments(legacy);
        Check(runtimeStandard.Contains("--cache-type-k")&&runtimeStandard.Contains("f16")&&
            runtimeStandard.Contains("--cache-type-v")&&!runtimeStandard.Contains("--flash-attn"),
            "standard runtime keeps the existing Flash Attention auto mode");
        var runtimeQ8=LlamaServer.BuildProfileArguments(q8);
        Check(runtimeQ8.Contains("--cache-type-k")&&runtimeQ8.Contains("q8_0")&&
            runtimeQ8.Contains("--cache-type-v")&&runtimeQ8.Contains("--flash-attn")&&runtimeQ8.Contains("on"),
            "Q8 runtime passes both quantized formats and requires Flash Attention ON");
        var unsupported=legacy.Copy();unsupported.KvCacheTypeK="q4_0";
        Check(unsupported.Validate()!=null,"unsupported runtime cache types are rejected before launch");
        var asymmetric=legacy.Copy();asymmetric.KvCacheTypeV="q8_0";
        Check(asymmetric.Validate()!=null,"unexposed asymmetric pairs are rejected by the current UI contract");
    }

    static void TopologyChecks()
    {
        var homogeneous = CpuTopologyBuilder.Build(Enumerable.Range(0, 4)
            .Select(i => new CpuProcessorCore(0, new Dictionary<ushort, ulong> { [0] = 3UL << (i * 2) })).ToArray(),
            8, new Dictionary<ushort, ulong> { [0] = 0xff }, true, false, "synthetic");
        Check(homogeneous.IsReliable && homogeneous.AvailablePhysicalCores == 4 && homogeneous.EffectiveLogicalProcessors == 8,
            "homogeneous physical/logical topology");
        Check(homogeneous.SmtEnabled == true && !homogeneous.IsHybrid && homogeneous.EfficiencyClasses.Count == 1,
            "homogeneous SMT classification");

        var hybridCores = new List<CpuProcessorCore>();
        for (int i = 0; i < 8; i++) hybridCores.Add(new(2, new Dictionary<ushort, ulong> { [0] = 3UL << (i * 2) }));
        for (int i = 0; i < 12; i++) hybridCores.Add(new(0, new Dictionary<ushort, ulong> { [0] = 1UL << (16 + i) }));
        var hybrid = CpuTopologyBuilder.Build(hybridCores, 28, new Dictionary<ushort, ulong> { [0] = (1UL << 28) - 1 },
            true, false, "synthetic-hybrid");
        Check(hybrid.IsReliable && hybrid.IsHybrid && hybrid.SystemPhysicalCores == 20 && hybrid.EffectiveLogicalProcessors == 28,
            "hybrid topology counts");
        Check(hybrid.FastestClass?.EfficiencyClass == 2 && hybrid.FastestClass.AvailablePhysicalCores == 8 &&
            hybrid.FastestClass.AvailableLogicalProcessors == 16, "fastest class physical and logical counts");

        var restricted = CpuTopologyBuilder.Build(hybridCores, 8, new Dictionary<ushort, ulong> { [0] = 0xff },
            true, true, "synthetic-affinity");
        Check(restricted.IsReliable && restricted.AffinityRestricted && restricted.EffectiveLogicalProcessors == 8 &&
            restricted.AvailablePhysicalCores == 4, "restricted affinity mapping");
        var unknown = CpuTopologyBuilder.Build(hybridCores, 8, null, false, true, "synthetic", "unknown CPU-set restriction");
        Check(!unknown.IsReliable && unknown.AvailablePhysicalCores is null && unknown.EfficiencyClasses.Count == 0,
            "unknown restriction falls back without invented classes");
        var noSmt = CpuTopologyBuilder.Build(Enumerable.Range(0, 4)
            .Select(i => new CpuProcessorCore(0, new Dictionary<ushort, ulong> { [0] = 1UL << i })).ToArray(),
            4, new Dictionary<ushort, ulong> { [0] = 0xf }, true, false, "synthetic-no-smt");
        Check(noSmt.SmtEnabled == false && noSmt.AvailablePhysicalCores == 4, "topology without SMT");

        byte[] malformed = new byte[8];
        BitConverter.GetBytes(0u).CopyTo(malformed, 0); BitConverter.GetBytes(64u).CopyTo(malformed, 4);
        Throws<InvalidDataException>(() => CpuTopologyReader.ParseCoreRecords(malformed), "malformed topology data must be rejected");
        byte[] valid = new byte[48];
        BitConverter.GetBytes(0u).CopyTo(valid, 0); BitConverter.GetBytes(48u).CopyTo(valid, 4);
        valid[9] = 2; BitConverter.GetBytes((ushort)1).CopyTo(valid, 30);
        BitConverter.GetBytes(3UL).CopyTo(valid, 32); BitConverter.GetBytes((ushort)0).CopyTo(valid, 40);
        var parsed = CpuTopologyReader.ParseCoreRecords(valid);
        Check(parsed.Count == 1 && parsed[0].EfficiencyClass == 2 && parsed[0].GroupMasks[0] == 3,
            "Windows topology record parser");
        var native = CpuTopologyReader.ReadCurrent();
        Check(native.EffectiveLogicalProcessors == Environment.ProcessorCount, "native topology safe fallback and effective count");
    }

    static void CandidateChecks()
    {
        var hybridCores = new List<CpuProcessorCore>();
        for (int i = 0; i < 8; i++) hybridCores.Add(new(2, new Dictionary<ushort, ulong> { [0] = 3UL << (i * 2) }));
        for (int i = 0; i < 12; i++) hybridCores.Add(new(0, new Dictionary<ushort, ulong> { [0] = 1UL << (16 + i) }));
        var hybrid = CpuTopologyBuilder.Build(hybridCores, 28, new Dictionary<ushort, ulong> { [0] = (1UL << 28) - 1 },
            true, false, "synthetic-hybrid");
        var planned = CpuCalibrationCandidatePlanner.Plan(new ModelProfile(), hybrid);
        Check(planned.Count <= 7 && planned.Select(x => x.Configuration).Distinct().Count() == planned.Count,
            "candidate count and de-duplication");
        Check(planned.Any(x => x.Axis == CpuCalibrationCandidateAxis.Threads && x.Configuration.Threads == 8),
            "hybrid plan retains fastest-class physical core candidate");
        Check(planned.Any(x => x.Axis == CpuCalibrationCandidateAxis.PromptThreads && x.Configuration.PromptThreads == 16),
            "hybrid plan retains fastest-class logical candidate");

        var fallback = CpuTopologySnapshot.Fallback(8, "synthetic missing topology");
        var manual = new ModelProfile { Threads = 3, PromptThreads = 5 };
        var fallbackPlan = CpuCalibrationCandidatePlanner.Plan(manual, fallback);
        Check(fallbackPlan.Any(x => x.Axis == CpuCalibrationCandidateAxis.Current && x.Configuration == new CpuThreadConfiguration(3, 5)),
            "current manual profile included");
        Check(fallbackPlan.Any(x => x.Configuration == new CpuThreadConfiguration(0, 0)), "AUTO included");
        Check(fallbackPlan.Select(x => x.Configuration).Distinct().Count() == fallbackPlan.Count && fallbackPlan.Count <= 7,
            "fallback candidates are unique and bounded");
        Check(CpuCalibrationCandidatePlanner.Plan(new ModelProfile(), fallback).Count == 5,
            "AUTO is not duplicated as Current");
        var serverInfo = CpuCalibrationServerRunner.CreateStartInfo("C:\\runtime\\llama-server.exe", "C:\\models\\model.gguf",
            new ModelProfile { Threads = 8, PromptThreads = 16 }, 12345);
        var args = serverInfo.ArgumentList.ToArray();
        Check(args.Contains("--no-cache-prompt") && args.Contains("--cache-reuse") && args.Contains("0") &&
            args.Contains("--threads") && args.Contains("8") && args.Contains("--threads-batch") && args.Contains("16"),
            "runner disables prompt cache and passes independent thread counts");
        string requestJson = JsonSerializer.Serialize(CpuCalibrationServerRunner.CreateRequest("synthetic user content", 96));
        Check(requestJson.Contains("\"cache_prompt\":false", StringComparison.OrdinalIgnoreCase) &&
            requestJson.Contains("synthetic user content", StringComparison.Ordinal), "request cache flag is off and prompt is synthetic test data");
    }

    static void ScoringChecks()
    {
        var current = new CpuThreadConfiguration(0, 0);
        var baseline = Measurement(current, CpuCalibrationCandidateAxis.Current, 100, 10);
        var prompt = Measurement(new(0, 8), CpuCalibrationCandidateAxis.PromptThreads, 116, 10);
        var threads = Measurement(new(8, 0), CpuCalibrationCandidateAxis.Threads, 100, 12);
        var first = CpuCalibrationScorer.Evaluate([baseline, prompt, threads], current);
        Check(first.RequiresJointConfirmation && first.Recommendation is null && first.PrefillWinner?.Configuration.PromptThreads == 8 &&
            first.DecodeWinner?.Configuration.Threads == 8, "separate prefill/decode winners require joint confirmation");
        var jointCandidate = CpuCalibrationCandidatePlanner.Joint(first, current);
        Check(jointCandidate?.Configuration == new CpuThreadConfiguration(8, 8), "joint combination reserved and formed");
        var joint = Measurement(new(8, 8), CpuCalibrationCandidateAxis.Joint, 120, 13);
        var confirmed = CpuCalibrationScorer.Evaluate([baseline, prompt, threads, joint], current);
        Check(!confirmed.RequiresJointConfirmation && confirmed.Recommendation == new CpuThreadConfiguration(8, 8),
            "joint configuration becomes recommendation only after confirmation");

        var insignificant = Measurement(new(0, 8), CpuCalibrationCandidateAxis.PromptThreads, 103, 10);
        var noChange = CpuCalibrationScorer.Evaluate([baseline, insignificant], current);
        Check(noChange.Recommendation == current && !noChange.HasSignificantImprovement,
            "small improvement below threshold keeps current profile");

        var manualCurrent = new CpuThreadConfiguration(3, 4);
        var manualBaseline = Measurement(manualCurrent, CpuCalibrationCandidateAxis.Current, 100, 10);
        var autoOnlyPrefill = Measurement(new(0, 0), CpuCalibrationCandidateAxis.Auto, 120, 10);
        Check(CpuCalibrationScorer.Evaluate([manualBaseline, autoOnlyPrefill], manualCurrent).Recommendation == manualCurrent,
            "AUTO is not recommended when only one metric benefits from changing both fields");
        var autoBoth = Measurement(new(0, 0), CpuCalibrationCandidateAxis.Auto, 120, 12);
        Check(CpuCalibrationScorer.Evaluate([manualBaseline, autoBoth], manualCurrent).Recommendation == new CpuThreadConfiguration(0, 0),
            "measured AUTO is recommended only when both dimensions improve significantly");

        var noisyBaseline = Measurement(current, CpuCalibrationCandidateAxis.Current, 100, 10,
            [Sample(2048, 96, 80, 10), Sample(2048, 96, 120, 10), Sample(2048, 96, 100, 10)]);
        var noisyCandidate = Measurement(new(0, 8), CpuCalibrationCandidateAxis.PromptThreads, 110, 10,
            [Sample(2048, 96, 80, 10), Sample(2048, 96, 140, 10), Sample(2048, 96, 110, 10)]);
        var noisyResult = CpuCalibrationScorer.Evaluate([noisyBaseline, noisyCandidate], current);
        Check(noisyResult.Recommendation == current && CpuCalibrationScorer.IsNoisy(noisyCandidate.Samples),
            "noise raises significance threshold and is surfaced");

        var mismatched = Measurement(new(0, 8), CpuCalibrationCandidateAxis.PromptThreads, 200, 15,
            [Sample(2048, 96, 200, 10), Sample(2049, 96, 200, 10)]);
        Check(CpuCalibrationScorer.Evaluate([baseline, mismatched], current).Recommendation == current,
            "different token workloads are not compared");
        var partial = Measurement(new(0, 8), CpuCalibrationCandidateAxis.PromptThreads, 200, 10,
            [Sample(200, 10)]) with { Completed = false };
        Check(CpuCalibrationScorer.Evaluate([baseline, partial], current).Recommendation == current,
            "partial measurements cannot create recommendations");
    }

    static void PersistenceChecks()
    {
        string folder = Path.Combine(Path.GetTempPath(), "orfen-cpu-calibration-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "cpu-calibrations.json");
            var store = new CpuCalibrationStore(path);
            var fingerprint = Fingerprint();
            var record = new CpuCalibrationStoredRecord(1, fingerprint.CompositeKey, DateTimeOffset.UtcNow,
                fingerprint, new(0, 0), [Measurement(new(0, 0), CpuCalibrationCandidateAxis.Current, 100, 10)],
                new(0, 0), CpuCalibrationStatus.Completed, "verified", false);
            store.Save(record);
            Check(store.Find(fingerprint)?.Recommendation == new CpuThreadConfiguration(0, 0), "atomic store round trip");
            Check(store.ReadAll().Count == 1 && !Directory.GetFiles(folder).Any(x => x.EndsWith(".tmp")), "no abandoned temp record");
            store.Save(record with { UpdatedUtc = DateTimeOffset.UtcNow.AddMinutes(1), Status = CpuCalibrationStatus.Cancelled,
                Recommendation = null, StopReason = "cancelled" });
            Check(store.ReadAll().Count == 1 && store.Find(fingerprint)?.Status == CpuCalibrationStatus.Completed &&
                store.Find(fingerprint)?.Recommendation == new CpuThreadConfiguration(0, 0),
                "cancelled rerun does not replace a completed calibration result");
            Check(record.Freshness(fingerprint, DateTimeOffset.UtcNow) == CpuCalibrationFreshness.Current, "fresh result state");
            var different = fingerprint with { EffectiveProcessorCount = fingerprint.EffectiveProcessorCount + 1 };
            Check(record.Freshness(different, DateTimeOffset.UtcNow) == CpuCalibrationFreshness.Outdated, "fingerprint invalidation");
            Check(record.Freshness(fingerprint, record.UpdatedUtc.AddDays(91)) == CpuCalibrationFreshness.Recheck,
                "90-day recheck state");
            string serialized = File.ReadAllText(path);
            Check(!serialized.Contains("C:\\Users", StringComparison.OrdinalIgnoreCase) &&
                !serialized.Contains("synthetic user content", StringComparison.OrdinalIgnoreCase), "store contains no path or prompt text");
            Check(CpuCalibrationMemoryGate.HasEnough(11_000, 10_000, 1_000) &&
                !CpuCalibrationMemoryGate.HasEnough(10_999, 10_000, 1_000), "RAM preflight boundary");
            var profile = new ModelProfile { Threads = 2, PromptThreads = 4 };
            var copied = new CpuThreadConfiguration(5, 6).ApplyTo(profile);
            Check(profile.Threads == 2 && profile.PromptThreads == 4 && copied.Threads == 5 && copied.PromptThreads == 6,
                "candidate application does not mutate user profile");
        }
        finally { Directory.Delete(folder, true); }
    }

    static async Task ReplacingRuntimeStopsTrackedProcess()
    {
        string folder = Path.Combine(Path.GetTempPath(), "orfen-cpu-runtime-replace-" + Guid.NewGuid().ToString("N"));
        string runtime = Path.Combine(folder, "runtime");
        Directory.CreateDirectory(runtime);
        var model = Path.Combine(folder, "model.gguf");
        File.WriteAllBytes(model, [0]);
        File.WriteAllBytes(Path.Combine(runtime, "llama-server.exe"), [0]);
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe")
        { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("/c");
        start.ArgumentList.Add("ping 127.0.0.1 -n 30 >nul");
        using var existing = Process.Start(start) ?? throw new InvalidOperationException("Could not start tracked-process fixture.");
        int processId = existing.Id;
        try
        {
            var server = new LlamaServer(runtime);
            typeof(LlamaServer).GetField("process", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(server, existing);
            bool launchFailed = false;
            try { await server.StartAsync(model, new ModelProfile(), CancellationToken.None); }
            catch (Exception) { launchFailed = true; }
            Check(launchFailed, "invalid runtime fixture must fail to start");
            Check(!IsProcessRunning(processId), "replacing a runtime must stop the previously tracked llama-server process");
        }
        finally
        {
            try { using var leftover = Process.GetProcessById(processId); if (!leftover.HasExited) leftover.Kill(true); } catch { }
            Directory.Delete(folder, true);
        }

        static bool IsProcessRunning(int id)
        {
            try { using var process = Process.GetProcessById(id); return !process.HasExited; }
            catch (ArgumentException) { return false; }
        }
    }

    static void RequestCreationChecks()
    {
        var savedAutoProfile = new ModelProfile { AutomaticContext = true, ContextSize = 32768 };
        var runtimeAutoProfile = new ModelProfile { AutomaticContext = true, ContextSize = 262144 };
        Check(savedAutoProfile.SameLoadSettings(runtimeAutoProfile),
            "Auto context accepts the runtime-resolved effective context size");
        Check(!new ModelProfile { AutomaticContext = false, ContextSize = 32768 }
                .SameLoadSettings(new ModelProfile { AutomaticContext = false, ContextSize = 262144 }),
            "manual context size remains part of load settings");

        string folder = Path.Combine(Path.GetTempPath(), "orfen-cpu-calibration-shards-" + Guid.NewGuid().ToString("N"));
        string runtime = Path.Combine(folder, "runtime");
        Directory.CreateDirectory(runtime);
        try
        {
            string first = Path.Combine(folder, "synthetic-00001-of-00002.gguf");
            string second = Path.Combine(folder, "synthetic-00002-of-00002.gguf");
            WriteSyntheticShard(first, 0, 1000);
            WriteSyntheticShard(second, 1, 2000);
            File.WriteAllBytes(Path.Combine(runtime, "llama-server.exe"), [1, 2, 3, 4]);
            var profile = new ModelProfile { ContextSize = 32768 };
            var topology = CpuTopologySnapshot.Fallback(8, "synthetic");
            var request = CpuCalibrationRequest.Create(first, profile, runtime, topology);
            Check(request.ModelPath == Path.GetFullPath(first) &&
                request.ModelFileSizeBytes == new FileInfo(first).Length + new FileInfo(second).Length,
                "calibration RAM gate counts every GGUF shard");
        var q8Profile=profile.Copy();q8Profile.KvCacheTypeK=q8Profile.KvCacheTypeV="q8_0";
        var q8Request=CpuCalibrationRequest.Create(first,q8Profile,runtime,topology);
        Check(q8Request.Fingerprint.KvCacheTypeK=="q8_0"&&q8Request.Fingerprint.KvCacheTypeV=="q8_0"&&
            q8Request.Fingerprint.FlashAttentionMode=="on"&&!q8Request.Fingerprint.SameEnvironment(request.Fingerprint),
            "CPU calibration fingerprint includes K/V formats and Flash Attention mode");
        var legacyFingerprint=new CpuCalibrationFingerprint(request.Fingerprint.CpuTopologyHash,request.Fingerprint.EffectiveProcessorCount,
            request.Fingerprint.ModelFingerprint,request.Fingerprint.ModelQuantization,request.Fingerprint.RuntimeSha256,
            request.Fingerprint.RuntimeBuild,request.Fingerprint.ContextSize,request.Fingerprint.BatchSize,
            request.Fingerprint.MicroBatchSize,request.Fingerprint.LoadMode);
        Check(!legacyFingerprint.SameEnvironment(request.Fingerprint),"legacy calibration records without KV fingerprint fields are stale");
            var originalFingerprint = request.Fingerprint.ModelFingerprint;
            using (var stream = new FileStream(second, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                stream.Position = stream.Length - 1;
                stream.WriteByte(0x7f);
            }
            var changedRequest = CpuCalibrationRequest.Create(first, profile, runtime, topology);
            Check(originalFingerprint != changedRequest.Fingerprint.ModelFingerprint,
                "calibration fingerprint includes all GGUF shards");
        }
        finally { Directory.Delete(folder, true); }

        static void WriteSyntheticShard(string path, int shardIndex, int payloadBytes)
        {
            using var stream = File.Create(path);
            using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
            writer.Write(Encoding.ASCII.GetBytes("GGUF")); writer.Write(3u); writer.Write(0UL); writer.Write(4UL);
            WriteString("general.architecture"); writer.Write(8u); WriteString("llama");
            WriteString("llama.context_length"); writer.Write(4u); writer.Write(32768u);
            WriteString("split.count"); writer.Write(4u); writer.Write(2u);
            WriteString("split.no"); writer.Write(4u); writer.Write((uint)shardIndex);
            writer.Write(Enumerable.Range(0, payloadBytes).Select(i => (byte)(i % 251)).ToArray());

            void WriteString(string value)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                writer.Write((ulong)bytes.Length); writer.Write(bytes);
            }
        }
    }

    static async Task CoordinatorChecks()
    {
        string folder = Path.Combine(Path.GetTempPath(), "orfen-cpu-calibration-coordinator-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var request = Request();
            var store = new CpuCalibrationStore(Path.Combine(folder, "cpu-calibrations.json"));
            var host = new FakeHost((candidate, _) =>
            {
                double prefill = candidate.Configuration.PromptThreads == 8 ? 116 : 100;
                double decode = candidate.Configuration.Threads == 8 ? 12 : 10;
                if (candidate.Axis == CpuCalibrationCandidateAxis.Joint) { prefill = 120; decode = 13; }
                return Task.FromResult(Measurement(candidate.Configuration, candidate.Axis, prefill, decode));
            });
            var progress = new List<CpuCalibrationProgress>();
            var outcome = await new CpuCalibrationCoordinator(store).RunAsync(request, host,
                new(() => true, true, value => host.ParticipationRestored = value), CancellationToken.None,
                new InlineProgress<CpuCalibrationProgress>(progress.Add));
            Check(outcome.Result.Status == CpuCalibrationStatus.Completed &&
                outcome.Result.Recommendation == new CpuThreadConfiguration(8, 8), "coordinator confirms joint result");
            Check(progress.Any(x => x.Phase == CpuCalibrationPhase.Preparing) &&
                progress.Any(x => x.Phase == CpuCalibrationPhase.Warming) &&
                progress.Any(x => x.Phase == CpuCalibrationPhase.Measuring) &&
                progress.Any(x => x.Phase == CpuCalibrationPhase.RestoringRuntime) &&
                progress.Last().Phase == CpuCalibrationPhase.Finished,
                "coordinator reports preparation, measurement, recovery and completion phases");
            Check(outcome.Recovery.Restored && host.Session?.RestoreCalled == true && host.ParticipationRestored == true,
                $"runtime and participation restore (recovery={outcome.Recovery.Restored}, called={host.Session?.RestoreCalled}, participation={host.ParticipationRestored}, status={outcome.Result.Status})");
            Check(host.Session?.RestoreTokenCancelled == false, "recovery does not reuse benchmark cancellation token");
            Check(store.Find(request.Fingerprint)?.Status == CpuCalibrationStatus.Completed, "final result saved locally");

            var lowMemoryHost = new FakeHost((candidate, _) => Task.FromResult(Measurement(candidate.Configuration, candidate.Axis, 100, 10)))
                { AvailableBytes = 10 };
            var lowMemory = await new CpuCalibrationCoordinator(new CpuCalibrationStore(Path.Combine(folder, "low.json")))
                .RunAsync(request, lowMemoryHost, new(() => true, false), CancellationToken.None);
            Check(lowMemory.Result.Status == CpuCalibrationStatus.InsufficientMemory &&
                lowMemoryHost.Session?.Measurements == 0 && lowMemory.Recovery.Restored, "insufficient RAM refusal restores runtime");

            var busyHost = new FakeHost((candidate, _) => Task.FromResult(Measurement(candidate.Configuration, candidate.Axis, 100, 10)));
            var busy = await new CpuCalibrationCoordinator(new CpuCalibrationStore(Path.Combine(folder, "busy.json")))
                .RunAsync(request, busyHost, new(() => false, false), CancellationToken.None);
            Check(busy.Result.Status == CpuCalibrationStatus.Busy && busyHost.Session is null, "active work blocks calibration");

            var cancelHost = new FakeHost(async (candidate, token) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(1), token);
                return Measurement(candidate.Configuration, candidate.Axis, 100, 10);
            });
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(80));
            var cancelled = await new CpuCalibrationCoordinator(new CpuCalibrationStore(Path.Combine(folder, "cancel.json")))
                .RunAsync(request, cancelHost, new(() => true, false), cancel.Token);
            Check(cancelled.Result.Status == CpuCalibrationStatus.Cancelled && cancelled.Recovery.Restored &&
                cancelHost.Session?.RestoreTokenCancelled == false, "cancelled measurement still restores with independent token");

            var errorHost = new FakeHost((_, _) => Task.FromException<CpuCalibrationMeasurement>(new InvalidOperationException("synthetic failure")));
            var failed = await new CpuCalibrationCoordinator(new CpuCalibrationStore(Path.Combine(folder, "failed.json")))
                .RunAsync(request, errorHost, new(() => true, false), CancellationToken.None);
            Check(failed.Result.Status == CpuCalibrationStatus.Failed && failed.Recovery.Restored,
                "runner failure restores runtime");

            var recoveryHost = new FakeHost((candidate, _) => Task.FromResult(Measurement(candidate.Configuration, candidate.Axis, 100, 10)))
                { FailRestore = true };
            var recoveryFailed = await new CpuCalibrationCoordinator(new CpuCalibrationStore(Path.Combine(folder, "recovery.json")))
                .RunAsync(request, recoveryHost, new(() => true, false), CancellationToken.None);
            Check(recoveryFailed.Result.Status == CpuCalibrationStatus.RecoveryFailed &&
                recoveryFailed.Result.Recommendation is null, "recovery failure is separate and suppresses recommendation");

            var timeoutHost = new FakeHost(async (candidate, token) =>
            {
                await Task.Delay(TimeSpan.FromMilliseconds(1500), token);
                return Measurement(candidate.Configuration, candidate.Axis, 100, 10);
            });
            var shortRequest = request with { TimeBudget = TimeSpan.FromSeconds(1) };
            var timedOut = await new CpuCalibrationCoordinator(new CpuCalibrationStore(Path.Combine(folder, "timeout.json")))
                .RunAsync(shortRequest, timeoutHost, new(() => true, false), CancellationToken.None);
            Check(timedOut.Result.Status == CpuCalibrationStatus.Partial && timedOut.Recovery.Restored,
                "budget timeout returns partial status and restores runtime");
        }
        finally { Directory.Delete(folder, true); }
    }

    static CpuCalibrationRequest Request()
    {
        var topology = CpuTopologySnapshot.Fallback(8, "synthetic");
        var profile = new ModelProfile { ContextSize = 8192 };
        return new("model.gguf", profile, topology, Fingerprint(), 100, TimeSpan.FromSeconds(20),
            2048, 96, 256, 16, 0);
    }

    static CpuCalibrationFingerprint Fingerprint() => new("cpu-topology", 8, "model-hash", "Q4_K_M",
        "runtime-sha", "runtime-build", 8192, 2048, 512, "auto","f16","f16","auto");

    static CpuCalibrationMeasurement Measurement(CpuThreadConfiguration configuration,
        CpuCalibrationCandidateAxis axis, double prefill, double decode, IReadOnlyList<CpuCalibrationSample>? samples = null) =>
        new(configuration, axis, samples ?? [Sample(2048, 96, prefill, decode), Sample(2048, 96, prefill, decode)],
            DateTimeOffset.UtcNow, 30, true);

    static CpuCalibrationSample Sample(int promptTokens, int outputTokens, double prefill = 100, double decode = 10) =>
        new(promptTokens, outputTokens, 0, promptTokens, 1000, 1000,
            prefill, decode, 20, 1200, 60, 1024 * 1024 * 512, 8L * 1024 * 1024 * 1024);

    static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    static void Throws<T>(Action body, string message) where T : Exception
    { try { body(); } catch (T) { return; } throw new InvalidOperationException(message); }

    sealed class FakeHost(Func<CpuCalibrationCandidate, CancellationToken, Task<CpuCalibrationMeasurement>> measure) : ICpuCalibrationRuntimeHost
    {
        internal long AvailableBytes { get; set; } = 8L * 1024 * 1024 * 1024;
        internal bool FailRestore { get; set; }
        internal bool? ParticipationRestored { get; set; }
        internal FakeSession? Session { get; private set; }
        public Task<ICpuCalibrationRuntimeSession> BeginAsync(CpuCalibrationRequest request,
            CpuCalibrationSessionContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!context.IsApplicationIdle()) throw new CpuCalibrationBusyException("not idle");
            Session = new FakeSession(measure, AvailableBytes, FailRestore, context);
            return Task.FromResult<ICpuCalibrationRuntimeSession>(Session);
        }
    }

    sealed class FakeSession(Func<CpuCalibrationCandidate, CancellationToken, Task<CpuCalibrationMeasurement>> measure,
        long available, bool failRestore, CpuCalibrationSessionContext context) : ICpuCalibrationRuntimeSession
    {
        internal int Measurements { get; private set; }
        internal bool RestoreCalled { get; private set; }
        internal bool? RestoreTokenCancelled { get; private set; }
        public long? AvailablePhysicalBytes => available;
        public async Task<CpuCalibrationMeasurement> MeasureAsync(CpuCalibrationRequest request,
            CpuCalibrationCandidate candidate, Action<CpuCalibrationPhase>? reportPhase, CancellationToken cancellationToken)
        { Measurements++; reportPhase?.Invoke(CpuCalibrationPhase.Warming); reportPhase?.Invoke(CpuCalibrationPhase.Measuring); return await measure(candidate, cancellationToken); }
        public Task<CpuCalibrationRestoreResult> RestoreAsync(CancellationToken cancellationToken)
        {
            RestoreCalled = true; RestoreTokenCancelled = cancellationToken.IsCancellationRequested;
            context.RestoreParticipation?.Invoke(context.ParticipantEnabled);
            return Task.FromResult(failRestore ? new CpuCalibrationRestoreResult(false, "SyntheticRestoreFailure") : new(true));
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    { public void Report(T value) => report(value); }
}
