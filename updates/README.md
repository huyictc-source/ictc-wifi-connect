# Quy trình phát hành & Auto-Update (ICTC WiFi Connect PRO)

Thư mục `updates/` lưu bộ phát hành chuẩn phục vụ cơ chế **Auto-Update** (xác thực SHA-512) và lưu trữ lịch sử phiên bản tại `updates/archive/v<version>/`.

## Quy trình 3 bước phát hành phiên bản mới

1. **Tăng số phiên bản:**
   - Cập nhật `<Version>`, `<AssemblyVersion>`, `<FileVersion>` trong `windows/ICTC.WifiConnect/ICTC.WifiConnect.csproj` (và `versionCode`/`versionName` trong `android/app/build.gradle`).
2. **Đẩy mã nguồn lên GitHub (`main`):**
   - `git add -A && git commit -m "Release vX.Y.Z PRO" && git push origin main`
   - GitHub Actions tự động: chạy unit test → build Windows x64 + **Inno Setup Installer (`ICTC-WiFi-Connect-Setup-X.Y.Z.exe`)** + **Android APK** → tính mã **SHA-512 Base64** sinh `latest.json` → tự động tạo **GitHub Release `vX.Y.Z`**.
3. **Đồng bộ thư mục `updates/` cục bộ (tùy chọn lưu trữ):**
   - Chạy `.\package-release.ps1 -Version "X.Y.Z-pro"` để đóng gói lưu trữ vào `releases/vX.Y.Z-pro/` và cập nhật `updates/`.

## Lưu ý về Auto-Update trên máy người dùng
- Ứng dụng tự kiểm tra ngầm sau **3,5 giây** khi khởi động tại URL:
  `https://github.com/huyictc-source/ictc-wifi-connect/releases/latest/download/latest.json`
- Khi có bản mới, banner đầu cửa sổ tự bật kèm tiến trình tải `%`, xác thực **SHA-512**, và bấm **Khởi động lại & Cài** sẽ tự đóng app cũ, cài đè bản mới (giữ nguyên dữ liệu người dùng) rồi tự mở lại.
- *(Để Auto-Update hoạt động không cần token GitHub trên mọi máy khách, repository phát hành trên GitHub cần ở chế độ **Public** hoặc cung cấp URL hosting công khai qua `%LocalAppData%\ICTC-WiFi-Connect\update-url.txt`.)*
