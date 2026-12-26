# Đã khắc phục lỗi HTTP 408 khi push lên GitHub

## Vấn đề

Lỗi `HTTP 408` và `RPC failed` xảy ra vì repository quá lớn (271 MB) do commit các file build artifacts (`bin/`, `obj/`).

## Giải pháp đã thực hiện

### 1. Tạo file `.gitignore`

Đã tạo file `.gitignore` để loại bỏ các file sau khỏi Git tracking:

- `bin/` - thư mục build output
- `obj/` - thư mục intermediate build
- `publish/` - thư mục publish
- `dist/` - thư mục distribution
- Các file cache và temp khác

### 2. Xóa các file build artifacts khỏi Git

Đã chạy lệnh để xóa 1,379 files khỏi tracking:

```powershell
git rm -r --cached src/PMshield.App/bin
git rm -r --cached src/PMshield.App/obj
```

**Lưu ý:** Lệnh này chỉ xóa files khỏi Git tracking, **không xóa files khỏi máy tính**. Các file vẫn còn nguyên trong thư mục `bin/` và `obj/`.

### 3. Commit thay đổi

```powershell
git add .gitignore
git commit -m "chore: add .gitignore and remove build artifacts from tracking"
```

Kết quả: 1,379 files changed, 35 insertions(+), 105,486 deletions(-)

## Tiếp theo: Push lên GitHub

Bây giờ push sẽ thành công vì repository đã nhỏ hơn nhiều:

```powershell
git push origin main
```

Sau khi push thành công:

1. **GitHub Actions sẽ tự động chạy** workflow build và release
2. Chờ 5-10 phút để workflow hoàn tất
3. Kiểm tra tại: https://github.com/phongnv150696/PMshield/actions
4. Sau khi workflow thành công, release sẽ xuất hiện tại: https://github.com/phongnv150696/PMshield/releases

## Kiểm tra kích thước repository

Trước khi sửa:
- 1,012 objects
- 271.55 MiB

Sau khi sửa (ước tính):
- khoảng 10-20 MB (chỉ mã nguồn, không có build artifacts)

## Lưu ý quan trọng

### Các file build vẫn còn trên máy

Mặc dù đã xóa khỏi Git, các file sau vẫn còn trên máy tính:

- `src\PMshield.App\bin\` - chứa các bản build Debug và Release
- `src\PMshield.App\obj\` - chứa intermediate files

Các file này **không bị ảnh hưởng** và vẫn có thể sử dụng để chạy ứng dụng.

### Lần build tiếp theo

Khi build lại, các file trong `bin/` và `obj/` sẽ được tạo lại bình thường, nhưng Git sẽ **không theo dõi** chúng nữa thanks to `.gitignore`.

### Nếu cần clone repository trên máy khác

```powershell
git clone https://github.com/phongnv150696/PMshield.git
cd PMshield
dotnet build  # hoặc dotnet publish
```

Repository sẽ chỉ chứa mã nguồn (~10-20 MB), không chứa build artifacts. Build trên máy mới sẽ tạo ra các file `bin/` và `obj/` riêng.

## Tóm tắt

✅ Đã tạo `.gitignore` để loại bỏ build artifacts  
✅ Đã xóa 1,379 files khỏi Git tracking (không xóa khỏi máy)  
✅ Đã commit thay đổi  
✅ Repository giờ chỉ chứa mã nguồn, nhỏ gọn hơn nhiều  

**Bước tiếp theo:** Chạy `git push origin main` để push lên GitHub. Workflow sẽ tự động chạy và tạo release.