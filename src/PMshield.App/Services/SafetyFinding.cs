using System.IO;

namespace PMshield.App.Services;

internal sealed record SafetyFinding(int Priority, string Category, string Item, string Explanation, string Action, string Detail)
{
    public string Label => Priority switch
    {
        0 or 1 => "Nghi ngờ",
        2 => "Chưa đủ dữ liệu",
        3 => "Chưa đánh giá",
        _ => "Bình thường"
    };

    private static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".dll", ".msi", ".com", ".scr", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".hta", ".wsf" };
    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".pdf", ".doc", ".docx", ".xlsx", ".txt", ".png", ".jpg", ".jpeg" };

    internal static bool HasAssessment(string title) =>
        title is "Ứng dụng chạy từ thư mục tạm" or "Tệp bạn đã chọn" or "Tệp Windows dùng ở màn hình đăng nhập"
            or "Cảnh báo do Microsoft Defender ghi nhận" or "Tường lửa của mạng đang dùng"
            or "Cài đặt bảo vệ thông tin đăng nhập" || title.EndsWith(" · Mới xuất hiện", StringComparison.Ordinal);

    internal static IEnumerable<SafetyFinding> From(SafetyReport report) => report.Sections.SelectMany(From);

    internal static IEnumerable<SafetyFinding> From(SafetySection section)
    {
        if (section.State != "ok")
            yield return new(2, section.Title, "Thiếu thông tin",
                section.Reason.Length > 0 ? section.Reason : "Một phần dữ liệu chưa đọc được.",
                "Thử kiểm tra lại hoặc nhờ người hỗ trợ.", "");
        else if (section.Rows.Length == 0)
            yield return new(4, section.Title, "Không có mục được ghi nhận", section.Reason, "", "");

        foreach (var row in section.Rows)
            yield return Describe(section, row);
    }

    internal static string DefenderSummary(SafetyReport report)
    {
        var source = report.Sections.Find(s => s.Title == "Cảnh báo do Microsoft Defender ghi nhận");
        if (source == null) return "Lần kiểm tra này chưa có mục Defender";
        if (source.State != "ok" && source.Rows.Length == 0) return "Chưa đọc được lịch sử Defender";
        return $"{source.Rows.Length} cảnh báo do Defender ghi nhận";
    }

    private static SafetyFinding Describe(SafetySection section, string row)
    {
        var parts = row.Split(" · ", 2);
        string item = parts[0], rest = parts.Length > 1 ? parts[1] : "";
        string category = section.Title;
        if (category == "Cảnh báo do Microsoft Defender ghi nhận")
            return new(0, category, item, "Defender đã ghi nhận mối đe dọa hoặc phần mềm có thể không mong muốn.",
                "Mở Bảo mật Windows → Lịch sử bảo vệ để xem kết quả xử lý.", row);
        if (category == "Ứng dụng chạy từ thư mục tạm")
            return new(1, category, item, "Ứng dụng đang chạy từ nơi thường dùng để lưu tệp tạm.",
                "Nếu bạn không vừa cài ứng dụng này, hãy nhờ người hỗ trợ kiểm tra.", row);
        if (category == "Tệp bạn đã chọn" && rest == "Chưa đọc được tệp.")
            return new(2, category, item, rest, "Kiểm tra lại quyền đọc tệp.", row);
        if (category == "Tệp bạn đã chọn" && ExecutableExtensions.Contains(Path.GetExtension(item)))
        {
            string name = Path.GetFileName(item);
            if (DocumentExtensions.Contains(Path.GetExtension(Path.GetFileNameWithoutExtension(name))))
                return new(1, category, name, "Tên trông giống tài liệu hoặc ảnh nhưng phần cuối cho biết tệp có thể chạy lệnh.",
                    "Hãy xác minh người gửi trước khi mở.", row);
            return new(3, category, name, "Tệp có thể chứa chương trình hoặc lệnh.",
                "Chỉ mở khi bạn biết nguồn gửi.", row);
        }
        if (item == "Cần xem lại" && HasAssessment(category))
            return new(1, category, rest, section.Reason, "Đối chiếu với người quản lý máy.", row);
        if (category == "Ứng dụng đang dùng mạng") rest = rest.Split(" · ")[0];
        if (category == "Tệp bạn đã chọn") rest = rest.Split(" · SHA-256 ")[0];
        if (category == "Chương trình mở khi đăng nhập") rest = "Chương trình được đặt để tự mở.";
        return new(4, category, item, rest.Length > 0 ? rest : section.Reason, "", row);
    }
}
