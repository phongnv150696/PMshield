using System.Globalization;
using System.Text.Json.Serialization;
using PMshield.App.Services;

namespace PMshield.App.Models;

/// <summary>Thiết lập lịch do người dùng nhập trong hộp thoại "Lên lịch".</summary>
public sealed class HistoryScheduleInput
{
    public string Cadence { get; set; } = "";
    public int? Weekday { get; set; }
    public string Time { get; set; } = "";
    public string Action { get; set; } = "";
    public IReadOnlyList<string>? Ids { get; set; }
}

/// <summary>Lịch đã được kiểm tra hợp lệ (cùng quy tắc với history-scheduler.js của bản Electron).</summary>
public sealed class HistorySchedule
{
    public string Cadence { get; init; } = "";
    public int? Weekday { get; init; }
    public string Time { get; init; } = "";
    public int MinuteOfDay { get; init; }
    public string Action { get; init; } = "";
    public IReadOnlyList<string> Ids { get; init; } = Array.Empty<string>();
}

/// <summary>Kết quả của lần chạy lịch gần nhất (tệp last-run.json).</summary>
public sealed class HistoryLastRun
{
    [JsonPropertyName("at")] public long At { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("failed")] public bool Failed { get; set; }

    [JsonIgnore]
    public DateTime LocalTime => DateTimeOffset.FromUnixTimeMilliseconds(At).LocalDateTime;
}

public sealed class HistoryScheduleStatus
{
    public HistorySchedule? Schedule { get; init; }
    public HistoryLastRun? LastRun { get; init; }
    public DateTime? NextAt { get; init; }
    public bool Running { get; init; }

    internal static string ScopeLabel(string scope) => scope switch
    {
        "wifi" => "WiFi",
        "usb" => "USB",
        "activity" => "Hoạt động",
        _ => throw new ArgumentOutOfRangeException(nameof(scope)),
    };

    internal string Describe(string scope)
    {
        var details = new List<string>();
        if (Schedule is not null)
        {
            string action = Schedule.Action == "scan" ? "Chỉ quét" :
                scope == "activity" ? "Xóa lịch sử cá nhân" : "Quét và xóa";
            if (Schedule.Cadence == "logon")
                details.Add("Lịch sắp tới: " + action + " khi đăng nhập Windows" +
                    (scope == "usb" && Schedule.Action == "delete" ? " (quyền quản trị)" : ""));
            else if (NextAt is DateTime nextAt)
                details.Add("Lịch sắp tới: " + action + " lúc " + FormatTime(nextAt));
            else
                details.Add("Lịch sắp tới: Chưa xác định");
        }
        else
            details.Add("Lịch sắp tới: Chưa đặt lịch");

        if (LastRun is not null)
            details.Add("Lần gần nhất: " + FormatTime(LastRun.LocalTime));
        else
            details.Add("Lần gần nhất: Chưa chạy");

        string result = LastRun is null
            ? "Chưa có kết quả"
            : string.IsNullOrWhiteSpace(LastRun.Message)
                ? (LastRun.Failed ? "Thất bại" : "Hoàn tất")
                : (LastRun.Failed ? "Thất bại - " : "Hoàn tất - ") + LastRun.Message;
        details.Add("Kết quả: " + result);
        return string.Join(Environment.NewLine, details);
    }
    private static string FormatTime(DateTime time) => time.ToString("HH:mm dd/MM/yy", CultureInfo.InvariantCulture);
}

/// <summary>Một mục có thể chọn làm phạm vi xóa tự động.</summary>
public sealed class ScheduleTarget
{
    public ScheduleTarget(string id, string label)
    {
        Id = id;
        Label = label;
    }

    public string Id { get; }
    public string Label { get; }
}

internal sealed record RecentShortcut
{
    public string Name { get; init; } = "";
    public long LastWriteUtcTicks { get; init; }
    public long CreationUtcTicks { get; init; }
    public long Length { get; init; }
}

internal sealed record ActivityEntry
{
    public string Time { get; init; } = "";
    public string Action { get; init; } = "";
    public string Filename { get; init; } = "";
    public string Path { get; init; } = "";
    public RecentShortcut? Shortcut { get; init; }

    public string Availability => Shortcut is null ? "Chỉ xem" : "Có thể xóa";
}

public sealed class ScheduledHistoryRunResult
{
    public string Message { get; init; } = "";
    public bool Failed { get; init; }
    public HistoryScanResult? Inventory { get; init; }
    internal IReadOnlyList<ActivityEntry>? Activity { get; init; }
}
