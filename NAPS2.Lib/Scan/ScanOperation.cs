using System.Threading;
using NAPS2.Scan.Internal;

namespace NAPS2.Scan;

public class ScanOperation : OperationBase
{
    private readonly bool _flatbed;

    public ScanOperation(ScanOptions options)
    {
        _flatbed = options.PaperSource == PaperSource.Flatbed;
        ProgressTitle = options.Device!.Name;
        Status = new OperationStatus
        {
            StatusText = _flatbed
                ? UiStrings.AcquiringData
                : string.Format(UiStrings.ScanProgressPage, 1),
            MaxProgress = 1000,
            ProgressType = OperationProgressType.BarOnly,
            IndeterminateProgress = ProgressEstimator.SupportsDriver(options.Driver) && !ProgressEstimator.HasTimingInfo(options)
        };
        AllowBackground = true;
        AllowCancel = true;
    }

    public new CancellationToken CancelToken => base.CancelToken;

    public void Progress(int current, int total)
    {
        if (current > 0 && total > 0)
        {
            Status.IndeterminateProgress = false;
        }
        Status.CurrentProgress = current;
        Status.MaxProgress = total;
        InvokeStatusChanged();
    }

    public void NextPage(int newPageNumber)
    {
        if (_flatbed) return;
        Status.StatusText = string.Format(UiStrings.ScanProgressPage, newPageNumber);
        InvokeStatusChanged();
    }

    public void Completed()
    {
        InvokeFinished();
    }
}
