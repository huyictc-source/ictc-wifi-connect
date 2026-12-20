using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media.Imaging;
using Windows.Devices.Enumeration;
namespace ICTC.WifiConnect;
public partial class MainWindow : Window
{
    bool busy;
    public MainWindow() { InitializeComponent(); Loaded += async (_,_)=>{ await RefreshAsync(); Scan(); Profiles(); LinkInfo_Load(); }; }
    async void Refresh_Click(object sender, RoutedEventArgs e)=>await RefreshAsync();
    async Task RefreshAsync(){
        if(busy)return;
        try { var list=await BluetoothTransport.PairedAsync(); Devices.ItemsSource=list; Status.Text=list.Count>0?"Chọn điện thoại đã ghép nối.":"Chưa có điện thoại đã ghép nối."; }
        catch { Status.Text="Không đọc được Bluetooth. Kiểm tra Bluetooth, quyền và trình điều khiển."; }
    }
    void Bluetooth_Click(object sender,RoutedEventArgs e) {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth"){UseShellExecute=true}); } catch {Status.Text="Mở Settings → Bluetooth & devices thủ công.";}
    }
    void Scan_Click(object sender,RoutedEventArgs e)=>Scan();
    void Profiles_Click(object sender,RoutedEventArgs e)=>Profiles();
    void Scan(){
        try {
            var list=NativeWifi.Scan();
            Networks.ItemsSource=list;
            ConnectionPillText.Text=list.FirstOrDefault(x=>x.State=="Đang kết nối") is { } connected?$"Wi-Fi đang kết nối · {connected.Ssid}":"Chưa kết nối Wi-Fi";
            ManageStatus.Text=list.Count>0?($"Tìm thấy {list.Count} mạng quanh đây. Nhấp đúp một mạng để điền tên vào phần chia sẻ."):"Không thấy mạng nào. Bật Wi-Fi và bấm Làm mới.";
        } catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){ ManageStatus.Text=ex.Message; ConnectionPillText.Text="Không đọc được Wi-Fi"; }
    }
    void Profiles(){
        try {
            var list=NativeWifi.Profiles();
            ProfileList.ItemsSource=list;
            ManageStatus.Text=$"Có {list.Count} cấu hình Wi-Fi của người dùng hiện tại.";
        } catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){ ManageStatus.Text=ex.Message; }
    }
    void Networks_DoubleClick(object sender,System.Windows.Input.MouseButtonEventArgs e){
        if(Networks.SelectedItem is WifiNetwork network){ Ssid.Text=network.Ssid; Status.Text="Đã điền tên mạng. Nhập mật khẩu rồi chọn tác vụ."; }
    }
    async void Disconnect_Click(object sender,RoutedEventArgs e){
        try { NativeWifi.Disconnect(); ManageStatus.Text="Đã yêu cầu Windows ngắt kết nối Wi-Fi hiện tại."; await Task.Delay(1500); Scan(); }
        catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){ ManageStatus.Text=ex.Message; }
    }
    async void Forget_Click(object sender,RoutedEventArgs e){
        if(ProfileList.SelectedItem is not WifiProfile profile){ ManageStatus.Text="Hãy chọn một cấu hình để xóa."; return; }
        if(MessageBox.Show($"Xóa cấu hình \"{profile.Name}\" khỏi Windows? Bạn sẽ phải nhập lại mật khẩu khi kết nối lại.","Xác nhận xóa",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes) return;
        try { NativeWifi.DeleteProfile(profile.Name); ManageStatus.Text=$"Đã xóa cấu hình {profile.Name}."; await Task.Delay(800); Profiles(); Scan(); }
        catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){ ManageStatus.Text=ex.Message; }
    }
    void Qr_Click(object sender,RoutedEventArgs e){
        string ssid=Ssid.Text, pass=Secret.Password;
        try {
            byte[] png=QrShare.Png(ssid,pass);
            var image=new BitmapImage();
            using(var stream=new MemoryStream(png)){
                image.BeginInit(); image.CacheOption=BitmapCacheOption.OnLoad; image.StreamSource=stream; image.EndInit();
            }
            image.Freeze(); QrImage.Source=image; QrImage.Visibility=Visibility.Visible;
            Status.Text="Đã tạo mã QR từ nội dung vừa nhập. Xóa mã khi chia sẻ xong.";
        } catch(ArgumentException ex){ Status.Text=ex.Message; }
        catch { Status.Text="Không tạo được mã QR. Kiểm tra tên mạng và mật khẩu."; }
        finally { pass=string.Empty; }
    }
    void QrClear_Click(object sender,RoutedEventArgs e){ QrImage.Source=null; QrImage.Visibility=Visibility.Collapsed; Secret.Clear(); Status.Text="Đã xóa mã QR và ô mật khẩu."; }
    void Link_Click(object sender,RoutedEventArgs e)=>LinkInfo_Load();
    void LinkInfo_Load(){
        try {
            var nic=System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n=>n.NetworkInterfaceType==System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211&&n.OperationalStatus==System.Net.NetworkInformation.OperationalStatus.Up);
            if(nic==null){ LinkInfo.Text="Chưa thấy Wi-Fi đang bật."; return; }
            string connected="";
            try { connected=NativeWifi.Scan().FirstOrDefault(x=>x.State=="Đang kết nối") is { } n?($" · Sóng Wi-Fi: {n.Signal}"):string.Empty; }
            catch { }
            LinkInfo.Text=$"Tốc độ kết nối: {nic.Speed/1_000_000} Mbps · Adapter: {nic.Description}{connected}";
        } catch { LinkInfo.Text="Không đọc được tốc độ Wi-Fi. Kiểm tra adapter và quyền Windows."; }
    }
    async void Latency_Click(object sender,RoutedEventArgs e){
        if(LatencyButton.IsEnabled==false)return;
        try {
            LatencyButton.IsEnabled=false;
            var nic=System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n=>n.NetworkInterfaceType==System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211&&n.OperationalStatus==System.Net.NetworkInformation.OperationalStatus.Up);
            var gateway=nic?.GetIPProperties().GatewayAddresses.FirstOrDefault()?.Address;
            if(gateway is null){ LatencyResult.Text="Không tìm thấy bộ định tuyến để đo. Kiểm tra Wi-Fi đã kết nối."; return; }
            var samples=new List<long>(); int loss=0;
            using var ping=new System.Net.NetworkInformation.Ping();
            for(int i=0;i<10;i++){
                var reply=await ping.SendPingAsync(gateway,1000);
                if(reply.Status==System.Net.NetworkInformation.IPStatus.Success) samples.Add(reply.RoundtripTime); else loss++;
            }
            SpeedStatus.Text=$"Đo xong tới {gateway}.";
            if(samples.Count==0){ LatencyResult.Text="10 gói đều không phản hồi. Có thể tường lửa chặn ping trong mạng cục bộ."; return; }
            LatencyResult.Text=$"Gửi 10 · Nhận {samples.Count} · Mất {(double)loss/10:P0} · Nhanh nhất {samples.Min()} ms · Trung bình {(int)Math.Round(samples.Average())} ms · Chậm nhất {samples.Max()} ms";
        } catch(Exception ex) when(ex is InvalidOperationException or System.Net.NetworkInformation.PingException or System.ComponentModel.Win32Exception){ LatencyResult.Text=ex.Message; }
        catch { LatencyResult.Text="Không đo được. Kiểm tra Wi-Fi đang kết nối và thử lại."; }
        finally { LatencyButton.IsEnabled=true; }
    }
    void BluetoothReceiver_Status(string message){ Dispatcher.Invoke(()=>ReceiveStatus.Text=message); }
    async void ReceiveStart_Click(object sender,RoutedEventArgs e){
        try {
            BluetoothReceiver.AllowProfileUpdate=ReverseUpdate.IsChecked==true;
            BluetoothReceiver.StatusChanged-=BluetoothReceiver_Status; BluetoothReceiver.StatusChanged+=BluetoothReceiver_Status;
            await BluetoothReceiver.StartAsync();
        } catch { ReceiveStatus.Text="Không mở được dịch vụ nhận. Kiểm tra Bluetooth và quyền Windows."; return; }
        ReceiveStart.IsEnabled=false; ReceiveStop.IsEnabled=true; ReceiveStatus.Text=BluetoothReceiver.LastStatus;
    }
    void ReceiveStop_Click(object sender,RoutedEventArgs e){
        BluetoothReceiver.Stop(); BluetoothReceiver.StatusChanged-=BluetoothReceiver_Status;
        ReceiveStart.IsEnabled=true; ReceiveStop.IsEnabled=false; ReceiveStatus.Text=BluetoothReceiver.LastStatus;
    }
    async void Connect_Click(object sender, RoutedEventArgs e)=>await Transfer(true);
    async void Send_Click(object sender, RoutedEventArgs e)=>await Transfer(false);
    async Task Transfer(bool connectWindows){
        if(busy)return;
        if(Devices.SelectedItem is not DeviceInformation device){Status.Text="Hãy chọn điện thoại.";return;}
        if(Consent.IsChecked!=true){Status.Text="Hãy xác nhận quyền sử dụng và chia sẻ mạng.";return;}
        string ssid=Ssid.Text, pass=Secret.Password;
        byte[]? frame=null;
        try {
            frame=Protocol.Encode(ssid,pass);
            busy=true;ConnectButton.IsEnabled=SendButton.IsEnabled=QrButton.IsEnabled=false;Progress.Visibility=Visibility.Visible;
            if(connectWindows){
                Status.Text="Đang kết nối Windows với Wi-Fi…";
                using var wlanTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(40));
                await NativeWifi.ConnectAsync(ssid,pass,ReplaceProfile.IsChecked==true,wlanTimeout.Token);
            }
            Status.Text="Đang gửi cấu hình đến điện thoại qua Bluetooth bảo mật…";
            using var ct=new CancellationTokenSource(TimeSpan.FromSeconds(50));
            byte result=await BluetoothTransport.SendAsync(device,frame,ct.Token);
            Status.Text=result switch {
                0=>"Điện thoại đã nhận và Android đã chấp nhận đề xuất. Kiểm tra thông báo cấp quyền lần đầu và trạng thái Wi-Fi trên điện thoại.",
                1=>"Điện thoại từ chối cấu hình. Kiểm tra máy tính được phép nhận và thông tin WPA2.",
                2=>"Android chưa cho phép ứng dụng đề xuất Wi-Fi. Mở ICTC trên điện thoại để cấp quyền.",
                _=>"Điện thoại chưa thêm được đề xuất Wi-Fi. Kiểm tra cài đặt và thử lại."
            };
        } catch(OperationCanceledException){ Status.Text="Hết thời gian kết nối. Kiểm tra điện thoại và Bluetooth."; }
        catch(ArgumentException ex){Status.Text=ex.Message;}
        catch(TimeoutException ex){Status.Text=ex.Message;}
        catch(InvalidOperationException ex){Status.Text=ex.Message;}
        catch { Status.Text="Không hoàn thành. Kiểm tra thiết bị đã ghép nối, Bluetooth, adapter Wi-Fi và quyền Windows; không có chế độ truyền không bảo mật."; }
        finally {
            if(frame!=null)CryptographicOperations.ZeroMemory(frame);
            Secret.Clear(); pass=string.Empty; Consent.IsChecked=false;
            busy=false;ConnectButton.IsEnabled=SendButton.IsEnabled=QrButton.IsEnabled=true;Progress.Visibility=Visibility.Collapsed;
        }
    }
}
