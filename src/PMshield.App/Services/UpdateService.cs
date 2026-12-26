using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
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
    private const string GitHubOwner = "phongnv150696";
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

            string? zipName = null;
            string? zipUrl = null;
            string? exeName = null;
            string? exeUrl = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? "" : "";
                    var assetUrl = asset.TryGetProperty("browser_download_url", out var urlProp)
                        ? urlProp.GetString()
                        : null;
                    if (string.IsNullOrWhiteSpace(assetUrl)) continue;

                    if (zipName is null && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        zipName = name;
                        zipUrl = assetUrl;
                    }
                    else if (exeName is null && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        exeName = name;
                        exeUrl = assetUrl;
                    }
                }
            }

            // Prefer the installer (.exe) when present so both installed and portable copies
            // upgrade into Program Files through the standard setup flow. Older releases
            // without an installer fall back to the portable ZIP below.
            var fileName = exeName ?? zipName;
            var downloadUrl = exeName is not null ? exeUrl : zipUrl;

            if (string.IsNullOrWhiteSpace(downloadUrl) || string.IsNullOrWhiteSpace(fileName))
            {
                return new UpdateCheckResult(false, current, normalizedLatest, null, null, null,
                    "Bản phát hành mới chưa đính kèm tệp cập nhật (.zip hoặc .exe).");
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

    public async Task<string> DownloadUpdateAsync(string downloadUrl, string fileName, CancellationToken ct = default)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "PMshield-Update");
        Directory.CreateDirectory(tempDir);
        var destPath = Path.Combine(tempDir, fileName);

        using (var response = await Http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();

            using var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await input.CopyToAsync(output, ct);
        }

        if (!fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            return destPath;
        }

        var extractDir = Path.Combine(tempDir, "extracted");
        if (Directory.Exists(extractDir))
        {
            Directory.Delete(extractDir, recursive: true);
        }

        ZipFile.ExtractToDirectory(destPath, extractDir, overwriteFiles: true);

        var exePath = Directory.GetFiles(extractDir, "PMshield.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (exePath is null)
        {
            throw new InvalidOperationException("Gói cập nhật không chứa PMshield.exe.");
        }

        return Path.GetDirectoryName(exePath)!;
    }

    /// <summary>
    /// Khởi chạy trình cập nhật: với .exe thì chạy trực tiếp, với thư mục đã giải nén thì
    /// dùng PowerShell chờ ứng dụng thoát rồi ghi đè file mới và mở lại PMshield.
    /// </summary>
    public static void LaunchUpdateAndExit(string updatePath)
    {
        if (updatePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            LaunchInstallerAndExit(updatePath);
            return;
        }

        if (!Directory.Exists(updatePath))
        {
            throw new DirectoryNotFoundException("Không tìm thấy thư mục cập nhật.");
        }

        var processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath))
        {
            processPath = Path.Combine(AppContext.BaseDirectory, "PMshield.exe");
        }

        var installDir = Path.GetDirectoryName(processPath) ?? AppContext.BaseDirectory;
        var scriptPath = Path.Combine(Path.GetDirectoryName(updatePath) ?? Path.GetTempPath(), "apply-update.ps1");

        const string script = """
            param(
                [int]$TargetPid,
                [string]$SourceDir,
                [string]$InstallDir
            )
            $ErrorActionPreference = 'Stop'
            try {
                $proc = Get-Process -Id $TargetPid -ErrorAction SilentlyContinue
                if ($proc) { $proc.WaitForExit(60000) | Out-Null }
                Start-Sleep -Milliseconds 1500
                Copy-Item -Path (Join-Path $SourceDir '*') -Destination $InstallDir -Recurse -Force
                Start-Process -FilePath (Join-Path $InstallDir 'PMshield.exe') -WorkingDirectory $InstallDir
            } catch {
                try { Start-Process -FilePath (Join-Path $InstallDir 'PMshield.exe') -WorkingDirectory $InstallDir } catch { }
            }
            """;

        File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var arguments =
            $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\" " +
            $"-TargetPid {Environment.ProcessId} -SourceDir \"{updatePath}\" -InstallDir \"{installDir}\"";
        Process.Start(new ProcessStartInfo("powershell.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        });
    }

    private static void LaunchInstallerAndExit(string installerPath)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            UseShellExecute = true,
            Verb = "runas",
        });
    }
}
