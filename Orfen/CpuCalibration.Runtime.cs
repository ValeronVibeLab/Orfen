using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Orfen;

internal sealed record CpuCalibrationRequest(string ModelPath, ModelProfile CurrentProfile,
    CpuTopologySnapshot Topology, CpuCalibrationFingerprint Fingerprint, long ModelFileSizeBytes,
    TimeSpan TimeBudget, int PromptTokenTarget = 2048, int OutputTokenLimit = 96,
    int WarmupPromptTokenTarget = 256, int WarmupOutputTokenLimit = 16,
    long MemoryReserveBytes = 1024L * 1024 * 1024)
{
    internal static CpuCalibrationRequest Create(string modelPath, ModelProfile profile, string runtimeDirectory,
        CpuTopologySnapshot topology, TimeSpan? timeBudget = null)
    {
        var files = GgufModelFiles.Resolve(modelPath);
        return new(files.FirstPath, profile.Copy(), topology,
            CpuCalibrationFingerprints.Create(files.FirstPath, profile, runtimeDirectory, topology),
            files.TotalBytes, timeBudget ?? TimeSpan.FromMinutes(10));
    }
}

internal sealed record CpuCalibrationSessionContext(Func<bool> IsApplicationIdle,
    bool ParticipantEnabled, Action<bool>? RestoreParticipation = null);
internal enum CpuCalibrationPhase { Preparing, CheckingResources, StartingRuntime, Warming, Measuring, SavingCheckpoint, RestoringRuntime, Finished }
internal sealed record CpuCalibrationProgress(CpuCalibrationPhase Phase, int CompletedMeasurements,
    CpuThreadConfiguration? Configuration = null);
internal sealed record CpuCalibrationRestoreResult(bool Restored, string? FailureCode = null);
internal sealed record CpuCalibrationRunOutcome(CpuCalibrationStoredRecord Result,
    CpuCalibrationRestoreResult Recovery, string? StorageFailureCode = null);

internal interface ICpuCalibrationRuntimeHost
{
    Task<ICpuCalibrationRuntimeSession> BeginAsync(CpuCalibrationRequest request,
        CpuCalibrationSessionContext context, CancellationToken cancellationToken);
}

internal interface ICpuCalibrationRuntimeSession : IAsyncDisposable
{
    long? AvailablePhysicalBytes { get; }
    Task<CpuCalibrationMeasurement> MeasureAsync(CpuCalibrationRequest request,
        CpuCalibrationCandidate candidate, Action<CpuCalibrationPhase>? reportPhase, CancellationToken cancellationToken);
    Task<CpuCalibrationRestoreResult> RestoreAsync(CancellationToken cancellationToken);
}

internal sealed class CpuCalibrationBusyException(string message) : InvalidOperationException(message);
internal sealed class CpuCalibrationRuntimeRecoveryException(string failureCode) : InvalidOperationException("Original runtime recovery failed.")
{ internal string FailureCode { get; } = failureCode; }

internal static class CpuCalibrationMemoryGate
{
    internal static long RequiredBytes(long modelBytes, long reserveBytes)
    {
        if (modelBytes < 0 || reserveBytes < 0) throw new ArgumentOutOfRangeException(nameof(modelBytes));
        return checked(modelBytes + reserveBytes);
    }
    internal static bool HasEnough(long? availableBytes, long modelBytes, long reserveBytes) =>
        availableBytes is long available && available >= RequiredBytes(modelBytes, reserveBytes);
}

internal sealed class CpuCalibrationCoordinator
{
    static readonly TimeSpan RecoveryTimeout = TimeSpan.FromMinutes(2);
    readonly CpuCalibrationStore store;
    internal CpuCalibrationCoordinator(CpuCalibrationStore store) => this.store = store;

    internal async Task<CpuCalibrationRunOutcome> RunAsync(CpuCalibrationRequest request,
        ICpuCalibrationRuntimeHost host, CpuCalibrationSessionContext context, CancellationToken cancellationToken,
        IProgress<CpuCalibrationProgress>? progress = null)
    {
        ValidateRequest(request);
        var current = CpuThreadConfiguration.From(request.CurrentProfile);
        var measurements = new List<CpuCalibrationMeasurement>();
        var stopwatch = Stopwatch.StartNew();
        var status = CpuCalibrationStatus.Failed;
        string stopReason = "Calibration did not start.";
        string? failureCode = null;
        bool needsJoint = false;
        CpuThreadConfiguration? recommendation = null;
        CpuCalibrationRestoreResult recovery = new(false, "RuntimeStateNotCaptured");
        string? storageFailure = null;
        ICpuCalibrationRuntimeSession? session = null;
        void Report(CpuCalibrationPhase phase, CpuCalibrationCandidate? candidate = null) =>
            progress?.Report(new(phase, measurements.Count(x => x.Completed), candidate?.Configuration));

        try
        {
            Report(CpuCalibrationPhase.Preparing);
            session = await host.BeginAsync(request, context, cancellationToken);
            Report(CpuCalibrationPhase.CheckingResources);
            if (!CpuCalibrationMemoryGate.HasEnough(session.AvailablePhysicalBytes,
                    request.ModelFileSizeBytes, request.MemoryReserveBytes))
            {
                status = CpuCalibrationStatus.InsufficientMemory;
                stopReason = "Available physical memory is below the model-file estimate plus the safety reserve.";
            }
            else
            {
                var candidates = CpuCalibrationCandidatePlanner.Plan(request.CurrentProfile, request.Topology).ToList();
                if (candidates.Count == 0)
                {
                    status = CpuCalibrationStatus.Failed;
                    stopReason = "No valid CPU thread configurations could be generated.";
                }
                else
                {
                    status = CpuCalibrationStatus.Partial;
                    stopReason = "Time budget expired before the comparison was complete.";
                    foreach (var candidate in candidates)
                    {
                        if (measurements.Count(x => x.Configuration == candidate.Configuration) > 0) continue;
                        TimeSpan remaining = request.TimeBudget - stopwatch.Elapsed;
                        if (remaining <= TimeSpan.Zero) break;
                        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        budget.CancelAfter(remaining);
                        CpuCalibrationMeasurement measured;
                        try
                        {
                            Report(CpuCalibrationPhase.StartingRuntime, candidate);
                            measured = await session.MeasureAsync(request, candidate,
                                phase => Report(phase, candidate), budget.Token);
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            status = CpuCalibrationStatus.Cancelled;
                            stopReason = "Calibration was cancelled by the user.";
                            break;
                        }
                        catch (OperationCanceledException)
                        {
                            status = CpuCalibrationStatus.Partial;
                            stopReason = "The time budget expired during a candidate measurement.";
                            break;
                        }
                        catch (Exception error)
                        {
                            status = measurements.Count == 0 ? CpuCalibrationStatus.Failed : CpuCalibrationStatus.Partial;
                            stopReason = "A candidate measurement could not be completed.";
                            failureCode = error.GetType().Name;
                            break;
                        }

                        if (measured.Configuration != candidate.Configuration || !measured.Completed || measured.Samples.Count < 2)
                        {
                            measurements.Add(measured with { Completed = false, FailureCode = measured.FailureCode ?? "IncompleteMeasurement" });
                            status = measurements.Count(x => x.Completed) == 0 ? CpuCalibrationStatus.Failed : CpuCalibrationStatus.Partial;
                            stopReason = "A candidate did not produce two valid measured samples.";
                            failureCode = measured.FailureCode;
                            break;
                        }
                        measurements.Add(measured);
                        Report(CpuCalibrationPhase.SavingCheckpoint, candidate);
                        SaveCheckpoint(request, current, measurements, null, CpuCalibrationStatus.Partial,
                            "Candidate measurement completed; the comparison is still running.", false, null, ref storageFailure);
                    }

                    bool initialCandidatesComplete = candidates.All(x => measurements.Any(m => m.Configuration == x.Configuration && m.Completed));
                    var evaluation = CpuCalibrationScorer.Evaluate(measurements, current);
                    var joint = initialCandidatesComplete ? CpuCalibrationCandidatePlanner.Joint(evaluation, current) : null;
                    if (joint is not null)
                    {
                        TimeSpan remaining = request.TimeBudget - stopwatch.Elapsed;
                        if (remaining > TimeSpan.Zero)
                        {
                            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                            budget.CancelAfter(remaining);
                            try
                            {
                                Report(CpuCalibrationPhase.StartingRuntime, joint);
                                var measured = await session.MeasureAsync(request, joint,
                                    phase => Report(phase, joint), budget.Token);
                                if (measured.Completed && measured.Samples.Count >= 2 && measured.Configuration == joint.Configuration)
                                    measurements.Add(measured);
                                else
                                {
                                    measurements.Add(measured with { Completed = false, FailureCode = measured.FailureCode ?? "JointConfirmationIncomplete" });
                                    failureCode = measured.FailureCode;
                                }
                            }
                            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                            {
                                status = CpuCalibrationStatus.Cancelled;
                                stopReason = "Calibration was cancelled during joint confirmation.";
                            }
                            catch (OperationCanceledException)
                            {
                                status = CpuCalibrationStatus.Partial;
                                stopReason = "Time budget expired before joint confirmation completed.";
                            }
                            catch (Exception error)
                            {
                                status = CpuCalibrationStatus.Partial;
                                stopReason = "The recommended combination could not be jointly confirmed.";
                                failureCode = error.GetType().Name;
                            }
                        }
                        else
                        {
                            status = CpuCalibrationStatus.Partial;
                            stopReason = "Time budget was exhausted before joint confirmation.";
                        }
                    }

                    evaluation = CpuCalibrationScorer.Evaluate(measurements, current);
                    bool allComplete = candidates.All(x => measurements.Any(m => m.Configuration == x.Configuration && m.Completed)) &&
                        (joint is null || measurements.Any(m => m.Configuration == joint.Configuration && m.Completed));
                    if (status is not CpuCalibrationStatus.Cancelled && status is not CpuCalibrationStatus.Failed &&
                        status is not CpuCalibrationStatus.InsufficientMemory)
                    {
                        if (allComplete && !evaluation.RequiresJointConfirmation)
                        {
                            status = CpuCalibrationStatus.Completed;
                            recommendation = evaluation.Recommendation ?? current;
                            stopReason = evaluation.Reason;
                        }
                        else
                        {
                            status = CpuCalibrationStatus.Partial;
                            recommendation = null;
                            needsJoint = evaluation.RequiresJointConfirmation;
                            if (stopReason == "Time budget expired before the comparison was complete.")
                                stopReason = needsJoint ? "Joint confirmation is still required." : "The comparison ended before all candidates were measured.";
                        }
                    }
                }
            }
        }
        catch (CpuCalibrationBusyException error)
        {
            status = CpuCalibrationStatus.Busy;
            stopReason = "Calibration requires an idle local runtime and no active Development task.";
            failureCode = error.GetType().Name;
            recovery = new(true);
        }
        catch (CpuCalibrationRuntimeRecoveryException error)
        {
            status = CpuCalibrationStatus.RecoveryFailed;
            stopReason = "The original runtime could not be restored after calibration setup failed.";
            failureCode = error.FailureCode;
            recovery = new(false, error.FailureCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = CpuCalibrationStatus.Cancelled;
            stopReason = "Calibration was cancelled before runtime setup completed.";
            recovery = new(true);
        }
        catch (Exception error)
        {
            status = CpuCalibrationStatus.Failed;
            stopReason = "Calibration could not start.";
            failureCode = error.GetType().Name;
            recovery = new(true);
        }
        finally
        {
            if (session is not null)
            {
                Report(CpuCalibrationPhase.RestoringRuntime);
                using var recoveryTimeout = new CancellationTokenSource(RecoveryTimeout);
                try { recovery = await RestoreSessionAsync(session, recoveryTimeout.Token); }
                catch (Exception error) { recovery = new(false, error.GetType().Name); }
                try { await session.DisposeAsync(); } catch { }
            }
        }

        if (!recovery.Restored && session is not null)
        {
            status = CpuCalibrationStatus.RecoveryFailed;
            recommendation = null;
            needsJoint = false;
            stopReason = "Calibration ended, but the original runtime state was not fully restored.";
            failureCode = recovery.FailureCode;
        }

        var record = MakeRecord(request, current, measurements, recommendation, status, stopReason, needsJoint, failureCode);
        try { store.Save(record); }
        catch (Exception error) { storageFailure = error.GetType().Name; }
        Report(CpuCalibrationPhase.Finished);
        return new(record, recovery, storageFailure);
    }

    static async Task<CpuCalibrationRestoreResult> RestoreSessionAsync(ICpuCalibrationRuntimeSession session, CancellationToken token)
    {
        // The recovery token has its own lifetime and is never the cancelled benchmark token.
        return await session.RestoreAsync(token);
    }

    void SaveCheckpoint(CpuCalibrationRequest request, CpuThreadConfiguration current,
        IReadOnlyList<CpuCalibrationMeasurement> measurements, CpuThreadConfiguration? recommendation,
        CpuCalibrationStatus status, string reason, bool needsJoint, string? failureCode, ref string? storageFailure)
    {
        try { store.Save(MakeRecord(request, current, measurements, recommendation, status, reason, needsJoint, failureCode)); }
        catch (Exception error) { storageFailure ??= error.GetType().Name; }
    }

    static CpuCalibrationStoredRecord MakeRecord(CpuCalibrationRequest request, CpuThreadConfiguration current,
        IReadOnlyList<CpuCalibrationMeasurement> measurements, CpuThreadConfiguration? recommendation,
        CpuCalibrationStatus status, string reason, bool needsJoint, string? failureCode) =>
        new(1, request.Fingerprint.CompositeKey, DateTimeOffset.UtcNow, request.Fingerprint, current,
            measurements.ToArray(), recommendation, status, reason, needsJoint, failureCode);

    static void ValidateRequest(CpuCalibrationRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ModelPath) || !request.ModelPath.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("CPU calibration requires a local GGUF model.", nameof(request));
        if (request.TimeBudget < TimeSpan.FromSeconds(1) || request.TimeBudget > TimeSpan.FromMinutes(30))
            throw new ArgumentOutOfRangeException(nameof(request), "Calibration budget must be between one second and thirty minutes.");
        if (request.PromptTokenTarget < 256 || request.OutputTokenLimit < 8 || request.WarmupPromptTokenTarget < 32 || request.WarmupOutputTokenLimit < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "Calibration workload is too small to compare safely.");
        var profile = request.CurrentProfile.Copy();
        if (profile.Validate() is { } error) throw new ArgumentException(error, nameof(request));
        if (request.PromptTokenTarget + request.OutputTokenLimit + 128 >= profile.ContextSize)
            throw new ArgumentException("The synthetic calibration request does not fit the existing model context.", nameof(request));
    }
}

internal static class CpuCalibrationFingerprints
{
    internal static CpuCalibrationFingerprint Create(string modelPath, ModelProfile profile,
        string runtimeDirectory, CpuTopologySnapshot topology)
    {
        var modelFiles = GgufModelFiles.Resolve(modelPath);
        var model = new FileInfo(modelFiles.FirstPath);
        string runtimePath = Path.Combine(runtimeDirectory, "llama-server.exe");
        var runtime = new FileInfo(runtimePath);
        if (!runtime.Exists) throw new FileNotFoundException("Pinned llama-server was not found.");
        string cpuMaterial = string.Join(";", topology.EffectiveLogicalProcessors, topology.SystemLogicalProcessors,
            topology.SystemPhysicalCores, topology.AvailablePhysicalCores, topology.SmtEnabled, topology.IsReliable,
            topology.EfficiencyClasses.OrderBy(x => x.EfficiencyClass).Select(x =>
                $"{x.EfficiencyClass}:{x.SystemPhysicalCores}:{x.SystemLogicalProcessors}:{x.AvailablePhysicalCores}:{x.AvailableLogicalProcessors}").Aggregate("", (a, b) => a + ";" + b));
        string modelMaterial = string.Join("|", modelFiles.Parts.Select(path =>
            SampledFileFingerprint(path, new FileInfo(path))));
        string quantization = QuantizationFromName(model.Name);
        using var runtimeStream = File.OpenRead(runtimePath);
        string runtimeHash = Convert.ToHexString(SHA256.HashData(runtimeStream));
        return new(CpuCalibrationFingerprint.Hash(cpuMaterial), topology.EffectiveLogicalProcessors,
            modelMaterial, quantization, runtimeHash, runtime.LastWriteTimeUtc.ToString("O"),
            profile.ContextSize, profile.BatchSize, profile.MicroBatchSize, profile.LoadMode,
            profile.KvCacheTypeK.ToLowerInvariant(),profile.KvCacheTypeV.ToLowerInvariant(),profile.FlashAttentionMode);
    }

    static string SampledFileFingerprint(string path, FileInfo file)
    {
        using var stream = File.OpenRead(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var metadata = Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant() + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks);
        hash.AppendData(metadata);
        byte[] buffer = new byte[64 * 1024];
        int first = stream.Read(buffer, 0, buffer.Length);
        hash.AppendData(buffer, 0, first);
        if (stream.Length > buffer.Length)
        {
            stream.Seek(Math.Max(0, stream.Length - buffer.Length), SeekOrigin.Begin);
            int last = 0;
            while (last < buffer.Length)
            {
                int read = stream.Read(buffer, last, buffer.Length - last);
                if (read == 0) break;
                last += read;
            }
            hash.AppendData(buffer, 0, last);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    static string QuantizationFromName(string name)
    {
        var match = System.Text.RegularExpressions.Regex.Match(name, "(?i)(?:^|[-_.])(Q[0-9](?:_[KMS]_[A-Z]|_[0-9A-Z]+)?)");
        return match.Success ? match.Groups[1].Value.ToUpperInvariant() : "unknown";
    }
}

internal sealed class CpuCalibrationServerRunner
{
    readonly string runtimeDirectory;
    internal CpuCalibrationServerRunner(string runtimeDirectory) => this.runtimeDirectory = Path.GetFullPath(runtimeDirectory);
    internal static bool CacheDisabledAtStartup => true;

    internal async Task<CpuCalibrationMeasurement> MeasureAsync(CpuCalibrationRequest request,
        CpuCalibrationCandidate candidate, Action<CpuCalibrationPhase>? reportPhase, CancellationToken cancellationToken)
    {
        string executable = Path.Combine(runtimeDirectory, "llama-server.exe");
        if (!File.Exists(executable)) throw new FileNotFoundException("Pinned llama-server was not found.");
        if (!File.Exists(request.ModelPath)) throw new FileNotFoundException("Selected GGUF model was not found.");
        var profile = candidate.Configuration.ApplyTo(request.CurrentProfile);
        var validation = profile.Validate();
        if (validation is not null) throw new ArgumentException(validation);
        int port = FreePort();
        var startInfo = CreateStartInfo(executable, request.ModelPath, profile, port);
        var started = DateTimeOffset.UtcNow;
        var clock = Stopwatch.StartNew();
        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        reportPhase?.Invoke(CpuCalibrationPhase.StartingRuntime);
        if (!process.Start()) throw new InvalidOperationException("llama-server process did not start.");
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = Timeout.InfiniteTimeSpan };
        try
        {
            await WaitForReadyAsync(process, client, cancellationToken);
            string warmup = BuildSyntheticPrompt(request.WarmupPromptTokenTarget);
            reportPhase?.Invoke(CpuCalibrationPhase.Warming);
            _ = await MeasureRequestAsync(process, client, warmup, request.WarmupOutputTokenLimit, cancellationToken);
            string prompt = BuildSyntheticPrompt(request.PromptTokenTarget);
            reportPhase?.Invoke(CpuCalibrationPhase.Measuring);
            var samples = new List<CpuCalibrationSample>
            {
                await MeasureRequestAsync(process, client, prompt, request.OutputTokenLimit, cancellationToken),
                await MeasureRequestAsync(process, client, prompt, request.OutputTokenLimit, cancellationToken)
            };
            if (CpuCalibrationScorer.IsNoisy(samples))
                samples.Add(await MeasureRequestAsync(process, client, prompt, request.OutputTokenLimit, cancellationToken));
            bool sameWorkload = samples.All(x => x.PromptTokens == samples[0].PromptTokens && x.OutputTokens == samples[0].OutputTokens);
            return new(candidate.Configuration, candidate.Axis, samples, started, clock.Elapsed.TotalMilliseconds,
                sameWorkload, sameWorkload ? null : "WorkloadTokenCountChanged");
        }
        finally
        {
            // This Process instance is created here; only this calibration-owned process is stopped.
            try
            {
                if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(CancellationToken.None); }
            }
            catch { }
        }
    }

    internal static ProcessStartInfo CreateStartInfo(string executable, string modelPath,
        ModelProfile profile, int port)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        void Arg(string name, string value) { info.ArgumentList.Add(name); info.ArgumentList.Add(value); }
        Arg("--model", modelPath); Arg("--host", "127.0.0.1"); Arg("--port", port.ToString());
        Arg("--ctx-size", profile.ContextSize.ToString()); Arg("--batch-size", profile.BatchSize.ToString());
        Arg("--ubatch-size", profile.MicroBatchSize.ToString());
        if (profile.Threads > 0) Arg("--threads", profile.Threads.ToString());
        if (profile.PromptThreads > 0) Arg("--threads-batch", profile.PromptThreads.ToString());
        if (profile.LoadMode != "auto") Arg("--load-mode", profile.LoadMode);
        info.ArgumentList.Add("--no-cache-prompt"); Arg("--cache-reuse", "0"); info.ArgumentList.Add("--log-disable");
        return info;
    }

    internal static Dictionary<string, object> CreateRequest(string prompt, int outputLimit) => new()
    {
        ["model"] = "local", ["messages"] = new object[]
        {
            new { role = "system", content = "This is a local synthetic CPU calibration. Return a short summary of the fixed test text." },
            new { role = "user", content = prompt }
        },
        ["stream"] = true, ["stream_options"] = new { include_usage = true }, ["cache_prompt"] = false,
        ["temperature"] = 0, ["seed"] = 734219, ["max_tokens"] = outputLimit
    };

    static async Task WaitForReadyAsync(Process process, HttpClient client, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromMinutes(5))
        {
            token.ThrowIfCancellationRequested();
            if (process.HasExited) throw new InvalidOperationException("Calibration llama-server exited during startup.");
            try
            {
                using var response = await client.GetAsync("/health", token);
                if (response.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException) { }
            await Task.Delay(200, token);
        }
        throw new TimeoutException("Calibration llama-server startup timed out.");
    }

    static async Task<CpuCalibrationSample> MeasureRequestAsync(Process process, HttpClient client,
        string prompt, int outputLimit, CancellationToken token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions")
        { Content = JsonContent.Create(CreateRequest(prompt, outputLimit)) };
        var wall = Stopwatch.StartNew();
        TimeSpan? firstToken = null;
        int? inputTokens = null, outputTokens = null;
        ServerTiming? timing = null;
        using var sampleCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var resourceTask = SampleResourcesAsync(process, sampleCancellation.Token);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            using var reader = new StreamReader(stream);
            while (await reader.ReadLineAsync(token) is { } line)
            {
                if (!line.StartsWith("data: ", StringComparison.Ordinal)) continue;
                string data = line[6..];
                if (data == "[DONE]") break;
                using var json = JsonDocument.Parse(data);
                var root = json.RootElement;
                if (root.TryGetProperty("timings", out _)) timing = ServerTiming.Parse(root);
                if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
                {
                    if (usage.TryGetProperty("prompt_tokens", out var promptCount) && promptCount.TryGetInt32(out int input)) inputTokens = input;
                    if (usage.TryGetProperty("completion_tokens", out var completionCount) && completionCount.TryGetInt32(out int output)) outputTokens = output;
                }
                if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
                {
                    var choice = choices[0];
                    if (choice.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object)
                    {
                        bool hasText = delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(content.GetString());
                        hasText |= delta.TryGetProperty("reasoning_content", out var reasoning) && reasoning.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(reasoning.GetString());
                        if (hasText) firstToken ??= wall.Elapsed;
                    }
                }
            }
        }
        finally
        {
            sampleCancellation.Cancel();
            try { await resourceTask; } catch (OperationCanceledException) { }
            request.Dispose();
        }
        wall.Stop();
        var resources = await resourceTask;
        if (inputTokens is not > 0 || outputTokens is not > 0 || firstToken is null || timing?.PrefillMs is not > 0 || timing.DecodeMs is not > 0)
            throw new InvalidDataException("llama-server did not return complete input, output and timing metrics.");
        double prefillTokens = timing.Processed ?? Math.Max(0, inputTokens.Value - timing.Cached.GetValueOrDefault());
        double decodeTokens = outputTokens.Value;
        return new(inputTokens.Value, outputTokens.Value, timing.Cached, timing.Processed,
            timing.PrefillMs, timing.DecodeMs, prefillTokens * 1000 / timing.PrefillMs.Value,
            decodeTokens * 1000 / timing.DecodeMs.Value, firstToken.Value.TotalMilliseconds,
            wall.Elapsed.TotalMilliseconds, resources.CpuPercent, resources.PeakWorkingSetBytes,
            resources.MinimumAvailableBytes);
    }

    static async Task<(double? CpuPercent, long? PeakWorkingSetBytes, long? MinimumAvailableBytes)> SampleResourcesAsync(Process process, CancellationToken token)
    {
        var samples = new List<AgentResourceSample> { AgentResourceSample.Capture(process) };
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        try { while (await timer.WaitForNextTickAsync(token)) samples.Add(AgentResourceSample.Capture(process)); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        samples.Add(AgentResourceSample.Capture(process));
        long? peak = samples.Where(x => x.ModelWorkingSetBytes.HasValue).Select(x => x.ModelWorkingSetBytes!.Value).DefaultIfEmpty().Max();
        if (peak == 0) peak = null;
        long? minimum = samples.Where(x => x.AvailablePhysicalBytes.HasValue).Select(x => x.AvailablePhysicalBytes!.Value).DefaultIfEmpty().Min();
        if (minimum == 0) minimum = null;
        var first = samples[0]; var last = samples[^1];
        double seconds = (last.Time - first.Time).TotalSeconds;
        double? cpu = first.ModelCpu is { } a && last.ModelCpu is { } b && b >= a && seconds > 0
            ? (b - a).TotalSeconds * 100 / seconds / Math.Max(1, Environment.ProcessorCount) : null;
        return (cpu, peak, minimum);
    }

    static string BuildSyntheticPrompt(int targetTokens)
    {
        const string segment = "Calibration input block 0041: fixed synthetic text for measuring prompt processing. It contains no user data. ";
        int characters = checked(targetTokens * 4);
        var output = new StringBuilder(characters);
        while (output.Length < characters) output.Append(segment);
        return output.ToString(0, characters);
    }
    static int FreePort() { using var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); return ((IPEndPoint)listener.LocalEndpoint).Port; }
}
