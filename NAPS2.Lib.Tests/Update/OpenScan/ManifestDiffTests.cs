using NAPS2.Update.OpenScan;
using Xunit;

namespace NAPS2.Lib.Tests.Update.OpenScan;

public class ManifestDiffTests
{
    private static ManifestFile F(string path, string sha, string release = "v1.0.0", long size = 10) =>
        new(path, sha, size, release);

    private static OpenScanManifest M(string version, params ManifestFile[] files) => new(version, "win-x64", files);

    [Fact]
    public void Compute_ChangedHash_IsNeeded()
    {
        var plan = ManifestDiff.Compute(M("1.0.0", F("app/a.dll", "aa")), M("1.1.0", F("app/a.dll", "bb", "v1.1.0")));

        Assert.Equal(["app/a.dll"], plan.Needed.Select(f => f.Path));
        Assert.Empty(plan.Removed);
    }

    [Fact]
    public void Compute_NewPath_IsNeeded()
    {
        var plan = ManifestDiff.Compute(M("1.0.0"), M("1.1.0", F("app/new.dll", "cc", "v1.1.0")));

        Assert.Equal(["app/new.dll"], plan.Needed.Select(f => f.Path));
    }

    [Fact]
    public void Compute_SameHash_NotNeeded()
    {
        var plan = ManifestDiff.Compute(M("1.0.0", F("app/a.dll", "aa")), M("1.1.0", F("app/a.dll", "aa")));

        Assert.Empty(plan.Needed);
        Assert.Empty(plan.ReleaseTags);
    }

    [Fact]
    public void Compute_MissingInLatest_IsRemoved()
    {
        var plan = ManifestDiff.Compute(M("1.0.0", F("app/a.dll", "aa"), F("app/old.dll", "dd")),
            M("1.1.0", F("app/a.dll", "aa")));

        Assert.Equal(["app/old.dll"], plan.Removed);
    }

    [Fact]
    public void Compute_PathCaseDiffers_TreatedSame()
    {
        var plan = ManifestDiff.Compute(M("1.0.0", F("app/A.dll", "aa")), M("1.1.0", F("app/a.dll", "aa")));

        Assert.Empty(plan.Needed);
        Assert.Empty(plan.Removed);
    }

    [Fact]
    public void Compute_TagsDistinct()
    {
        var plan = ManifestDiff.Compute(M("1.0.0"),
            M("1.2.0", F("a", "1", "v1.1.0"), F("b", "2", "v1.2.0"), F("c", "3", "v1.1.0")));

        Assert.Equal(["v1.1.0", "v1.2.0"], plan.ReleaseTags);
    }

    [Fact]
    public void Parse_RoundTrips()
    {
        var m = M("1.3.0", F("app/NAPS2.Lib.dll", "abc123", "v1.3.0", 1234567), F("OpenScan.exe", "def", "v1.1.0", 5));

        var parsed = OpenScanManifest.Parse(m.ToJson());

        Assert.Equal(m.Version, parsed.Version);
        Assert.Equal(m.Rid, parsed.Rid);
        Assert.Equal(m.Files, parsed.Files);
        Assert.Contains("\"sha256\"", m.ToJson());
    }

    [Fact]
    public void ParsedVersion_StripsV()
    {
        Assert.Equal(new Version(1, 3, 0), M("v1.3.0").ParsedVersion);
        Assert.Equal(new Version(1, 3, 0), M("1.3.0").ParsedVersion);
    }
}
