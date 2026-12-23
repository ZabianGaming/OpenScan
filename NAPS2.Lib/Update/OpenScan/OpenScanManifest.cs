using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace NAPS2.Update.OpenScan;

/// <summary>
/// One file in an OpenScan release. Path is relative to the install root with '/' separators, Sha256 is lowercase
/// hex, and Release names the release whose openscan-files.zip holds this exact file.
/// </summary>
public record ManifestFile(string Path, string Sha256, long Size, string Release);

/// <summary>
/// The complete file list of one OpenScan version (the openscan-manifest.json release asset).
/// </summary>
public record OpenScanManifest(string Version, string Rid, IReadOnlyList<ManifestFile> Files)
{
    public const string FileName = "openscan-manifest.json";

    private static readonly JsonSerializerSettings Settings = new()
    {
        ContractResolver = new CamelCasePropertyNamesContractResolver(),
        Formatting = Formatting.Indented
    };

    [JsonIgnore]
    public Version ParsedVersion => ParseVersion(Version);

    public static Version ParseVersion(string version) => System.Version.Parse(version.TrimStart('v', 'V'));

    public static OpenScanManifest Parse(string json)
    {
        var manifest = JsonConvert.DeserializeObject<OpenScanManifest>(json, Settings);
        if (manifest?.Version == null || manifest.Files == null)
        {
            throw new InvalidDataException("Invalid OpenScan manifest");
        }
        return manifest;
    }

    public static OpenScanManifest Load(string path) => Parse(File.ReadAllText(path));

    public string ToJson() => JsonConvert.SerializeObject(this, Settings);
}

/// <summary>
/// What an install needs to reach a newer version: files to fetch, paths to delete, and the releases to download.
/// </summary>
public record UpdatePlan(IReadOnlyList<ManifestFile> Needed, IReadOnlyList<string> Removed,
    IReadOnlyList<string> ReleaseTags);

public static class ManifestDiff
{
    public static UpdatePlan Compute(OpenScanManifest installed, OpenScanManifest latest)
    {
        var installedByPath = new Dictionary<string, ManifestFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in installed.Files)
        {
            installedByPath[file.Path] = file;
        }
        var latestPaths = new HashSet<string>(latest.Files.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);

        var needed = latest.Files
            .Where(f => !installedByPath.TryGetValue(f.Path, out var old) ||
                        !string.Equals(old.Sha256, f.Sha256, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var removed = installed.Files.Select(f => f.Path).Where(p => !latestPaths.Contains(p)).ToList();
        var tags = needed.Select(f => f.Release).Distinct().ToList();
        return new UpdatePlan(needed, removed, tags);
    }
}
