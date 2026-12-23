using System.Threading;
using NAPS2.EtoForms.Desktop;
using NAPS2.EtoForms.Notifications;

namespace NAPS2.Update.OpenScan;

/// <summary>
/// The quiet update check on every launch (when "Check for updates on launch" is on). Shows the update notification
/// when a newer release exists; failures are only logged.
/// </summary>
public class OpenScanLaunchCheck
{
    private readonly Naps2Config _config;
    private readonly IOpenScanUpdater _updater;
    private readonly INotify _notify;
    private readonly Lazy<IDesktopSubFormController> _subForms;

    public OpenScanLaunchCheck(Naps2Config config, IOpenScanUpdater updater, INotify notify,
        Lazy<IDesktopSubFormController> subForms)
    {
        _config = config;
        _updater = updater;
        _notify = notify;
        _subForms = subForms;
    }

    public async Task Run()
    {
        if (!_config.Get(c => c.CheckForUpdates) || _config.Get(c => c.NoUpdatePrompt) || !_updater.IsReleaseInstall)
        {
            return;
        }
        OpenScanUpdate? update;
        try
        {
            update = await _updater.Check(CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.ErrorException("Error checking for updates", ex);
            return;
        }

        var transact = _config.User.BeginTransaction();
        transact.Set(c => c.HasCheckedForUpdates, true);
        transact.Set(c => c.LastUpdateCheckDate, DateTime.Now);
        transact.Commit();

        if (update != null)
        {
            _notify.OpenScanUpdateAvailable(update, () => _subForms.Value.ShowUpdatesForm());
        }
    }
}
