# Kế hoạch Mốc 5 — Tối ưu Windows

## 1. Mục tiêu

Thêm menu **Tối ưu Windows** vào bản PMshield .NET/WPF để người dùng có thể xem trạng thái hệ thống, chọn các thay đổi Windows có mô tả rõ ràng, tạo bản sao lưu trước khi áp dụng và hoàn tác khi cần.

Bản Electron vẫn là bản phát hành chính trong suốt Mốc 5. Mọi thay đổi trong mốc này chỉ thực hiện trên `PMshield-dotnet`.

## 2. Nguồn tham khảo

- Repo: https://github.com/itsfatduck/optimizerDuck
- Giấy phép: GPLv3
- Bản dịch Tiếng Việt: `.github/readmes/README.vi.md`
- Kiến trúc tham khảo:
  - `Domain/Optimizations`
  - `Domain/Customize`
  - `Services/Optimization`
  - `Services/Revert`
  - `Services/System/Primitives`
  - `UI`

optimizerDuck hiện là ứng dụng WPF trên .NET 10, có các nhóm tối ưu hệ thống, tùy chỉnh Windows, backup, hoàn tác và công cụ quản lý hệ thống.

## 3. Quyết định kiến trúc dự kiến

### 3.1. Tách mô-đun tối ưu thành tiến trình riêng

Không đưa toàn bộ mã nguồn optimizerDuck trực tiếp vào `PMshield.App` ngay từ đầu. Kiến trúc dự kiến:

```text
PMshield.exe
  └── PMshield.Optimizer.exe
        ├── đọc trạng thái Windows
        ├── kiểm tra điều kiện áp dụng
        ├── tạo backup
        ├── áp dụng thay đổi
        └── hoàn tác thay đổi
```

PMshield và mô-đun tối ưu giao tiếp bằng JSON qua stdin/stdout hoặc named pipe. Mỗi yêu cầu cần có mã thao tác, tham số, thời gian chờ và kết quả từng bước.

Lợi ích:

- Giữ PMshield hiện tại trên .NET 8.
- Không trộn WPF UI và dependency của optimizerDuck vào cửa sổ chính.
- Chỉ yêu cầu UAC khi người dùng thực hiện thao tác cần quyền quản trị.
- Dễ kiểm thử, thay thế hoặc tắt mô-đun tối ưu.
- Giữ bản Electron nguyên vẹn.

### 3.2. Phương án dự phòng

Nếu chưa chốt được quyền tích hợp GPLv3, Mốc 5 chỉ thêm trang giới thiệu và nút mở optimizerDuck độc lập. PMshield không sao chép mã, không liên kết thư viện GPL và không điều khiển thay đổi hệ thống từ bên trong.

## 4. Yêu cầu giấy phép

Trước khi đóng gói mã nguồn hoặc mã đã sửa đổi từ optimizerDuck vào bản phát hành PMshield, cần xác nhận cách tuân thủ GPLv3 với người quản lý dự án hoặc tác giả.

Các việc cần hoàn thành:

1. Xác định chính xác phần mã hoặc tài nguyên nào sẽ được sử dụng.
2. Xin phép tích hợp riêng nếu muốn giữ phần PMshield dưới giấy phép khác.
3. Nếu dùng mã GPLv3, bổ sung toàn bộ thông báo bản quyền và giấy phép phù hợp.
4. Cung cấp mã nguồn tương ứng của phần GPLv3 khi phân phối bản nhị phân theo yêu cầu của GPLv3.
5. Ghi rõ các phần đã sửa đổi và ngày sửa đổi.
6. Bổ sung `THIRD-PARTY-NOTICES.md` và thư mục `licenses/`.
7. Thêm mục optimizerDuck vào trang **Giới thiệu & Bản quyền**.

Không phát hành bản tích hợp chính thức trước khi yêu cầu giấy phép và cách cung cấp mã nguồn đã được chốt.

## 5. Phạm vi theo từng mốc nhỏ

### Mốc 5A — Menu và trang khung

Thêm mục điều hướng **Tối ưu Windows** và trang WPF tương ứng.

Trang khung cần có:

- Trạng thái quyền quản trị.
- Phiên bản Windows và bản dựng.
- CPU, RAM, GPU và ổ đĩa.
- Trạng thái mô-đun tối ưu.
- Trạng thái backup gần nhất.
- Nút **Mở optimizerDuck** hoặc **Bắt đầu tối ưu** tùy phương án giấy phép.
- Nút xem giấy phép và thông báo an toàn.

Giai đoạn này chưa tự áp dụng thay đổi Windows.

### Mốc 5B — Danh sách tối ưu

Hiển thị các nhóm:

1. Hiệu suất.
2. Quyền riêng tư.
3. GPU.
4. Nguồn điện.
5. Dịch vụ Windows.
6. Trải nghiệm Windows.
7. Tính năng AI.

Mỗi mục phải có:

- Tên tiếng Việt ngắn.
- Mô tả thay đổi.
- Trạng thái hiện tại.
- Mức rủi ro: **An toàn**, **Cẩn trọng** hoặc **Nâng cao**.
- Thông tin có cần khởi động lại hay không.
- Thông tin có thể hoàn tác hay không.
- Nguồn tham khảo.

Chỉ đưa vào bản đầu khoảng 8 đến 12 mục có tác động thấp và có thể kiểm tra trạng thái rõ ràng.

### Mốc 5C — Áp dụng các mục an toàn

Ưu tiên các mục dễ kiểm tra và hoàn tác, ví dụ:

- Hiện phần mở rộng tệp.
- Hiện tệp ẩn.
- Clipboard history.
- Một số tùy chọn File Explorer.
- Gợi ý và quảng cáo trong Windows.
- Một số tùy chỉnh taskbar.
- Game Mode.
- Đọc trạng thái power plan.

Mỗi thao tác phải chạy theo quy trình:

```text
Đọc trạng thái hiện tại
  ↓
Hiển thị thay đổi dự kiến
  ↓
Tạo backup
  ↓
Xác nhận lần cuối
  ↓
Áp dụng
  ↓
Đọc lại trạng thái
  ↓
Hiển thị kết quả
```

Không tự áp dụng thay đổi khi mở ứng dụng hoặc khi mở trang.

### Mốc 5D — Backup và hoàn tác

Dữ liệu tối ưu nên được lưu riêng trong:

```text
%LocalAppData%\PMshield\Optimizer\
  Backups\
  Revert\
  History\
```

Mỗi thay đổi cần lưu:

- ID ổn định.
- Thời điểm thực hiện.
- Giá trị trước và sau.
- Loại thay đổi: Registry, Service, Scheduled Task hoặc Shell.
- Kết quả từng bước.
- Yêu cầu khởi động lại.
- Phiên bản Windows lúc thực hiện.

Chức năng cần có:

- Hoàn tác một thay đổi.
- Hoàn tác một nhóm thay đổi.
- Khôi phục bản backup gần nhất.
- Xem chi tiết backup.

Không xóa backup nếu trạng thái trước đó chưa được xác minh khôi phục thành công.

### Mốc 5E — Nhóm rủi ro cao

Chỉ triển khai sau khi backup và hoàn tác đã đạt kiểm thử:

- Thay đổi Windows service.
- Thay đổi power plan.
- Tắt hibernation hoặc Fast Startup.
- Thay đổi scheduled task hệ thống.
- Tối ưu GPU theo phần cứng.
- Dọn thành phần Windows.
- Gỡ AppX.

Các mục này phải hiển thị cảnh báo riêng, điều kiện hỗ trợ, yêu cầu quyền Administrator và yêu cầu khởi động lại nếu có.

## 6. Tích hợp bản quyền PMshield

Menu Tối ưu Windows dùng chung `LicenseService` hiện có.

| Trạng thái | Mở menu | Xem trạng thái | Áp dụng | Hoàn tác |
|---|---:|---:|---:|---:|
| Đã kích hoạt | Có | Có | Có | Có |
| Dùng thử còn hạn | Có | Có | Có | Có |
| Hết hạn | Không | Không | Không | Không |
| Đồng hồ sai | Không | Không | Không | Không |
| Lỗi bản quyền | Không | Không | Không | Không |

Khi license mất hiệu lực, menu phải bị khóa cùng quy tắc với WiFi, USB và lịch hiện tại. Không được gọi tiến trình tối ưu khi chưa qua chốt license.

## 7. Quyền Administrator và UAC

PMshield không cần chạy Administrator toàn thời gian chỉ vì có menu tối ưu.

Luồng dự kiến:

1. Kiểm tra license.
2. Đọc trạng thái hiện tại.
3. Hiển thị bản tóm tắt thay đổi.
4. Người dùng xác nhận.
5. Khởi chạy `PMshield.Optimizer.exe` với quyền Administrator.
6. Windows hiển thị UAC.
7. Nhận kết quả và lỗi từ tiến trình phụ.
8. Đọc lại trạng thái sau thao tác.
9. Hiển thị kết quả và yêu cầu khởi động lại nếu cần.

Nếu người dùng hủy UAC, PMshield phải báo rõ thao tác chưa được thực hiện và không ghi nhận thành công.

## 8. Phạm vi chưa làm trong bản đầu

Chưa tích hợp các chức năng sau trong bản đầu:

- Nút **Tối ưu tất cả**.
- Gỡ AppX hàng loạt.
- Tắt Windows Defender.
- Tắt Windows Update.
- Tắt nhiều service cùng lúc.
- Xóa Windows Update hoặc dữ liệu hệ thống hàng loạt.
- Tối ưu GPU khi chưa xác định đúng phần cứng.
- Tự động áp dụng tối ưu theo lịch.
- Tự động áp dụng tối ưu khi khởi động PMshield.

## 9. Kiểm thử

### 9.1. Unit test

- Đọc trạng thái Registry, service và power plan.
- Kiểm tra phiên bản Windows và điều kiện phần cứng.
- Tạo backup đúng dữ liệu.
- Khôi phục đúng giá trị trước đó.
- Không ghi khi điều kiện không phù hợp.
- Hủy giữa chừng vẫn giữ được dữ liệu hoàn tác.
- Chặn thao tác khi license hết hạn hoặc đồng hồ sai.
- Không áp dụng lại khi trạng thái đã đúng.
- Báo lỗi khi bị từ chối quyền.
- Xử lý backup hỏng hoặc thiếu.

### 9.2. UI Automation

- Menu hiển thị đúng tiếng Việt.
- Menu bị khóa khi license không hợp lệ.
- Nhóm tối ưu hiển thị đúng.
- Nhãn rủi ro và mô tả hiển thị đúng.
- Hộp thoại chi tiết cho thấy thay đổi dự kiến.
- Hủy xác nhận không sửa hệ thống và không tạo backup.
- Kết quả áp dụng hiển thị đúng.
- Hủy UAC được báo rõ.
- Hoàn tác trả trạng thái về giá trị cũ.
- Tiến trình lâu không làm treo cửa sổ chính.

### 9.3. Kiểm thử thực tế

Chỉ kiểm thử trên máy thử nghiệm hoặc máy ảo:

1. Tạo System Restore Point.
2. Áp dụng một thay đổi.
3. Khởi động lại nếu cần.
4. Đọc lại trạng thái.
5. Hoàn tác.
6. Khởi động lại lần nữa.
7. Kiểm tra PMshield, WiFi, USB và lịch sử vẫn hoạt động.

Các bài kiểm thử thao tác hệ thống phải có danh sách thay đổi, kết quả trước/sau và cách phục hồi.

## 10. Cấu trúc tệp dự kiến

```text
src/PMshield.App/
  Models/OptimizerModels.cs
  Services/OptimizerService.cs
  Services/OptimizerProcessRunner.cs
  Services/OptimizerLicenseGate.cs
  Views/OptimizerView.xaml
  Views/OptimizerView.xaml.cs
  Views/Dialogs/OptimizerDetailsDialog.xaml
  Views/Dialogs/OptimizerConfirmDialog.xaml
  Assets/optimizerDuck-license.txt

optimizer/
  PMshield.Optimizer.csproj
  Domain/
  Services/
  Revert/
  THIRD-PARTY-NOTICES.md
  LICENSE-GPL-3.0.txt
```

Cấu trúc cuối cùng phụ thuộc vào phương án giấy phép đã được chốt.

## 11. Phiên bản dự kiến

| Phiên bản | Nội dung |
|---|---|
| `0.5.0-preview` | Menu, trang khung, thông tin hệ thống, kiểm tra quyền và license |
| `0.5.1-preview` | Danh sách tối ưu, trạng thái hiện tại và chi tiết thay đổi |
| `0.5.2-preview` | Backup và áp dụng các mục an toàn |
| `0.5.3-preview` | Hoàn tác và lịch sử thay đổi |
| `0.6.0-preview` | Service, power plan và các mục rủi ro cao |
| `0.7.0-preview` | Startup, scheduled task, dọn dẹp và AppX nếu đủ an toàn |

## 12. Điều kiện hoàn thành Mốc 5

Mốc 5 chỉ được đánh dấu hoàn tất khi:

- Menu hoạt động đúng qua luồng UI chính.
- License chặn đúng mọi thao tác tối ưu khi không hợp lệ.
- Mọi thay đổi được áp dụng sau xác nhận rõ ràng.
- Backup được tạo trước khi sửa hệ thống.
- Hoàn tác đã được kiểm thử trên các mục được hỗ trợ.
- UAC và lỗi quyền được xử lý rõ ràng.
- Không có thao tác tự động ngoài ý muốn.
- Kiểm thử UI và unit test đạt đầy đủ.
- README và thông báo giấy phép đã được cập nhật.
- Cách phân phối phần mã GPLv3 đã được chốt.

## 13. Bước bắt đầu sau khi duyệt kế hoạch

1. Chốt phương án giấy phép.
2. Tạo menu và trang khung `Tối ưu Windows`.
3. Thêm mô hình dữ liệu và license gate.
4. Tạo trình chạy tiến trình phụ ở chế độ chỉ đọc.
5. Hiển thị trạng thái hệ thống và danh sách tối ưu thử nghiệm.
6. Build và kiểm thử UI trước khi cho phép thay đổi Windows.
