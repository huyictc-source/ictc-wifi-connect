# HƯỚNG DẪN SỬ DỤNG — ICTC WIFI CONNECT 0.2.2 Pro

Ứng dụng gồm hai bản: **ICTC.WifiConnect.exe** chạy trên Windows 10/11 và **ICTC WiFi Connect** trên Android 11+. Ứng dụng giúp bạn kết nối và chia sẻ Wi-Fi giữa máy tính và điện thoại, không cần root, không cần máy chủ, không gửi dữ liệu lên Internet.

Giao diện 0.2.2: trên Windows, ba chức năng nằm trong **thanh bên trái** và trạng thái Wi-Fi hiện thành viên nhãn ở đầu cửa sổ; trên Android, các chức năng vẫn là các thẻ sáng xếp dọc và nút chính màu ngọc.

## Chuẩn bị lần đầu

1. Lấy bản cài từ GitHub Actions (repo của bạn) hoặc tự build bằng script trong thư mục dự án.
2. Trên Windows: giải nén cả thư mục đã tải rồi chạy `ICTC.WifiConnect.exe`. Giữ nguyên thư mục, không chạy file exe riêng lẻ.
3. Trên điện thoại: mở file APK đã tải, cho phép cài từ nguồn này. Cài đặt chỉ để thử nghiệm; bản phát hành chính thức cần được ký và kiểm định trước.
4. Bật Bluetooth trên cả hai máy. Vào Cài đặt Bluetooth của Windows, chọn **Thêm thiết bị**, ghép nối với điện thoại và xác nhận mã ghép nối trên cả hai màn hình.
5. Bật Wi-Fi trên cả hai máy.

## Mục "Quản lý Wi-Fi" (trên Windows)

| Việc bạn muốn | Cách làm |
|---|---|
| Xem các mạng quanh đây | Bấm **Làm mới danh sách**. Danh sách hiện tên mạng, cột sóng, loại bảo mật và trạng thái đã lưu/đang kết nối. |
| Điền nhanh tên mạng vào phần chia sẻ | Nhấp đúp một dòng trong danh sách. Sau đó nhập mật khẩu ở mục Chia sẻ Wi-Fi. |
| Ngắt Wi-Fi hiện tại | Bấm **Ngắt kết nối Wi-Fi**. |
| Xóa một mạng đã lưu | Mục **Cấu hình Wi-Fi đã lưu**: chọn dòng rồi bấm **Xóa cấu hình đã chọn**, xác nhận. Lần sau kết nối mạng đó bạn phải nhập lại mật khẩu. |

Ứng dụng không bao giờ đọc hoặc hiển thị mật khẩu Wi-Fi đã lưu trong Windows.

## Gửi Wi-Fi từ Windows xuống điện thoại

1. Trên điện thoại: mở ICTC, cấp quyền **Thiết bị ở gần** khi được hỏi. Chọn đúng máy tính trong **Máy tính được phép gửi**. Bấm **Bật nhận Wi-Fi** và xác nhận.
2. Trên Windows: mở mục **Chia sẻ Wi-Fi** trong thanh bên trái, bấm **Làm mới thiết bị**, chọn điện thoại đã ghép nối.
3. Nhập tên mạng (SSID) và mật khẩu WPA2. Chú ý chữ hoa/thường phải chính xác.
4. Tick ô xác nhận quyền sử dụng mạng. Bấm một trong các nút:
   - **Kết nối và đồng bộ**: Windows vừa kết nối vừa gửi xuống điện thoại.
   - **Chỉ đồng bộ điện thoại**: chỉ gửi xuống điện thoại, dùng khi Windows đã kết nối sẵn.
5. Nếu Windows báo "mạng đã có cấu hình", chọn **Chỉ đồng bộ điện thoại**, hoặc tick ô cho phép cập nhật cấu hình rồi thử lại.
6. Trên điện thoại: khi Android hỏi có cho phép ICTC đề xuất mạng không, bấm cho phép. Android tự quyết thời điểm kết nối; nếu chưa vào, mở **Cài đặt Wi-Fi** trên điện thoại và chọn mạng đó.
7. Bấm **Dừng nhận** trên điện thoại khi không cần nhận nữa.

## Chia sẻ bằng mã QR

- Trên Windows, sau khi nhập SSID và mật khẩu, bấm **Tạo mã QR chia sẻ**. Mã hiện ngay trong ứng dụng. Mở camera điện thoại khác, quét mã là vào được mạng.
- Trên Android, sau khi nhận Wi-Fi từ máy tính, app hiện mã QR của mạng vừa nhận. Mã chỉ tồn tại trong phiên nhận hiện tại.
- Bấm nút **Xóa mã QR** trên bất kỳ máy nào ngay khi chia sẻ xong. Mã chứa mật khẩu ở dạng quét được, không ghi ra file và không gửi đi đâu.

## Gửi Wi-Fi từ điện thoại lên Windows (đảo chiều)

1. Trên Windows, mục **Chia sẻ Wi-Fi** trong thanh bên trái, bấm **Bật nhận từ điện thoại**. Nếu muốn ghi đè cấu hình cùng tên, tick ô cho phép cập nhật trước khi bật.
2. Trên điện thoại, cuộn tới thẻ **Gửi Wi-Fi từ điện thoại về Windows**. Chọn đúng máy tính đã ghép nối.
3. Nhập tên mạng và mật khẩu WPA2 rồi bấm **Gửi Wi-Fi về máy tính**.
4. Đọc trạng thái trong thẻ **Nhận Wi-Fi từ điện thoại** trên Windows để biết kết quả thật: đã kết nối, dữ liệu không hợp lệ, hay lỗi kết nối.
5. Bấm **Dừng nhận từ điện thoại** trên Windows khi xong.

## Kiểm tra tốc độ Wi-Fi

- Trên Windows, mục **Kiểm tra tốc độ** trong thanh bên trái:
  - **Đọc lại tốc độ**: hiện tốc độ kết nối (Mbps) giữa máy và bộ định tuyến, kèm mức sóng của mạng đang kết nối.
  - **Đo ngay**: gửi 10 gói ping tới bộ định tuyến trong nhà. Kết quả cho biết mất gói và độ trễ nhanh nhất/trung bình/chậm nhất (ms). Số nhỏ và không mất gói là Wi-Fi đang tốt.
- Trên Android, thẻ **Tốc độ Wi-Fi** hiện tốc độ kết nối và mức sóng; bấm **Đọc lại tốc độ** để làm mới.
- Lưu ý: hai chỉ số này đo Wi-Fi trong mạng nhà bạn. Ứng dụng không đo và không thể đo tốc độ Internet vì không gửi dữ liệu ra ngoài.

## Quản lý mạng đã đề xuất trên Android

- Thẻ **Mạng ICTC đã đề xuất** liệt kê các mạng app đã đề xuất cho Android.
- Chạm một dòng rồi bấm **Gỡ đề xuất đã chọn**, hoặc bấm **Gỡ tất cả đề xuất** để Android quên hết các mạng do app thêm.
- Cài đặt Wi-Fi của hệ thống vẫn là nơi kiểm soát cuối cùng của Android.

## Bảng mã trạng thái (gửi Windows → Android)

| Mã | Ý nghĩa |
|---|---|
| 0 | Android đã chấp nhận đề xuất mạng. Chưa chắc là đã kết nối ngay. |
| 1 | Thông tin không hợp lệ (độ dài, ký tự). |
| 2 | Android chưa cho phép app đề xuất Wi-Fi. |
| 3 | Android chưa thêm được đề xuất (xung đột, giới hạn, không tương thích). |

## Kiểu mạng được hỗ trợ

- WPA2-Personal (AES). Tên mạng tối đa 32 byte UTF-8, mật khẩu 8–63 ký tự ASCII in được.
- Không hỗ trợ trong bản này: mạng chỉ WPA3, Wi-Fi doanh nghiệp, mạng bắt đăng nhập qua trang web, mạng ẩn.

## Khi gặp lỗi

| Hiện tượng | Việc nên làm |
|---|---|
| Không thấy điện thoại trong danh sách | Kiểm tra hai máy đã ghép nối trong Cài đặt Bluetooth rồi bấm Làm mới thiết bị. |
| "Không tìm thấy dịch vụ ICTC trên điện thoại" | Trên điện thoại: chọn đúng máy, bấm **Bật nhận Wi-Fi**, giữ màn hình app và thông báo dịch vụ đang chạy. |
| Hết thời gian khi kết nối | Kiểm tra sóng Wi-Fi, mật khẩu đúng chưa, Bluetooth hai máy vẫn bật. |
| Android không tự kết nối | Mở Cài đặt Wi-Fi trên điện thoại, chọn mạng đã đề xuất. Android quyết định ưu tiên. |
| Gửi ngược sang Windows không được | Bật **Nhận từ điện thoại** trên Windows trước, giữ app Windows đang mở, kiểm tra ghép nối. |
| Mã QR không quét được | Xóa mã, nhập lại SSID/mật khẩu chính xác rồi tạo lại; giữ mã nằm gọn trong khung khi quét. |

## An toàn

- Mật khẩu chỉ đi qua Bluetooth đã mã hóa và xác thực, giữa hai máy bạn chọn. Không có chế độ truyền không bảo mật.
- Không dùng ứng dụng để chia sẻ mạng của cơ quan, tổ chức khi chưa được phép.
- Mã QR là bản sao mật khẩu dạng hình: chỉ hiện khi cần và xóa ngay sau khi dùng.
