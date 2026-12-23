using System.Threading;
using Eto.Forms;
using NAPS2.EtoForms.Desktop;
using NAPS2.EtoForms.Layout;
using NAPS2.Update.OpenScan;

namespace NAPS2.EtoForms.Ui;

/// <summary>
/// Tools → Check for updates: shows the installed/latest OpenScan version, release notes, and downloads and applies
/// the update (app-only restart). Copy is English-only, like the rest of the OpenScan workspace.
/// </summary>
public class UpdatesForm : EtoDialogBase
{
    private const string DevBuildText = "Development build — updates apply to release installs only.";
    private const string CheckFailedText = "Couldn't check for updates. Check your internet connection and try again.";
    private const string StageFailedText = "The update couldn't be downloaded. Nothing was changed.";

    private readonly IOpenScanUpdater _updater;
    private readonly DesktopFormProvider _desktopFormProvider;

    private readonly Label _installed = new();
    private readonly Label _latest = new();
    private readonly Label _status = new();
    private readonly TextArea _notes = new() { ReadOnly = true, Wrap = true };
    private readonly ProgressBar _progress = new() { MaxValue = 1000 };
    private readonly LayoutVisibility _notesVisibility = new(false);
    private readonly LayoutVisibility _progressVisibility = new(false);
    private readonly Button _checkNow;
    private readonly Button _update;
    private readonly Button _cancelDownload;
    private readonly CheckBox _checkOnLaunch = C.CheckBox("Check for updates on launch");

    private OpenScanUpdate? _available;
    private CancellationTokenSource? _cts;

    public UpdatesForm(Naps2Config config, IOpenScanUpdater updater, DesktopFormProvider desktopFormProvider)
        : base(config)
    {
        _updater = updater;
        _desktopFormProvider = desktopFormProvider;
        _checkNow = C.Button("Check now", () => _ = CheckNow());
        _update = C.Button("Update and restart", () => _ = UpdateAndRestart());
        _cancelDownload = C.Button("Cancel download", () => _cts?.Cancel());
        _cancelDownload.Visible = false;

        _checkOnLaunch.Checked = config.Get(c => c.CheckForUpdates);
        _checkOnLaunch.CheckedChanged += (_, _) => config.User.Set(c => c.CheckForUpdates, _checkOnLaunch.IsChecked());
    }

    protected override void BuildLayout()
    {
        Title = "Updates";
        IconName = "information";
        FormStateController.RestoreFormState = false;
        FormStateController.DefaultExtraLayoutSize = new Eto.Drawing.Size(80, 0);

        LayoutController.DefaultSpacing = 4;
        LayoutController.Content = L.Column(
            L.Row(
                L.Column(C.NoWrap("Installed version"), C.NoWrap("Latest version")).Padding(right: 12),
                L.Column(_installed, _latest).Scale()),
            _notes.NaturalHeight(140).NaturalWidth(420).Visible(_notesVisibility).Scale(),
            L.Column(_status, _progress).Visible(_progressVisibility),
            L.Row(_checkNow, _update, _cancelDownload, C.Filler(), C.DialogButton(this, "Close", isAbort: true)),
            C.Spacer(),
            _checkOnLaunch,
            C.Label("OpenScan checks GitHub quietly each time it starts and shows a notice when an update is ready.")
                .DynamicWrap(420)
        );

        _installed.Text = _updater.InstalledVersion ?? "Built from source";
        if (!_updater.IsReleaseInstall)
        {
            _latest.Text = DevBuildText;
            _checkNow.Enabled = false;
            _update.Enabled = false;
        }
        else
        {
            _update.Enabled = false;
            _ = CheckNow();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _cts?.Cancel();
        base.OnClosed(e);
    }

    private async Task CheckNow()
    {
        _checkNow.Enabled = false;
        _update.Enabled = false;
        _latest.Text = "Checking…";
        try
        {
            _available = await Task.Run(() => _updater.Check(CancellationToken.None));
            ShowAvailable();
        }
        catch (Exception ex)
        {
            Log.ErrorException("Error checking for updates", ex);
            _latest.Text = CheckFailedText;
        }
        finally
        {
            _checkNow.Enabled = true;
        }
    }

    private void ShowAvailable()
    {
        if (_available == null)
        {
            _latest.Text = "Up to date";
            _notesVisibility.IsVisible = false;
            _update.Text = "Update and restart";
            _update.Enabled = false;
            return;
        }
        _latest.Text = _available.Version;
        _notes.Text = string.IsNullOrWhiteSpace(_available.Notes) ? "No release notes." : _available.Notes;
        _notesVisibility.IsVisible = true;
        _update.Text = $"Update and restart ({FormatSize(_available.DownloadBytes)})";
        _update.Enabled = true;
    }

    internal static string FormatSize(long bytes) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0:0.0} MB", bytes / 1024.0 / 1024.0);

    private async Task UpdateAndRestart()
    {
        if (_available == null) return;
        var update = _available;
        _cts = new CancellationTokenSource();
        _checkNow.Enabled = false;
        _update.Enabled = false;
        _cancelDownload.Visible = true;
        _status.Text = "Downloading update…";
        _progress.Value = 0;
        _progressVisibility.IsVisible = true;

        var progress = new Progress<(long done, long total)>(p =>
            _progress.Value = p.total <= 0 ? 0 : (int) Math.Min(1000, p.done * 1000 / p.total));
        try
        {
            var token = _cts.Token;
            await Task.Run(() => _updater.Stage(update, progress, token));
        }
        catch (OperationCanceledException)
        {
            ResetAfterDownload("Download cancelled. Nothing was changed.");
            return;
        }
        catch (Exception ex)
        {
            Log.ErrorException("Error downloading update", ex);
            ResetAfterDownload(StageFailedText);
            return;
        }

        _status.Text = "Restarting OpenScan…";
        _updater.ScheduleApplyOnExit();
        Close();
        _desktopFormProvider.DesktopForm.Close();
    }

    private void ResetAfterDownload(string message)
    {
        _status.Text = message;
        _progress.Value = 0;
        _cancelDownload.Visible = false;
        _checkNow.Enabled = true;
        _update.Enabled = _available != null;
    }
}
