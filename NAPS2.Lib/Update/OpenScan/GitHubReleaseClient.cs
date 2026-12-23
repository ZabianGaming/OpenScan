using System.Net.Http;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace NAPS2.Update.OpenScan;

public record ReleaseAsset(string Name, string DownloadUrl, long Size);

public record GitHubRelease(string Tag, string Notes, IReadOnlyList<ReleaseAsset> Assets)
{
    public ReleaseAsset? FindAsset(string name) =>
        Assets.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Reads OpenScan releases from the GitHub REST API (unauthenticated; the repo is public).
/// </summary>
public class GitHubReleaseClient
{
    public const string UserAgent = "OpenScan-Updater";

    private readonly HttpClient _http;
    private readonly string _repo;

    public GitHubReleaseClient(HttpClient http, string repo)
    {
        _http = http;
        _repo = repo;
    }

    public Task<GitHubRelease> GetLatest(CancellationToken ct) =>
        GetRelease($"https://api.github.com/repos/{_repo}/releases/latest", ct);

    public Task<GitHubRelease> GetByTag(string tag, CancellationToken ct) =>
        GetRelease($"https://api.github.com/repos/{_repo}/releases/tags/{Uri.EscapeDataString(tag)}", ct);

    public async Task<string> GetString(string url, CancellationToken ct)
    {
        using var response = await Send(url, HttpCompletionOption.ResponseContentRead, ct);
        return await response.Content.ReadAsStringAsync(ct);
    }

    public async Task DownloadTo(string url, string path, IProgress<long>? bytes, CancellationToken ct)
    {
        using var response = await Send(url, HttpCompletionOption.ResponseHeadersRead, ct);
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var dest = File.Create(path);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            await dest.WriteAsync(buffer.AsMemory(0, read), ct);
            total += read;
            bytes?.Report(total);
        }
    }

    private async Task<GitHubRelease> GetRelease(string url, CancellationToken ct)
    {
        var json = JObject.Parse(await GetString(url, ct));
        var assets = (json["assets"] as JArray ?? [])
            .Select(a => new ReleaseAsset(
                a.Value<string>("name") ?? "",
                a.Value<string>("browser_download_url") ?? "",
                a.Value<long?>("size") ?? 0))
            .ToList();
        return new GitHubRelease(json.Value<string>("tag_name") ?? throw new InvalidDataException("Release has no tag"),
            json.Value<string>("body") ?? "", assets);
    }

    private async Task<HttpResponseMessage> Send(string url, HttpCompletionOption option, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        var response = await _http.SendAsync(request, option, ct);
        if (!response.IsSuccessStatusCode)
        {
            var status = response.StatusCode;
            response.Dispose();
            throw new HttpRequestException($"GET {url} returned {(int) status}", null, status);
        }
        return response;
    }
}
