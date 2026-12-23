#if TEST_SCENARIOS
using System.Threading;
using NAPS2.Update.OpenScan;

namespace NAPS2.TestScenarios;

/// <summary>
/// Replaces OpenScan update checks in test scenarios with TestScenarioSetup.FakeOpenScanUpdate so there's no network
/// access. FakeOpenScanReleaseInstall simulates a release install (otherwise it behaves as a dev build).
/// </summary>
internal class FakeOpenScanUpdater(TestScenarioSetup setup) : IOpenScanUpdater
{
    public bool IsReleaseInstall => setup.FakeOpenScanReleaseInstall;

    public string? InstalledVersion => IsReleaseInstall ? "1.0.0" : null;

    public Task<OpenScanUpdate?> Check(CancellationToken ct) =>
        Task.FromResult(IsReleaseInstall ? setup.FakeOpenScanUpdate : null);

    public Task Stage(OpenScanUpdate update, IProgress<(long done, long total)>? progress, CancellationToken ct) =>
        new TaskCompletionSource().Task;

    public void ScheduleApplyOnExit() => ApplyScheduled = true;

    public bool ApplyScheduled { get; private set; }

    public void CancelScheduledApply() => ApplyScheduled = false;

    public void LaunchScheduledApply()
    {
    }
}
#endif
