using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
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

    /// <summary>Undoes ScheduleApplyOnExit (e.g. the user cancelled closing) and discards the staged update.</summary>
    void CancelScheduledApply();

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

    private string UpdatesDir => Path.Combine(_installRoot, "updates");
    private string DownloadDir => Path.Combine(UpdatesDir, "download");
    private string StagingDir => Path.Combine(UpdatesDir, "staging");
    private string PendingPath => Path.Combine(_installRoot, PendingUpdateFile.RelativePath);

    public async Task Stage(OpenScanUpdate update, IProgress<(long done, long total)>? progress,
        CancellationToken ct)
    {
        CleanStaging();
        try
        {
            Directory.CreateDirectory(DownloadDir);
            Directory.CreateDirectory(StagingDir);
            var neededByRelease = update.Plan.Needed.ToLookup(f => f.Release, StringComparer.OrdinalIgnoreCase);
            long completed = 0;
            for (int i = 0; i < update.Plan.ReleaseTags.Count; i++)
            {
                var tag = update.Plan.ReleaseTags[i];
                var zipPath = Path.Combine(DownloadDir, SafeFileName(tag) + ".zip");
                long before = completed;
                await _client.DownloadTo(update.Zips[i].DownloadUrl, zipPath,
                    new InlineProgress(b => progress?.Report((before + b, update.DownloadBytes))), ct);
                completed += new FileInfo(zipPath).Length;
                ExtractNeeded(zipPath, neededByRelease[tag], ct);
            }

            File.WriteAllText(Path.Combine(StagingDir, OpenScanManifest.FileName), update.Manifest.ToJson());
            var replace = update.Plan.Needed.Select(f => f.Path).Append(OpenScanManifest.FileName);
            PendingUpdateFile.Write(PendingPath, replace, update.Plan.Removed.Select(CheckRelativePath));
            Directory.Delete(DownloadDir, true);
        }
        catch
        {
            CleanStaging();
            throw;
        }
    }

    private void ExtractNeeded(string zipPath, IEnumerable<ManifestFile> files, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            entries[entry.FullName.Replace('\\', '/')] = entry;
        }
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            if (!entries.TryGetValue(CheckRelativePath(file.Path), out var entry))
            {
                throw new InvalidDataException($"{file.Path} is missing from the {file.Release} update archive");
            }
            var dest = Path.Combine(StagingDir, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, true);
            if (!string.Equals(Sha256(dest), file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{file.Path} failed verification");
            }
        }
    }

    /// <summary>Rejects manifest paths that are absolute or climb out of the install folder.</summary>
    private static string CheckRelativePath(string path)
    {
        var parts = path.Split('/', '\\');
        if (path.Length == 0 || Path.IsPathRooted(path) || parts.Any(p => p is "" or "." or ".."))
        {
            throw new InvalidDataException($"Invalid update path: {path}");
        }
        return path;
    }

    private static string SafeFileName(string tag) =>
        string.Concat(tag.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    internal static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private void CleanStaging()
    {
        foreach (var dir in new[] { DownloadDir, StagingDir })
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        if (File.Exists(PendingPath)) File.Delete(PendingPath);
    }

    private class InlineProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    private bool _applyScheduled;

    public void ScheduleApplyOnExit() => _applyScheduled = File.Exists(PendingPath);

    // Re-checks the pending file so a later cancelled/failed re-stage never launches an empty apply.
    public bool ApplyScheduled => _applyScheduled && File.Exists(PendingPath);

    public void CancelScheduledApply()
    {
        _applyScheduled = false;
        CleanStaging();
    }

    public void LaunchScheduledApply()
    {
        var launcher = Path.Combine(_installRoot, "OpenScan.exe");
        try
        {
            Process.Start(new ProcessStartInfo(launcher, $"--apply-update {Environment.ProcessId}")
            {
                UseShellExecute = false
            });
        }
        catch (Exception ex)
        {
            // The staged files stay in place; the next update attempt re-stages them.
            Log.ErrorException("Could not start the OpenScan launcher to apply the update", ex);
        }
    }
}
