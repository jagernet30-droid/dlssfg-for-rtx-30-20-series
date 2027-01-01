using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using DlssfgFor3020Series.Models;

namespace DlssfgFor3020Series.Services;

public class ToolVaultService
{
    public const string Sm86Repo = "sdli1995/dlssg_for_sm86";
    public const string OptiNightlyRepo = "optiscaler/OptiScaler-nightly";
    public const string OptiStableRepo = "optiscaler/OptiScaler";

    private readonly HttpClient _http;
    public string VaultDir { get; }
    public string TrackerPath => Path.Combine(VaultDir, "tracker.json");

    public ToolVaultService()
    {
        VaultDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DlssfgFor3020Series");
        Directory.CreateDirectory(VaultDir);

        _http = new HttpClient();
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DlssfgFor3020Series", "0.1"));
        _http.Timeout = TimeSpan.FromMinutes(3);
    }

    public TrackerState LoadTracker()
    {
        if (!File.Exists(TrackerPath))
            return new TrackerState();

        try
        {
            var json = File.ReadAllText(TrackerPath);
            var state = JsonSerializer.Deserialize<TrackerState>(json) ?? new TrackerState();
            // Ensure case-insensitive dictionary
            state.Games = new Dictionary<string, TrackedGame>(state.Games, StringComparer.OrdinalIgnoreCase);
            return state;
        }
        catch
        {
            return new TrackerState();
        }
    }

    public void SaveTracker(TrackerState state)
    {
        Directory.CreateDirectory(VaultDir);
        var json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(TrackerPath, json);
    }

    public async Task<(RemoteReleaseCheck Opti, RemoteReleaseCheck Sm86)> CheckLatestReleasesAsync(
        TrackerState state, bool useNightly = true, CancellationToken ct = default)
    {
        var optiRepo = useNightly ? OptiNightlyRepo : OptiStableRepo;
        var cachedOpti = useNightly ? state.OptiNightly : state.OptiStable;

        var optiTask = CheckGitHubReleaseAsync(optiRepo, ".7z", cachedOpti, ct);
        var sm86Task = CheckGitHubReleaseAsync(Sm86Repo, ".zip", state.Sm86, ct);

        await Task.WhenAll(optiTask, sm86Task);
        return (optiTask.Result, sm86Task.Result);
    }

    private async Task<RemoteReleaseCheck> CheckGitHubReleaseAsync(
        string repo, string assetExt, ToolReleaseInfo? cached, CancellationToken ct)
    {
        var url = $"https://api.github.com/repos/{repo}/releases?per_page=5";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrEmpty(cached?.ETag))
            req.Headers.TryAddWithoutValidation("If-None-Match", cached.ETag);

        using var resp = await _http.SendAsync(req, ct);

        if (resp.StatusCode == HttpStatusCode.NotModified && cached != null)
        {
            var exists = File.Exists(Path.Combine(VaultDir, cached.FileName));
            return new RemoteReleaseCheck
            {
                Tag = cached.Tag,
                FileName = cached.FileName,
                DownloadUrl = cached.DownloadUrl,
                ETag = cached.ETag,
                IsDownloaded = exists,
                UpdateAvailable = !exists
            };
        }

        resp.EnsureSuccessStatusCode();
        var etag = resp.Headers.ETag?.Tag ?? "";
        using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        foreach (var rel in doc.RootElement.EnumerateArray())
        {
            if (!rel.TryGetProperty("assets", out var assets)) continue;
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (!name.EndsWith(assetExt, StringComparison.OrdinalIgnoreCase)) continue;

                var tag = rel.GetProperty("tag_name").GetString() ?? "";
                var dlUrl = asset.GetProperty("browser_download_url").GetString() ?? "";
                var localPath = Path.Combine(VaultDir, name);
                var isDownloaded = cached != null && cached.Tag == tag && File.Exists(localPath);

                return new RemoteReleaseCheck
                {
                    Tag = tag,
                    FileName = name,
                    DownloadUrl = dlUrl,
                    ETag = etag,
                    IsDownloaded = isDownloaded,
                    UpdateAvailable = !isDownloaded
                };
            }
        }

        throw new InvalidOperationException($"No {assetExt} release asset found for {repo}.");
    }

    public async Task DownloadToolAsync(
        RemoteReleaseCheck release,
        ToolReleaseInfo? previousCached,
        Action<ToolReleaseInfo> assignToState,
        TrackerState state,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (release.IsDownloaded && File.Exists(Path.Combine(VaultDir, release.FileName)))
            return;

        // Remove only the previous cached archive for this specific channel/tool
        if (previousCached != null &&
            !string.IsNullOrEmpty(previousCached.FileName) &&
            !string.Equals(previousCached.FileName, release.FileName, StringComparison.OrdinalIgnoreCase))
        {
            var oldPath = Path.Combine(VaultDir, previousCached.FileName);
            try { if (File.Exists(oldPath)) File.Delete(oldPath); } catch { }
        }

        var targetPath = Path.Combine(VaultDir, release.FileName);
        var tmpPath = targetPath + ".part";

        progress?.Report($"Downloading {release.FileName}…");
        using (var resp = await _http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(tmpPath);
            await src.CopyToAsync(dst, ct);
        }

        if (File.Exists(targetPath)) File.Delete(targetPath);
        File.Move(tmpPath, targetPath);

        assignToState(new ToolReleaseInfo
        {
            Tag = release.Tag,
            FileName = release.FileName,
            DownloadUrl = release.DownloadUrl,
            ETag = release.ETag
        });

        release.IsDownloaded = true;
        release.UpdateAvailable = false;
        SaveTracker(state);
    }

    public string GetToolPath(ToolReleaseInfo? info)
    {
        if (info == null || string.IsNullOrEmpty(info.FileName)) return "";
        return Path.Combine(VaultDir, info.FileName);
    }
}
