using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PMshield.App.Models;

namespace PMshield.App.Services;

public sealed class ScheduleFormatException : Exception
{
    public ScheduleFormatException(string message) : base(message) { }
}

public sealed class HistoryScheduleUpdatedEventArgs : EventArgs
{
    public HistoryScheduleUpdatedEventArgs(string scope, HistoryScheduleStatus state, HistoryScanResult? inventory)
    {
        Scope = scope;
        State = state;
        Inventory = inventory;
    }

    public string Scope { get; }
    public HistoryScheduleStatus State { get; }
    public HistoryScanResult? Inventory { get; }
    internal IReadOnlyList<ActivityEntry>? Activity { get; init; }
}

/// <summary>
/// Lên lịch quét/xóa WiFi, USB và hoạt động. Lịch theo giờ của WiFi/USB giữ định dạng Electron:
/// cùng thư mục %APPDATA%\wifi-usb-eraser\history-schedules và cùng định dạng tệp
/// (wifi-schedule.json, wifi-last-run.json, wifi-run-YYYY-M-D, ...).
/// Lịch đăng nhập chạy riêng qua Windows Task Scheduler.
/// </summary>
public sealed class HistoryScheduler
{
    public static readonly string[] Scopes = { "wifi", "usb", "activity" };
    private const int MaxIds = 1000;
    private const int MaxIdLength = 400;
    private const string LegacyProfileFolder = "wifi-usb-eraser";
    private const string ScheduleFolder = "history-schedules";

    private static readonly Regex TimePattern =
        new(@"^(?:[01][0-9]|2[0-3]):[0-5][0-9]\z", RegexOptions.CultureInvariant);

    private static readonly Regex WifiIdPattern =
        new(@"^wlan:[0-9a-f-]{36}:(?:all|S-1-(?:[0-9]+-)*[0-9]+):[^
]+\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex UsbIdPattern =
        new(@"^(?:(?:USBSTOR|SCSI)\\DISK[A-Z0-9_&.+-]*|USB\\VID_[A-F0-9]{4}&PID_[A-F0-9]{4}[A-Z0-9_&.+-]*)\\[A-Z0-9_&.+-]+\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _directory;
    private readonly HistoryBackend _backend;
    private readonly Func<Task<bool>> _licenseAllowsUse;
    private readonly Func<DateTime> _clock;
    private readonly object _sync = new();
    private readonly HashSet<string> _running = new(StringComparer.Ordinal);
    private Timer? _timer;
    private Task? _currentTick;
    private Task? _stopTask;
    private volatile bool _stopping;

    public HistoryScheduler(HistoryBackend backend)
        : this(DefaultDirectory(), backend, null, () => DateTime.Now)
    {
    }

    public HistoryScheduler(HistoryBackend backend, Func<Task<bool>>? licenseAllowsUse)
        : this(DefaultDirectory(), backend, licenseAllowsUse, () => DateTime.Now)
    {
    }

    internal HistoryScheduler(
        string directory,
        HistoryBackend backend,
        Func<Task<bool>>? licenseAllowsUse = null,
        Func<DateTime>? clock = null)
    {
        _directory = directory;
        _backend = backend;
        _licenseAllowsUse = licenseAllowsUse ?? (() => Task.FromResult(true));
        _clock = clock ?? (() => DateTime.Now);
    }

    internal Action<string, bool> ConfigureLogonTask { get; init; } = HistoryLogonTask.SetEnabled;

    public event EventHandler<HistoryScheduleUpdatedEventArgs>? Updated;

    public string DirectoryPath => _directory;

    public static string DefaultDirectory()
    {
        // Cho phép bộ kiểm thử trỏ sang thư mục tạm để không đụng lịch thật của người dùng.
        string? overrideDirectory = Environment.GetEnvironmentVariable("PMSHIELD_SCHEDULE_DIR");
        if (!string.IsNullOrWhiteSpace(overrideDirectory)) return overrideDirectory;

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            LegacyProfileFolder,
            ScheduleFolder);
    }

    // ==================== Đọc / ghi lịch ====================

    public async Task<HistoryScheduleStatus> GetStatusAsync(string scope)
    {
        await EnsureLicensedForScheduleAsync().ConfigureAwait(false);
        return await ReadStatusAsync(scope).ConfigureAwait(false);
    }

    public async Task<HistoryScheduleStatus> SetAsync(string scope, HistoryScheduleInput? input)
    {
        await EnsureLicensedForScheduleAsync().ConfigureAwait(false);

        string target = SchedulePath(scope);
        StoredSchedule? previous = await ReadJsonAsync<StoredSchedule>(target);
        bool adminUsbActive = scope == "usb" && await ReadAdminUsbScheduleAsync() is not null;
        StoredSchedule record;
        if (input is null)
        {
            record = new StoredSchedule
            {
                Enabled = false,
                SavedAt = NowMs(),
                Revision = Guid.NewGuid().ToString(),
            };
        }
        else
        {
            HistorySchedule parsed = ParseInput(scope, input);
            record = new StoredSchedule
            {
                Cadence = parsed.Cadence,
                Weekday = parsed.Weekday,
                Time = parsed.Time,
                MinuteOfDay = parsed.MinuteOfDay,
                Action = parsed.Action,
                Ids = parsed.Ids.ToList(),
                Enabled = parsed.Cadence != "logon",
                AtLogon = parsed.Cadence == "logon",
                SavedAt = NowMs(),
                Revision = Guid.NewGuid().ToString(),
            };
        }

        bool useAdminTask = scope == "usb" && IsUsbLogonDeletion(record);
        if (useAdminTask || adminUsbActive) HistoryLogonTask.RequireAdminInstallation();
        if (useAdminTask)
        {
            string directory = HistoryLogonTask.AdminScheduleDirectory;
            Directory.CreateDirectory(directory);
            try { HistoryLogonTask.SetAdminUsbEnabled(true); }
            catch (Exception ex) when (ex is not ScheduleFormatException)
            {
                throw new ScheduleFormatException($"Không đăng ký được lịch USB với quyền quản trị: {ex.Message}");
            }
            await WriteJsonAtomicAsync(Path.Combine(directory, "usb-schedule.json"), record);
            return await ReadStatusAsync(scope);
        }

        Directory.CreateDirectory(_directory);
        if (record.AtLogon)
        {
            // Không lưu lịch đăng nhập nếu Windows không đăng ký được tác vụ.
            try { ConfigureLogonTask(scope, true); }
            catch (Exception ex) { throw new ScheduleFormatException($"Không đăng ký được lịch đăng nhập Windows: {ex.Message}"); }
        }

        await WriteJsonAtomicAsync(target, record);
        if (adminUsbActive)
        {
            // Bỏ lệnh xóa trong thư mục quản trị trước khi gỡ tác vụ.
            await WriteJsonAtomicAsync(AdminUsbSchedulePath(), new StoredSchedule { Enabled = false, SavedAt = NowMs() });
            try { HistoryLogonTask.SetAdminUsbEnabled(false); }
            catch (Exception ex) { Debug.WriteLine($"PMshield remove elevated USB task: {ex}"); }
        }
        if (!record.AtLogon && previous is { AtLogon: true })
        {
            // Nếu Windows không xóa được tác vụ, lịch đã tắt nên lời gọi cũ sẽ thoát ngay.
            try { ConfigureLogonTask(scope, false); }
            catch (Exception ex) { Debug.WriteLine($"PMshield remove logon task ({scope}): {ex}"); }
        }
        return await ReadStatusAsync(scope);
    }

    private static bool IsUsbLogonDeletion(StoredSchedule? record) =>
        record is { AtLogon: true, Action: "delete" };

    private static string AdminUsbSchedulePath() =>
        Path.Combine(HistoryLogonTask.AdminScheduleDirectory, "usb-schedule.json");

    private static async Task<StoredSchedule?> ReadAdminUsbScheduleAsync()
    {
        var record = await ReadJsonAsync<StoredSchedule>(AdminUsbSchedulePath()).ConfigureAwait(false);
        return IsUsbLogonDeletion(record) ? record : null;
    }

    private async Task<HistoryScheduleStatus> ReadStatusAsync(string scope)
    {
        if (scope == "usb" && await ReadAdminUsbScheduleAsync() is { } adminSchedule)
        {
            var last = await ReadJsonAsync<HistoryLastRun>(
                Path.Combine(HistoryLogonTask.AdminScheduleDirectory, "usb-last-run.json"));
            return BuildStatus(scope, adminSchedule, last);
        }
        string schedulePath = SchedulePath(scope);
        StoredSchedule? stored = await ReadJsonAsync<StoredSchedule>(schedulePath);
        HistoryLastRun? lastRun = await ReadJsonAsync<HistoryLastRun>(LastRunPath(scope));
        return BuildStatus(scope, stored, lastRun);
    }

    private async Task EnsureLicensedForScheduleAsync()
    {
        // Tương đương handleLicensed('history-schedule-status' / 'history-schedule-set') của bản Electron.
        if (!await _licenseAllowsUse().ConfigureAwait(false))
        {
            throw new InvalidOperationException("Hãy mở mục Giới thiệu để kích hoạt PMshield.");
        }
    }

    private HistoryScheduleStatus BuildStatus(string scope, StoredSchedule? stored, HistoryLastRun? lastRun)
    {
        if (stored is null || (!stored.Enabled && !stored.AtLogon))
        {
            return new HistoryScheduleStatus
            {
                Schedule = null,
                LastRun = lastRun,
                NextAt = null,
                Running = IsRunning(scope),
            };
        }

        HistorySchedule schedule = ParseStored(scope, stored);
        return new HistoryScheduleStatus
        {
            Schedule = schedule,
            LastRun = lastRun,
            NextAt = NextOccurrence(schedule, NowLocal()),
            Running = IsRunning(scope),
        };
    }

    // ==================== Kiểm tra dữ liệu (giống parseSchedule của Electron) ====================

    public static HistorySchedule ParseInput(string scope, HistoryScheduleInput? input)
    {
        ValidateScope(scope);
        if (input is null) throw new ScheduleFormatException("Lịch quét không hợp lệ.");

        string cadence = input.Cadence ?? "";
        string action = input.Action ?? "";
        string time = input.Time ?? "";
        bool logon = cadence == "logon";
        if (cadence is not ("daily" or "weekly" or "logon") || action is not ("scan" or "delete") ||
            (!logon && !TimePattern.IsMatch(time)) ||
            (cadence == "weekly" && (input.Weekday is null || input.Weekday < 0 || input.Weekday > 6)))
        {
            throw new ScheduleFormatException("Lịch quét không hợp lệ.");
        }

        int minuteOfDay = logon ? 0 :
            int.Parse(time.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture) * 60 +
            int.Parse(time.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture);

        var ids = new List<string>();
        if (action == "delete" && scope != "activity")
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            bool hasNull = false;
            foreach (string? id in input.Ids ?? Array.Empty<string>())
            {
                if (id is null) { hasNull = true; continue; }
                if (seen.Add(id)) ids.Add(id);
            }

            Regex pattern = scope == "wifi" ? WifiIdPattern : UsbIdPattern;
            if (hasNull || ids.Count > MaxIds ||
                ids.Any(id => id.Length > MaxIdLength || !pattern.IsMatch(id)))
            {
                throw new ScheduleFormatException("Danh sách mục xóa không hợp lệ.");
            }
        }

        return new HistorySchedule
        {
            Cadence = cadence,
            Weekday = input.Weekday,
            Time = logon ? "" : time,
            MinuteOfDay = minuteOfDay,
            Action = action,
            Ids = ids,
        };
    }

    private static HistorySchedule ParseStored(string scope, StoredSchedule stored) =>
        ParseInput(scope, new HistoryScheduleInput
        {
            Cadence = stored.AtLogon ? "logon" : stored.Cadence ?? "",
            Weekday = stored.Weekday,
            Time = stored.Time ?? "",
            Action = stored.Action ?? "",
            Ids = stored.Ids,
        });

    private static void ValidateScope(string scope)
    {
        if (Array.IndexOf(Scopes, scope) < 0) throw new ScheduleFormatException("Loại lịch không hợp lệ.");
    }

    public static DateTime? NextOccurrence(HistorySchedule schedule, DateTime nowLocal)
    {
        if (schedule.Cadence == "logon") return null;
        for (int offset = 0; offset <= 14; offset++)
        {
            DateTime candidate = nowLocal.Date.AddDays(offset).AddMinutes(schedule.MinuteOfDay);
            if (candidate > nowLocal &&
                (schedule.Cadence == "daily" || (int)candidate.DayOfWeek == schedule.Weekday))
            {
                return candidate;
            }
        }
        return null;
    }

    private static bool Matches(HistorySchedule schedule, DateTime nowLocal) =>
        nowLocal.Hour * 60 + nowLocal.Minute == schedule.MinuteOfDay &&
        (schedule.Cadence == "daily" || (int)nowLocal.DayOfWeek == schedule.Weekday);

    // ==================== Bộ hẹn giờ ====================

    public void Start()
    {
        lock (_sync)
        {
            if (_stopping || _timer is not null) return;
            _timer = new Timer(_ => _ = TickAsync(), null, TimeSpan.Zero, TimeSpan.FromSeconds(10));
        }
    }

    public Task StopAsync()
    {
        lock (_sync)
        {
            if (_stopTask is not null) return _stopTask;
            _stopping = true;
            _timer?.Dispose();
            _timer = null;
            Task? current = _currentTick;
            _stopTask = current is null || current.IsCompleted ? Task.CompletedTask : WaitQuietlyAsync(current);
            return _stopTask;
        }
    }

    private static async Task WaitQuietlyAsync(Task task)
    {
        try { await task; } catch { }
    }

    /// <summary>Một lượt kiểm tra các lịch đang bật (bộ hẹn giờ gọi mỗi 10 giây).</summary>
    public Task TickAsync()
    {
        lock (_sync)
        {
            if (_stopping) return Task.CompletedTask;
            if (_currentTick is { IsCompleted: false }) return _currentTick;
            Task task = TickCoreAsync();
            _currentTick = task;
            return task;
        }
    }

    private async Task TickCoreAsync()
    {
        try
        {
            Task[] tasks = Scopes.Select(scope => RunScopeSafelyAsync(scope)).ToArray();
            await Task.WhenAll(tasks);
        }
        finally
        {
            lock (_sync) { _currentTick = null; }
        }
    }

    internal async Task RunAtLogonAsync(string scope)
    {
        ValidateScope(scope);
        await RunScopeAsync(scope, atLogon: true);
    }

    internal Task RunAdminUsbAtLogonAsync()
    {
        HistoryLogonTask.RequireAdminInstallation();
        if (!string.Equals(_directory, HistoryLogonTask.AdminScheduleDirectory, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Thiếu thư mục lịch USB dành cho quản trị viên.");
        return RunScopeAsync("usb", atLogon: true, adminUsb: true);
    }

    private async Task RunScopeSafelyAsync(string scope)
    {
        try
        {
            await RunScopeAsync(scope);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"PMshield history schedule ({scope}): {ex}");
        }
    }

    private async Task RunScopeAsync(string scope, bool atLogon = false, bool adminUsb = false)
    {
        string schedulePath = SchedulePath(scope);
        StoredSchedule? stored = await ReadJsonAsync<StoredSchedule>(schedulePath);
        if (stored is null || _stopping || (atLogon ? !stored.AtLogon : !stored.Enabled || stored.AtLogon)) return;

        if (scope == "usb" && (adminUsb ? !IsUsbLogonDeletion(stored) :
            IsUsbLogonDeletion(stored) || await ReadAdminUsbScheduleAsync() is not null)) return;

        HistorySchedule schedule = ParseStored(scope, stored);
        DateTime nowLocal = NowLocal();
        long slot = atLogon ? ToEpochMs(nowLocal) : ToEpochMs(new DateTime(nowLocal.Year, nowLocal.Month, nowLocal.Day,
            nowLocal.Hour, nowLocal.Minute, 0, DateTimeKind.Local));
        if (!atLogon && (stored.SavedAt >= slot || !Matches(schedule, nowLocal))) return;

        Directory.CreateDirectory(_directory);
        string lockPath = Path.Combine(_directory, $"{scope}-running.lock");
        FileStream runLock;
        try
        {
            runLock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) == 32) // ERROR_SHARING_VIOLATION
        {
            return;
        }
        using var currentRun = runLock;

        string? revision = stored.Revision;
        // Lịch theo giờ chỉ chạy một lần mỗi ngày cho mỗi lần lưu lịch; lịch đăng nhập chạy mỗi phiên.
        if (!atLogon)
        {
            string day = $"{nowLocal.Year}-{nowLocal.Month}-{nowLocal.Day}";
            string claimPath = Path.Combine(_directory, $"{scope}-run-{day}");
            string claimValue = revision ?? "saved:" + stored.SavedAt.ToString(CultureInfo.InvariantCulture);
            try
            {
                using var claim = new FileStream(claimPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                using (var reader = new StreamReader(claim, Utf8NoBom, detectEncodingFromByteOrderMarks: false, 128, leaveOpen: true))
                {
                    if (await reader.ReadToEndAsync().ConfigureAwait(false) == claimValue) return;
                }
                // Lần chạy trước trong ngày có thể đã thất bại (ví dụ thiếu quyền quản trị)
                // hoặc lịch vừa được lưu lại. Revision mới được phép chạy một lần nữa.
                claim.SetLength(0);
                claim.Position = 0;
                await claim.WriteAsync(Utf8NoBom.GetBytes(claimValue)).ConfigureAwait(false);
                await claim.FlushAsync().ConfigureAwait(false);
            }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33)
            {
                return;
            }
        }
        lock (_sync) { _running.Add(scope); }
        ScheduledHistoryRunResult result;
        try
        {
            result = await ExecuteAsync(scope, schedule, async () =>
                await _licenseAllowsUse().ConfigureAwait(false) &&
                await CheckStillEnabledAsync(scope, revision, adminUsb));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"PMshield scheduled {scope}: {ex}");
            result = new ScheduledHistoryRunResult
            {
                Message = "Không hoàn tất được thao tác với Windows.",
                Failed = true,
            };
        }
        finally
        {
            lock (_sync) { _running.Remove(scope); }
        }

        await WriteJsonAtomicAsync(LastRunPath(scope), new HistoryLastRun
        {
            At = slot,
            Message = result.Message,
            Failed = result.Failed,
        });

        HistoryScheduleStatus state = await ReadStatusAsync(scope);
        Updated?.Invoke(this, new HistoryScheduleUpdatedEventArgs(scope, state, result.Inventory)
        {
            Activity = result.Activity,
        });
    }

    private async Task<bool> CheckStillEnabledAsync(string scope, string? revision, bool adminUsb)
    {
        if (_stopping || (scope == "usb" && !adminUsb && await ReadAdminUsbScheduleAsync() is not null))
            return false;
        StoredSchedule? stored = await ReadJsonAsync<StoredSchedule>(SchedulePath(scope));
        return stored is not null && (stored.Enabled || stored.AtLogon) && stored.Revision == revision;
    }

    private async Task<ScheduledHistoryRunResult> ExecuteAsync(
        string scope, HistorySchedule schedule, Func<Task<bool>> stillEnabled)
    {
        if (!await _licenseAllowsUse().ConfigureAwait(false))
        {
            return Failed("Đã bỏ qua vì PMshield chưa được kích hoạt.");
        }

        if (scope == "activity")
        {
            if (schedule.Action == "scan")
            {
                var entries = await ActivityCleanup.ScanAsync().ConfigureAwait(false);
                return new ScheduledHistoryRunResult
                {
                    Message = $"Đã quét {entries.Count} dòng nhật ký hoạt động.",
                    Activity = entries,
                };
            }
            if (!await stillEnabled())
                return Failed("Đã dừng trước khi xóa vì lịch hoặc giấy phép đã thay đổi.");

            // Chỉ xóa lịch sử của tài khoản hiện tại; không cần nâng quyền hoặc khởi động lại Explorer.
            var cleanup = await ActivityCleanup.RunAsync(["clearRecent", "clearOpenSaveMRU"]);
            return cleanup.Status == "Success" && cleanup.Errors.Length == 0
                ? new ScheduledHistoryRunResult { Message = "Đã xóa lịch sử tệp gần đây, Mở/Lưu và hộp thoại Run." }
                : Failed($"Chưa xóa hết lịch sử hoạt động. {string.Join("; ", cleanup.Errors.Take(3))}".TrimEnd());
        }

        // Quét với hạn 60 giây như bản Electron.
        HistoryScanResult inventory = await _backend.ScanAsync(
            scope == "wifi" ? HistoryScope.Wifi : HistoryScope.Usb, TimeSpan.FromSeconds(60));

        List<WifiHistoryEntry>? wifiRows = inventory.Wifi;
        List<UsbHistoryEntry>? usbRows = inventory.Usb;
        if (scope == "wifi")
        {
            if (!string.IsNullOrEmpty(inventory.WifiError) || wifiRows is null)
                return Failed("Không thể đọc danh sách từ Windows.");
        }
        else
        {
            if (!string.IsNullOrEmpty(inventory.UsbError) || usbRows is null)
                return Failed("Không thể đọc danh sách từ Windows.");
        }

        int rowCount = scope == "wifi" ? wifiRows!.Count : usbRows!.Count;
        string scanned = $"Đã quét {rowCount} mục.";
        if (schedule.Action == "scan")
        {
            return new ScheduledHistoryRunResult { Message = scanned, Inventory = inventory };
        }

        var targetIds = new HashSet<string>(schedule.Ids, StringComparer.Ordinal);
        if (scope == "wifi")
        {
            List<WifiHistoryEntry> eligible = wifiRows!
                .Where(row => row.CanDelete && row.Kind == "saved" &&
                              (targetIds.Count == 0 || targetIds.Contains(row.Id)))
                .ToList();
            if (eligible.Count == 0)
                return new ScheduledHistoryRunResult
                {
                    Message = scanned + " Không có mục đã chọn đủ điều kiện xóa.",
                    Inventory = inventory,
                };

            if (!await stillEnabled())
                return Stopped(scanned, inventory);

            HistoryCleanResult result = await _backend.CleanScheduledAsync(
                HistoryScope.Wifi, eligible.Select(row => row.Id).ToList(), stillEnabled);
            WifiCleanupResult? cleanup = result.WifiCleanup;
            if (cleanup?.Removed is null || cleanup.Skipped is null)
                return Unconfirmed(scanned, inventory);

            var removed = new HashSet<string>(cleanup.Removed, StringComparer.Ordinal);
            int remaining = eligible.Count - removed.Count;
            var updated = new HistoryScanResult
            {
                Wifi = wifiRows!.Where(row => !removed.Contains(row.Id)).ToList(),
                WifiError = inventory.WifiError,
                WifiHistoryUnavailable = inventory.WifiHistoryUnavailable,
            };
            string message = scanned + $" Đã xóa {removed.Count} mục." +
                             (remaining > 0 ? $" {remaining} mục được bỏ qua hoặc không xóa được." : "");
            return new ScheduledHistoryRunResult { Message = message, Failed = remaining > 0, Inventory = updated };
        }
        else
        {
            List<UsbHistoryEntry> eligible = usbRows!
                .Where(row => row.CanDelete && !row.Present &&
                              (targetIds.Count == 0 || targetIds.Contains(row.InstanceId)))
                .ToList();
            if (eligible.Count == 0)
                return new ScheduledHistoryRunResult
                {
                    Message = scanned + " Không có mục đã chọn đủ điều kiện xóa.",
                    Inventory = inventory,
                };

            // Xóa USB tự động cần quyền quản trị nhưng không bao giờ hiện UAC.
            if (!HistoryBackend.IsAdministrator())
                return Failed(scanned + " Mở PMshield bằng quyền quản trị để xóa USB tự động.", inventory);

            if (!await stillEnabled())
                return Stopped(scanned, inventory);

            HistoryCleanResult result = await _backend.CleanScheduledAsync(
                HistoryScope.Usb, eligible.Select(row => row.InstanceId).ToList(), stillEnabled);
            UsbCleanupResult? cleanup = result.UsbCleanup;
            if (cleanup?.Removed is null || cleanup.Skipped is null)
                return Unconfirmed(scanned, inventory);

            var removed = new HashSet<string>(cleanup.Removed, StringComparer.Ordinal);
            int remaining = eligible.Count - removed.Count;
            var updated = new HistoryScanResult
            {
                Usb = usbRows!.Where(row => !removed.Contains(row.InstanceId)).ToList(),
                UsbError = inventory.UsbError,
            };
            string message = scanned + $" Đã xóa {removed.Count} mục." +
                             (remaining > 0 ? $" {remaining} mục được bỏ qua hoặc không xóa được." : "");
            return new ScheduledHistoryRunResult { Message = message, Failed = remaining > 0, Inventory = updated };
        }
    }

    private static ScheduledHistoryRunResult Failed(string message, HistoryScanResult? inventory = null) => new()
    {
        Message = message,
        Failed = true,
        Inventory = inventory,
    };

    private static ScheduledHistoryRunResult Stopped(string scanned, HistoryScanResult inventory) => new()
    {
        Message = scanned + " Đã dừng trước khi xóa vì lịch hoặc giấy phép đã thay đổi.",
        Failed = true,
        Inventory = inventory,
    };

    private static ScheduledHistoryRunResult Unconfirmed(string scanned, HistoryScanResult inventory) => new()
    {
        Message = scanned + " Windows không xác nhận được kết quả xóa.",
        Failed = true,
        Inventory = inventory,
    };

    // ==================== Tiện ích tệp ====================

    private string SchedulePath(string scope)
    {
        ValidateScope(scope);
        return Path.Combine(_directory, scope + "-schedule.json");
    }

    private string LastRunPath(string scope) => Path.Combine(_directory, scope + "-last-run.json");

    private bool IsRunning(string scope)
    {
        lock (_sync) { return _running.Contains(scope); }
    }

    private DateTime NowLocal() => _clock();

    private long NowMs() => ToEpochMs(NowLocal());

    private static long ToEpochMs(DateTime local)
    {
        DateTime value = local.Kind == DateTimeKind.Utc
            ? local
            : DateTime.SpecifyKind(local, DateTimeKind.Local);
        return new DateTimeOffset(value).ToUnixTimeMilliseconds();
    }

    private static async Task<T?> ReadJsonAsync<T>(string file) where T : class
    {
        string json;
        try
        {
            json = await File.ReadAllTextAsync(file, Encoding.UTF8);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        return JsonSerializer.Deserialize<T>(json, JsonOptions);
    }

    private static async Task WriteJsonAtomicAsync<T>(string target, T value)
    {
        string temp = target + "." + Guid.NewGuid().ToString() + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(value, JsonOptions), Utf8NoBom);
        try
        {
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    private sealed class StoredSchedule
    {
        [JsonPropertyName("cadence"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Cadence { get; set; }

        [JsonPropertyName("weekday"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Weekday { get; set; }

        [JsonPropertyName("time"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Time { get; set; }

        [JsonPropertyName("minuteOfDay"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? MinuteOfDay { get; set; }

        [JsonPropertyName("action"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Action { get; set; }

        [JsonPropertyName("ids"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? Ids { get; set; }

        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; }

        // Bản Electron chỉ đọc enabled. Lịch đăng nhập mang enabled=false để Electron bỏ qua.
        [JsonPropertyName("atLogon"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool AtLogon { get; set; }

        [JsonPropertyName("savedAt")]
        public long SavedAt { get; set; }

        [JsonPropertyName("revision"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Revision { get; set; }
    }
}
