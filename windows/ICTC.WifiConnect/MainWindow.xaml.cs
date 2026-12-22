using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Devices.Enumeration;

namespace ICTC.WifiConnect;

public partial class MainWindow : Window
{
    bool busy;
    bool isDarkTheme;
    readonly WifiAutoHealer autoHealer = new();
    readonly ObservableCollection<RoomMeasurement> roomMeasurements = new();
    readonly List<long> livePingHistory = new();
    List<LanDevice> lastLanDevices = new();
    List<string> lastFindings = new();
    ActiveWifiContext? lastContext;
    DnsRaceResult? fastestDns;
    DispatcherTimer? liveTimer;
    bool liveTickBusy;

    public MainWindow()
    {
        InitializeComponent();
        RoomList.ItemsSource = roomMeasurements;
        Loaded += async (_, _) =>
        {
            await RefreshAsync();
            Scan();
            Profiles();
            LinkInfo_Load();
            await RefreshKpiSnapshotAsync();
        };
        Closing += (_, _) =>
        {
            liveTimer?.Stop();
            autoHealer.Stop();
            BluetoothReceiver.Stop();
        };
    }

    void SetStatus(string message) => GlobalStatusText.Text = message;

    void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        isDarkTheme = !isDarkTheme;
        if (isDarkTheme)
        {
            Resources["AppBg"] = new SolidColorBrush(Color.FromRgb(11, 17, 32));
            Resources["SidebarBg"] = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            Resources["CardBg"] = new SolidColorBrush(Color.FromRgb(17, 24, 39));
            Resources["SubtleBg"] = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            Resources["BorderHairline"] = new SolidColorBrush(Color.FromRgb(51, 65, 85));
            Resources["InkPrimary"] = new SolidColorBrush(Color.FromRgb(241, 245, 249));
            Resources["InkMuted"] = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            Resources["AccentBrush"] = new SolidColorBrush(Color.FromRgb(20, 184, 166));
            Resources["AccentSoft"] = new SolidColorBrush(Color.FromRgb(19, 78, 74));
            Resources["AccentInk"] = new SolidColorBrush(Color.FromRgb(94, 234, 212));
            Resources["DangerBg"] = new SolidColorBrush(Color.FromRgb(69, 10, 10));
            Resources["DangerInk"] = new SolidColorBrush(Color.FromRgb(252, 165, 165));
            SetStatus("Đã chuyển sang giao diện Tối (Flat Dark).");
        }
        else
        {
            Resources["AppBg"] = new SolidColorBrush(Color.FromRgb(246, 248, 250));
            Resources["SidebarBg"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));
            Resources["CardBg"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));
            Resources["SubtleBg"] = new SolidColorBrush(Color.FromRgb(241, 245, 249));
            Resources["BorderHairline"] = new SolidColorBrush(Color.FromRgb(226, 232, 240));
            Resources["InkPrimary"] = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            Resources["InkMuted"] = new SolidColorBrush(Color.FromRgb(100, 116, 139));
            Resources["AccentBrush"] = new SolidColorBrush(Color.FromRgb(13, 148, 136));
            Resources["AccentSoft"] = new SolidColorBrush(Color.FromRgb(204, 251, 241));
            Resources["AccentInk"] = new SolidColorBrush(Color.FromRgb(15, 118, 110));
            Resources["DangerBg"] = new SolidColorBrush(Color.FromRgb(254, 242, 242));
            Resources["DangerInk"] = new SolidColorBrush(Color.FromRgb(220, 38, 38));
            SetStatus("Đã chuyển sang giao diện Sáng (Flat Light).");
        }
    }

    async Task RefreshKpiSnapshotAsync()
    {
        try
        {
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            lastContext = ctx;
            UpdateKpiCards(ctx, null, null, false);
        }
        catch { }
    }

    void LiveToggle_Click(object sender, RoutedEventArgs e)
    {
        if (liveTimer is not null && liveTimer.IsEnabled)
        {
            liveTimer.Stop();
            LiveToggleButton.Content = "Bật Live (2s)";
            SetStatus("Đã tắt theo dõi sóng & ping thời gian thực.");
            return;
        }

        livePingHistory.Clear();
        liveTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        liveTimer.Tick -= LiveTimer_Tick;
        liveTimer.Tick += LiveTimer_Tick;
        liveTimer.Start();
        LiveToggleButton.Content = "Dừng Live";
        SetStatus("Đang theo dõi sóng Wi-Fi & Ping Gateway trực tiếp mỗi 2 giây…");
    }

    async void LiveTimer_Tick(object? sender, EventArgs e)
    {
        if (liveTickBusy) return;
        liveTickBusy = true;
        try
        {
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            lastContext = ctx;
            if (ctx is null) return;

            LatencyStats? lat = null;
            if (!string.IsNullOrEmpty(ctx.GatewayIp))
            {
                var one = await WifiAdvisor.MeasureGatewayLatencyAsync(ctx.GatewayIp, 1);
                if (one is not null && one.Samples is not null && one.Samples.Count > 0)
                {
                    livePingHistory.Add(one.Samples[0]);
                    if (livePingHistory.Count > 30) livePingHistory.RemoveAt(0);
                    lat = WifiAdvisorLogic.ComputeLatencyStats(livePingHistory.Count, livePingHistory);
                }
            }
            UpdateKpiCards(ctx, lat, null, false);
            if (lat is not null) RenderLatencyChart(lat);
        }
        catch { }
        finally { liveTickBusy = false; }
    }

    async void RecordRoom_Click(object sender, RoutedEventArgs e)
    {
        if (!RecordRoomButton.IsEnabled) return;
        string room = string.IsNullOrWhiteSpace(RoomNameInput.Text) ? $"Điểm #{roomMeasurements.Count + 1}" : RoomNameInput.Text.Trim();
        try
        {
            RecordRoomButton.IsEnabled = false;
            SetStatus($"Đang đo sóng & 5 gói ping tại \"{room}\"…");
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            if (ctx is null) { SetStatus("Chưa kết nối Wi-Fi để ghi điểm đo."); return; }
            var lat = ctx.GatewayIp is not null ? await WifiAdvisor.MeasureGatewayLatencyAsync(ctx.GatewayIp, 5) : null;
            int pingMs = lat?.AvgMs ?? 0;
            double jitter = lat?.JitterMs ?? 0;
            string rating = WifiAdvisorLogic.RateRoomQuality(ctx.SignalPercent, pingMs, jitter);
            roomMeasurements.Add(new RoomMeasurement(room, ctx.Band, ctx.Channel, ctx.SignalPercent, ctx.LinkMbps, pingMs, jitter, rating));
            SetStatus($"Đã ghi điểm \"{room}\": Sóng {ctx.SignalPercent}% · {ctx.Band} Ch {ctx.Channel} · Ping {pingMs} ms ({rating}).");
        }
        catch (Exception ex) { SetStatus($"Lỗi ghi điểm đo: {ex.Message}"); }
        finally { RecordRoomButton.IsEnabled = true; }
    }

    void ClearRooms_Click(object sender, RoutedEventArgs e)
    {
        roomMeasurements.Clear();
        SetStatus("Đã xóa danh sách đo theo phòng.");
    }

    void ExportReport_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new SaveFileDialog
            {
                Filter = "Markdown Report (*.md)|*.md|Text File (*.txt)|*.txt",
                FileName = $"ICTC-WiFi-Report-{DateTime.Now:yyyyMMdd-HHmm}.md",
                Title = "Xuất báo cáo chẩn đoán Wi-Fi"
            };
            if (dlg.ShowDialog() != true) return;
            string report = WifiAdvisorLogic.BuildDiagnosticReportMarkdown(
                lastContext?.ConnectedSsid,
                lastContext?.GatewayIp,
                lastContext?.Band ?? "—",
                lastContext?.Channel ?? 0,
                lastContext?.SignalPercent ?? 0,
                lastContext?.LinkMbps ?? 0,
                DiagSummary.Text,
                lastFindings,
                lastLanDevices,
                roomMeasurements);
            File.WriteAllText(dlg.FileName, report);
            SetStatus($"Đã xuất báo cáo chẩn đoán tới {System.IO.Path.GetFileName(dlg.FileName)}.");
        }
        catch (Exception ex) { SetStatus($"Không xuất được báo cáo: {ex.Message}"); }
    }

    async void Mtu_Click(object sender, RoutedEventArgs e)
    {
        if (!MtuButton.IsEnabled) return;
        try
        {
            MtuButton.IsEnabled = false;
            MtuResultText.Text = "Đang tìm MTU tối ưu (binary search Don't Fragment)…";
            SetStatus("Đang chạy tìm kiếm nhị phân MTU tới 1.1.1.1…");
            var res = await WifiAdvisor.FindOptimalMtuAsync();
            MtuResultText.Text = res.OptimalMtu > 0
                ? $"MTU tối ưu: {res.OptimalMtu} byte (payload {res.MaxPayload}) — {res.Advice}"
                : res.Advice;
            SetStatus(res.OptimalMtu > 0 ? $"Đã tìm thấy MTU tối ưu: {res.OptimalMtu} byte." : res.Advice);
        }
        catch (Exception ex) { MtuResultText.Text = $"Lỗi đo MTU: {ex.Message}"; }
        finally { MtuButton.IsEnabled = true; }
    }

    async void LanScan_Click(object sender, RoutedEventArgs e)
    {
        if (!LanScanButton.IsEnabled) return;
        try
        {
            LanScanButton.IsEnabled = false;
            LanSummaryText.Text = "Đang quét dải mạng nội bộ (/24) và phân tích hãng sản xuất (OUI)…";
            SetStatus("Đang quét Radar thiết bị LAN…");
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            lastContext = ctx;
            var list = await WifiAdvisor.DiscoverLanDevicesAsync(ctx?.GatewayIp);
            lastLanDevices = list;
            LanDeviceList.ItemsSource = list;
            LanSummaryText.Text = $"Phát hiện {list.Count} thiết bị đang hoạt động trong mạng LAN (Gateway: {ctx?.GatewayIp ?? "—"}).";
            SetStatus($"Radar LAN: phát hiện {list.Count} thiết bị đang dùng chung Wi-Fi.");
        }
        catch (Exception ex) { LanSummaryText.Text = $"Lỗi quét LAN: {ex.Message}"; }
        finally { LanScanButton.IsEnabled = true; }
    }

    async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    async Task RefreshAsync()
    {
        if (busy) return;
        try
        {
            var list = await BluetoothTransport.PairedAsync();
            Devices.ItemsSource = list;
            SetStatus(list.Count > 0 ? $"Sẵn sàng · Có {list.Count} thiết bị Bluetooth đã ghép nối." : "Chưa có điện thoại đã ghép nối Bluetooth.");
        }
        catch { SetStatus("Không đọc được Bluetooth. Kiểm tra Bluetooth và quyền Windows."); }
    }

    void Bluetooth_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); }
        catch { SetStatus("Mở Settings → Bluetooth & devices thủ công."); }
    }

    void Scan_Click(object sender, RoutedEventArgs e) => Scan();
    void Profiles_Click(object sender, RoutedEventArgs e) => Profiles();

    void Scan()
    {
        try
        {
            var list = NativeWifi.Scan();
            Networks.ItemsSource = list;
            ConnectionPillText.Text = list.FirstOrDefault(x => x.State == "Đang kết nối") is { } connected
                ? $"Đang nối · {connected.Ssid} ({connected.Signal})"
                : "Chưa kết nối Wi-Fi";
            SetStatus(list.Count > 0
                ? $"Tìm thấy {list.Count} mạng Wi-Fi quanh đây. Nhấp đúp một mạng để điền nhanh tên."
                : "Không thấy mạng nào. Bật Wi-Fi và bấm Làm mới.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetStatus(ex.Message);
            ConnectionPillText.Text = "Không đọc được Wi-Fi";
        }
    }

    void Profiles()
    {
        try
        {
            var list = NativeWifi.Profiles();
            ProfileList.ItemsSource = list;
            SetStatus($"Có {list.Count} cấu hình Wi-Fi đã lưu theo thứ tự ưu tiên Windows.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetStatus(ex.Message);
        }
    }

    void Networks_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (Networks.SelectedItem is WifiNetwork network)
        {
            Ssid.Text = network.Ssid;
            SetStatus($"Đã điền tên mạng \"{network.Ssid}\" vào mục Chia sẻ & Kho mã hóa.");
        }
    }

    async void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            NativeWifi.Disconnect();
            SetStatus("Đã ngắt kết nối Wi-Fi hiện tại.");
            await Task.Delay(1200);
            Scan();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetStatus(ex.Message);
        }
    }

    async void Forget_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileList.SelectedItem is not WifiProfile profile) { SetStatus("Hãy chọn một cấu hình để xóa."); return; }
        if (MessageBox.Show($"Xóa cấu hình \"{profile.Name}\" khỏi Windows?", "Xác nhận xóa", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            NativeWifi.DeleteProfile(profile.Name);
            SetStatus($"Đã xóa cấu hình \"{profile.Name}\".");
            await Task.Delay(700);
            Profiles();
            Scan();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetStatus(ex.Message);
        }
    }

    void MoveSelectedProfile(int targetIndex)
    {
        if (ProfileList.SelectedItem is not WifiProfile profile) { SetStatus("Hãy chọn một cấu hình để đổi thứ tự ưu tiên."); return; }
        try
        {
            var current = NativeWifi.Profiles();
            int clamped = WifiAdvisorLogic.ClampProfilePosition(targetIndex, current.Count);
            NativeWifi.SetProfilePosition(profile.Name, (uint)clamped);
            Profiles();
            if (ProfileList.ItemsSource is List<WifiProfile> updated)
            {
                var moved = updated.FirstOrDefault(p => p.Name == profile.Name);
                if (moved is not null) ProfileList.SelectedItem = moved;
            }
            SetStatus($"Đã chuyển \"{profile.Name}\" sang vị trí ưu tiên #{clamped + 1}.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetStatus(ex.Message);
        }
    }

    void ProfileTop_Click(object sender, RoutedEventArgs e) => MoveSelectedProfile(0);
    void ProfileUp_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileList.SelectedItem is not WifiProfile profile) { SetStatus("Hãy chọn một cấu hình để đẩy lên."); return; }
        MoveSelectedProfile(profile.Priority - 2);
    }
    void ProfileDown_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileList.SelectedItem is not WifiProfile profile) { SetStatus("Hãy chọn một cấu hình để đẩy xuống."); return; }
        MoveSelectedProfile(profile.Priority);
    }
    async void ProfileAutoOn_Click(object sender, RoutedEventArgs e) => await SetSelectedAutoConnectAsync(true);
    async void ProfileAutoOff_Click(object sender, RoutedEventArgs e) => await SetSelectedAutoConnectAsync(false);
    async Task SetSelectedAutoConnectAsync(bool enabled)
    {
        if (ProfileList.SelectedItem is not WifiProfile profile) { SetStatus("Hãy chọn một cấu hình Wi-Fi."); return; }
        var (_, msg) = await WifiAdvisor.SetProfileAutoConnectAsync(profile.Name, enabled);
        SetStatus(msg);
    }

    void Qr_Click(object sender, RoutedEventArgs e)
    {
        string ssid = Ssid.Text, pass = Secret.Password;
        try
        {
            byte[] png = QrShare.Png(ssid, pass);
            var image = new BitmapImage();
            using (var stream = new MemoryStream(png))
            {
                image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit();
            }
            image.Freeze(); QrImage.Source = image; QrImage.Visibility = Visibility.Visible;
            SetStatus("Đã tạo mã QR cục bộ (không ghi ra đĩa). Hãy xóa mã khi chia sẻ xong.");
        }
        catch (ArgumentException ex) { SetStatus(ex.Message); }
        catch { SetStatus("Không tạo được mã QR. Kiểm tra tên mạng và mật khẩu."); }
        finally { pass = string.Empty; }
    }

    void VaultSave_Click(object sender, RoutedEventArgs e)
    {
        string ssid = Ssid.Text.Trim(), pass = Secret.Password, master = VaultMasterPass.Password;
        try
        {
            Protocol.Encode(ssid, pass);
            if (string.IsNullOrEmpty(master) || master.Length < 8) { VaultStatus.Text = "Mật khẩu chủ tối thiểu 8 ký tự."; return; }
            var dlg = new SaveFileDialog { Filter = "ICTC Encrypted Wi-Fi Vault (*.ictcvault)|*.ictcvault", FileName = "ictc-wifi-vault.ictcvault", Title = "Lưu kho Wi-Fi mã hóa" };
            if (dlg.ShowDialog() != true) return;
            var entries = new List<VaultEntry>();
            if (File.Exists(dlg.FileName))
            {
                try { entries = WifiVault.Decrypt(File.ReadAllBytes(dlg.FileName), master); }
                catch (UnauthorizedAccessException ex) { VaultStatus.Text = ex.Message; return; }
            }
            entries.RemoveAll(x => string.Equals(x.Ssid, ssid, StringComparison.Ordinal));
            entries.Add(new VaultEntry(ssid, pass, "ICTC 0.5.0 Pro", DateTime.UtcNow));
            File.WriteAllBytes(dlg.FileName, WifiVault.Encrypt(entries, master));
            VaultStatus.Text = $"Đã mã hóa lưu \"{ssid}\" ({entries.Count} mạng, AES-256-GCM).";
            SetStatus($"Đã lưu kho mã hóa {System.IO.Path.GetFileName(dlg.FileName)}.");
        }
        catch (ArgumentException ex) { VaultStatus.Text = ex.Message; }
        catch (Exception ex) { VaultStatus.Text = $"Lỗi lưu kho: {ex.Message}"; }
        finally { pass = string.Empty; master = string.Empty; VaultMasterPass.Clear(); }
    }

    void VaultLoad_Click(object sender, RoutedEventArgs e)
    {
        string master = VaultMasterPass.Password;
        try
        {
            if (string.IsNullOrEmpty(master)) { VaultStatus.Text = "Hãy nhập Mật khẩu chủ trước khi mở kho."; return; }
            var dlg = new OpenFileDialog { Filter = "ICTC Encrypted Wi-Fi Vault (*.ictcvault)|*.ictcvault", Title = "Mở kho Wi-Fi mã hóa" };
            if (dlg.ShowDialog() != true) return;
            var entries = WifiVault.Decrypt(File.ReadAllBytes(dlg.FileName), master);
            if (entries.Count == 0) { VaultStatus.Text = "Kho mã hóa trống."; return; }
            var latest = entries[^1];
            Ssid.Text = latest.Ssid;
            Secret.Password = latest.Password;
            VaultStatus.Text = $"Đã giải mã {entries.Count} mạng và điền sẵn \"{latest.Ssid}\".";
            SetStatus($"Đã nạp \"{latest.Ssid}\" từ kho mã hóa.");
        }
        catch (Exception ex) { VaultStatus.Text = ex.Message; }
        finally { master = string.Empty; VaultMasterPass.Clear(); }
    }

    void QrClear_Click(object sender, RoutedEventArgs e)
    {
        QrImage.Source = null; QrImage.Visibility = Visibility.Collapsed; Secret.Clear();
        SetStatus("Đã xóa mã QR và ô mật khẩu.");
    }

    void Link_Click(object sender, RoutedEventArgs e) => LinkInfo_Load();
    void LinkInfo_Load()
    {
        try
        {
            var nic = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211 && n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up);
            if (nic is null) { LinkInfo.Text = "Chưa thấy Wi-Fi đang bật."; return; }
            string connected = "";
            try { connected = NativeWifi.Scan().FirstOrDefault(x => x.State == "Đang kết nối") is { } n ? $" · Sóng: {n.Signal}" : ""; }
            catch { }
            LinkInfo.Text = $"{nic.Speed / 1_000_000} Mbps · {nic.Description}{connected}";
        }
        catch { LinkInfo.Text = "Không đọc được adapter Wi-Fi."; }
    }

    async void Latency_Click(object sender, RoutedEventArgs e)
    {
        if (!LatencyButton.IsEnabled) return;
        try
        {
            LatencyButton.IsEnabled = false;
            var nic = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211 && n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up);
            var gateway = nic?.GetIPProperties().GatewayAddresses.FirstOrDefault()?.Address;
            if (gateway is null) { LatencyResult.Text = "Không tìm thấy bộ định tuyến để đo."; return; }
            var samples = new List<long>();
            using var ping = new System.Net.NetworkInformation.Ping();
            for (int i = 0; i < 10; i++)
            {
                var reply = await ping.SendPingAsync(gateway, 1000);
                if (reply.Status == System.Net.NetworkInformation.IPStatus.Success) samples.Add(reply.RoundtripTime);
            }
            var stats = WifiAdvisorLogic.ComputeLatencyStats(10, samples);
            if (stats.Received == 0) { LatencyResult.Text = "10 gói đều không phản hồi."; return; }
            LatencyResult.Text = $"TB {stats.AvgMs} ms · Min {stats.MinMs} · Max {stats.MaxMs} · Jitter {stats.JitterMs} ms · Mất {stats.LossRate:P0}";
            RenderLatencyChart(stats);
            SetStatus($"Đo 10 gói ping tới {gateway}: {stats.QualityLabel}.");
        }
        catch (Exception ex) { LatencyResult.Text = ex.Message; }
        finally { LatencyButton.IsEnabled = true; }
    }

    void WifiSettings_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:network-wifi") { UseShellExecute = true }); }
        catch { SetStatus("Mở Settings → Network & internet → Wi-Fi thủ công."); }
    }

    void VpnSettings_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:network-vpn") { UseShellExecute = true }); }
        catch { SetStatus("Mở Settings → Network & internet → VPN thủ công."); }
    }

    async void OpenRouter_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            WifiAdvisor.OpenRouterAdmin(ctx?.GatewayIp);
            SetStatus($"Đã mở trình duyệt tới http://{ctx?.GatewayIp ?? "192.168.1.1"} để bạn tự đăng nhập.");
        }
        catch { SetStatus("Không mở được trình duyệt. Hãy truy cập http://192.168.1.1 thủ công."); }
    }

    void UpdateKpiCards(ActiveWifiContext? ctx, LatencyStats? lat, SecurityAuditReport? sec, bool hasThreat)
    {
        if (ctx is not null)
        {
            KpiSignalText.Text = $"{ctx.SignalPercent}%";
            KpiSignalBar.Value = ctx.SignalPercent;
            KpiSignalBar.Foreground = new SolidColorBrush(ctx.SignalPercent >= 70 ? Color.FromRgb(13, 148, 136) : (ctx.SignalPercent >= 45 ? Color.FromRgb(217, 119, 6) : Color.FromRgb(220, 38, 38)));
            KpiSpeedText.Text = $"{ctx.LinkMbps} Mbps";
            KpiBandText.Text = $"{ctx.Band} · Kênh {(ctx.Channel > 0 ? ctx.Channel.ToString() : "?")} · {ctx.RadioType}";
        }
        if (lat is not null)
        {
            KpiLatencyText.Text = lat.Received > 0 ? $"{lat.AvgMs} ms" : "Mất gói";
            KpiJitterText.Text = $"Jitter {lat.JitterMs} ms · Mất {lat.LossRate:P0}";
        }
        if (sec is not null)
        {
            KpiSecurityText.Text = $"{sec.PassedCount}/{sec.TotalCount}";
            KpiThreatText.Text = hasThreat ? "CẢNH BÁO TẤN CÔNG!" : "ARP & Evil Twin an toàn";
            KpiThreatText.Foreground = new SolidColorBrush(hasThreat ? Color.FromRgb(220, 38, 38) : Color.FromRgb(13, 148, 136));
        }
    }

    void RenderChannelChart(List<BssidChannelInfo> bssids, string band, int currentChannel, int recommendedChannel, string? connectedSsid)
    {
        ChannelChartCanvas.Children.Clear();
        double w = ChannelChartCanvas.ActualWidth > 40 ? ChannelChartCanvas.ActualWidth : 380;
        double h = ChannelChartCanvas.Height - 18;
        var onBand = bssids.Where(b => b.Band == band).Take(16).ToList();
        ChannelChartTitle.Text = $"Phổ kênh {band} · Hiện tại: Ch {currentChannel} · Gợi ý tối ưu: Ch {recommendedChannel}";
        int minCh = band == "2.4 GHz" ? 1 : 36;
        int maxCh = band == "2.4 GHz" ? 13 : 165;
        double MapX(int ch) => 16 + ((double)(Math.Clamp(ch, minCh, maxCh) - minCh) / Math.Max(1, maxCh - minCh)) * (w - 32);

        ChannelChartCanvas.Children.Add(new Line { X1 = 10, Y1 = h, X2 = w - 10, Y2 = h, Stroke = new SolidColorBrush(Color.FromRgb(148, 163, 184)), StrokeThickness = 1 });
        if (recommendedChannel > 0)
        {
            double rx = MapX(recommendedChannel);
            ChannelChartCanvas.Children.Add(new Line { X1 = rx, Y1 = 6, X2 = rx, Y2 = h, Stroke = new SolidColorBrush(Color.FromRgb(16, 185, 129)), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 3, 3 } });
        }
        foreach (var ap in onBand)
        {
            bool isSelf = !string.IsNullOrEmpty(connectedSsid) && string.Equals(ap.Ssid, connectedSsid, StringComparison.Ordinal);
            double cx = MapX(ap.Channel);
            double halfW = band == "2.4 GHz" ? Math.Max(22, (w - 32) / 6.0) : 16;
            double peakY = Math.Max(8, h - (ap.SignalPercent / 100.0) * (h - 12));
            var fig = new PathFigure { StartPoint = new Point(cx - halfW, h) };
            fig.Segments.Add(new QuadraticBezierSegment(new Point(cx, peakY - (h - peakY) * 0.55), new Point(cx + halfW, h), true));
            var geo = new PathGeometry(); geo.Figures.Add(fig);
            var strokeColor = isSelf ? Color.FromRgb(13, 148, 136) : Color.FromRgb(234, 88, 12);
            var fillColor = isSelf ? Color.FromArgb(65, 13, 148, 136) : Color.FromArgb(28, 234, 88, 12);
            ChannelChartCanvas.Children.Add(new System.Windows.Shapes.Path { Data = geo, Stroke = new SolidColorBrush(strokeColor), StrokeThickness = isSelf ? 2.2 : 1.2, Fill = new SolidColorBrush(fillColor) });
        }
        int[] ticks = band == "2.4 GHz" ? new[] { 1, 6, 11 } : new[] { 36, 48, 149, 161 };
        foreach (int t in ticks)
        {
            var lbl = new TextBlock { Text = t.ToString(), FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)) };
            Canvas.SetLeft(lbl, MapX(t) - 8); Canvas.SetTop(lbl, h + 2);
            ChannelChartCanvas.Children.Add(lbl);
        }
    }

    void RenderLatencyChart(LatencyStats? stats)
    {
        LatencyChartCanvas.Children.Clear();
        if (stats is null || stats.Samples is null || stats.Samples.Count == 0) return;
        double w = LatencyChartCanvas.ActualWidth > 40 ? LatencyChartCanvas.ActualWidth : 380;
        double h = LatencyChartCanvas.Height - 18;
        long maxVal = Math.Max(20, stats.MaxMs);
        LatencyChartTitle.Text = $"Ping Modem · TB {stats.AvgMs} ms · Jitter {stats.JitterMs} ms (Max {stats.MaxMs} ms)";
        LatencyChartCanvas.Children.Add(new Line { X1 = 8, Y1 = h, X2 = w - 8, Y2 = h, Stroke = new SolidColorBrush(Color.FromRgb(148, 163, 184)), StrokeThickness = 1 });
        var poly = new Polyline { Stroke = new SolidColorBrush(stats.JitterMs >= 15 ? Color.FromRgb(217, 119, 6) : Color.FromRgb(13, 148, 136)), StrokeThickness = 2 };
        int n = stats.Samples.Count;
        for (int i = 0; i < n; i++)
        {
            double x = 12 + (n > 1 ? (double)i / (n - 1) * (w - 24) : 0);
            double y = Math.Max(6, h - ((double)stats.Samples[i] / maxVal) * (h - 10));
            poly.Points.Add(new Point(x, y));
        }
        LatencyChartCanvas.Children.Add(poly);
        var lblMin = new TextBlock { Text = $"Min {stats.MinMs}ms", FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)) };
        Canvas.SetLeft(lblMin, 8); Canvas.SetTop(lblMin, h + 2);
        LatencyChartCanvas.Children.Add(lblMin);
        var lblMax = new TextBlock { Text = $"Max {stats.MaxMs}ms", FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)) };
        Canvas.SetLeft(lblMax, Math.Max(80, w - 65)); Canvas.SetTop(lblMax, h + 2);
        LatencyChartCanvas.Children.Add(lblMax);
    }

    async void Diagnose_Click(object sender, RoutedEventArgs e)
    {
        if (!DiagnoseButton.IsEnabled) return;
        try
        {
            DiagnoseButton.IsEnabled = false;
            SetStatus("Đang quét phổ kênh RF, đo Jitter RFC 3550 và phân tách lỗi Dual-Hop…");
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            lastContext = ctx;
            if (ctx is null)
            {
                DiagSummary.Text = "Chưa thấy adapter Wi-Fi đang kết nối.";
                DiagFindings.Text = "Hãy bật Wi-Fi và kết nối mạng trước khi chạy chẩn đoán.";
                SetStatus("Chưa kết nối Wi-Fi.");
                return;
            }
            var bssids = await WifiAdvisor.ScanBssidsAsync();
            var chRec = ctx.Channel > 0 ? WifiAdvisorLogic.RecommendChannel(bssids, ctx.Band, ctx.Channel, ctx.ConnectedSsid) : null;
            var latency = ctx.GatewayIp is not null ? await WifiAdvisor.MeasureGatewayLatencyAsync(ctx.GatewayIp, 20) : null;
            LatencyStats? internetLatency = DualHopCheck.IsChecked == true ? await WifiAdvisor.MeasureGatewayLatencyAsync("1.1.1.1", 10) : null;
            var diag = WifiAdvisorLogic.BuildRootCauseDiagnosis(ctx.ConnectedSsid, ctx.SignalPercent, ctx.Band, ctx.Channel, ctx.LinkMbps, latency, chRec);

            var findings = new List<string>(diag.Findings);
            if (internetLatency is not null) findings.Add("Dual-Hop: " + WifiAdvisorLogic.AnalyzeDualHop(latency, internetLatency));
            lastFindings = findings;

            DiagSummary.Text = $"{diag.Headline} · {ctx.Band} (Kênh {(ctx.Channel > 0 ? ctx.Channel.ToString() : "?")}) · Sóng {ctx.SignalPercent}% · {ctx.LinkMbps} Mbps";
            DiagFindings.Text = string.Join("\n", findings.Select(f => "• " + f));
            RouterChecklistText.Text = string.Join("\n", diag.RouterChecklist);
            UpdateKpiCards(ctx, latency, null, false);
            if (chRec is not null) RenderChannelChart(bssids, ctx.Band, ctx.Channel, chRec.RecommendedChannel, ctx.ConnectedSsid);
            RenderLatencyChart(latency);
            SetStatus("Chẩn đoán RF & Jitter RFC 3550 hoàn tất (chỉ đọc).");
        }
        catch (Exception ex) { SetStatus($"Lỗi chẩn đoán: {ex.Message}"); }
        finally { DiagnoseButton.IsEnabled = true; }
    }

    async void DnsRace_Click(object sender, RoutedEventArgs e)
    {
        if (!DnsRaceButton.IsEnabled) return;
        try
        {
            DnsRaceButton.IsEnabled = false;
            DnsRaceText.Text = "Đang đo song song Cloudflare, Google, Quad9, OpenDNS…";
            var ranked = await WifiAdvisor.RaceDnsProvidersAsync();
            fastestDns = ranked.FirstOrDefault(r => r.Reachable);
            DnsRaceText.Text = string.Join("\n", ranked.Select((r, i) =>
                r.Reachable
                    ? $"{i + 1}. {r.Provider} ({r.PrimaryIp}): P50 {r.P50Ms:0.#} ms · P95 {r.P95Ms:0.#} ms{(i == 0 ? " ← Nhanh nhất" : "")}"
                    : $"{i + 1}. {r.Provider} ({r.PrimaryIp}): Không phản hồi"));
            SetStatus(fastestDns is not null
                ? $"DNS nhanh nhất: {fastestDns.Provider} ({fastestDns.PrimaryIp}, P50 {fastestDns.P50Ms:0.#} ms)."
                : "Không đo được máy chủ DNS.");
        }
        catch (Exception ex) { DnsRaceText.Text = $"Lỗi đo DNS: {ex.Message}"; }
        finally { DnsRaceButton.IsEnabled = true; }
    }

    async void AuditSecurity_Click(object sender, RoutedEventArgs e) => await RunSecurityAuditAsync();
    async Task RunSecurityAuditAsync()
    {
        if (!AuditSecurityButton.IsEnabled) return;
        try
        {
            AuditSecurityButton.IsEnabled = false;
            SetStatus("Đang kiểm tra 5 tiêu chí bảo mật, bảng ARP và Evil Twin…");
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            lastContext = ctx;
            var report = await WifiAdvisor.AuditPublicWifiSecurityAsync(ctx);
            var (arpAlert, evilAlert) = await WifiAdvisor.RunPublicThreatScanAsync(ctx);
            bool anyThreat = arpAlert.HasThreat || evilAlert.HasThreat;
            SecurityScoreText.Text = report.Summary;
            ThreatStatusText.Text = $"• {arpAlert.Title}: {arpAlert.Detail}\n• {evilAlert.Title}: {evilAlert.Detail}";
            ThreatStatusText.Foreground = new SolidColorBrush(anyThreat ? Color.FromRgb(220, 38, 38) : Color.FromRgb(13, 148, 136));
            SecurityDetailsText.Text = string.Join("\n", report.Items.Select(i => $"{(i.Passed ? "[Đạt]" : "[Cần bật]")} {i.Name}: {i.Detail}"));
            UpdateKpiCards(ctx, null, report, anyThreat);
            SetStatus(anyThreat ? "CẢNH BÁO: Phát hiện dấu hiệu bất thường trên mạng Wi-Fi!" : "Hoàn tất kiểm tra bảo mật & mối đe dọa.");
        }
        catch (Exception ex) { SetStatus($"Lỗi kiểm tra bảo mật: {ex.Message}"); }
        finally { AuditSecurityButton.IsEnabled = true; }
    }

    async void Boost_Click(object sender, RoutedEventArgs e)
    {
        if (!BoostButton.IsEnabled) return;
        var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
        if (ctx is null) { SetStatus("Chưa thấy Wi-Fi đang kết nối để tối ưu."); return; }
        bool useDns = BoostUseDns.IsChecked == true;
        string dnsLabel = fastestDns is not null ? $"{fastestDns.Provider} ({fastestDns.PrimaryIp} / {fastestDns.SecondaryIp})" : "Cloudflare (1.1.1.1 / 1.0.0.1)";
        string confirm = "Áp dụng tối ưu tốc độ trên máy tính (cần xác nhận quyền quản trị UAC):\n"
            + "• Tắt tiết kiệm điện card Wi-Fi (hiệu năng tối đa)\n"
            + "• Bật TCP Auto-Tuning (normal) & RSS\n"
            + (useDns ? $"• Đặt DNS {dnsLabel} + mã hóa DoH\n" : "")
            + "• Xóa bộ nhớ đệm DNS (flushdns)\n\nBạn có đồng ý không?";
        if (MessageBox.Show(confirm, "Xác nhận tăng tốc Wi-Fi", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            BoostButton.IsEnabled = false;
            SetStatus("Đang áp dụng tối ưu tốc độ Wi-Fi…");
            var (ok, msg) = await WifiAdvisor.ApplySpeedBoostAsync(ctx.InterfaceAlias, useDns && fastestDns is null);
            if (ok && useDns && fastestDns is not null)
            {
                var (_, dnsMsg) = await WifiAdvisor.ApplyCustomDnsAsync(ctx.InterfaceAlias, fastestDns);
                msg = dnsMsg + " (kèm hiệu năng card Wi-Fi & TCP/RSS).";
            }
            SetStatus(msg);
            LinkInfo_Load();
        }
        finally { BoostButton.IsEnabled = true; }
    }

    async void Shield_Click(object sender, RoutedEventArgs e)
    {
        if (!ShieldButton.IsEnabled) return;
        var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
        if (ctx is null) { SetStatus("Chưa thấy Wi-Fi đang kết nối."); return; }
        string confirm = "Bật Lá chắn Wi-Fi công cộng (cần xác nhận UAC):\n"
            + "• Chuyển hồ sơ mạng sang Public\n"
            + "• Bật Windows Firewall (Public) chặn kết nối đến\n"
            + "• Tắt File & Printer Sharing + Network Discovery\n"
            + "• Bật DNS mã hóa Cloudflare 1.1.1.1 + DoH\n\nBạn có đồng ý không?";
        if (MessageBox.Show(confirm, "Xác nhận Lá chắn Wi-Fi công cộng", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            ShieldButton.IsEnabled = false;
            SetStatus("Đang bật Lá chắn Wi-Fi công cộng…");
            var (ok, msg) = await WifiAdvisor.EnablePublicWifiShieldAsync(ctx.InterfaceAlias);
            SetStatus(msg);
            if (ok) await RunSecurityAuditAsync();
        }
        finally { ShieldButton.IsEnabled = true; }
    }

    async void RestoreHome_Click(object sender, RoutedEventArgs e)
    {
        if (!RestoreHomeButton.IsEnabled) return;
        var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
        if (ctx is null) { SetStatus("Chưa thấy Wi-Fi đang kết nối."); return; }
        if (MessageBox.Show("Khôi phục chế độ mạng nhà (Hồ sơ Private + DNS tự động DHCP)?", "Khôi phục mạng nhà", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            RestoreHomeButton.IsEnabled = false;
            var (ok, msg) = await WifiAdvisor.RestoreHomeDefaultsAsync(ctx.InterfaceAlias);
            SetStatus(msg);
            if (ok) await RunSecurityAuditAsync();
        }
        finally { RestoreHomeButton.IsEnabled = true; }
    }

    void AutoHealStart_Click(object sender, RoutedEventArgs e)
    {
        autoHealer.Start(AutoHealStrongest.IsChecked == true, msg => Dispatcher.Invoke(() => { AutoHealStatus.Text = msg; SetStatus(msg); }));
        AutoHealStartButton.IsEnabled = false; AutoHealStopButton.IsEnabled = true; AutoHealStrongest.IsEnabled = false;
    }

    void AutoHealStop_Click(object sender, RoutedEventArgs e)
    {
        autoHealer.Stop();
        AutoHealStartButton.IsEnabled = true; AutoHealStopButton.IsEnabled = false; AutoHealStrongest.IsEnabled = true;
        AutoHealStatus.Text = "Đã tắt giám sát Auto-Heal.";
        SetStatus("Đã dừng Auto-Heal.");
    }

    async void HealNow_Click(object sender, RoutedEventArgs e)
    {
        if (!HealNowButton.IsEnabled) return;
        try
        {
            HealNowButton.IsEnabled = false;
            AutoHealStatus.Text = "Đang làm mới kết nối Wi-Fi ưu tiên…";
            var (_, msg) = await WifiAdvisor.HealConnectionOnceAsync(AutoHealStrongest.IsChecked == true, forceReconnect: true);
            AutoHealStatus.Text = msg; SetStatus(msg);
            await Task.Delay(1500);
            Scan(); LinkInfo_Load();
        }
        catch (Exception ex) { AutoHealStatus.Text = $"Lỗi khắc phục: {ex.Message}"; }
        finally { HealNowButton.IsEnabled = true; }
    }

    void BluetoothReceiver_Status(string message) => Dispatcher.Invoke(() => { ReceiveStatus.Text = message; SetStatus(message); });

    async void ReceiveStart_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            BluetoothReceiver.AllowProfileUpdate = ReverseUpdate.IsChecked == true;
            BluetoothReceiver.StatusChanged -= BluetoothReceiver_Status;
            BluetoothReceiver.StatusChanged += BluetoothReceiver_Status;
            await BluetoothReceiver.StartAsync();
        }
        catch { ReceiveStatus.Text = "Không mở được dịch vụ nhận Bluetooth."; return; }
        ReceiveStart.IsEnabled = false; ReceiveStop.IsEnabled = true;
        ReceiveStatus.Text = BluetoothReceiver.LastStatus;
        SetStatus(BluetoothReceiver.LastStatus);
    }

    void ReceiveStop_Click(object sender, RoutedEventArgs e)
    {
        BluetoothReceiver.Stop();
        BluetoothReceiver.StatusChanged -= BluetoothReceiver_Status;
        ReceiveStart.IsEnabled = true; ReceiveStop.IsEnabled = false;
        ReceiveStatus.Text = BluetoothReceiver.LastStatus;
        SetStatus(BluetoothReceiver.LastStatus);
    }

    async void Connect_Click(object sender, RoutedEventArgs e) => await Transfer(true);
    async void Send_Click(object sender, RoutedEventArgs e) => await Transfer(false);

    async Task Transfer(bool connectWindows)
    {
        if (busy) return;
        if (Devices.SelectedItem is not DeviceInformation device) { SetStatus("Hãy chọn điện thoại đã ghép nối."); return; }
        if (Consent.IsChecked != true) { SetStatus("Hãy xác nhận quyền sử dụng và chia sẻ mạng."); return; }
        string ssid = Ssid.Text, pass = Secret.Password;
        byte[]? frame = null;
        try
        {
            frame = Protocol.Encode(ssid, pass);
            busy = true; ConnectButton.IsEnabled = SendButton.IsEnabled = QrButton.IsEnabled = false; Progress.Visibility = Visibility.Visible;
            if (connectWindows)
            {
                SetStatus("Đang kết nối Windows với Wi-Fi…");
                using var wlanTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                await NativeWifi.ConnectAsync(ssid, pass, ReplaceProfile.IsChecked == true, wlanTimeout.Token);
            }
            SetStatus("Đang gửi cấu hình sang điện thoại qua Bluetooth bảo mật…");
            using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(50));
            byte result = await BluetoothTransport.SendAsync(device, frame, ct.Token);
            SetStatus(result switch
            {
                0 => "Điện thoại đã nhận và Android đã chấp nhận đề xuất Wi-Fi.",
                1 => "Điện thoại từ chối cấu hình. Kiểm tra máy tính được phép nhận và thông tin WPA2.",
                2 => "Android chưa cho phép ứng dụng đề xuất Wi-Fi.",
                _ => "Điện thoại chưa thêm được đề xuất Wi-Fi."
            });
        }
        catch (OperationCanceledException) { SetStatus("Hết thời gian kết nối Bluetooth."); }
        catch (Exception ex) when (ex is ArgumentException or TimeoutException or InvalidOperationException) { SetStatus(ex.Message); }
        catch { SetStatus("Không hoàn thành đồng bộ Bluetooth."); }
        finally
        {
            if (frame is not null) CryptographicOperations.ZeroMemory(frame);
            Secret.Clear(); pass = string.Empty; Consent.IsChecked = false;
            busy = false; ConnectButton.IsEnabled = SendButton.IsEnabled = QrButton.IsEnabled = true; Progress.Visibility = Visibility.Collapsed;
        }
    }
}
