# ICTC WIFI CONNECT 0.5.0 Pro — phiên bản thử nghiệm

Ứng dụng Windows và Android cho phép nhập SSID, mật khẩu WPA2-Personal trên Windows một lần, kết nối Windows và gửi cấu hình trực tiếp đến một điện thoại đã ghép nối. Android tiếp nhận cấu hình bằng WifiNetworkSuggestion. Không có máy chủ, không yêu cầu root, không truy xuất mật khẩu đã lưu trên PC.

## Có gì mới trong 0.5.0 Pro
- **Thiết kế Phẳng, Gọn, Hiện đại (Flat Modern Bento UI):**
  - **Windows:** Thiết kế lại hoàn toàn với custom flat `ControlTemplate` cho mọi nút bấm/ô nhập/danh sách (không còn viền 3D WPF cũ), bỏ header tối cồng kềnh, dùng **Left Rail** nhỏ gọn có biểu tượng `Segoe MDL2 Assets`, bố cục **Bento 2 cột**, thanh trạng thái toàn cục luôn hiển thị, và nút chuyển nhanh **Sáng / Tối (Flat Light & Flat Dark)**.
  - **Android:** Bỏ bóng đổ nặng, chuyển sang thanh tiêu đề trắng phẳng 1dp, nút bấm phẳng bo góc hiện đại và Bottom Navigation 3 Tab gọn gàng.
- **5 tính năng tiên tiến mới:**
  1. **Live Telemetry (Theo dõi trực tiếp 2s/lần):** Cập nhật sóng %, tốc độ và Sparkline ping thời gian thực khi đi lại trong nhà.
  2. **Radar thiết bị LAN & Nhận diện hãng (OUI):** Quét dải `/24` tìm toàn bộ thiết bị đang dùng chung Wi-Fi (IP, MAC, Hãng sản xuất / MAC ngẫu nhiên, Vai trò) để phát hiện máy lạ chiếm băng thông.
  3. **Tìm MTU tối ưu (Binary Search Don't Fragment):** Đo chính xác MTU không phân mảnh (1492 cho cáp quang PPPoE VNPT / 1500 cho IPoE).
  4. **Đo sóng từng phòng (Mesh Heatmap Logger):** Ghi bảng so sánh sóng/kênh/ping/đánh giá từng vị trí (Nhà trước, Nhà sau, Phòng ngủ) để chọn vị trí đặt cục Mesh chuẩn nhất.
  5. **Xuất báo cáo chẩn đoán (`.md`/`.txt`):** Xuất toàn bộ kết quả RF, Dual-Hop, LAN Radar và bảng đo phòng chỉ với 1 chạm.

## Có gì mới trong 0.4.0 Pro
- **Nâng cấp UI/UX (Windows & Android):**
  - Windows: Hàng **4 thẻ KPI** (Tín hiệu + thanh sóng màu, Tốc độ & Băng tần, Độ ổn định Ping/Jitter, Bảo mật công cộng) và **2 biểu đồ trực quan** không cần thư viện ngoài (**Biểu đồ phổ kênh RF 2.4/5 GHz** dạng parabol + **Sparkline 20 gói Ping**).
  - Android: Chuyển sang **Bottom Navigation 3 Tab** (`Tổng quan` · `Chia sẻ` · `Bảo mật`) với lưới 4 thẻ KPI ngay màn hình đầu.
- **6 Thuật toán nâng cao tích hợp trực tiếp:**
  1. **Weighted RF Channel Scoring (CCI + ACI):** Chấm điểm nhiễu kênh theo công suất tuyến tính và mặt nạ chồng lấn phổ 802.11.
  2. **Auto-Heal EWMA + Hysteresis + Exponential Backoff:** Chống nhảy sóng qua lại giữa modem chính và cục Mesh nhà sau.
  3. **RFC 3550 Smoothed Jitter + Dual-Hop Probe:** Phân tách rõ lỗi Wi-Fi trong nhà (Gateway) vs lỗi đường truyền quang VNPT/ISP (`1.1.1.1`).
  4. **Multi-Probe DNS Racing:** Đo đua P50/P95 song song tới Cloudflare, Google, Quad9, OpenDNS và áp dụng DNS thắng cuộc + DoH.
  5. **Phát hiện tấn công Wi-Fi công cộng:** Cảnh báo **ARP Spoofing / đổi MAC Gateway** và **Evil Twin** (trạm giả mạo trùng SSID hạ cấp xuống Mở).
  6. **Kho sao lưu Wi-Fi mã hóa (`.ictcvault`):** Mã hóa cấu hình Wi-Fi bằng **PBKDF2-HMAC-SHA256 (600.000 vòng) + AES-256-GCM** với mật khẩu chủ.
- **Đóng gói chuẩn hóa:** Script `package-release.ps1` xuất bộ cài vào `releases/v<version>/` kèm `CAI_DAT_WINDOWS.bat` (cài 1 chạm tạo shortcut Desktop/Start Menu), ZIP portable, APK và `SHA256SUMS.txt`.

## Có gì mới trong 0.3.0 Pro
- **Mục mới "Tối ưu & Bảo mật" trên Windows** (thanh bên trái 4 mục):
  - **Chẩn đoán Wi-Fi & nhiễu kênh (Chỉ đọc):** Quét toàn bộ trạm phát quanh đây (`netsh wlan show networks mode=bssid`), xác định băng tần 2.4/5 GHz, độ đông kênh và gợi ý kênh thoáng nhất (1/6/11 cho 2.4 GHz; 36–48/149–161 cho 5 GHz), đo 20 gói ping kèm **Jitter** tới modem để phát hiện chập chờn/Mesh backhaul yếu.
  - **Mở trang quản trị Modem an toàn:** Tự động nhận diện Gateway (ví dụ `http://192.168.1.1` cho VNPT iGate 040H) và mở trình duyệt để người dùng tự đăng nhập — tuyệt đối không hỏi hay lưu mật khẩu modem — kèm checklist kiểm tra công suất quang PON, kênh sóng và Mesh.
  - **Tăng tốc tối đa (có xác nhận UAC):** Tắt tiết kiệm điện card Wi-Fi (hiệu năng tối đa), bật TCP Auto-Tuning & RSS, cấu hình DNS nhanh Cloudflare `1.1.1.1` + mã hóa DoH (Windows 11) và xóa cache DNS; kèm nút khôi phục cấu hình mạng nhà (Private + DHCP).
  - **Lá chắn bảo mật Wi-Fi công cộng:** Chấm điểm 5 tiêu chí bảo mật (mã hóa Wi-Fi, hồ sơ Public/Private, Windows Firewall Public, chia sẻ file/dò mạng, DNS bảo mật) và kích hoạt bảo vệ 1 chạm (có hộp thoại xác nhận), kèm lối tắt tới cài đặt MAC ngẫu nhiên và VPN.
  - **Ưu tiên kết nối Wi-Fi (trong Quản lý Wi-Fi):** Hiển thị thứ tự ưu tiên `#1, #2…` của các mạng đã lưu trong Windows, cho phép **Đặt ưu tiên #1**, **Đẩy lên/xuống** (`WlanSetProfilePosition`) và **Bật/Tắt tự kết nối** cho từng mạng.
  - **Tự động khắc phục rớt mạng (Auto-Heal):** Giám sát nền mỗi 15 giây; nếu phát hiện mất Wi-Fi hoặc treo kết nối (mất 100% gói tới modem), tự động nối lại mạng ưu tiên (hoặc mạng đã lưu sóng mạnh nhất) và làm mới DNS; kèm nút **Khắc phục kết nối ngay**.
- **Nâng cấp Android 0.3.0 Pro** (vẫn không yêu cầu quyền `INTERNET`):
  - Thẻ **Tốc độ & Chẩn đoán Wi-Fi** hiển thị thêm băng tần (2.4/5/6 GHz), kênh sóng, chuẩn Wi-Fi (Wi-Fi 4/5/6/7) và cảnh báo sóng yếu / nên chuyển 5 GHz.
  - Thẻ **Bảo mật Wi-Fi công cộng** kiểm tra chuẩn mã hóa Wi-Fi (cảnh báo mạng Mở/WEP), DNS riêng tư (Private DNS/DoT) và VPN, kèm nút mở nhanh cài đặt hệ thống.

## Có gì trong 0.2.2 Pro
- Giao diện phương án A: Windows đổi tab ngang thành **thanh bên trái ba mục**, thêm viên nhãn trạng thái Wi-Fi ở đầu cửa sổ; Android giữ bố cục thẻ sáng, bo góc viền mềm và thêm viên nhãn trạng thái nhận.
- Mục **Quản lý Wi-Fi** trên Windows: quét danh sách mạng quanh đây (tên, tín hiệu, loại bảo mật, đã lưu/đang kết nối), ngắt kết nối Wi-Fi, xem và xóa cấu hình Wi-Fi đã lưu của người dùng hiện tại. Không đọc mật khẩu đã lưu.
- Mục **Chia sẻ Wi-Fi**: luồng Windows → Android như bản 0.1, thêm nút **Tạo mã QR chia sẻ** từ nội dung vừa nhập; mã hiển thị trong ứng dụng và không được ghi ra đĩa.
- Android: hiển thị mã QR của cấu hình vừa nhận trong phiên nhận hiện tại (xóa khi dừng nhận), và quản lý danh sách mạng ICTC đã đề xuất: xem, gỡ từng mạng hoặc gỡ tất cả.
- Chiều ngược Android → Windows: điện thoại nhập SSID/mật khẩu và gửi qua RFCOMM bảo mật; Windows tự tạo profile và kết nối, phản hồi kết quả về điện thoại.
- Kiểm tra tốc độ Wi-Fi: Windows có mục chuyên dụng (tốc độ đàm phán, sóng, ping 10 gói tới bộ định tuyến, chỉ trong mạng cục bộ); Android có thẻ tốc độ (link speed + RSSI). Không đo tốc độ Internet.
- Thư viện thêm mới: QRCoder (MIT) trên Windows, ZXing core (Apache-2.0) trên Android; chỉ sinh mã QR cục bộ, không thêm quyền INTERNET.

## Trạng thái bàn giao

- Có mã nguồn hai ứng dụng, giao diện thanh bên trái ba mục trên Windows, giao tiếp RFCOMM, WLAN API (kết nối, quét mạng, liệt kê và xóa cấu hình), sinh mã QR Wi-Fi, Wi-Fi suggestion, kiểm tra đầu vào, và quy trình build.
- Môi trường biên soạn Linux có Java nhưng không có .NET SDK, Android SDK, Gradle, Bluetooth/Windows. Chỉ phần giao thức Java đã chạy kiểm thử tại đây. Không có EXE/APK đã biên dịch; phải build và kiểm thử trên thiết bị thật trước khi sử dụng.
- Luồng hiện tại hỗ trợ **WPA2-Personal/AES** hai chiều: **Windows → Android** (Bluetooth + đề xuất Wi-Fi) và **Android → Windows** (điện thoại nhập SSID/mật khẩu, gửi qua RFCOMM bảo mật, Windows tự tạo profile và kết nối) (SSID UTF-8 tối đa 32 byte, mật khẩu ASCII in được 8–63 ký tự). Không hỗ trợ WPA3-only, captive portal, Wi-Fi Enterprise, 64 hex PSK hay mạng ẩn.
- Android nhận đề xuất, không bảo đảm Android chọn kết nối ngay; cần phê duyệt ứng dụng/cấp quyền khi hệ điều hành yêu cầu. Không thông báo đã kết nối nếu mới nhận đề xuất.
- Chiều ngược Android → Windows: Windows chỉ nhận qua dịch vụ RFCOMM mã hóa và xác thực cùng UUID giao thức; khung dữ liệu được kiểm tra chặt trước khi tạo profile; phản hồi cho điện thoại các mã 0 (thành công), 1 (dữ liệu không hợp lệ), 3 (không kết nối được Wi-Fi). Người dùng bật/tắt chế độ nhận thủ công trên mỗi máy.

## Hướng dẫn sử dụng
Xem tệp `HUONG_DAN_SU_DUNG.md` trong thư mục dự án để biết thao tác từng bước cho hai chiều, mã QR và xử lý lỗi.
- Dùng Bluetooth Classic RFCOMM có xác thực và mã hóa thay vì BLE để giảm phức tạp; xác thực do hệ điều hành quản lý và không có chế độ kết nối không bảo mật.
- Không phải ứng dụng thương mại đã kiểm định; thử nghiệm với Wi-Fi của chính mình.

## Cách tạo bộ chạy (khuyến nghị GitHub Actions)

1. Giải nén thư mục. Tạo **repository riêng tư của anh** trên GitHub; đưa toàn bộ nội dung thư mục này lên (bao gồm thư mục ẩn .github).
2. Mở Actions → **ICTC WiFi Connect native builds** → Run workflow. Hoặc push lên nhánh main.
3. Chờ cả hai job thành công; kiểm tra log. Nếu lỗi, chuyển lỗi build cho AI/Codex xử lý.
4. Tải Artifacts:
   - ICTC-WiFi-Connect-Windows-x64: giải nén cả thư mục và chạy ICTC.WifiConnect.exe trên Windows 10 (build 19041+) hoặc 11.
   - ICTC-WiFi-Connect-Android-debug: APK debug để thử nghiệm Android 11+.
5. Phiên bản debug chưa ký phát hành chính thức; không cài nếu không biết nguồn gốc. Khi phát hành cần ký ứng dụng bằng chứng thư/keystore của mình, kiểm thử và rà soát bảo mật. Không tải keystore hay mật khẩu lên repository.

## Tự build trên máy Windows

### Windows
Cài .NET SDK 8 từ https://dotnet.microsoft.com/download/dotnet/8.0 .
Mở PowerShell tại thư mục dự án, chạy lệnh:

    dotnet run --project tests/dotnet/ProtocolTest.csproj -c Release
    dotnet publish windows/ICTC.WifiConnect/ICTC.WifiConnect.csproj -c Release -r win-x64 --self-contained true -o artifacts/windows

Có thể dùng script build-windows.ps1 nếu chính sách máy cho phép; không cần tắt chính sách bảo mật. Chạy file EXE từ toàn bộ thư mục publish.

### Android
Cài Android Studio, JDK 17, Android SDK Platform 35, Android Build Tools 35 và Gradle 8.9. Mở thư mục android trong Android Studio, đồng bộ Gradle, chọn Build APK. Hoặc:

    gradle --project-dir android assembleDebug lintDebug

APK: android/app/build/outputs/apk/debug/app-debug.apk.

## Hướng dẫn thực tế

1. Bật Bluetooth ở Windows và Xiaomi; ghép nối trong cài đặt hệ điều hành, kiểm tra mã ghép nối trên hai thiết bị. Bật Wi-Fi ở cả hai.
2. Mở Android app, cấp quyền Thiết bị ở gần, chọn đúng máy tính từ danh sách thiết bị đã ghép nối. Bấm **Bật nhận Wi-Fi**, chấp thuận hộp thoại. Đảm bảo thông báo dịch vụ đang chạy.
3. Mở Windows app, bấm Làm mới thiết bị, chọn Xiaomi. Có thể mở mục **Quản lý Wi-Fi** trong thanh bên trái, bấm Làm mới danh sách và nhấp đúp mạng cần dùng để điền sẵn tên mạng. Nhập tên Wi-Fi và password (chính xác chữ hoa/thường), xác nhận có quyền chia sẻ.
4. Chọn **Kết nối và đồng bộ**. Windows tạo profile thuộc người dùng hiện tại, yêu cầu kết nối, kiểm tra SSID liên kết trước khi gửi. Nếu profile đã tồn tại, chọn **Chỉ đồng bộ điện thoại** nếu Wi-Fi đã kết nối, hoặc cho phép cập nhật profile khi phù hợp. Để chia sẻ cho bất kỳ điện thoại nào có camera, bấm **Tạo mã QR chia sẻ** rồi xóa mã khi xong.
5. Android nhận mật khẩu qua Bluetooth mã hóa. Khi Android hiện thông báo cho phép đề xuất mạng Wi-Fi, chấp thuận. Sau đó kiểm tra Wi-Fi trong cài đặt điện thoại. Trong ứng dụng Android có thể xem mã QR của cấu hình vừa nhận (hiện đến khi dừng nhận hoặc bấm xóa mã) và danh sách **Mạng ICTC đã đề xuất** để gỡ mạng không còn dùng.
6. Có thể giữ chế độ nhận bật để phục vụ các lần sau. Khi không cần, bấm Dừng nhận. Android/HyperOS có thể ngừng dịch vụ khi tiết kiệm pin; mở lại nếu bị ngừng. Không vô hiệu hóa cơ chế an toàn hệ điều hành.
7. Nếu không dùng được Bluetooth: Windows 11 có thể hiển thị QR Wi-Fi trong Settings → Network & internet → Wi-Fi → thuộc tính mạng → Show password (tùy phiên bản), quét bằng điện thoại.

## Giải thích trạng thái
- PC liên kết SSID không có nghĩa Internet đã hoạt động hoặc mật khẩu mới được kiểm chứng khi đã liên kết sẵn.
- Phản hồi 0: Android chấp nhận thao tác thêm suggestion; KHÔNG phải đã kết nối.
- 1: Frame/thiết bị hoặc thông tin không hợp lệ.
- 2: Android chưa cho phép thao tác Wi-Fi.
- 3: Android chưa thêm được đề xuất (ví dụ xung đột, giới hạn, không tương thích).
- Nếu Android chọn mạng khác, chờ hoặc chọn mạng trong cài đặt Wi-Fi; Android quyết định ưu tiên. Mạng đã lưu do app đề xuất có thể bị gỡ khi gỡ app. Để xóa đề xuất, dùng cài đặt Wi-Fi/điều khiển Wi-Fi của hệ điều hành hoặc gỡ ứng dụng theo nhu cầu.

## Bảo mật
Chỉ gửi dữ liệu do người dùng nhập và xác nhận. Windows sử dụng WlanSetProfile/WlanConnect với quyền hệ điều hành và không đọc khóa đã lưu. Android dùng secure RFCOMM server, Windows yêu cầu BluetoothEncryptionWithAuthentication; chỉ tiếp nhận từ địa chỉ Bluetooth đã chọn trong danh sách ghép nối. Không fallback sang socket không mã hóa. Giới hạn frame, thời gian đọc và kích thước SSID/password; không log mật khẩu; Android không yêu cầu INTERNET, không lưu mật khẩu vào SharedPreferences (chỉ trạng thái). Windows xóa PasswordBox và buffer sau tác vụ; chuỗi managed không thể bảo đảm xóa khỏi RAM ngay. OS quản lý cấu hình mạng. Mã QR Wi-Fi chứa mật khẩu ở dạng quét được: chỉ hiện trên màn hình khi cần, không ghi file, không gửi đi, và xóa ngay sau khi chia sẻ xong. Mật khẩu Wi-Fi là bí mật: chỉ chia sẻ với thiết bị do mình kiểm soát, không dùng trên mạng tổ chức khi chưa được phép.

## Cấu trúc

- windows/ICTC.WifiConnect: WPF thanh bên trái, native WLAN (kết nối, quét, cấu hình), Bluetooth WinRT, sinh QR bằng QRCoder.
- android/app: Java, Android foreground service, WifiNetworkSuggestion, quản lý đề xuất, hiển thị QR bằng ZXing core.
- tests: kiểm thử protocol và chuỗi QR (không cần phần cứng, Java + C#).
- .github/workflows/build.yml: build hai ứng dụng, kiểm thử và lưu artifacts.

## Checklist nghiệm thu thiết bị thật
- Tạo bản cài và khởi động hai ứng dụng.
- Ghép nối đúng máy; không nhận từ máy ghép nối khác.
- Tắt/bật Bluetooth; lỗi hết thời gian xử lý được; ngừng nhận đóng socket.
- Nhập SSID có dấu, mật khẩu ký tự đặc biệt ASCII; gửi thành công; kiểm tra cả hai thiết bị.
- Mạng sai mật khẩu/ngoài vùng phủ: không báo thành công liên kết.
- Từ chối quyền Android, cấp lại, kiểm tra kết nối; thử HyperOS nền và sau khởi động lại.
- Không mở mật khẩu trong log, lịch sử, tệp hoặc mạng Internet.
- Kiểm tra profile đã tồn tại, không ghi đè nếu chưa chọn; test reverse direction riêng trước khi bổ sung.
- Mục Quản lý Wi-Fi: quét thấy mạng thật, ngắt kết nối hoạt động, xóa đúng cấu hình đã chọn, danh sách cập nhật sau thao tác.
- Mã QR Windows và Android quét được bằng camera điện thoại, đúng SSID/mật khẩu đã nhập; sau khi xóa mã, không còn dấu vết trên màn hình.
- Danh sách đề xuất trên Android: gỡ từng mạng và gỡ tất cả phản ánh đúng trong ứng dụng và cài đặt Wi-Fi hệ thống.
- Phải thực hiện kiểm thử cài đặt thực tế và kiểm định bảo mật trước khi phát hành.

## Tài liệu kỹ thuật
- https://developer.android.com/develop/connectivity/wifi/wifi-suggest
- https://developer.android.com/develop/connectivity/bluetooth/connect-bluetooth-devices
- https://developer.android.com/develop/background-work/services/fgs/service-types
- https://learn.microsoft.com/en-us/windows/win32/api/wlanapi/nf-wlanapi-wlansetprofile
- https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.bluetoothdevice.getrfcommservicesforidasync
- https://support.microsoft.com/en-us/windows/experience/connectivity-networking/connect-to-a-wi-fi-network-in-windows
