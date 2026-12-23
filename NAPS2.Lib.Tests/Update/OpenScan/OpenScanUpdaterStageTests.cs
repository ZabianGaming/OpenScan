using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using NAPS2.Update.OpenScan;
using RichardSzalay.MockHttp;
using Xunit;
using static NAPS2.Lib.Tests.Update.OpenScan.OpenScanTestData;

namespace NAPS2.Lib.Tests.Update.OpenScan;

public class OpenScanUpdaterStageTests : IDisposable
{
    private readonly MockHttpMessageHandler _mock = new();
    private readonly string _root = CreateInstallRoot(Manifest("1.0.0"));

    public void Dispose() => Directory.Delete(_root, true);

    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static byte[] Zip(params (string path, byte[] data)[] entries)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var (path, data) in entries)
            {
                using var entry = zip.CreateEntry(path).Open();
                entry.Write(data);
            }
        }
        return stream.ToArray();
    }

    private OpenScanUpdate Update(byte[] zip, IEnumerable<ManifestFile> needed, IEnumerable<string>? removed = null)
    {
        var neededList = needed.ToList();
        var manifest = Manifest("1.1.0", neededList.ToArray());
        _mock.When(Dl("v1.1.0", "openscan-files.zip")).Respond("application/zip", new MemoryStream(zip));
        var asset = new ReleaseAsset("openscan-files.zip", Dl("v1.1.0", "openscan-files.zip"), zip.Length);
        return new OpenScanUpdate("1.1.0", "", manifest,
            new UpdatePlan(neededList, (removed ?? []).ToList(), ["v1.1.0"]), [asset], zip.Length);
    }

    private string Staged(string path) => Path.Combine(_root, "updates", "staging", path);
    private string PendingPath => Path.Combine(_root, PendingUpdateFile.RelativePath);

    [Fact]
    public async Task Stage_WritesStagedFilesAndPending()
    {
        var lib = "new lib"u8.ToArray();
        var update = Update(Zip(("app/NAPS2.Lib.dll", lib)),
            [new ManifestFile("app/NAPS2.Lib.dll", Sha(lib), lib.Length, "v1.1.0")], ["app/Old.dll"]);
        var reports = new List<(long done, long total)>();

        await Updater(_mock, _root).Stage(update, new SyncProgress(reports), CancellationToken.None);

        Assert.Equal(lib, File.ReadAllBytes(Staged("app/NAPS2.Lib.dll")));
        Assert.Equal("1.1.0", OpenScanManifest.Load(Staged(OpenScanManifest.FileName)).Version);
        var (replace, delete) = PendingUpdateFile.Read(PendingPath);
        Assert.Equal(["app/NAPS2.Lib.dll", "openscan-manifest.json"], replace);
        Assert.Equal(["app/Old.dll"], delete);
        Assert.Equal((update.DownloadBytes, update.DownloadBytes), reports.Last());
    }

    [Fact]
    public async Task Stage_OnlyExtractsNeededEntries()
    {
        var a = "a"u8.ToArray();
        var update = Update(Zip(("app/a.dll", a), ("app/other.dll", "x"u8.ToArray())),
            [new ManifestFile("app/a.dll", Sha(a), a.Length, "v1.1.0")]);

        await Updater(_mock, _root).Stage(update, null, CancellationToken.None);

        Assert.True(File.Exists(Staged("app/a.dll")));
        Assert.False(File.Exists(Staged("app/other.dll")));
    }

    [Fact]
    public async Task Stage_HashMismatchThrowsAndCleans()
    {
        var update = Update(Zip(("app/a.dll", "tampered"u8.ToArray())),
            [new ManifestFile("app/a.dll", Sha("original"u8.ToArray()), 8, "v1.1.0")]);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Updater(_mock, _root).Stage(update, null, CancellationToken.None));

        Assert.False(Directory.Exists(Path.Combine(_root, "updates", "staging")));
        Assert.False(Directory.Exists(Path.Combine(_root, "updates", "download")));
        Assert.False(File.Exists(PendingPath));
    }

    [Fact]
    public async Task Stage_MissingEntryThrows()
    {
        var update = Update(Zip(("app/a.dll", "a"u8.ToArray())),
            [new ManifestFile("app/missing.dll", Sha("m"u8.ToArray()), 1, "v1.1.0")]);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Updater(_mock, _root).Stage(update, null, CancellationToken.None));
        Assert.False(File.Exists(PendingPath));
    }

    [Fact]
    public async Task Stage_Cancelled_Cleans()
    {
        var a = "a"u8.ToArray();
        var update = Update(Zip(("app/a.dll", a)), [new ManifestFile("app/a.dll", Sha(a), 1, "v1.1.0")]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Updater(_mock, _root).Stage(update, null, new CancellationToken(true)));

        Assert.False(Directory.Exists(Path.Combine(_root, "updates", "staging")));
        Assert.False(File.Exists(PendingPath));
    }

    [Fact]
    public async Task ApplyScheduled_FalseOncePendingRemoved()
    {
        var a = "a"u8.ToArray();
        var update = Update(Zip(("app/a.dll", a)), [new ManifestFile("app/a.dll", Sha(a), 1, "v1.1.0")]);
        var updater = Updater(_mock, _root);
        await updater.Stage(update, null, CancellationToken.None);
        updater.ScheduleApplyOnExit();
        Assert.True(updater.ApplyScheduled);

        File.Delete(PendingPath);

        Assert.False(updater.ApplyScheduled);
    }

    [Fact]
    public async Task CancelScheduledApply_ClearsFlagAndPending()
    {
        var a = "a"u8.ToArray();
        var update = Update(Zip(("app/a.dll", a)), [new ManifestFile("app/a.dll", Sha(a), 1, "v1.1.0")]);
        var updater = Updater(_mock, _root);
        await updater.Stage(update, null, CancellationToken.None);
        updater.ScheduleApplyOnExit();

        updater.CancelScheduledApply();

        Assert.False(updater.ApplyScheduled);
        Assert.False(File.Exists(PendingPath));
    }

    [Fact]
    public void PendingUpdateFile_RoundTrips()
    {
        var path = Path.Combine(_root, "pending.txt");
        PendingUpdateFile.Write(path, ["app/a b.dll", "OpenScan.exe"], ["app/old.dll"]);

        var (replace, delete) = PendingUpdateFile.Read(path);

        Assert.Equal(["app/a b.dll", "OpenScan.exe"], replace);
        Assert.Equal(["app/old.dll"], delete);
        Assert.Contains("R\tapp/a b.dll", File.ReadAllText(path, Encoding.UTF8));
    }

    private class SyncProgress(List<(long, long)> reports) : IProgress<(long done, long total)>
    {
        public void Report((long done, long total) value) => reports.Add(value);
    }
}
