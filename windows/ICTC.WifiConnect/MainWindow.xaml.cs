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
    readonly WifiAutoHealer autoHealer = new();
    public MainWindow() { InitializeComponent(); Loaded += async (_,_)=>{ await RefreshAsync(); Scan(); Profiles(); LinkInfo_Load(); }; Closing += (_,_)=>{ autoHealer.Stop(); BluetoothReceiver.Stop(); }; }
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
    void MoveSelectedProfile(int targetIndex){
        if(ProfileList.SelectedItem is not WifiProfile profile){ ManageStatus.Text="Hãy chọn một cấu hình để đổi thứ tự ưu tiên."; return; }
        try {
            var current=NativeWifi.Profiles();
            int clamped=WifiAdvisorLogic.ClampProfilePosition(targetIndex,current.Count);
            NativeWifi.SetProfilePosition(profile.Name,(uint)clamped);
            Profiles();
            if(ProfileList.ItemsSource is List<WifiProfile> updated){
                var moved=updated.FirstOrDefault(p=>p.Name==profile.Name);
                if(moved is not null) ProfileList.SelectedItem=moved;
            }
            ManageStatus.Text=$"Đã chuyển \"{profile.Name}\" sang vị trí ưu tiên #{clamped+1}.";
        } catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){ ManageStatus.Text=ex.Message; }
    }
    void ProfileTop_Click(object sender,RoutedEventArgs e)=>MoveSelectedProfile(0);
    void ProfileUp_Click(object sender,RoutedEventArgs e){
        if(ProfileList.SelectedItem is not WifiProfile profile){ ManageStatus.Text="Hãy chọn một cấu hình để đẩy lên."; return; }
        MoveSelectedProfile(profile.Priority-2);
    }
    void ProfileDown_Click(object sender,RoutedEventArgs e){
        if(ProfileList.SelectedItem is not WifiProfile profile){ ManageStatus.Text="Hãy chọn một cấu hình để đẩy xuống."; return; }
        MoveSelectedProfile(profile.Priority);
    }
    async void ProfileAutoOn_Click(object sender,RoutedEventArgs e)=>await SetSelectedAutoConnectAsync(true);
    async void ProfileAutoOff_Click(object sender,RoutedEventArgs e)=>await SetSelectedAutoConnectAsync(false);
    async Task SetSelectedAutoConnectAsync(bool enabled){
        if(ProfileList.SelectedItem is not WifiProfile profile){ ManageStatus.Text="Hãy chọn một cấu hình Wi-Fi."; return; }
        var (_, msg)=await WifiAdvisor.SetProfileAutoConnectAsync(profile.Name,enabled);
        ManageStatus.Text=msg;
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
            var samples=new List<long>();
            using var ping=new System.Net.NetworkInformation.Ping();
            for(int i=0;i<10;i++){
                var reply=await ping.SendPingAsync(gateway,1000);
                if(reply.Status==System.Net.NetworkInformation.IPStatus.Success) samples.Add(reply.RoundtripTime);
            }
            SpeedStatus.Text=$"Đo xong tới {gateway}.";
            var stats=WifiAdvisorLogic.ComputeLatencyStats(10,samples);
            if(stats.Received==0){ LatencyResult.Text="10 gói đều không phản hồi. Có thể tường lửa chặn ping trong mạng cục bộ."; return; }
            LatencyResult.Text=$"Gửi {stats.Sent} · Nhận {stats.Received} · Mất {stats.LossRate:P0} · Nhanh nhất {stats.MinMs} ms · TB {stats.AvgMs} ms · Chậm nhất {stats.MaxMs} ms · Jitter {stats.JitterMs} ms ({stats.QualityLabel})";
        } catch(Exception ex) when(ex is InvalidOperationException or System.Net.NetworkInformation.PingException or System.ComponentModel.Win32Exception){ LatencyResult.Text=ex.Message; }
        catch { LatencyResult.Text="Không đo được. Kiểm tra Wi-Fi đang kết nối và thử lại."; }
        finally { LatencyButton.IsEnabled=true; }
    }
    void WifiSettings_Click(object sender, RoutedEventArgs e){
        try { Process.Start(new ProcessStartInfo("ms-settings:network-wifi"){UseShellExecute=true}); }
        catch { AdvisorStatus.Text="Mở Settings → Network & internet → Wi-Fi → Random hardware addresses thủ công."; }
    }
    void VpnSettings_Click(object sender, RoutedEventArgs e){
        try { Process.Start(new ProcessStartInfo("ms-settings:network-vpn"){UseShellExecute=true}); }
        catch { AdvisorStatus.Text="Mở Settings → Network & internet → VPN thủ công."; }
    }
    async void OpenRouter_Click(object sender, RoutedEventArgs e){
        try {
            var ctx=await WifiAdvisor.GetActiveWifiContextAsync();
            WifiAdvisor.OpenRouterAdmin(ctx?.GatewayIp);
            string gw=ctx?.GatewayIp ?? "192.168.1.1";
            AdvisorStatus.Text=$"Đã mở trình duyệt tới http://{gw}. Hãy tự đăng nhập modem (ứng dụng không hỏi hay lưu mật khẩu).";
        } catch { AdvisorStatus.Text="Không mở được trình duyệt. Hãy truy cập http://192.168.1.1 thủ công."; }
    }
    async void Diagnose_Click(object sender, RoutedEventArgs e){
        if(!DiagnoseButton.IsEnabled) return;
        try {
            DiagnoseButton.IsEnabled=false;
            AdvisorStatus.Text="Đang quét kênh sóng, đo Jitter (20 gói tới modem) và phân tích nhiễu…";
            var ctx=await WifiAdvisor.GetActiveWifiContextAsync();
            if(ctx is null){
                DiagSummary.Text="Chưa thấy adapter Wi-Fi đang kết nối.";
                DiagFindings.Text="Hãy bật Wi-Fi và kết nối mạng trước khi chạy chẩn đoán.";
                AdvisorStatus.Text="Chưa kết nối Wi-Fi.";
                return;
            }
            var bssids=await WifiAdvisor.ScanBssidsAsync();
            var chRec=ctx.Channel>0?WifiAdvisorLogic.RecommendChannel(bssids,ctx.Band,ctx.Channel):null;
            var latency=ctx.GatewayIp is not null?await WifiAdvisor.MeasureGatewayLatencyAsync(ctx.GatewayIp,20):null;
            var diag=WifiAdvisorLogic.BuildRootCauseDiagnosis(ctx.ConnectedSsid,ctx.SignalPercent,ctx.Band,ctx.Channel,ctx.LinkMbps,latency,chRec);

            DiagSummary.Text=$"{diag.Headline} · {ctx.Band} (Kênh {(ctx.Channel>0?ctx.Channel.ToString():"?")}) · Sóng {ctx.SignalPercent}% · Tốc độ {ctx.LinkMbps} Mbps · Gateway {ctx.GatewayIp ?? "—"}";
            DiagFindings.Text=string.Join("\n",diag.Findings.Select(f=>"• "+f));
            RouterChecklistText.Text=string.Join("\n",diag.RouterChecklist);
            AdvisorStatus.Text="Chẩn đoán xong (chế độ chỉ đọc — chưa thay đổi bất kỳ cấu hình nào).";
        } catch(Exception ex){
            AdvisorStatus.Text=$"Lỗi chẩn đoán: {ex.Message}";
        } finally { DiagnoseButton.IsEnabled=true; }
    }
    async void AuditSecurity_Click(object sender, RoutedEventArgs e)=>await RunSecurityAuditAsync();
    async Task RunSecurityAuditAsync(){
        if(!AuditSecurityButton.IsEnabled) return;
        try {
            AuditSecurityButton.IsEnabled=false;
            AdvisorStatus.Text="Đang kiểm tra bảo mật kết nối Wi-Fi hiện tại…";
            var ctx=await WifiAdvisor.GetActiveWifiContextAsync();
            var report=await WifiAdvisor.AuditPublicWifiSecurityAsync(ctx);
            SecurityScoreText.Text=report.Summary;
            SecurityDetailsText.Text=string.Join("\n",report.Items.Select(i=>$"{(i.Passed?"[Đạt]":"[Cần bật]")} {i.Name}: {i.Detail}"));
            AdvisorStatus.Text="Đã hoàn tất kiểm tra bảo mật (chỉ đọc).";
        } catch(Exception ex){
            AdvisorStatus.Text=$"Không kiểm tra được bảo mật: {ex.Message}";
        } finally { AuditSecurityButton.IsEnabled=true; }
    }
    async void Boost_Click(object sender, RoutedEventArgs e){
        if(!BoostButton.IsEnabled) return;
        var ctx=await WifiAdvisor.GetActiveWifiContextAsync();
        if(ctx is null){ AdvisorStatus.Text="Chưa thấy Wi-Fi đang kết nối để tối ưu."; return; }
        bool useDns=BoostUseDns.IsChecked==true;
        string confirm="Ứng dụng sẽ áp dụng tối ưu tốc độ trên máy tính (cần xác nhận quyền quản trị UAC):\n"
            +"• Tắt chế độ tiết kiệm điện card Wi-Fi (hiệu năng tối đa)\n"
            +"• Bật TCP Auto-Tuning (normal) & Receive-Side Scaling (RSS)\n"
            +(useDns?"• Đặt DNS Cloudflare 1.1.1.1 / 1.0.0.1 + mã hóa DoH (Windows 11)\n":"")
            +"• Xóa bộ nhớ đệm DNS (flushdns)\n\nBạn có đồng ý thực hiện không?";
        if(MessageBox.Show(confirm,"Xác nhận tối ưu tốc độ Wi-Fi",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
        try {
            BoostButton.IsEnabled=false;
            AdvisorStatus.Text="Đang áp dụng tối ưu tốc độ Wi-Fi…";
            var (_, msg)=await WifiAdvisor.ApplySpeedBoostAsync(ctx.InterfaceAlias,useDns);
            AdvisorStatus.Text=msg;
            LinkInfo_Load();
        } finally { BoostButton.IsEnabled=true; }
    }
    async void Shield_Click(object sender, RoutedEventArgs e){
        if(!ShieldButton.IsEnabled) return;
        var ctx=await WifiAdvisor.GetActiveWifiContextAsync();
        if(ctx is null){ AdvisorStatus.Text="Chưa thấy Wi-Fi đang kết nối để bật lá chắn."; return; }
        string confirm="Bật Lá chắn Wi-Fi công cộng cho kết nối hiện tại (cần xác nhận quyền quản trị UAC):\n"
            +"• Chuyển hồ sơ mạng sang Public (ẩn máy tính khỏi mạng công cộng)\n"
            +"• Bật Windows Firewall (Public) và chặn kết nối đến không được phép\n"
            +"• Tắt File and Printer Sharing & Network Discovery trên mạng Public\n"
            +"• Bật DNS Cloudflare 1.1.1.1 + DoH chống nghe lén/giả mạo DNS\n\nBạn có đồng ý thực hiện không?";
        if(MessageBox.Show(confirm,"Xác nhận bật Lá chắn Wi-Fi công cộng",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes) return;
        try {
            ShieldButton.IsEnabled=false;
            AdvisorStatus.Text="Đang bật Lá chắn Wi-Fi công cộng…";
            var (ok, msg)=await WifiAdvisor.EnablePublicWifiShieldAsync(ctx.InterfaceAlias);
            AdvisorStatus.Text=msg;
            if(ok) await RunSecurityAuditAsync();
        } finally { ShieldButton.IsEnabled=true; }
    }
    async void RestoreHome_Click(object sender, RoutedEventArgs e){
        if(!RestoreHomeButton.IsEnabled) return;
        var ctx=await WifiAdvisor.GetActiveWifiContextAsync();
        if(ctx is null){ AdvisorStatus.Text="Chưa thấy Wi-Fi đang kết nối."; return; }
        if(MessageBox.Show("Khôi phục kết nối hiện tại về chế độ mạng nhà (Hồ sơ Private + DNS tự động DHCP)?","Khôi phục mạng nhà",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
        try {
            RestoreHomeButton.IsEnabled=false;
            AdvisorStatus.Text="Đang khôi phục chế độ mạng nhà…";
            var (ok, msg)=await WifiAdvisor.RestoreHomeDefaultsAsync(ctx.InterfaceAlias);
            AdvisorStatus.Text=msg;
            if(ok) await RunSecurityAuditAsync();
        } finally { RestoreHomeButton.IsEnabled=true; }
    }
    void AutoHealStart_Click(object sender, RoutedEventArgs e){
        bool preferStrongest=AutoHealStrongest.IsChecked==true;
        autoHealer.Start(preferStrongest, msg=>Dispatcher.Invoke(()=>{ AutoHealStatus.Text=msg; AdvisorStatus.Text=msg; }));
        AutoHealStartButton.IsEnabled=false;
        AutoHealStopButton.IsEnabled=true;
        AutoHealStrongest.IsEnabled=false;
    }
    void AutoHealStop_Click(object sender, RoutedEventArgs e){
        autoHealer.Stop();
        AutoHealStartButton.IsEnabled=true;
        AutoHealStopButton.IsEnabled=false;
        AutoHealStrongest.IsEnabled=true;
        AutoHealStatus.Text="Đã tắt giám sát tự động khắc phục rớt mạng.";
        AdvisorStatus.Text="Đã dừng Auto-Heal.";
    }
    async void HealNow_Click(object sender, RoutedEventArgs e){
        if(!HealNowButton.IsEnabled) return;
        try {
            HealNowButton.IsEnabled=false;
            AutoHealStatus.Text="Đang kiểm tra và làm mới kết nối Wi-Fi ưu tiên…";
            var (_, msg)=await WifiAdvisor.HealConnectionOnceAsync(AutoHealStrongest.IsChecked==true, forceReconnect: true);
            AutoHealStatus.Text=msg;
            AdvisorStatus.Text=msg;
            await Task.Delay(1500);
            Scan();
            LinkInfo_Load();
        } catch(Exception ex){
            AutoHealStatus.Text=$"Không khắc phục được: {ex.Message}";
        } finally { HealNowButton.IsEnabled=true; }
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
