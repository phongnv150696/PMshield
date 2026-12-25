using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using PMshield.App.Models;

namespace PMshield.App.Services;

public enum HistoryScope
{
    All,
    Wifi,
    Usb,
}

public sealed class HistoryBackendException : Exception
{
    public HistoryBackendException(string message) : base(message) { }
}

public sealed class HistoryScanResult
{
    [JsonPropertyName("wifi")] public List<WifiHistoryEntry>? Wifi { get; set; }
    [JsonPropertyName("wifiError")] public string? WifiError { get; set; }
    [JsonPropertyName("wifiHistoryUnavailable")] public bool WifiHistoryUnavailable { get; set; }
    [JsonPropertyName("usb")] public List<UsbHistoryEntry>? Usb { get; set; }
    [JsonPropertyName("usbError")] public string? UsbError { get; set; }
}

public sealed class HistoryCleanResult
{
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("message")] public string? Message { get; set; }
    [JsonPropertyName("wifiCleanup")] public WifiCleanupResult? WifiCleanup { get; set; }
    [JsonPropertyName("usbCleanup")] public UsbCleanupResult? UsbCleanup { get; set; }
}

public sealed class WifiCleanupResult
{
    [JsonPropertyName("removed")] public List<string>? Removed { get; set; }
    [JsonPropertyName("skipped")] public List<WifiSkippedItem>? Skipped { get; set; }
}

public sealed class WifiSkippedItem
{
    [JsonPropertyName("Id")] public string Id { get; set; } = "";
    [JsonPropertyName("Reason")] public string Reason { get; set; } = "";
    [JsonPropertyName("NeedsAdmin")] public bool NeedsAdmin { get; set; }
}

public sealed class UsbCleanupResult
{
    [JsonPropertyName("removed")] public List<string>? Removed { get; set; }
    [JsonPropertyName("skipped")] public List<UsbSkippedItem>? Skipped { get; set; }
}

public sealed class UsbSkippedItem
{
    [JsonPropertyName("InstanceID")] public string InstanceId { get; set; } = "";
    [JsonPropertyName("Reason")] public string Reason { get; set; } = "";
}

/// <summary>
/// Cầu nối sang bộ script WiFi/USB dùng chung với bản Electron (thư mục Backend cạnh exe).
/// Script đã được kiểm thử trong bản Electron; lớp này lo gọi tiến trình, đọc JSON, khóa theo phạm vi
/// và tự nâng quyền khi thao tác cần Administrator.
/// </summary>
public sealed class HistoryBackend
{
    private static readonly SemaphoreSlim WifiCleanLock = new(1, 1);
    private static readonly SemaphoreSlim UsbCleanLock = new(1, 1);
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    // Ghi options.json giống JSON.stringify của Electron: giữ nguyên ký tự tiếng Việt.
    private static readonly JsonSerializerOptions OptionJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _backendDirectory;

    public HistoryBackend() : this(Path.Combine(AppContext.BaseDirectory, "Backend"))
    {
    }

    internal HistoryBackend(string backendDirectory)
    {
        _backendDirectory = backendDirectory;
    }

    private string CleanerScript => Path.Combine(_backendDirectory, "cleaner.ps1");

    private static string PowerShellPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System),
        "WindowsPowerShell", "v1.0", "powershell.exe");

    public Task<HistoryScanResult> ScanAsync(HistoryScope scope, CancellationToken cancellationToken = default) =>
        ScanAsync(scope, TimeSpan.FromSeconds(120), cancellationToken);

    public async Task<HistoryScanResult> ScanAsync(
        HistoryScope scope, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        EnsureBackendFiles();
        string scanScope = scope switch
        {
            HistoryScope.Wifi => "Wifi",
            HistoryScope.Usb => "Usb",
            _ => "All",
        };

        var args = new[]
        {
            "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", CleanerScript,
            "-Action", "Scan", "-ScanScope", scanScope,
        };

        var result = await RunPowerShellJsonAsync<HistoryScanResult>(args, timeout, cancellationToken);
        return result ?? throw new HistoryBackendException("Không nhận được dữ liệu quét từ Windows.");
    }

    public Task<HistoryCleanResult> CleanWifiAsync(
        IReadOnlyCollection<string> ids, bool elevateWifi = false, CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0) return Task.FromResult(new HistoryCleanResult());

        bool needsAdmin = elevateWifi || ids.Any(id => id.StartsWith("history:", StringComparison.OrdinalIgnoreCase));
        var options = new Dictionary<string, object?>
        {
            ["wifiIds"] = ids.ToArray(),
            ["scheduledWifi"] = false,
        };

        return CleanWithLockAsync(WifiCleanLock, options, needsAdmin, cancellationToken);
    }

    public Task<HistoryCleanResult> CleanUsbAsync(
        IReadOnlyCollection<string> instanceIds, CancellationToken cancellationToken = default)
    {
        if (instanceIds.Count == 0) return Task.FromResult(new HistoryCleanResult());

        var options = new Dictionary<string, object?>
        {
            ["usbInstanceIds"] = instanceIds.ToArray(),
        };

        // pnputil /remove-device luôn cần quyền quản trị.
        return CleanWithLockAsync(UsbCleanLock, options, needsAdmin: true, cancellationToken);
    }

    /// <summary>
    /// Xóa theo lịch: không bao giờ hiện UAC. Nếu thiếu quyền quản trị hoặc lịch đã thay đổi
    /// trong lúc chờ thì trả về kết quả lỗi để lịch dừng lại thay vì nâng quyền.
    /// </summary>
    public Task<HistoryCleanResult> CleanScheduledAsync(
        HistoryScope scope,
        IReadOnlyCollection<string> ids,
        Func<Task<bool>> stillEnabled,
        CancellationToken cancellationToken = default)
    {
        if (scope is not (HistoryScope.Wifi or HistoryScope.Usb))
        {
            throw new ArgumentOutOfRangeException(nameof(scope));
        }
        if (ids.Count == 0) return Task.FromResult(new HistoryCleanResult());

        bool isWifi = scope == HistoryScope.Wifi;
        var options = new Dictionary<string, object?>
        {
            ["scheduledWifi"] = true,
        };
        if (isWifi)
        {
            options["wifiIds"] = ids.ToArray();
        }
        else
        {
            options["usbInstanceIds"] = ids.ToArray();
        }

        bool needsAdmin = !isWifi ||
            ids.Any(id => id.StartsWith("history:", StringComparison.OrdinalIgnoreCase));
        return CleanScheduledCoreAsync(
            isWifi ? WifiCleanLock : UsbCleanLock, options, needsAdmin, stillEnabled, cancellationToken);
    }

    private async Task<HistoryCleanResult> CleanScheduledCoreAsync(
        SemaphoreSlim gate,
        Dictionary<string, object?> options,
        bool needsAdmin,
        Func<Task<bool>> stillEnabled,
        CancellationToken cancellationToken)
    {
        EnsureBackendFiles();
        if (!await gate.WaitAsync(0, cancellationToken))
        {
            return ErrorResult("PMshield đang xóa lịch sử. Hãy thử lại sau.");
        }

        try
        {
            DirectoryInfo tempDir = Directory.CreateTempSubdirectory("PMshield-options-");
            try
            {
                string optionsPath = Path.Combine(tempDir.FullName, "options.json");
                await File.WriteAllTextAsync(optionsPath, JsonSerializer.Serialize(options, OptionJsonOptions), Utf8NoBom, cancellationToken);

                if ((needsAdmin && !IsAdministrator()) || !await stillEnabled())
                {
                    return ErrorResult("Lịch tự động đã thay đổi hoặc thiếu quyền quản trị.");
                }

                var args = new[]
                {
                    "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", CleanerScript,
                    "-Action", "Clean", "-OptionsJson", optionsPath,
                };
                var result = await RunPowerShellJsonAsync<HistoryCleanResult>(
                    args, TimeSpan.FromSeconds(120), cancellationToken);
                return result ?? ErrorResult("Windows chưa trả về kết quả xóa.");
            }
            finally
            {
                try { tempDir.Delete(recursive: true); } catch { }
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<HistoryCleanResult> CleanWithLockAsync(
        SemaphoreSlim gate,
        Dictionary<string, object?> options,
        bool needsAdmin,
        CancellationToken cancellationToken)
    {
        EnsureBackendFiles();
        if (!await gate.WaitAsync(0, cancellationToken))
        {
            throw new HistoryBackendException("PMshield đang xóa lịch sử. Hãy thử lại sau.");
        }

        try
        {
            DirectoryInfo tempDir = Directory.CreateTempSubdirectory("PMshield-options-");
            try
            {
                string optionsPath = Path.Combine(tempDir.FullName, "options.json");
                await File.WriteAllTextAsync(optionsPath, JsonSerializer.Serialize(options, OptionJsonOptions), Utf8NoBom, cancellationToken);

                if (needsAdmin && !IsAdministrator())
                {
                    return await RunElevatedCleanAsync(optionsPath, tempDir.FullName, cancellationToken);
                }

                var args = new[]
                {
                    "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", CleanerScript,
                    "-Action", "Clean", "-OptionsJson", optionsPath,
                };
                var result = await RunPowerShellJsonAsync<HistoryCleanResult>(
                    args, TimeSpan.FromSeconds(120), cancellationToken);
                return result ?? ErrorResult("Windows chưa trả về kết quả xóa.");
            }
            finally
            {
                try { tempDir.Delete(recursive: true); } catch { }
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<HistoryCleanResult> RunElevatedCleanAsync(
        string optionsPath, string tempDirectory, CancellationToken cancellationToken)
    {
        string resultPath = Path.Combine(tempDirectory, "result.json");
        string arguments = "-NoProfile -ExecutionPolicy Bypass -File " + QuoteArgument(CleanerScript) +
                           " -Action Clean -OptionsJson " + QuoteArgument(optionsPath) +
                           " -ResultJson " + QuoteArgument(resultPath);

        var startInfo = new ProcessStartInfo
        {
            FileName = PowerShellPath,
            Arguments = arguments,
            WorkingDirectory = _backendDirectory,
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return ErrorResult("Không thể mở tiến trình quản trị.");
            }

            await process.WaitForExitAsync(cancellationToken);
            if (!File.Exists(resultPath))
            {
                return ErrorResult("Windows chưa trả về kết quả xóa.");
            }

            string json = await File.ReadAllTextAsync(resultPath, Encoding.UTF8, cancellationToken);
            return JsonSerializer.Deserialize<HistoryCleanResult>(json, JsonOptions)
                   ?? ErrorResult("Windows chưa trả về kết quả xóa.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return ErrorResult("Không thể hoàn tất thao tác với quyền Administrator (có thể đã hủy yêu cầu UAC).");
        }
        catch (Win32Exception ex)
        {
            return ErrorResult("Không thể yêu cầu quyền Administrator: " + ex.Message);
        }
        catch (JsonException)
        {
            return ErrorResult("Windows chưa trả về kết quả xóa hợp lệ.");
        }
    }

    private async Task<T?> RunPowerShellJsonAsync<T>(
        IEnumerable<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = PowerShellPath,
            WorkingDirectory = _backendDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new HistoryBackendException("Không thể chạy thành phần xử lý WiFi/USB.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();

        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        try
        {
            await process.WaitForExitAsync(linkedCts.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            if (cancellationToken.IsCancellationRequested) throw;
            throw new HistoryBackendException("Windows phản hồi quá lâu. Hãy thử lại.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new HistoryBackendException(BuildError(stderr, stdout, process.ExitCode));
        }

        string json = ExtractJson(stdout);
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch (JsonException)
        {
            throw new HistoryBackendException("Dữ liệu Windows trả về không hợp lệ. Hãy thử lại.");
        }
    }

    private void EnsureBackendFiles()
    {
        string[] required = { "cleaner.ps1", "wifi-history.ps1", "wifi-native.cs", "usb-history.ps1" };
        if (required.Any(name => !File.Exists(Path.Combine(_backendDirectory, name))))
        {
            throw new HistoryBackendException("Thiếu tệp xử lý WiFi/USB. Hãy cài đặt lại PMshield.");
        }
    }

    private static string ExtractJson(string output)
    {
        string trimmed = output.Trim();
        if (trimmed.StartsWith('{') && trimmed.EndsWith('}')) return trimmed;

        int start = output.IndexOf('{');
        int end = output.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            throw new HistoryBackendException("Windows không trả về dữ liệu hợp lệ.");
        }
        return output[start..(end + 1)];
    }

    private static string BuildError(string stderr, string stdout, int exitCode)
    {
        string detail = string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : stderr.Trim();
        if (detail.Length > 600) detail = detail[..600] + "…";
        return string.IsNullOrWhiteSpace(detail)
            ? $"Windows xử lý thất bại (mã {exitCode})."
            : $"Windows xử lý thất bại (mã {exitCode}): {detail}";
    }

    private static string QuoteArgument(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static HistoryCleanResult ErrorResult(string message) => new()
    {
        Status = "Error",
        Message = message,
    };
}
