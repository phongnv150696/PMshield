# PMshield bản .NET (WPF) — bản xem trước

Đây là mã nguồn viết lại PMshield bằng C#/.NET 8 (WPF), phát triển song song với bản Electron.
**Bản Electron 2.6.0 trong `PrivacyShield-win32-x64` vẫn là bản chính thức** cho đến khi bản .NET
có đủ chức năng và được kiểm thử tương đương.

## Cài đặt nhanh (Windows 10/11 x64)

1. Vào trang [Releases](https://github.com/phongnv150696/PMshield/releases/latest), tải file `PMshield-Setup-<phiên bản>.exe`.
2. Chạy file vừa tải, bấm **Yes** khi Windows hỏi quyền quản trị.
3. Bấm **Cài đặt**, chờ cài xong; giữ chọn **Mở PMshield ngay** rồi bấm **Hoàn tất**.
4. PMshield tự cài vào `C:\Program Files\PMshield`, tạo lối tắt Desktop/Start Menu và mở sẵn quyền quản trị để đặt lịch USB khi đăng nhập.

## Có gì mới ở 0.5.13

- Kiểm tra cập nhật qua trang phát hành nếu GitHub giới hạn lượt truy vấn API.

## Có gì mới ở 0.5.12

- Đổi tên menu **Kiểm tra an toàn máy** thành **Kiểm tra an toàn**, dùng icon khiên có dấu tích riêng.

## Có gì mới ở 0.5.11

- **Kiểm tra an toàn máy** hiển thị đường dẫn tệp chạy; bấm đúp vào ô để xem và sao chép nội dung đầy đủ.
- Khi cuộn bảng dài, tên các cột vẫn hiển thị; cột thời điểm ở bảng **Lỗi ứng dụng** gọn hơn.

## Có gì mới ở 0.5.9

- Thêm **Kiểm tra an toàn máy** với cột **Mức chú ý** ở các bảng có đánh giá, danh sách bảng và tiêu đề luôn thấy khi cuộn.
- Kiểm tra chỉ đọc; có thể lọc kết quả, mở lần kiểm tra đã lưu và xuất báo cáo Excel.

## Có gì mới ở 0.5.8

- Cho phép xóa bản ghi thiết bị ngoại vi đã ngắt kết nối, kể cả USB JTAG/serial, hub USB và các mục SD/microSD có trong danh sách. Thiết bị đang kết nối không thể chọn để xóa.

## Có gì mới ở 0.5.7

- Quét thiết bị qua cổng USB/USB-C bên ngoài, đầu đọc và thẻ SD/microSD; hiển thị màn hình HDMI đang hoạt động. Bỏ qua các linh kiện dùng USB nội bộ.

## Có gì mới ở 0.5.6

- Phân loại đúng đầu đọc thẻ thông minh USB (CCID); không còn hiển thị nhầm thành ổ cứng.

## Có gì mới ở 0.5.5

- Chỉ hiển thị Lịch sắp tới, Lần gần nhất và Kết quả trong **Lên lịch quét**. Đã bỏ ô tóm tắt khỏi các tab USB, WiFi và Hoạt động.

## Có gì mới ở 0.5.3

- Sửa lỗi mở tab **Dọn dẹp** bị đứng hình rồi tự thoát (sự kiện XAML bị obfuscate đổi tên).
- Sửa các chức năng không hoạt động sau khi obfuscate: quét/nhập dữ liệu JSON ở Dọn dẹp, Hoạt động, Khôi phục tệp và lịch quét; lưu tùy chọn nâng cao; ghi nhớ giao diện.
- Bộ cài đặt tự mở PMshield bằng quyền quản trị sau khi cài để đặt lịch USB khi đăng nhập ngay.
- Bấm vào dòng ở tab Khôi phục tệp cập nhật khung xem trước bình thường.

## Trạng thái hiện tại — 0.5.13

Đã có:

- Khung ứng dụng WPF: thanh đầu tối `#0b1216` với logo `lgo.png` và chữ **PMshield** 32px Consolas,
  thanh điều hướng bên trái, thanh trạng thái dưới cùng, icon cửa sổ `pmshield.ico`.
  Nút **Giao diện tối / Giao diện sáng** ở thanh đầu, cạnh số ngày dùng thử, đổi màu ngay và ghi nhớ lựa chọn.
- **Trang chủ thông tin máy** đọc trực tiếp từ Windows:
  - CPU: tên bộ xử lý (`ProcessorNameString`) và số bộ xử lý logic.
  - RAM: tổng dung lượng và dung lượng còn trống (`GlobalMemoryStatusEx`).
  - Hệ điều hành: tên, phiên bản, bản dựng, kiến trúc (registry + `Environment`).
  - Bộ nhớ lưu trữ: các ổ cố định/loại bỏ được, nhãn, dung lượng trống/tổng và thanh sử dụng.
  - Nút **Cập nhật** để đọc lại thông tin.
- **Lịch sử WiFi** (dùng lại `cleaner.ps1`, `wifi-history.ps1`, `wifi-native.cs` của bản Electron):
  - Chỉ quét khi bấm **Quét** (chưa tự quét khi mở tab); hiển thị tên mạng, bảo mật,
    lần kết nối gần nhất, trạng thái (Đã lưu / Chỉ lịch sử / Chính sách) và thao tác.
  - Cảnh báo “Một phần lịch sử cần quyền quản trị để xem.” khi Windows không trả đủ lịch sử.
  - Bấm vào dòng để chọn; giữ **Ctrl** hoặc **Shift** để chọn nhiều. Có nút **Chọn tất cả** / **Bỏ chọn tất cả**. Mục không thể xóa chỉ để xem,
    nhãn “Chỉ xem” và lý do.
  - Xóa mục đã chọn hoặc xóa từng dòng sau hộp thoại xác nhận (tiêu điểm mặc định ở **Hủy**);
    sau khi xóa, danh sách tự cập nhật và quét lại.
  - Nếu Windows từ chối vì thiếu quyền quản trị: hộp thoại “Không thể xóa một số mục WiFi” cho phép
    **Thử lại N mục với quyền quản trị** (UAC). Các mục bị bỏ qua vì lý do khác hiện trong hộp thoại
    “Một số mục chưa xóa”.
  - Khi chạy bằng quyền quản trị có thể xóa cả hồ sơ `wlan:` lẫn bản ghi lịch sử `history:`;
    script gốc giữ nguyên quy tắc không quên WiFi đang kết nối.
- **Lịch sử USB** (dùng lại `cleaner.ps1`, `usb-history.ps1`):
  - Quét thiết bị qua USB-A hoặc USB-C có dữ liệu, đầu đọc và thẻ SD/microSD Windows nhận diện,
    cùng màn hình HDMI đang hoạt động. Kết quả không chứng minh đã truyền tệp hoặc cho biết hình dạng cổng USB.
  - Thiết bị đang kết nối không thể chọn để xóa. Các bản ghi thiết bị đã ngắt kết nối có thể chọn,
    bao gồm cả USB JTAG/serial, hub USB và thẻ SD/microSD.
  - Bấm vào dòng để chọn, giữ **Ctrl** hoặc **Shift** để chọn nhiều. Xóa mục đã chọn hoặc xóa từng dòng
    sau hộp thoại xác nhận.
  - Xóa USB luôn yêu cầu quyền Administrator (hộp thoại UAC); báo lỗi rõ nếu hủy UAC; sau khi xóa
    cập nhật danh sách, đánh số lại và hiện chi tiết mục chưa xóa (nếu có).
- **Lên lịch quét** trên thanh điều hướng: đặt lịch riêng cho **Hoạt động**, **Lịch sử USB** và **Lịch sử WiFi**.
  - Cả ba mục đều có **Chỉ quét**. Chọn **Hằng ngày** hoặc **Hằng tuần** để chạy khi ứng dụng đang mở,
    hoặc **Khi đăng nhập Windows** để chạy nền khoảng 30 giây sau khi vào tài khoản.
    Trang **Lên lịch quét** hiển thị lịch và kết quả lần chạy gần nhất. Với lịch chạy nền khi ứng dụng
    đang đóng, kết quả lưu là trạng thái và số mục; mở trang lịch sử để quét lại và xem danh sách mới.
  - Với WiFi hoặc USB, quét và chọn mục đủ điều kiện ở trang lịch sử trước khi đặt lịch xóa.
    Hộp thoại cho giữ các mục đã lưu hoặc dùng các mục vừa chọn, yêu cầu đồng ý phạm vi và có nút **Tắt lịch**.
    Lịch chỉ xóa các mục đã đồng ý mà Windows vẫn cho phép xóa ở thời điểm chạy.
  - Hoạt động có thể xóa lịch sử tệp gần đây, Mở/Lưu và hộp thoại Run của tài khoản hiện tại.
    Lịch xóa hoạt động và nút xóa từng mục trên trang Hoạt động có phạm vi riêng.
  - **Xóa USB khi đăng nhập** chạy bằng quyền quản trị. Cách dễ nhất là cài bằng bộ cài
    `PMshield-Setup-*.exe` (tự cài vào `%ProgramFiles%\PMshield` và mở sẵn quyền quản trị);
    hoặc dùng bản ZIP tự chứa Windows x64 cài đúng thư mục `%ProgramFiles%\PMshield` rồi mở
    `PMshield.exe` bằng **Run as administrator** từ chính tài khoản Windows sẽ dùng lịch.
    Chọn **Lên lịch quét → Lịch sử USB → Thiết lập → Khi đăng nhập Windows → Lưu lịch**.
    Khi đã lưu, lịch chạy nền, không hỏi UAC ở mỗi lần đăng nhập. Lần sau cần sửa hoặc tắt lịch,
    mở bản cài bằng quyền quản trị (chuột phải lối tắt → **Run as administrator**).
  - Bản chạy thử từ Desktop vẫn hỗ trợ quét lúc đăng nhập và lịch theo giờ. Lịch xóa USB theo giờ
    vẫn cần PMshield mở bằng quyền quản trị. Cả lịch quét lẫn xóa đều kiểm tra bản quyền.
  - Lịch thường của WiFi/USB giữ định dạng Electron tại `%APPDATA%\wifi-usb-eraser\history-schedules`.
    Bản Electron bỏ qua lịch đăng nhập của PMshield .NET.
- **Bản quyền và kích hoạt** (tương thích hoàn toàn với `licensing.js` của bản Electron):
  - Dùng thử 7 ngày theo mã máy: SHA-256 của `MachineGuid` (đọc registry 64-bit) dưới dạng
    `XXXXXXXX-XXXXXXXX-XXXXXXXX-XXXXXXXX`, mã máy khớp với bản Electron trên cùng máy.
  - Mã kích hoạt `PM1-...` ký Ed25519, xác minh bằng khóa công khai trong `Assets\license-public.pem`
    **dùng chung với bản Electron**; thuật toán Ed25519 viết thuần C# theo RFC 8032 (không cần gói ngoài),
    đã đối chiếu với vector chuẩn RFC và chữ ký tạo bởi `node:crypto` của Electron.
  - Trạng thái lưu trong `%ProgramData%\PMshield` cùng định dạng tệp với bản Electron
    (`trial.json`, `activation.key`, `seen-<ngày>`): hai bản đọc chung dữ liệu, cài bản nào cũng giữ nguyên
    thời gian dùng thử và trạng thái kích hoạt.
  - Chống lùi ngày: phát hiện đồng hồ lùi quá 60 giây hoặc dấu ngày tương lai (`seen-<ngày>`), ghi dấu
    từng ngày sử dụng; dùng thử tính theo mốc `startedAt` + 7 ngày.
  - Hết hạn/đồng hồ sai/lỗi lưu trữ: vẫn mở được ứng dụng nhưng **chỉ còn tab Giới thiệu**; mọi thao tác
    nghiệp vụ (Quét, Xóa, Lên lịch, đọc/ghi lịch, lịch tự động) bị chặn kèm thông báo
    “Hãy mở mục Giới thiệu để kích hoạt PMshield.”; hộp thoại đang mở bị đóng lại; lịch tự động ghi
    lần chạy “Đã bỏ qua vì PMshield chưa được kích hoạt.”.
  - Nút trạng thái trên thanh đầu (badge): “Đã kích hoạt” / “Dùng thử · N ngày” / “Hết hạn dùng thử” /
    “Kiểm tra ngày giờ” / “Kiểm tra bản quyền”; bấm để mở trang Giới thiệu; làm mới khi khởi động,
    khi tập trung cửa sổ và mỗi 30 giây.
  - Trang **Giới thiệu & Bản quyền**: trạng thái bản quyền, mã định danh máy kèm nút **Sao chép mã**,
    ô nhập mã kích hoạt (tối đa 120 ký tự, tự trim), nút **Kích hoạt** với phản hồi từng bước
    (“Đang kiểm tra mã…”, “Kích hoạt thành công…”, “Mã kích hoạt không hợp lệ hoặc dành cho máy khác.”),
    dòng liên hệ cấp mã **0378528523**, nút **Giấy phép bên thứ ba** (TestDisk & PhotoRec GPL-2.0,
    FluentCleaner.Core MIT, Winapp2.ini CC-BY-SA-4.0). Sau khi kích hoạt, ô nhập mã tự ẩn.
- **Hoạt động**: **Quét lại** đọc nhật ký LastActivityView và danh sách Tệp gần đây.
  Chọn một dòng hoặc giữ Ctrl/Shift để chọn nhiều, rồi bấm **Xóa mục đã chọn**.
  Nút này chỉ bỏ lối tắt đã chọn khỏi Tệp gần đây; tệp/thư mục gốc và các dòng **Chỉ xem** được giữ nguyên.
- **Dọn dẹp**: Winapp2 phát hiện ứng dụng, nhóm quy tắc, phân tích tệp/Registry và ước lượng dung lượng.
  Tự phân tích sau khi quét hoặc đổi mục đã chọn. Có xem mẫu đường dẫn, hủy phân tích, xác nhận, kết quả, loại trừ và lịch sử.
- **Khôi phục tệp**: quét theo ổ đĩa và loại tệp. Quét nhanh đọc Thùng rác, ảnh bộ nhớ đệm và lối tắt;
  quét sâu đọc thêm nhật ký NTFS và chạy PhotoRec. Dấu vết chỉ để xem. Tệp được chọn sẽ được sao chép
  vào thư mục đích do người dùng chọn, đổi tên khi trùng và giữ nguyên Thùng rác.
  - **Xóa triệt để tệp đã chọn…** ghi đè nội dung rồi xóa những tệp còn khả dụng trong danh sách đã xác nhận.
    Tệp từ bộ nhớ đệm hoặc PhotoRec chỉ xóa bản tìm được. Mục chỉ còn dấu vết và các tệp không đủ điều kiện sẽ được giữ lại.
  - **Làm sạch vùng trống…** áp dụng cho cả ổ đang chọn, gồm dữ liệu đã xóa ngoài danh sách quét. PMshield báo dung lượng
    dự kiến và phần dự phòng trước khi chạy, hiển thị tiến độ, cho phép dừng và tự dọn tệp ghi tạm.
    Ghi đè chỉ giúp giảm khả năng khôi phục; không bảo đảm xóa vật lý trên SSD.
- Winapp2 và PhotoRec cần **Node.js 22+** (vị trí cài mặc định trên Windows, hoặc node.exe trong Backend).
  PhotoRec còn cần quyền quản trị và thư mục làm việc trên ổ đĩa khác. Tệp thô PhotoRec tìm được mặc định được giữ
  ở thư mục làm việc riêng, đường dẫn hiển thị sau khi quét. Giấy phép thành phần đi kèm nằm trong Backend.
- Hỗ trợ DPI theo từng màn hình (`PerMonitorV2`), cửa sổ mặc định 1180×720 nằm gọn trong vùng làm việc
  1366×728.

Tối ưu Windows vẫn theo kế hoạch riêng.

## Cấu trúc

```
PMshield.sln
NuGet.Config                     # thư mục gói NuGet đặt trên ổ D
chay-thu.cmd                     # build và chạy bản Release
backend/                         # bản sao backend và công cụ từ Electron, dùng riêng cho .NET
  cleaner.ps1                    # điều phối quét/xóa WiFi, USB
  wifi-history.ps1, wifi-native.cs
  usb-history.ps1
src/PMshield.App/
  App.xaml(.cs)                  # tài nguyên giao diện dùng chung
  MainWindow.xaml(.cs)           # khung ứng dụng, điều hướng, badge bản quyền, bộ hẹn lịch dùng chung, toast, chờ lịch khi đóng
  app.manifest                   # DPI, tương thích Windows 10/11
  AssemblyInfo.cs                # InternalsVisibleTo cho bộ kiểm thử
  Models/NavItem.cs              # mục điều hướng + bộ icon nét vẽ (hỗ trợ khóa mục khi hết hạn)
  Models/WifiHistoryEntry.cs     # dữ liệu một mục WiFi
  Models/UsbHistoryEntry.cs      # dữ liệu một thiết bị USB
  Models/HistorySchedule.cs      # mô hình lịch WiFi/USB và trạng thái lịch (kế tiếp, lần chạy gần nhất)
  Models/LicenseModels.cs        # trạng thái bản quyền và kết quả kích hoạt
  Services/ComputerInfo.cs       # đọc thông tin phần cứng, hệ điều hành, ổ đĩa
  Services/HistoryBackend.cs     # gọi powershell.exe, đọc JSON, khóa theo phạm vi, nâng quyền UAC, xóa theo lịch
  Services/HistoryScheduler.cs   # bộ hẹn giờ 10 giây, đọc/ghi lịch JSON tương thích Electron, chạy lịch
  Services/LicenseService.cs     # bản quyền/kích hoạt: mã máy, dùng thử 7 ngày, seen-<ngày>, kích hoạt PM1-
  Services/Ed25519Verifier.cs    # xác minh chữ ký Ed25519 (RFC 8032) thuần C#
  Views/HomeView.xaml(.cs)       # trang chủ thông tin máy
  Views/WifiHistoryView.xaml(.cs)# trang lịch sử WiFi (kèm dòng tóm tắt lịch)
  Views/UsbHistoryView.xaml(.cs) # trang lịch sử USB (kèm dòng tóm tắt lịch)
  Views/ToastHost.xaml(.cs)      # thông báo nổi góc dưới bên phải (thành công / thông tin / cảnh báo / lỗi)
  Views/NoticeUi.cs              # thanh thông báo nội tuyến (thành công/cảnh báo/lỗi)
  Views/Dialogs/ListDialog.xaml(.cs) # hộp thoại xác nhận / chi tiết dạng danh sách
  Views/HistorySchedulesView.xaml(.cs) # mục Lên lịch quét
  Views/Dialogs/ScheduleDialog.xaml(.cs) # hộp thoại thiết lập từng lịch
  Views/AboutView.xaml(.cs)      # trang Giới thiệu & Bản quyền (trạng thái, mã máy, nhập mã, giấy phép)
  Views/ActivityView.xaml(.cs)   # nhật ký hoạt động gần đây
  Views/CleanerView.xaml(.cs)    # dọn dẹp dấu vết Windows
  Views/RecoveryView.xaml(.cs)   # quét và sao chép tệp đã tìm được
  Views/PlaceholderView.xaml(.cs)# trang giữ chỗ cho các mục khác
  Assets/lgo.png, pmshield.ico   # nhúng vào ứng dụng
  Assets/license-public.pem      # khóa công khai Ed25519 dùng chung với bản Electron (nhúng resource)
```

`PMshield.App.csproj` liên kết 4 tệp trong `backend/` thành `Content` và sao ra thư mục `Backend\`
cạnh `PMshield.exe`. Các script này được dùng nguyên trạng từ bản Electron; lớp C# chỉ lo gọi tiến trình,
đọc JSON, khóa thao tác và nâng quyền khi cần.

## Build và chạy thử

Yêu cầu: .NET 8 SDK đã đặt tại `D:\PMshield-dotnet-sdk\dotnet.exe` (không có trên `PATH`).
Các gói NuGet dùng chung được trỏ vào `D:\PMshield-dotnet-sdk\packages` bởi `NuGet.Config` để tiết kiệm ổ C.

```powershell
# Build
& 'D:\PMshield-dotnet-sdk\dotnet.exe' build 'C:\Users\Admin\Desktop\PMshield-dotnet\PMshield.sln' -c Debug --nologo -v:minimal

# Chạy thử (cách thuận tiện nhất)
.\chay-thu.cmd
```

Hoặc chạy trực tiếp:

```powershell
$env:DOTNET_ROOT = 'D:\PMshield-dotnet-sdk'   # bắt buộc khi chạy exe khung phụ thuộc
.\src\PMshield.App\bin\Debug\net8.0-windows\PMshield.exe
# hoặc: & 'D:\PMshield-dotnet-sdk\dotnet.exe' .\src\PMshield.App\bin\Debug\net8.0-windows\PMshield.dll
```

Lưu ý: SDK được chuyển sang ổ D nên Windows chưa đăng ký runtime toàn máy; vì vậy cần đặt `DOTNET_ROOT`
như trên (hoặc dùng `chay-thu.cmd`). Khi phát hành chính thức, bản .NET sẽ được publish **self-contained**
để chạy không cần cài runtime.

### Bộ cài đặt Windows (khuyến nghị)

Mỗi bản phát hành tạo thêm `PMshield-Setup-<version>.exe` bằng Inno Setup 6 (workflow dùng sẵn Inno Setup trên `windows-latest`):

- Cài vào `%ProgramFiles%\PMshield` (Program Files 64-bit), tạo lối tắt Desktop và Start Menu, kèm mục **Gỡ cài đặt PMshield** trong Start Menu.
- Sau khi cài, tự mở PMshield bằng quyền quản trị để đặt lịch USB khi đăng nhập ngay, không cần mở lại bằng Run as administrator.
- Khi gỡ cài đặt, xóa các tác vụ `PMshield-history-*` và thư mục `AdminSchedules`.

Build thử bộ cài từ máy phát triển (sau khi đã publish vào `publish\PMshield-win-x64`):

```powershell
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" /DAppVersion=0.5.13 .\installer\PMshield.iss
```

## Phát hành tự động lên GitHub

Từ giờ, **mỗi lần commit và push lên branch `main`**, GitHub sẽ tự động:

1. **Build** ứng dụng ở chế độ Release
2. **Obfuscate** `PMshield.dll` bằng Obfuscar
3. **Publish** bản self-contained Windows x64
4. **Đóng gói** file ZIP, bộ cài `PMshield-Setup-<version>.exe` và checksum SHA-256
5. **Tạo/cập nhật Git tag** và **GitHub Release**
6. **Tải lên** file ZIP, bộ cài và checksum

Người dùng chỉ cần nhấn nút **"Kiểm tra cập nhật"** trong ứng dụng (trang Giới thiệu & Bản quyền) để tải bộ cài bản mới nhất (bản cũ hơn không có bộ cài sẽ dùng ZIP).

### Cách hoạt động

Workflow tự động tại [.github/workflows/release.yml](.github/workflows/release.yml) sẽ chạy khi:

- Có commit mới trên branch `main` (thay đổi trong `src/`, `backend/`, `installer/` hoặc workflow)
- Hoặc được chạy thủ công từ tab Actions trên GitHub

Workflow sử dụng GitHub Actions runner miễn phí của GitHub (windows-latest), không cần máy chủ riêng.

### Xem lịch sử build

Sau khi push code, vào tab **Actions** trên GitHub để xem tiến trình build:

1. Chọn workflow **"Auto Build and Release"**
2. Xem log của lần chạy gần nhất để biết trạng thái
3. Nếu thành công, vào tab **Releases** để tải bản mới

### Phát hành thủ công (nếu cần)

Nếu muốn chạy build thủ công không cần commit mới:

1. Vào tab **Actions** trên GitHub
2. Chọn workflow **"Auto Build and Release"**
3. Bấm **"Run workflow"** → chọn branch `main` → **Run workflow**

### Lưu ý về phiên bản

Phiên bản được đọc từ file [PMshield.App.csproj](src/PMshield.App/PMshield.App.csproj) (dòng `<Version>0.5.13</Version>`).

Khi phát hành phiên bản mới:

1. Cập nhật `<Version>` trong csproj (ví dụ: `0.5.13`)
2. Commit và push thay đổi
3. GitHub sẽ tự động build và tạo release với tag `v0.5.13` (kèm ZIP, bộ cài và checksum)

### Kiểm tra cập nhật trong ứng dụng

Người dùng mở ứng dụng → vào tab **Giới thiệu & Bản quyền** → bấm **"Kiểm tra cập nhật"**:

- Nếu có bản mới: ứng dụng sẽ tải và khởi chạy trình cập nhật
- Nếu đã là bản mới nhất: hiển thị thông báo "Bạn đang dùng phiên bản mới nhất"

Ứng dụng tự động kiểm tra GitHub Releases API để tìm bản mới nhất.

## Phát hành thủ công bằng script (tùy chọn)

Nếu muốn build và phát hành từ máy local thay vì chờ GitHub Actions, có thể dùng script:

```powershell
$env:DOTNET_ROOT = 'D:\PMshield-dotnet-sdk'

# Xác thực GitHub một lần (chỉ cần làm lần đầu)
gh auth login

# Phát hành phiên bản mới (đổi 0.5.1 thành số phiên bản mong muốn)
.\tools\publish-github-release.ps1 -Version 0.5.1 -DotnetPath 'D:\PMshield-dotnet-sdk\dotnet.exe'
```

Script này sẽ tự động thực hiện toàn bộ quy trình tương tự GitHub Actions nhưng trên máy local.

## Kiểm thử đã thực hiện

### Mốc 1

- Build Debug: 0 cảnh báo, 0 lỗi.
- Chạy thật trên Windows 10 Pro 19045: cửa sổ 1180×720 nằm trong vùng làm việc 1366×728.
- Đọc đúng thông tin máy thật: `Intel(R) Core(TM) i5-6300U CPU @ 2.40GHz`, 4 bộ xử lý logic,
  RAM `7.89 GB`, `Windows 10 Pro` 22H2 bản dựng `19045.6466`, ổ `C:` và `D: — Data` với dung lượng đúng.
- Chọn lần lượt cả 7 tab bằng UI Automation: đều hiển thị đúng nội dung, không lỗi runtime.
- Tên các mục điều hướng được trình đọc màn hình đọc đúng tiếng Việt (không đọc tên lớp).
- Bấm **Cập nhật** đọc lại thông tin thành công.

### Mốc 2

- Build Debug: 0 cảnh báo, 0 lỗi; 4 tệp backend được sao ra `bin\Debug\net8.0-windows\Backend\`.
- Quét WiFi thật (không nâng quyền): khoảng 2 giây, ra 6 mạng đã lưu với đủ tên, bảo mật, lần kết nối
  gần nhất, trạng thái; hiện cảnh báo “Một phần lịch sử cần quyền quản trị để xem.”, trạng thái
  “6 mục WiFi · Lịch sử chưa đầy đủ”.
- Quét USB thật: khoảng 4 giây, 68 thiết bị (12 đang kết nối, 54 xóa được, 5 ổ lưu trữ trong đó 4 ổ
  đủ điều kiện chọn). Giao diện hiện đúng 12 nhãn “Đang kết nối”, 2 nhãn “Chỉ xem”, 54 nút
  “Xóa lịch sử”; ô chọn của thiết bị đang cắm bị khóa kèm lý do.
- Kiểm thử bằng UI Automation: chọn/bỏ chọn từng mục; **Chọn tất cả** / **Bỏ chọn tất cả** hoạt động
  đúng (WiFi: 6 mục; USB: 4 ổ lưu trữ, không chọn thiết bị đang cắm hay hub); nhãn “Đã chọn N” và nút
  “Xóa mục đã chọn (N)” cập nhật đúng.
- Mở hộp thoại xác nhận WiFi (xóa lẻ) và USB (xóa lẻ, xóa 4 ổ lưu trữ): nội dung đúng, tiêu điểm mặc định
  vào **Hủy**; bấm **Hủy** đóng hộp thoại và không thay đổi dữ liệu.
- Kiểm thử luồng xóa WiFi đầu-cuối bằng bản sao build trong thư mục tạm với `Backend` giả
  (không đụng dữ liệu thật):
  - Xóa 2/2 mục đã chọn: danh sách tự quét lại còn 1 mục khóa, báo “Đã xóa 2/2 mục WiFi.”.
  - Xóa lẻ 1/1 mục: báo thành công, danh sách còn 2 mục.
  - Mục bị từ chối vì lý do khác: hộp thoại “Một số mục chưa xóa” liệt kê lý do, giữ nguyên lựa chọn.
  - Mục bị từ chối vì thiếu quyền: hộp thoại “Không thể xóa một số mục WiFi” có nút
    “Thử lại 1 mục với quyền quản trị”.
- **Chưa kiểm thử thật** (cần quyền Administrator/UAC và tránh sửa dữ liệu người dùng): xóa WiFi thật,
  xóa USB thật, luồng nâng quyền UAC và trường hợp hủy UAC. Cần kiểm thử có kiểm soát các luồng này
  trước khi phát hành bản .NET chính thức.

### Mốc 3

- Build Debug: 0 cảnh báo, 0 lỗi.
- Kiểm thử scheduler và backend giả (thư mục tạm, `Backend` giả không đụng dữ liệu thật): **108/108 đạt** —
  kiểm tra dữ liệu vào lịch, tính lần chạy kế tiếp, định dạng JSON đọc/ghi chéo với Electron, bỏ qua khi
  chưa tới giờ/đã lưu trong phút hiện tại, lỗi quét, xóa WiFi theo lịch (đủ/thiếu mục, không còn mục đủ
  điều kiện, Windows không xác nhận, lịch đổi revision giữa chừng), USB thiếu quyền quản trị, khóa
  Start/Stop và các chốt an toàn của `CleanScheduledAsync`.
- Kiểm thử giao diện bằng UI Automation (**91/91 đạt**) trên bản sao build + backend giả, dùng
  `PMSHIELD_SCHEDULE_DIR` trỏ thư mục tạm (không ghi gì vào `%APPDATA%` thật):
  - Nút **Lên lịch** trên tab WiFi/USB, hộp thoại mặc định (Hằng ngày / 20:00 / Chỉ quét, ẩn phần xóa và
    nút **Tắt lịch**), chọn “Quét và xóa mục đã chọn” thì hiện ghi chú, danh sách mục đích, ô đồng ý
    (mặc định chưa tick, nút **Lưu lịch** bị khóa), đổi thao tác/phạm vi thì tick bị xóa lại.
  - Lưu lịch WiFi (Hằng tuần / Thứ Sáu / 23:45, 2 mục đang chọn) và USB (Hằng tuần / Chủ Nhật / 21:05):
    tệp `wifi-schedule.json` / `usb-schedule.json` đúng thứ tự khóa, UTF-8 không BOM, giữ nguyên tiếng Việt,
    `savedAt`/`revision` đúng; toast “Đã lưu lịch.” tự ẩn; dòng tóm tắt hiện lần chạy kế tiếp.
  - Mở lại: nạp đúng giá trị đã lưu, có **Tắt lịch**, phạm vi “Giữ 2 mục đã lưu trong lịch”, đổi phạm vi
    sang mục đang chọn rồi quay lại đều đúng; lưu lại đổi `revision`; **Tắt lịch** ghi
    `{"enabled":false,"savedAt":...,"revision":...}` và ẩn dòng tóm tắt; giờ không hợp lệ (`25:00`) báo
    “Không lưu được lịch…” và không sửa tệp; phím Esc và nút × đóng hộp thoại không đổi tệp.
  - Đọc được lịch kiểu Electron có sẵn (`wifi-schedule.json` + `wifi-last-run.json`): dòng tóm tắt hiện
    đúng lần chạy kế tiếp và “Lần gần nhất …”.
- Kiểm thử lịch tự chạy đầu-cuối bằng UI Automation (**69/69 đạt**), giờ hẹn đặt bằng phút hiện tại:
  - **Chỉ quét** WiFi: mở app là tự quét, danh sách hiện 5 mục không cần bấm Quét, toast “Đã quét 5 mục.”,
    dòng tóm tắt có lần kế tiếp và lần gần nhất, `wifi-last-run.json` đúng định dạng
    (`at` = đầu phút hiện tại, `message`, `failed:false`), có tệp đánh dấu `wifi-run-YYYY-M-D`; các lượt
    kiểm tra sau 10 giây không chạy lại và không quét lại.
  - **Quét và xóa** WiFi: lịch chứa 4 ID (2 mục đã lưu đủ điều kiện, 1 mục “Chỉ lịch sử”, 1 mục bị khóa) —
    chỉ xóa đúng 2 mục đủ điều kiện, 3 mục còn lại giữ nguyên, tệp `options.json` gửi đi đúng
    `{"scheduledWifi":true,"wifiIds":[...2 ID...]}`, toast và tóm tắt “Đã quét 5 mục. Đã xóa 2 mục.”;
    các lượt sau không quét/xóa lại.
  - **Quét và xóa** USB khi không có quyền quản trị: tự quét 4 thiết bị, cảnh báo “Đã quét 4 mục. Mở
    PMshield bằng quyền quản trị để xóa USB tự động.”, `usb-last-run.json` có `failed:true`, không gọi xóa.
  - Lịch bị đổi `revision` ngay trong lúc quét: dừng trước khi xóa, không gọi xóa, giữ nguyên 5 mục, cảnh
    báo “Đã quét 5 mục. Đã dừng trước khi xóa vì lịch hoặc giấy phép đã thay đổi.”, `failed:true`.
  - Lịch hẹn giờ khác: không quét, không tạo tệp đánh dấu/last-run, tóm tắt chỉ hiện lần kế tiếp.
  - Đóng cửa sổ khi lịch đang quét: cửa sổ bị khóa, thanh trạng thái ghi “Đang hoàn tất thao tác đã hẹn…”,
    ứng dụng chờ quét xong mới thoát (mã thoát 0) và vẫn ghi `wifi-last-run.json`.
- **Chưa kiểm thử thật**: xóa WiFi/USB theo lịch trên dữ liệu thật; nhánh xóa USB thành công theo lịch cần
  chạy PMshield bằng quyền quản trị (chỉ mới kiểm thử nhánh thiếu quyền và luồng WiFi qua backend giả).

### Mốc 4

- Build Debug: 0 cảnh báo, 0 lỗi.
- Kiểm thử đơn vị `LicenseService` + `Ed25519Verifier` (**134/134 đạt**, thư mục tạm, không đụng
  `%ProgramData%\PMshield` thật):
  - Ed25519: vector chuẩn RFC 8032 (thông điệp rỗng và 1 byte), từ chối S ≥ L, y không chuẩn, sai độ dài;
    xác minh đúng chữ ký `PM1-` tạo bởi `node:crypto` của bản Electron, từ chối mã khác máy và mọi byte
    chữ ký bị sửa.
  - Mã máy: khớp kết quả `reg.exe query ... MachineGuid /reg:64` của bản Electron trên máy thật
    (`D84FA7CB-…`), chấp nhận GUID chữ hoa/khoảng trắng, từ chối GUID rỗng/sai định dạng; đọc ổn định
    qua nhiều lần gọi.
  - Dùng thử: tạo `trial.json` đúng byte với bản Electron (không BOM), tạo dấu `seen-<ngày>` rỗng; gọi
    lại không ghi đè; `daysLeft` đúng tại các mốc +10 ngày, còn 1 ms, hết hạn và sau hết hạn; khởi động
    lại dùng đúng `startedAt` cũ; không sót tệp `.tmp`.
  - Đồng hồ: lùi 60.001 ms phát hiện `clock`, lùi đúng 60 giây vẫn cho dùng; dấu `seen-` tương lai phát
    hiện lùi ngày; tên `seen-` sai regex bị bỏ qua.
  - Kích hoạt: khóa đúng máy (kèm khoảng trắng/xuống dòng) lưu `activation.key` đúng nội dung đã trim;
    khóa máy khác sai khóa bị từ chối và không tạo tệp; giới hạn 120 ký tự kiểm tra trước trim; 12 biến thể
    khóa lỗi đều bị từ chối; kích hoạt lặp lại không ghi đè; nhiều yêu cầu đồng thời được tuần tự hóa;
    kích hoạt thành công thắng cả đồng hồ sai/dấu ngày tương lai.
  - Lỗi lưu trữ: 13 dạng `trial.json` hỏng, `trial.json` là thư mục/quá 1024 byte, `activation.key` là
    thư mục/quá 1024 byte, thư mục không tạo được → trạng thái `error` kèm đúng thông báo; `activation.key`
    hỏng thì rơi về dùng thử; lỗi đọc mã máy không lưu đệm lỗi (lần sau đọc lại được).
  - Chốt license trong lịch: `GetStatusAsync`/`SetAsync` của scheduler bị chặn khi chưa đủ điều kiện;
    lịch đến giờ nhưng hết hạn ghi “Đã bỏ qua vì PMshield chưa được kích hoạt.” (`failed:true`) mà không
    gọi backend; mất hiệu lực giữa lúc quét → dừng trước khi xóa, không gọi xóa, ghi “Đã dừng trước khi
    xóa vì lịch hoặc giấy phép đã thay đổi.”.
- Kiểm thử giao diện bằng UI Automation trên bản build Debug với backend giả, thư mục license tạm
  (`PMSHIELD_LICENSE_DIR`) và cặp khóa thử nghiệm (`PMSHIELD_LICENSE_PUBLIC_KEY_FILE`, chữ ký tạo bởi
  `node:crypto`) — không đụng `%ProgramData%\PMshield` thật; mã máy là mã thật của máy:
  - Dùng thử mới: badge “Dùng thử · 7 ngày”, trang Giới thiệu hiện “Còn 7 ngày dùng thử · Hết hạn …”,
    ô mã máy điền đúng mã thật, **Sao chép mã** đưa mã máy vào clipboard kèm phản hồi “Đã sao chép mã máy.”.
  - Kích hoạt: mã của máy khác bị từ chối đúng thông báo; mã đúng máy kích hoạt thành công — badge
    “Đã kích hoạt”, `activation.key` đúng nội dung, trang hiện “Đã kích hoạt cho máy này.”, ô nhập mã ẩn đi.
  - Hết hạn: badge “Hết hạn dùng thử”, điều hướng chỉ còn Giới thiệu (Trang chủ/WiFi/USB khóa), ứng dụng
    tự về trang Giới thiệu, trạng thái “Đã hết 7 ngày dùng thử…”, nhập mã đúng mở khóa tất cả tab ngay.
  - Đồng hồ sai: badge “Kiểm tra ngày giờ” + thông báo chỉnh ngày giờ, tab bị khóa, kích hoạt vẫn được.
  - Chặn thao tác: hết hạn không gọi backend nào (không có lượt quét nào), mã sai vẫn giữ khóa tab.
  - Lịch tự động: hết hạn thì lịch đến giờ ghi “Đã bỏ qua vì PMshield chưa được kích hoạt.”, không quét;
    dùng thử hợp lệ thì lịch chạy bình thường và ghi `wifi-last-run.json`.
- **Ghi chú**: hai biến môi trường `PMSHIELD_LICENSE_DIR`/`PMSHIELD_LICENSE_PUBLIC_KEY_FILE` chỉ tồn tại
  trong bản Debug (rẽ nhánh `#if DEBUG`) để kiểm thử không đụng dữ liệu thật; bản Release luôn dùng
  `%ProgramData%\PMshield` và khóa công khai nhúng trong ứng dụng.
- **Chưa kiểm thử**: kích hoạt bằng mã production (khóa riêng của người quản trị), chạy bản Electron và
  bản .NET đọc chéo cùng thư mục `%ProgramData%\PMshield` trên máy thật (đã đối chiếu định dạng từng byte
  qua unit test; chưa chạy song song hai ứng dụng).

## Lộ trình chuyển đổi

| Mốc | Nội dung | Ghi chú |
| --- | --- | --- |
| 1 ✅ | Khung WPF + trang chủ thông tin máy + Giới thiệu | Đã xong bản xem trước |
| 2 ✅ | Lịch sử WiFi và USB | Đã xong bản xem trước; dùng lại `wifi-history.ps1`, `wifi-native.cs`, `usb-history.ps1`, `cleaner.ps1` của bản Electron; giữ nguyên quy tắc an toàn (không quên WiFi đang kết nối, không xóa USB đang cắm); còn chờ kiểm thử xóa thật/UAC |
| 3 ✅ | Lên lịch WiFi/USB | Đã xong bản xem trước; dùng chung định dạng JSON trong `%APPDATA%\wifi-usb-eraser\history-schedules` với bản Electron; chỉ quét hay xóa đúng mục đã chọn; đã kiểm thử bằng backend giả, còn chờ kiểm thử xóa thật và nhánh USB có quyền quản trị |
| 4 ✅ | Bản quyền và kích hoạt | Đã xong bản xem trước; Ed25519 thuần C# RFC 8032, dùng chung khóa `PM1-` và định dạng tệp với bản Electron (`trial.json`, `activation.key`, `seen-<ngày>` trong `%ProgramData%\PMshield`), dùng thử 7 ngày theo mã máy, chặn mọi nghiệp vụ khi hết hạn/đồng hồ sai; còn chờ kiểm thử với mã production |
| 5 | Dọn dẹp | Chuyển engine Winapp2.ini (rà `isDefault: true`, Winsys/Winsys2, cookie giữ lại, CLI và lệnh hậu kỳ); giữ giấy phép FluentCleaner.Core MIT, Winapp2.ini CC-BY-SA-4.0; không đóng gói FluentCleaner Classic/Winapp3.ini |
| 6 | Khôi phục tệp, hoạt động gần đây | Chỉ hiện tệp có thể lấy lại; dấu vết chỉ xem; làm sạch vùng trống tách riêng có cảnh báo SSD/ước lượng/Hủy; giữ nguồn và thông báo GPL-2.0 của TestDisk/PhotoRec |
| 7 | Đóng gói và chuyển giao | Publish self-contained, kiểm thử tương đương, sau đó mới thay bản Electron |

Nguyên tắc: trong suốt quá trình phát triển, bản Electron vẫn là bản phát hành chính; chỉ thay thế khi bản .NET
đã ngang chức năng và vượt qua kiểm thử. Giao diện giữ tiếng Việt, nhãn ngắn dễ hiểu, hạn chế thuật ngữ tiếng Anh.
