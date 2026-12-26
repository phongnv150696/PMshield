using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PMshield.App.Services;

internal sealed record SafetySection(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("rows")] string[] Rows,
    [property: JsonPropertyName("time")] DateTimeOffset Time)
{
    public string Status => State != "ok" ? "Chưa đủ dữ liệu" :
        SafetyFinding.From(this).Any(f => f.Priority <= 1) ? "Nghi ngờ" : "Đã kiểm tra";

    internal string[] ReadableRows() => Title switch
    {
        "Ứng dụng đang dùng mạng" => Rows.Select(r => string.Join(" · ", r.Split(" · ").Take(2))).Distinct().ToArray(),
        "Chương trình mở khi đăng nhập" => Rows.Select(r => r.Split(" · ")[0]).Distinct().ToArray(),
        "Tệp bạn đã chọn" => Rows.Select(r => r.Split(" · SHA-256 ")[0]).ToArray(),
        _ => Rows
    };
}

internal sealed record SafetyReport(
    [property: JsonPropertyName("started")] DateTimeOffset Started,
    [property: JsonPropertyName("days")] int Days,
    [property: JsonPropertyName("sections")] List<SafetySection> Sections)
{
    public string Format() => $"PMshield · Kiểm tra an toàn máy\n{Started:dd/MM/yyyy HH:mm} · Khoảng xem hoạt động: {Days} ngày\n\n" +
        string.Join("\n\n", Sections.Select(s => $"{s.Title} — {s.Status} ({s.Time:HH:mm:ss})\n" +
            (s.Reason.Length > 0 ? s.Reason + "\n" : "") +
            (s.Rows.Length > 0 ? string.Join("\n", s.ReadableRows()) : s.State == "ok" ? "Không ghi nhận mục nào." : "")));
}

[JsonSerializable(typeof(SafetySection))]
[JsonSerializable(typeof(SafetyReport))]
internal sealed partial class SafetyJsonContext : JsonSerializerContext
{
}

internal static class SafetyCheck
{
    internal static string HistoryDirectory => Path.Combine(Environment.GetEnvironmentVariable("PMSHIELD_SCHEDULE_DIR")
        ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PMshield", "SafetyHistory");

    internal static async Task<SafetyReport> ScanAsync(int days, CancellationToken token, IProgress<int> progress)
    {
        var report = new SafetyReport(DateTimeOffset.Now, days, []);
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
        };
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
            Path.Combine(AppContext.BaseDirectory, "Backend", "safety-check.ps1"), "-Days", days.ToString() })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Không mở được bộ kiểm tra Windows.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(4));
        using var registration = deadline.Token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        var errors = process.StandardError.ReadToEndAsync();
        while (await process.StandardOutput.ReadLineAsync() is string line)
        {
            var section = JsonSerializer.Deserialize(line, SafetyJsonContext.Default.SafetySection) ?? throw new InvalidDataException();
            report.Sections.Add(section);
            progress.Report(report.Sections.Count);
        }
        await process.WaitForExitAsync();
        await errors;
        token.ThrowIfCancellationRequested();
        if (deadline.IsCancellationRequested || process.ExitCode != 0 || report.Sections.Count == 0)
            report.Sections.Add(new("Các phần còn lại", "unknown", "Windows đã dừng bộ kiểm tra trước khi hoàn tất. Bạn có thể thử lại.", [], DateTimeOffset.Now));
        return report;
    }

    internal static Task AddSelectedFilesAsync(SafetyReport report, string[] files, string? webFolder, CancellationToken token) =>
        Task.Run(async () =>
        {
            if (files.Length > 0)
            {
                var rows = new List<string>();
                bool complete = true;
                foreach (string path in files)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var info = new FileInfo(path);
                        using var stream = info.OpenRead();
                        string hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
                        rows.Add($"{info.FullName} · {info.Length:N0} byte · Tạo {info.CreationTime:g} · Sửa {info.LastWriteTime:g} · SHA-256 {hash}");
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        complete = false;
                        rows.Add(path + " · Chưa đọc được tệp.");
                    }
                }
                report.Sections.Add(new("Tệp bạn đã chọn", complete ? "ok" : "unknown", "", rows.ToArray(), DateTimeOffset.Now));
            }
            if (webFolder == null) return;
            var entries = new List<string>();
            var pending = new Stack<string>();
            pending.Push(webFolder);
            bool limited = false;
            int unreadable = 0;
            var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".aspx", ".ashx", ".asmx", ".asp", ".php", ".jsp", ".jspx", ".cshtml", ".config" };
            while (pending.TryPop(out var directory) && !limited)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    foreach (var item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
                    {
                        token.ThrowIfCancellationRequested();
                        if (item.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                        if (item is DirectoryInfo) pending.Push(item.FullName);
                        else if (item is FileInfo file && extensions.Contains(file.Extension))
                        {
                            if (entries.Count >= 500) { limited = true; break; }
                            entries.Add($"{Path.GetRelativePath(webFolder, file.FullName)} · {file.Length:N0} byte · Sửa {file.LastWriteTime:g} · Tệp mã hoặc cấu hình web");
                        }
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unreadable++; }
            }
            string scope = $"Thư mục {webFolder}. Danh mục tệp mã và cấu hình để người quản lý trang web xem lại.";
            if (limited) scope += " Đã đạt giới hạn 500 tệp.";
            if (unreadable > 0) scope += $" Có {unreadable} thư mục chưa đọc hết.";
            report.Sections.Add(new("Tệp của trang web", limited || unreadable > 0 ? "unknown" : "ok", scope, entries.ToArray(), DateTimeOffset.Now));
        }, token);

    internal static async Task SaveHistoryAsync(SafetyReport report)
    {
        Directory.CreateDirectory(HistoryDirectory);
        string path = Path.Combine(HistoryDirectory, $"{report.Started:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.json");
        string temp = path + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(report, SafetyJsonContext.Default.SafetyReport));
            File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static async Task<SafetyReport> ReadAsync(string path)
    {
        var report = JsonSerializer.Deserialize(await File.ReadAllTextAsync(path), SafetyJsonContext.Default.SafetyReport);
        if (report?.Sections == null || report.Sections.Any(s => s?.Rows == null || s.Title == null || s.Reason == null || s.Rows.Any(r => r == null)))
            throw new InvalidDataException();
        report.Sections.RemoveAll(section => section.Title == "Thông tin máy");
        return report;
    }

    internal static void Compare(SafetyReport current, SafetyReport prior)
    {
        foreach (string title in new[] { "Ai có quyền thay đổi cài đặt máy?", "Chương trình mở khi đăng nhập" })
        {
            var now = current.Sections.Find(s => s.Title == title && s.State == "ok");
            var then = prior.Sections.Find(s => s.Title == title && s.State == "ok");
            if (now == null || then == null) continue;
            string[] added = now.Rows.Except(then.Rows, StringComparer.OrdinalIgnoreCase).ToArray();
            if (added.Length > 0)
                current.Sections.Insert(0, new(title + " · Mới xuất hiện", "ok", $"So với lần kiểm tra {prior.Started:dd/MM/yyyy HH:mm}.",
                    added.Select(r => "Cần xem lại · " + r).ToArray(), now.Time));
        }
    }
}
