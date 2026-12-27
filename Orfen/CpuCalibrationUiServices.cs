namespace Orfen;

internal sealed record CpuCalibrationPreviousResult(CpuCalibrationStoredRecord Record,
    CpuCalibrationFreshness Freshness, bool ConfigurationChanged)
{
    internal bool IsStale => Freshness != CpuCalibrationFreshness.Current || ConfigurationChanged;
}

internal sealed record CpuCalibrationPanelActions(string ModelPath,
    Func<ModelProfile, TimeSpan, IProgress<CpuCalibrationProgress>, CancellationToken, Task<CpuCalibrationRunOutcome>> RunAsync,
    Func<ModelProfile, CpuCalibrationPreviousResult?> ReadPrevious,
    Func<string, bool> Confirm,
    Action<bool> SetBusy);
