# ICTC WIFI CONNECT — kiểm tra bàn giao 0.2.1 Pro

## Phạm vi thay đổi trong 0.2.1
- Chiều đảo ngược Android → Windows: giao thức thêm encode/readAck (Java) và Decode/Ack (C#) đối xứng; Android có thẻ nhập SSID/mật khẩu và gửi về máy tính đã ghép nối qua RFCOMM bảo mật; Windows thêm dịch vụ nhận RfcommServiceProvider + StreamSocketListener gắn SocketProtectionLevel.BluetoothEncryptionWithAuthentication, tự tạo profile và kết nối rồi trả mã kết quả về điện thoại.
- Kiểm tra tốc độ Wi-Fi: Windows thêm tab thứ ba (tốc độ đàm phán adapter qua NetworkInterface, sóng mạng đang kết nối từ WlanGetAvailableNetworkList, ping 10 gói tới gateway mặc định chỉ trong mạng cục bộ bằng System.Net.NetworkInformation.Ping); Android thêm thẻ tốc độ (WifiInfo.getLinkSpeed, getRssi) — không quyền mới, không thêm INTERNET.
- Hướng dẫn sử dụng tiếng Việt đầy đủ tại HUONG_DAN_SU_DUNG.md; README cập nhật luồng hai chiều và bảng mã trạng thái.

## Đã chạy trong môi trường biên soạn
- Soát mã toàn bộ tệp vừa sửa (XAML ba tab, BluetoothReceiver.cs, MainWindow.xaml.cs, NativeWifi.cs, Protocol.cs/Protocol.java, MainActivity.java, ReceiverService.java, tests, gradle, csproj).
- Kiểm tra đối xứng giao thức hai nền tảng: encode C# (Encode) và Java (encode) sinh cùng khung byte cho cùng đầu vào; Decode C# và read() Java chấp nhận/cự cùng dạng khung; Ack/ReadStatus và reply()/readAck() cùng 6 byte phản hồi.
- Máy này KHÔNG có .NET SDK/JDK/Gradle nên test/build chưa chạy cục bộ; bộ kiểm thử protocol (nay gồm vòng lặp encode→decode, ack, QR payload) nằm trong tests/ để GitHub Actions chạy.

## Chưa chạy (thiếu SDK/phần cứng)
- .NET compile/publish, C# unit test; Gradle assembleDebug/lintDebug; chạy workflow Actions và tải artifact.
- Adapter Wi-Fi thật: quét/ngắt/xóa cấu hình, đảo chiều Android → Windows, dịch vụ nhận WinRT RFCOMM trên Windows 10/11.
- Ping gateway thật, chỉ số tốc độ trên điện thoại thật; quét mã QR thật; gỡ đề xuất trên thiết bị thật.
- Kiểm định an toàn thông tin và ký phát hành.

Không đánh đồng test protocol với kết quả kiểm thử tích hợp. Chỉ coi bản cài đạt nghiệm thu khi test đầy đủ trên thiết bị của người dùng và bản build thực tế.
