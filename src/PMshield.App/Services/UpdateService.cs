using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace PMshield.App.Services;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    Version CurrentVersion,
    Version? LatestVersion,
    string? ReleaseName,
    string? DownloadUrl,
    string? FileName,
    string? ErrorMessage = null);

/// <summary>Kiểm tra và tải bản cập nhật từ GitHub Releases (file .exe).</summary>
public sealed class UpdateService
{
    // TODO: Thay YOUR_GITHUB_USERNAME bằng tên tài khoản hoặc tổ chức GitHub của bạn.
    private const string GitHubOwner = "YOUR_GITHUB_USERNAME";
    private const string GitHubRepo = "PMshield";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PMshield", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static Version GetCurrentVersion()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        return v is null ? new Version(0, 5, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        var current = GetCurrentVersion();
        if (GitHubOwner == "YOUR_GITHUB_USERNAME")
        {
            return new UpdateCheckResult(false, current, null, null, null, null,
                "Chưa cấu hình tên tài khoản GitHub trong UpdateService.cs.");
        }

        try
        {
            var url = $"https://api.github.com/repos/{GitHubOwner}/{GitHubRepo}/releases/latest";
            using var response = await Http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(false, current, null, null, null, null,
                    $"Không thể kiểm tra cập nhật (HTTP {(int)response.StatusCode}).");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            var tagName = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? "" : "";
            var cleanTag = tagName.Trim().TrimStart('v', 'V');
            var dashIdx = cleanTag.IndexOf('-');
            if (dashIdx >= 0) cleanTag = cleanTag[..dashIdx];

            if (!Version.TryParse(cleanTag, out var latest))
            {
                return new UpdateCheckResult(false, current, null, null, null, null,
                    $"Không đọc được phiên bản từ release ({tagName}).");
            }

            var normalizedLatest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
            if (normalizedLatest <= current)
            {
                return new UpdateCheckResult(false, current, normalizedLatest, null, null, null);
            }

            string? downloadUrl = null;
            string? fileName = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? "" : "";
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        fileName = name;
                        downloadUrl = asset.TryGetProperty("browser_download_url", out var urlProp)
                            ? urlProp.GetString()
                            : null;
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(downloadUrl) || string.IsNullOrWhiteSpace(fileName))
            {
                return new UpdateCheckResult(false, current, normalizedLatest, null, null, null,
                    "Bản phát hành mới chưa đính kèm tệp .exe.");
            }

            var releaseName = root.TryGetProperty("name", out var relProp) ? relProp.GetString() : tagName;
            return new UpdateCheckResult(true, current, normalizedLatest, releaseName, downloadUrl, fileName);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new UpdateCheckResult(false, current, null, null, null, null,
                "Không thể kết nối tới GitHub để kiểm tra cập nhật.");
        }
    }

    public async Task<string> DownloadInstallerAsync(string downloadUrl, string fileName, CancellationToken ct = default)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "PMshield-Update");
        Directory.CreateDirectory(tempDir);
        var destPath = Path.Combine(tempDir, fileName);

        using var response = await Http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
        await input.CopyToAsync(output, ct);

        return destPath;
    }

    public static void LaunchInstallerAndExit(string installerPath)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            UseShellExecute = true,
        });
    }
}
