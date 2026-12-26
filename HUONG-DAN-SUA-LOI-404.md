# Hướng dẫn khắc phục lỗi "Không thể kiểm tra cập nhật (HTTP 404)"

## Nguyên nhân

Lỗi 404 xảy ra vì:
1. Repository GitHub chưa có release nào với tag đúng định dạng `vX.Y.Z`
2. Workflow tự động chưa được push lên GitHub nên chưa chạy
3. Release hiện tại có tag `shield` (không đúng định dạng) và không có assets

## Cách khắc phục

### Bước 1: Push workflow lên GitHub

Mở PowerShell tại thư mục `C:\Users\Admin\Desktop\PMshield-dotnet` và chạy:

```powershell
# Kiểm tra trạng thái hiện tại
git status

# Nếu có thay đổi chưa commit, commit chúng
git add .
git commit -m "Cập nhật workflow tự động và script phát hành"

# Push lên GitHub
git push origin main
```

Sau khi push, GitHub Actions sẽ **tự động phát hiện** workflow và bắt đầu chạy.

### Bước 2: Theo dõi workflow trên GitHub

1. Mở trình duyệt và vào: https://github.com/phongnv150696/PMshield/actions
2. Tìm workflow **"Auto Build and Release"**
3. Xem tiến trình build (mất khoảng 5-10 phút)

Nếu workflow không tự chạy, có thể chạy thủ công:
1. Vào tab **Actions** trên GitHub
2. Chọn workflow **"Auto Build and Release"** ở sidebar bên trái
3. Bấm nút **"Run workflow"** (dropdown ở góc phải)
4. Chọn branch `main` và bấm **"Run workflow"**

### Bước 3: Kiểm tra release sau khi workflow hoàn tất

Sau khi workflow chạy thành công:

1. Vào tab **Releases** trên GitHub: https://github.com/phongnv150696/PMshield/releases
2. Sẽ thấy release mới với tag `v0.5.0` (hoặc version hiện tại trong csproj)
3. Release sẽ có 2 assets:
   - `PMshield-0.5.0-win-x64.zip` (bản phát hành)
   - `PMshield-0.5.0-win-x64.zip.sha256` (checksum)

### Bước 4: Kiểm tra cập nhật trong ứng dụng

1. Mở ứng dụng PMshield
2. Vào tab **Giới thiệu & Bản quyền**
3. Bấm nút **"Kiểm tra cập nhật"**
4. Nếu version trong release cao hơn version hiện tại, ứng dụng sẽ thông báo có bản mới

**Lưu ý:** Nếu version trong release bằng version hiện tại (cả hai đều 0.5.0), ứng dụng sẽ thông báo "Bạn đang dùng phiên bản mới nhất". Điều này là bình thường.

## Tăng số phiên bản (nếu cần)

Nếu muốn测试 quy trình cập nhật, tăng số phiên bản trong `src\PMshield.App\PMshield.App.csproj`:

```xml
<PropertyGroup>
  ...
  <Version>0.5.1</Version>  <!-- Tăng từ 0.5.0 lên 0.5.1 -->
  ...
</PropertyGroup>
```

Sau đó commit và push:

```powershell
git add src/PMshield.App/PMshield.App.csproj
git commit -m "Tăng phiên bản lên 0.5.1"
git push origin main
```

GitHub Actions sẽ tự động build và tạo release `v0.5.1`. Khi đó, bản 0.5.0 đang chạy sẽ thấy có bản mới.

## Phát hành thủ công (nếu workflow không chạy)

Nếu GitHub Actions không hoạt động, có thể phát hành thủ công từ máy local:

```powershell
# Yêu cầu: GitHub CLI đã cài và đăng nhập
gh auth login

# Chạy script phát hành
$env:DOTNET_ROOT = 'D:\PMshield-dotnet-sdk'
.\tools\publish-github-release.ps1 -Version 0.5.0 -DotnetPath 'D:\PMshield-dotnet-sdk\dotnet.exe'
```

Script này sẽ build, obfuscate, đóng gói và tạo release trên GitHub.

## Kiểm tra nhanh không cần GitHub

Để test ứng dụng mà không cần chờ GitHub Actions, có thể test local:

1. Build và publish local:
```powershell
$env:DOTNET_ROOT = 'D:\PMshield-dotnet-sdk'
.\tools\publish-obfuscated.ps1 -DotnetPath 'D:\PMshield-dotnet-sdk\dotnet.exe'
```

2. Chạy ứng dụng từ thư mục publish:
```powershell
.\publish\PMshield-win-x64\PMshield.exe
```

3. Kiểm tra các tính năng hoạt động bình thường

## Tóm tắt

**Vấn đề:** Workflow chưa được push lên GitHub nên chưa chạy, không có release đúng định dạng.

**Giải pháp:** Push code lên GitHub (`git push origin main`), chờ workflow chạy (5-10 phút), sau đó release sẽ xuất hiện và ứng dụng có thể kiểm tra cập nhật.

**Kiểm tra:** Vào https://github.com/phongnv150696/PMshield/actions để xem workflow, và https://github.com/phongnv150696/PMshield/releases để xem release.