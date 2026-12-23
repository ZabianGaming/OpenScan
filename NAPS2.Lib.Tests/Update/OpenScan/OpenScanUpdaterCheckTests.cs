using System.Net;
using System.Net.Http;
using System.Threading;
using NAPS2.Update.OpenScan;
using RichardSzalay.MockHttp;
using Xunit;
using static NAPS2.Lib.Tests.Update.OpenScan.OpenScanTestData;

namespace NAPS2.Lib.Tests.Update.OpenScan;

public class OpenScanUpdaterCheckTests : IDisposable
{
    private readonly MockHttpMessageHandler _mock = new();
    private readonly string _root;

    public OpenScanUpdaterCheckTests()
    {
        _root = CreateInstallRoot(Manifest("1.0.0",
            new ManifestFile("app/a.dll", "aa", 1, "v1.0.0"),
            new ManifestFile("app/b.dll", "bb", 1, "v1.0.0")));
    }

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public async Task Check_NewerRelease_ReturnsPlanAndSize()
    {
        var latest = Manifest("1.2.0",
            new ManifestFile("app/a.dll", "a2", 1, "v1.1.0"),
            new ManifestFile("app/b.dll", "b2", 1, "v1.2.0"));
        _mock.When($"{Api}/latest").Respond("application/json",
            ReleaseJson("v1.2.0", "Notes 1.2", ("openscan-manifest.json", 50), ("openscan-files.zip", 500)));
        _mock.When($"{Api}/tags/v1.1.0").Respond("application/json",
            ReleaseJson("v1.1.0", "Notes 1.1", ("openscan-manifest.json", 50), ("openscan-files.zip", 300)));
        _mock.When(Dl("v1.2.0", "openscan-manifest.json")).Respond("application/json", latest.ToJson());

        var update = await Updater(_mock, _root).Check(CancellationToken.None);

        Assert.NotNull(update);
        Assert.Equal("1.2.0", update.Version);
        Assert.Equal("Notes 1.2", update.Notes);
        Assert.Equal(2, update.Zips.Count);
        Assert.Equal(300 + 500, update.DownloadBytes);
        Assert.Equal(["app/a.dll", "app/b.dll"], update.Plan.Needed.Select(f => f.Path));
    }

    [Fact]
    public async Task Check_SameVersion_ReturnsNull()
    {
        _mock.When($"{Api}/latest").Respond("application/json",
            ReleaseJson("v1.0.0", "", ("openscan-manifest.json", 50), ("openscan-files.zip", 500)));

        Assert.Null(await Updater(_mock, _root).Check(CancellationToken.None));
    }

    [Fact]
    public async Task Check_ReleaseWithoutManifest_ReturnsNull()
    {
        _mock.When($"{Api}/latest").Respond("application/json",
            ReleaseJson("v1.1.0", "", ("openscan-files.zip", 500)));

        Assert.Null(await Updater(_mock, _root).Check(CancellationToken.None));
    }

    [Fact]
    public async Task Check_HttpError_Throws()
    {
        _mock.When($"{Api}/latest").Respond(HttpStatusCode.Forbidden);

        await Assert.ThrowsAsync<HttpRequestException>(() => Updater(_mock, _root).Check(CancellationToken.None));
    }

    [Fact]
    public async Task Check_DevBuild_ReturnsNullWithoutRequests()
    {
        var devRoot = CreateInstallRoot(null);
        try
        {
            var request = _mock.When($"{Api}/latest").Respond("application/json", "{}");
            var updater = Updater(_mock, devRoot);

            Assert.False(updater.IsReleaseInstall);
            Assert.Null(updater.InstalledVersion);
            Assert.Null(await updater.Check(CancellationToken.None));
            Assert.Equal(0, _mock.GetMatchCount(request));
        }
        finally
        {
            Directory.Delete(devRoot, true);
        }
    }

    [Fact]
    public async Task Requests_SendUserAgent()
    {
        _mock.When($"{Api}/latest").WithHeaders("User-Agent", "OpenScan-Updater")
            .Respond("application/json", ReleaseJson("v1.0.0", ""));

        var updater = Updater(_mock, _root);
        Assert.True(updater.IsReleaseInstall);
        Assert.Equal("1.0.0", updater.InstalledVersion);
        Assert.Null(await updater.Check(CancellationToken.None));
    }
}
