using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using NpsPilot.Infrastructure;

namespace NpsPilot.Services;

public sealed class CoreUpdateInfo
{
    public string Tag { get; init; } = "";
    public string Name { get; init; } = "";
    public string PublishedAt { get; init; } = "";
    public string Notes { get; init; } = "";
    public string AssetUrl { get; init; } = "";
    public long AssetSize { get; init; }
    public bool IsNewer { get; init; }
}

public sealed class AppUpdateInfo
{
    public string Version { get; init; } = "";
    public string PublishedAt { get; init; } = "";
    public string Notes { get; init; } = "";
    public string DownloadUrl { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public string Source { get; init; } = "";
    public bool SourceConfigured { get; init; }
    public bool IsNewer { get; init; }
}

public sealed class UpdateService
{
    private readonly HttpClient _http;

    public UpdateService()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("NpsPilot/1.2");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static bool IsNewer(string candidate, string current)
        => CompareVersions(candidate, current) > 0;

    public static int CompareVersions(string left, string right)
    {
        static string Clean(string value)
        {
            value = (value ?? "").Trim().TrimStart('v', 'V');
            var suffix = value.IndexOfAny(new[] { '-', '+' });
            return suffix >= 0 ? value[..suffix] : value;
        }

        if (!Version.TryParse(Clean(left), out var a)) return 0;
        if (!Version.TryParse(Clean(right), out var b)) return 0;
        return a.CompareTo(b);
    }

    // ───────────────────────── nps core ─────────────────────────

    public async Task<CoreUpdateInfo> CheckCoreAsync(string currentCoreVersion, string? targetVersion = null,
        CancellationToken ct = default)
    {
        JsonDocument doc;
        if (!string.IsNullOrWhiteSpace(targetVersion))
        {
            doc = await FindReleaseAsync(targetVersion, ct).ConfigureAwait(false);
        }
        else
        {
            var response = await _http.GetAsync(AppInfo.LatestReleaseApi, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                response.Dispose();
                throw new InvalidOperationException($"GitHub 返回 HTTP {(int)response.StatusCode}，暂时无法检查核心更新。");
            }
            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            response.Dispose();
            doc = JsonDocument.Parse(json);
        }

        using (doc)
        {
            return BuildCoreInfo(doc.RootElement,
                string.IsNullOrWhiteSpace(currentCoreVersion) ? AppInfo.CoreVersion : currentCoreVersion);
        }
    }

    private async Task<JsonDocument> FindReleaseAsync(string targetVersion, CancellationToken ct)
    {
        var wanted = NormalizeVersion(targetVersion);
        foreach (var tag in new[] { "v" + wanted, wanted })
        {
            var url = $"https://api.github.com/repos/djylb/nps/releases/tags/{Uri.EscapeDataString(tag)}";
            var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                response.Dispose();
                continue;
            }
            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            response.Dispose();
            var doc = JsonDocument.Parse(json);
            if (string.Equals(NormalizeVersion(Text(doc.RootElement, "tag_name")), wanted,
                    StringComparison.OrdinalIgnoreCase))
                return doc;
            doc.Dispose();
        }

        // Some releases have a prefixed or nonstandard tag; find the version in the list.
        var listResponse = await _http.GetAsync(
            "https://api.github.com/repos/djylb/nps/releases?per_page=100", ct).ConfigureAwait(false);
        if (!listResponse.IsSuccessStatusCode)
        {
            listResponse.Dispose();
            throw new InvalidOperationException("无法读取 nps 核心发布列表。");
        }
        var listJson = await listResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        listResponse.Dispose();
        using var list = JsonDocument.Parse(listJson);
        if (list.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var release in list.RootElement.EnumerateArray())
            {
                if (!string.Equals(NormalizeVersion(Text(release, "tag_name")), wanted,
                        StringComparison.OrdinalIgnoreCase)) continue;
                return JsonDocument.Parse(release.GetRawText());
            }
        }
        throw new InvalidOperationException($"服务端版本 v{wanted} 没有找到对应的核心发布包，暂不推荐更新。");
    }

    private static CoreUpdateInfo BuildCoreInfo(JsonElement root, string currentCoreVersion)
    {
        var tag = Text(root, "tag_name");
        var name = Text(root, "name", tag);
        var published = Text(root, "published_at");
        var notes = Text(root, "body");

        string assetUrl = "";
        long assetSize = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var assetName = Text(asset, "name");
                if (assetName == "windows_amd64_client.tar.gz")
                {
                    assetUrl = Text(asset, "browser_download_url");
                    assetSize = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out var size) ? size : 0;
                    break;
                }
            }
        }

        return new CoreUpdateInfo
        {
            Tag = tag,
            Name = name,
            PublishedAt = published,
            Notes = notes,
            AssetUrl = assetUrl,
            AssetSize = assetSize,
            IsNewer = IsNewer(tag, currentCoreVersion)
        };
    }

    private static string NormalizeVersion(string value)
    {
        value = (value ?? "").Trim().TrimStart('v', 'V');
        var suffix = value.IndexOfAny(new[] { '-', '+' });
        return suffix >= 0 ? value[..suffix] : value;
    }

    private static string Text(JsonElement root, string name, string fallback = "")
        => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) &&
           value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    public async Task DownloadCoreAsync(CoreUpdateInfo info, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.AssetUrl))
            throw new InvalidOperationException("该版本没有 Windows 客户端核心包。");

        var tempDir = Path.Combine(Path.GetTempPath(), "NpsPilotCoreUpdate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var archive = Path.Combine(tempDir, "npc.tar.gz");
        try
        {
            await DownloadFileAsync(info.AssetUrl, archive, info.AssetSize, progress, ct).ConfigureAwait(false);

            Directory.CreateDirectory(AppPaths.CoreDirectory);
            var target = AppPaths.BundledNpc;
            var staging = target + ".new";
            var found = false;
            await using (var file = File.OpenRead(archive))
            await using (var gzip = new GZipStream(file, CompressionMode.Decompress))
            using (var reader = new TarReader(gzip))
            {
                while (await reader.GetNextEntryAsync(cancellationToken: ct).ConfigureAwait(false) is { } entry)
                {
                    if (!entry.Name.EndsWith("npc.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    if (entry.DataStream is null) continue;
                    await using var output = File.Create(staging);
                    await entry.DataStream.CopyToAsync(output, ct).ConfigureAwait(false);
                    found = true;
                    break;
                }
            }

            if (!found) throw new InvalidOperationException("更新包中未找到 npc.exe。");
            File.Move(staging, target, true);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    // ───────────────────────── NPS Pilot shell ─────────────────────────

    public async Task<AppUpdateInfo> CheckAppAsync(string configuredSource, CancellationToken ct = default)
    {
        var source = (configuredSource ?? "").Trim();
        string? json = null;
        var description = source;
        var remote = Uri.TryCreate(source, UriKind.Absolute, out var uri) &&
                     (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        var local = "";

        if (remote)
        {
            using var response = await _http.GetAsync(uri!, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"更新源返回 HTTP {(int)response.StatusCode}。");
            json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        else
        {
            local = string.IsNullOrWhiteSpace(source)
                ? Path.Combine(AppContext.BaseDirectory, "update.json")
                : source;
            description = local;
            if (File.Exists(local))
                json = await File.ReadAllTextAsync(local, ct).ConfigureAwait(false);
        }

        if (json is null)
        {
            return new AppUpdateInfo
            {
                Source = description,
                SourceConfigured = false,
                IsNewer = false
            };
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var version = GetString(root, "version");
        var notes = GetString(root, "notes");
        var published = GetString(root, "published_at");
        var downloadUrl = GetString(root, "download_url");
        var sha = GetString(root, "sha256");

        if (!string.IsNullOrWhiteSpace(downloadUrl) && !Uri.TryCreate(downloadUrl, UriKind.Absolute, out _))
        {
            if (remote && uri is not null)
                downloadUrl = new Uri(uri, downloadUrl).ToString();
            else if (File.Exists(local))
                downloadUrl = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(local)!, downloadUrl));
        }

        return new AppUpdateInfo
        {
            Version = version,
            Notes = notes,
            PublishedAt = published,
            DownloadUrl = downloadUrl,
            Sha256 = sha,
            Source = description,
            SourceConfigured = true,
            IsNewer = IsNewer(version, AppInfo.Version)
        };
    }

    public async Task<string> DownloadAppInstallerAsync(AppUpdateInfo info, IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.DownloadUrl))
            throw new InvalidOperationException("更新清单没有提供安装包下载地址。");

        var target = Path.Combine(Path.GetTempPath(), $"NpsPilot-Setup-{info.Version}.exe");
        if (File.Exists(info.DownloadUrl))
        {
            File.Copy(info.DownloadUrl, target, true);
            return target;
        }

        await DownloadFileAsync(info.DownloadUrl, target, 0, progress, ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(info.Sha256))
        {
            await using var stream = File.OpenRead(target);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
            if (!string.Equals(hash, info.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(target); } catch { }
                throw new InvalidOperationException("安装包 SHA-256 校验失败，已停止更新。");
            }
        }
        return target;
    }

    private async Task DownloadFileAsync(string url, string target, long knownSize, IProgress<double>? progress,
        CancellationToken ct)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? knownSize;
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = File.Create(target);
        var buffer = new byte[81920];
        long copied = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            copied += read;
            if (total > 0) progress?.Report(Math.Clamp(copied * 100.0 / total, 0, 100));
        }
    }

    private static string GetString(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    public void Dispose() => _http.Dispose();
}
