using System.Net.Http;
using System.Threading;

namespace NAPS2.Update.OpenScan;

public record OpenScanUpdate(string Version, string Notes, OpenScanManifest Manifest, UpdatePlan Plan,
    IReadOnlyList<ReleaseAsset> Zips, long DownloadBytes);

public interface IOpenScanUpdater
{
    /// <summary>True when an openscan-manifest.json sits in the install root (i.e. not a dev build).</summary>
    bool IsReleaseInstall { get; }

    string? InstalledVersion { get; }

    /// <summary>Returns the available update, or null if up to date / dev build / release incomplete.</summary>
    Task<OpenScanUpdate?> Check(CancellationToken ct);

    /// <summary>Downloads, verifies and stages the update into updates/staging and writes updates/pending.txt.</summary>
    Task Stage(OpenScanUpdate update, IProgress<(long done, long total)>? progress, CancellationToken ct);

    /// <summary>Marks the staged update to be applied by the launcher once the app exits.</summary>
    void ScheduleApplyOnExit();

    bool ApplyScheduled { get; }

    /// <summary>Starts "OpenScan.exe --apply-update &lt;pid&gt;". Called from DesktopController.Cleanup.</summary>
    void LaunchScheduledApply();
}

public class OpenScanUpdater : IOpenScanUpdater
{
    public const string DefaultRepo = "ZabianGaming/OpenScan";
    public const string ManifestAsset = OpenScanManifest.FileName;
    public const string FilesAsset = "openscan-files.zip";

    private readonly GitHubReleaseClient _client;
    private readonly string _installRoot;

    public OpenScanUpdater()
        : this(new GitHubReleaseClient(new HttpClient(),
                Environment.GetEnvironmentVariable("OPENSCAN_UPDATE_REPO") is { Length: > 0 } repo ? repo : DefaultRepo),
            Path.GetFullPath(Path.Combine(AssemblyHelper.EntryFolder, "..")))
    {
    }

    public OpenScanUpdater(GitHubReleaseClient client, string installRoot)
    {
        _client = client;
        _installRoot = installRoot;
    }

    public string InstallRoot => _installRoot;

    private string InstalledManifestPath => Path.Combine(_installRoot, OpenScanManifest.FileName);

    public bool IsReleaseInstall => File.Exists(InstalledManifestPath);

    public string? InstalledVersion => IsReleaseInstall ? LoadInstalled().Version : null;

    private OpenScanManifest LoadInstalled() => OpenScanManifest.Load(InstalledManifestPath);

    public async Task<OpenScanUpdate?> Check(CancellationToken ct)
    {
        if (!IsReleaseInstall) return null;
        var installed = LoadInstalled();

        var latest = await _client.GetLatest(ct);
        if (OpenScanManifest.ParseVersion(latest.Tag) <= installed.ParsedVersion) return null;
        var manifestAsset = latest.FindAsset(ManifestAsset);
        if (manifestAsset == null) return null;

        var manifest = OpenScanManifest.Parse(await _client.GetString(manifestAsset.DownloadUrl, ct));
        var plan = ManifestDiff.Compute(installed, manifest);

        var zips = new List<ReleaseAsset>();
        foreach (var tag in plan.ReleaseTags)
        {
            var release = string.Equals(tag, latest.Tag, StringComparison.OrdinalIgnoreCase)
                ? latest
                : await _client.GetByTag(tag, ct);
            zips.Add(release.FindAsset(FilesAsset) ??
                     throw new InvalidDataException($"Release {tag} has no {FilesAsset}"));
        }
        return new OpenScanUpdate(manifest.Version, latest.Notes, manifest, plan, zips, zips.Sum(z => z.Size));
    }

    public Task Stage(OpenScanUpdate update, IProgress<(long done, long total)>? progress, CancellationToken ct) =>
        throw new NotImplementedException();

    public void ScheduleApplyOnExit() => throw new NotImplementedException();

    public bool ApplyScheduled => false;

    public void LaunchScheduledApply() => throw new NotImplementedException();
}
