namespace PMshield.App.Services;

internal sealed record SafetyTableRow(int Priority, string[] Cells);

internal sealed record SafetyTable(string Title, bool HasAssessment, string[] Headers, List<SafetyTableRow> Rows)
{
    internal static List<SafetyTable> From(SafetyReport report, bool showTechnical = true)
    {
        return report.Sections.Where(s => s.Title != "Thông tin máy").Select(section =>
        {
            string title = section.Title;
            string[] fields = title switch
            {
                "Ứng dụng đang dùng mạng" => ["Ứng dụng", "Kết nối", "Địa chỉ kết nối", "Mã tiến trình", "Đường dẫn tệp chạy"],
                "Ứng dụng đang chạy" => ["Ứng dụng", "Số tiến trình", "Đường dẫn tệp chạy"],
                "Lỗi ứng dụng" => ["Thời điểm", "Nguồn", "Nội dung lỗi"],
                "Ứng dụng chạy từ thư mục tạm" => ["Ứng dụng", "Vị trí tệp", "Mã tiến trình"],
                "Chương trình mở khi đăng nhập" => ["Tên chương trình", "Lệnh mở chương trình"],
                "Cảnh báo do Microsoft Defender ghi nhận" => ["Tên phát hiện", "Thời điểm", "Tệp liên quan"],
                "Công việc Windows đã hẹn giờ" => ["Công việc", "Lần chạy tiếp theo"],
                "Tài khoản trên máy" => ["Tài khoản", "Trạng thái"],
                "Ai có quyền thay đổi cài đặt máy?" => ["Tài khoản có quyền quản trị"],
                "Tệp bạn đã chọn" => ["Tệp", "Kích thước", "Ngày tạo", "Ngày sửa", "Mã kiểm tra tệp"],
                "Tệp của trang web" => ["Tệp", "Kích thước", "Ngày sửa", "Loại tệp"],
                "Tệp Windows dùng ở màn hình đăng nhập" => ["Tệp Windows", "Kết quả chữ ký", "Đơn vị ký"],
                "Bản cập nhật Windows đã ghi nhận" => ["Bản cập nhật", "Nội dung", "Ngày cài"],
                "Ai có quyền thay đổi cài đặt máy? · Mới xuất hiện" => ["Tài khoản có quyền quản trị"],
                "Chương trình mở khi đăng nhập · Mới xuất hiện" => ["Tên chương trình", "Lệnh mở chương trình"],
                _ when title.StartsWith("Tệp vừa thay đổi") => ["Tên tệp", "Ngày tạo", "Ngày sửa"],
                _ => ["Thông tin ghi nhận", "Chi tiết"]
            };
            bool assessment = SafetyFinding.HasAssessment(title);
            var visibleFields = Enumerable.Range(0, fields.Length).Where(i => showTechnical ||
                fields[i] is not ("Mã tiến trình" or "Địa chỉ kết nối" or "Mã kiểm tra tệp" or "Đơn vị ký")).ToArray();
            var headers = visibleFields.Select(i => fields[i]).ToList();
            if (assessment) headers.Insert(0, "Mức chú ý");

            var findings = SafetyFinding.From(section).OrderBy(f => f.Priority).ToList();
            bool hasNotes = findings.Any(f => Note(f).Length > 0);
            if (hasNotes) headers.Add("Ghi chú");

            var rows = findings.Select(f =>
            {
                const string warning = "Cần xem lại · ";
                string detail = f.Detail.StartsWith(warning, StringComparison.Ordinal) ? f.Detail[warning.Length..] : f.Detail;
                string[] parts = detail.Length == 0 ? [f.Item] : detail.Split(" · ", fields.Length);
                int pid = Array.IndexOf(fields, "Mã tiến trình");
                if (pid >= 0 && pid < parts.Length && parts[pid].StartsWith("PID ", StringComparison.Ordinal))
                    parts[pid] = parts[pid][4..];

                int path = Array.IndexOf(fields, "Đường dẫn tệp chạy");
                if (path >= 0 && detail.Length > 0)
                {
                    Array.Resize(ref parts, fields.Length);
                    if (string.IsNullOrEmpty(parts[path])) parts[path] = "Không có dữ liệu đường dẫn";
                }

                var cells = visibleFields.Select(i => parts.ElementAtOrDefault(i) ?? "").ToList();
                if (assessment) cells.Insert(0, f.Label);
                if (hasNotes) cells.Add(Note(f));
                return new SafetyTableRow(f.Priority, cells.ToArray());
            }).ToList();
            return new SafetyTable(title, assessment, headers.ToArray(), rows);
        }).ToList();
    }

    private static string Note(SafetyFinding finding) => finding.Priority <= 3 || finding.Detail.Length == 0
        ? finding.Explanation : "";
}
