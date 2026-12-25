# Thông báo bên thứ ba — PMshield

PMshield tích hợp hoặc phân phối lại các thành phần mã nguồn mở sau. Giấy phép đầy đủ
được lưu kèm trong thư mục ứng dụng (`resources/app/`).

## 1. TestDisk & PhotoRec 7.2

- **Tác giả:** © Christophe Grenier / CGSecurity — https://www.cgsecurity.org/
- **Giấy phép:** GNU General Public License v2.0 (GPL-2.0)
- **Tệp giấy phép:** `testdisk/COPYING.txt`
- **Cách sử dụng:** PMshield chỉ gọi các tiến trình con `photorec_win.exe`,
  `qphotorec_win.exe` và `testdisk_win.exe` như công cụ độc lập, không liên kết tĩnh
  hay sửa đổi mã nguồn của TestDisk/PhotoRec. Mã nguồn tương ứng có tại
  https://github.com/cgsecurity/testdisk (bản phát hành 7.2).

## 2. FluentCleaner.Core

- **Tác giả:** © 2026 A Belim app creation — https://github.com/builtbybel/FluentCleaner
- **Giấy phép:** MIT License
- **Tệp giấy phép:** `cleaner/LICENSE-FluentCleaner.txt`
- **Cách sử dụng:** Engine dọn dẹp rác trong `cleaner-engine/` là bản viết lại bằng
  JavaScript cho PMshield, tham khảo cách FluentCleaner.Core xử lý quy tắc
  Winapp2.ini và ánh xạ nhóm (category). Bản phát hành này không sử dụng mã đóng
  của FluentCleaner Classic.

## 3. Winapp2.ini

- **Dự án:** MoscaDotTo/Winapp2 — https://github.com/MoscaDotTo/Winapp2
- **Giấy phép:** Creative Commons Attribution-ShareAlike 4.0 International (CC-BY-SA-4.0)
- **Tệp dữ liệu:** `cleaner/Winapp2.ini` (bản rút gọn/custom, phiên bản `261208-custom`)
- **Tệp giấy phép:** `cleaner/LICENSE-Winapp2.md`
- **Ghi chú Share-Alike:** Tệp dữ liệu `cleaner/Winapp2.ini` được phân phối lại theo
  đúng giấy phép CC-BY-SA-4.0. Nghĩa vụ Share-Alike chỉ áp dụng cho tệp dữ liệu quy tắc
  này, không áp dụng cho mã nguồn PMshield.

## 4. Thành phần khác

- **Electron** — MIT License — https://www.electronjs.org/
- **LastActivityView** (NirSoft) — xem tệp đi kèm trong `lastactivityview/` nếu có.
