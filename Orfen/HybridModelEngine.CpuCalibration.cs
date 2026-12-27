using System.IO;

namespace Orfen;

public sealed partial class HybridModelEngine
{
    internal bool IsCpuCalibrationActive => cpuCalibrationActive;

    void EnsureNotCalibrating()
    {
        if (cpuCalibrationActive)
            throw new InvalidOperationException("CPU calibration is active. Chat and Development requests are temporarily unavailable.");
    }

    async Task<ICpuCalibrationRuntimeSession> ICpuCalibrationRuntimeHost.BeginAsync(
        CpuCalibrationRequest request, CpuCalibrationSessionContext context, CancellationToken cancellationToken)
    {
        await localRuntimeGate.WaitAsync(cancellationToken);
        bool leaseTransferred = false;
        string? originalModel = localName;
        ModelProfile originalProfile = local.ActiveProfile;
        bool wasLoaded = local.IsRuntimeReady;
        try
        {
            if (cpuCalibrationActive) throw new CpuCalibrationBusyException("A CPU calibration is already active.");
            if (!context.IsApplicationIdle()) throw new CpuCalibrationBusyException("Chat generation or a Development task is active.");
            var validation = request.CurrentProfile.Validate();
            if (validation is not null) throw new ArgumentException(validation, nameof(request));
            if (wasLoaded)
            {
                if (string.IsNullOrWhiteSpace(originalModel) ||
                    !Path.GetFullPath(originalModel).Equals(Path.GetFullPath(request.ModelPath), StringComparison.OrdinalIgnoreCase))
                    throw new CpuCalibrationBusyException("The selected GGUF does not match the loaded local model.");
                if (!request.CurrentProfile.SameLoadSettings(originalProfile))
                    throw new CpuCalibrationBusyException("Apply or discard pending model load settings before calibration.");
            }

            cpuCalibrationActive = true;
            if (wasLoaded)
            {
                Guid? previousSession = localSession;
                try { await local.StopAsync(); }
                finally
                {
                    if (previousSession is Guid id) MonitoringData.Unloaded(id);
                    localSession = null;
                    localName = null;
                }
            }
            var session = new HybridCpuCalibrationSession(this, request, context, originalModel,
                originalProfile, wasLoaded);
            leaseTransferred = true;
            return session;
        }
        catch
        {
            bool recoveryFailed = false;
            string? recoveryFailureCode = null;
            if (!leaseTransferred)
            {
                if (wasLoaded && !local.IsRuntimeReady && !string.IsNullOrWhiteSpace(originalModel))
                {
                    using var recovery = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                    try
                    {
                        await local.StartAsync(originalModel, originalProfile, recovery.Token);
                        localName = originalModel;
                        var restoredId = MonitoringData.Loading("llama-server", originalModel, local.ResourceSample, activate: !useCloud);
                        localSession = restoredId; MonitoringData.Ready(restoredId);
                    }
                    catch (Exception recoveryError)
                    {
                        localName = null; localSession = null;
                        recoveryFailed = true;
                        recoveryFailureCode = recoveryError.GetType().Name;
                    }
                }
                cpuCalibrationActive = false;
                localRuntimeGate.Release();
            }
            if (recoveryFailed) throw new CpuCalibrationRuntimeRecoveryException(recoveryFailureCode ?? "RuntimeStartFailed");
            throw;
        }
    }

    sealed class HybridCpuCalibrationSession : ICpuCalibrationRuntimeSession
    {
        readonly HybridModelEngine engine;
        readonly CpuCalibrationRequest request;
        readonly CpuCalibrationSessionContext context;
        readonly string? originalModel;
        readonly ModelProfile originalProfile;
        readonly bool wasLoaded;
        readonly CpuCalibrationServerRunner runner;
        int restored;

        internal HybridCpuCalibrationSession(HybridModelEngine engine, CpuCalibrationRequest request,
            CpuCalibrationSessionContext context, string? originalModel, ModelProfile originalProfile, bool wasLoaded)
        {
            this.engine = engine; this.request = request; this.context = context;
            this.originalModel = originalModel; this.originalProfile = originalProfile.Copy();
            this.wasLoaded = wasLoaded; runner = new(engine.runtimeDirectoryPath);
        }

        public long? AvailablePhysicalBytes => AgentResourceSample.Capture(null).AvailablePhysicalBytes;

        public Task<CpuCalibrationMeasurement> MeasureAsync(CpuCalibrationRequest request,
            CpuCalibrationCandidate candidate, Action<CpuCalibrationPhase>? reportPhase, CancellationToken cancellationToken)
        {
            if (Volatile.Read(ref restored) != 0) throw new InvalidOperationException("Runtime calibration lease is already restored.");
            return runner.MeasureAsync(request, candidate, reportPhase, cancellationToken);
        }

        public async Task<CpuCalibrationRestoreResult> RestoreAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref restored, 1) != 0) return new(true);
            string? failure = null;
            bool runtimeRestored = !wasLoaded;
            try
            {
                if (wasLoaded && !string.IsNullOrWhiteSpace(originalModel))
                {
                    await engine.local.StartAsync(originalModel, originalProfile, cancellationToken);
                    engine.localName = originalModel;
                    var id = MonitoringData.Loading("llama-server", originalModel, engine.local.ResourceSample, activate: !engine.useCloud);
                    engine.localSession = id; MonitoringData.Ready(id);
                    runtimeRestored = true;
                }
            }
            catch (Exception error)
            {
                failure = error.GetType().Name;
                engine.localName = null;
                engine.localSession = null;
            }
            finally
            {
                try { context.RestoreParticipation?.Invoke(context.ParticipantEnabled); }
                catch { failure = failure is null ? "ParticipationRestoreFailed" : failure + "+ParticipationRestoreFailed"; }
                engine.cpuCalibrationActive = false;
                engine.localRuntimeGate.Release();
            }
            return new(runtimeRestored && failure is null, failure);
        }

        public async ValueTask DisposeAsync()
        {
            if (Volatile.Read(ref restored) == 0)
            {
                using var recovery = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                _ = await RestoreAsync(recovery.Token);
            }
        }
    }
}
