using NAPS2.Update.OpenScan;
using Newtonsoft.Json.Linq;
using RichardSzalay.MockHttp;

namespace NAPS2.Lib.Tests.Update.OpenScan;

internal static class OpenScanTestData
{
    public const string Repo = "test/OpenScan";
    public const string Api = "https://api.github.com/repos/test/OpenScan/releases";

    public static string Dl(string tag, string name) => $"https://dl.example.com/{tag}/{name}";

    public static OpenScanManifest Manifest(string version, params ManifestFile[] files) =>
        new(version, "win-x64", files);

    public static string ReleaseJson(string tag, string notes, params (string name, long size)[] assets) =>
        new JObject
        {
            ["tag_name"] = tag,
            ["body"] = notes,
            ["assets"] = new JArray(assets.Select(a => new JObject
            {
                ["name"] = a.name,
                ["size"] = a.size,
                ["browser_download_url"] = Dl(tag, a.name)
            }))
        }.ToString();

    public static string CreateInstallRoot(OpenScanManifest? installed)
    {
        var root = Path.Combine(Path.GetTempPath(), "openscan-test-" + Path.GetRandomFileName());
        Directory.CreateDirectory(root);
        if (installed != null)
        {
            File.WriteAllText(Path.Combine(root, OpenScanManifest.FileName), installed.ToJson());
        }
        return root;
    }

    public static OpenScanUpdater Updater(MockHttpMessageHandler mock, string root) =>
        new(new GitHubReleaseClient(mock.ToHttpClient(), Repo), root);
}
