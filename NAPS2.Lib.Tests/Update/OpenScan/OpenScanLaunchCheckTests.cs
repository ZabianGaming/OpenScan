using System.Net.Http;
using System.Threading;
using NAPS2.EtoForms.Desktop;
using NAPS2.EtoForms.Notifications;
using NAPS2.Update.OpenScan;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace NAPS2.Lib.Tests.Update.OpenScan;

public class OpenScanLaunchCheckTests
{
    private readonly Naps2Config _config = Naps2Config.Stub();
    private readonly IOpenScanUpdater _updater = Substitute.For<IOpenScanUpdater>();
    private readonly INotify _notify = Substitute.For<INotify>();
    private readonly IDesktopSubFormController _subForms = Substitute.For<IDesktopSubFormController>();
    private readonly OpenScanLaunchCheck _check;

    private static readonly OpenScanUpdate Update = new("1.1.0", "", new OpenScanManifest("1.1.0", "win-x64", []),
        new UpdatePlan([], [], []), [], 0);

    public OpenScanLaunchCheckTests()
    {
        _updater.IsReleaseInstall.Returns(true);
        _check = new OpenScanLaunchCheck(_config, _updater, _notify, new Lazy<IDesktopSubFormController>(() => _subForms));
    }

    [Fact]
    public void Defaults_CheckForUpdatesOn()
    {
        Assert.True(_config.Get(c => c.CheckForUpdates));
    }

    [Fact]
    public async Task Run_Disabled_DoesntCheck()
    {
        _config.User.Set(c => c.CheckForUpdates, false);

        await _check.Run();

        _ = _updater.DidNotReceive().Check(Arg.Any<CancellationToken>());
        Assert.False(_config.Get(c => c.HasCheckedForUpdates));
    }

    [Fact]
    public async Task Run_NoUpdate_DoesntNotify()
    {
        _updater.Check(Arg.Any<CancellationToken>()).Returns((OpenScanUpdate?) null);

        await _check.Run();

        _ = _updater.Received(1).Check(Arg.Any<CancellationToken>());
        Assert.True(_config.Get(c => c.HasCheckedForUpdates));
        Assert.NotNull(_config.Get(c => c.LastUpdateCheckDate));
        _notify.DidNotReceiveWithAnyArgs().OpenScanUpdateAvailable(null!, null!);
    }

    [Fact]
    public async Task Run_WithUpdate_NotifiesAndOpensUpdates()
    {
        _updater.Check(Arg.Any<CancellationToken>()).Returns(Update);
        Action? open = null;
        _notify.OpenScanUpdateAvailable(Update, Arg.Do<Action>(a => open = a));

        await _check.Run();

        _notify.Received(1).OpenScanUpdateAvailable(Update, Arg.Any<Action>());
        open!();
        _subForms.Received(1).ShowUpdatesForm();
    }

    [Fact]
    public async Task Run_NoUpdatePrompt_DoesntCheck()
    {
        _config.AppDefault.Set(c => c.NoUpdatePrompt, true);

        await _check.Run();

        _ = _updater.DidNotReceive().Check(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Run_RecentCheck_StillChecks()
    {
        _config.User.Set(c => c.HasCheckedForUpdates, true);
        _config.User.Set(c => c.LastUpdateCheckDate, DateTime.Now - TimeSpan.FromDays(1));

        await _check.Run();

        _ = _updater.Received(1).Check(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Run_DevBuild_DoesntCheck()
    {
        _updater.IsReleaseInstall.Returns(false);

        await _check.Run();

        _ = _updater.DidNotReceive().Check(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Run_CheckFails_NoNotification()
    {
        _updater.Check(Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("offline"));

        await _check.Run();

        _notify.DidNotReceiveWithAnyArgs().OpenScanUpdateAvailable(null!, null!);
        Assert.False(_config.Get(c => c.HasCheckedForUpdates));
    }
}
