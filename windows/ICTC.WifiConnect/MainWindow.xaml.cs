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
    bool suppressSyncToggle;
    readonly WifiAutoHealer autoHealer = new();
    readonly WifiDefenseGuard defenseGuard = new();
    readonly AppUpdater appUpdater = new();
    readonly ObservableCollection<RoomMeasurement> roomMeasurements = new();
    readonly List<HeatmapPin> heatmapPins = new();
    readonly List<long> livePingHistory = new();
    List<LanDevice> lastLanDevices = new();
    List<string> lastFindings = new();
    ActiveWifiContext? lastContext;
    DnsRaceResult? fastestDns;
    DispatcherTimer? liveTimer;
    DispatcherTimer? streamTimer;
    bool liveTickBusy;
    bool streamTickBusy;
    long prevRxBytes;
    long prevTxBytes;
    DateTime prevThroughputUtc = DateTime.MinValue;

    public MainWindow()
    {
        InitializeComponent();
        RoomList.ItemsSource = roomMeasurements;
        GreetingTitle.Text = $"Xin chào, {Environment.UserName}!";
        Loaded += async (_, _) =>
        {
            await RefreshAsync();
            await ScanAsync();
            await ProfilesAsync();
            LinkInfo_Load();
            LoadLicenseState();
            await RefreshKpiSnapshotAsync();
            await CheckNetworkContextAsync(quiet: true);
            // Silent background update check 3.5 seconds after startup
            _ = Task.Run(async () =>
            {
                await Task.Delay(3500);
                await appUpdater.CheckForUpdatesAsync(HandleUpdateStatus, silentIfUpToDate: true);
            });
        };
        Closing += (_, _) =>
        {
            liveTimer?.Stop();
            streamTimer?.Stop();
            autoHealer.Stop();
            defenseGuard.Stop();
            BluetoothReceiver.Stop();
        };
    }

    // Custom frameless window controls
    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();

    async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        await appUpdater.CheckForUpdatesAsync(HandleUpdateStatus, silentIfUpToDate: false);
    }

    async void UpdateAction_Click(object sender, RoutedEventArgs e)
    {
        if (appUpdater.DownloadedInstallerPath is not null)
        {
            if (appUpdater.LaunchSilentInstallerAndExit())
                Application.Current.Shutdown();
            return;
        }
        await appUpdater.DownloadAndVerifyAsync(HandleUpdateStatus);
    }

    void DismissUpdateBanner_Click(object sender, RoutedEventArgs e) => UpdateBanner.Visibility = Visibility.Collapsed;

    void HandleUpdateStatus(UpdateStatusEvent ev)
    {
        Dispatcher.Invoke(() =>
        {
            if (ev.State == UpdateState.Idle) return;
            SetStatus(ev.Message);
            switch (ev.State)
            {
                case UpdateState.Checking:
                    TopbarUpdateButton.IsEnabled = false;
                    TopbarUpdateButton.Content = "Đang kiểm tra…";
                    break;
                case UpdateState.Available:
                    TopbarUpdateButton.IsEnabled = true;
                    TopbarUpdateButton.Content = $"Cập nhật v{ev.Manifest?.Version}";
                    UpdateBanner.Visibility = Visibility.Visible;
                    UpdateBannerText.Text = ev.Message;
                    UpdateProgressBar.Visibility = Visibility.Collapsed;
                    UpdateActionButton.IsEnabled = true;
                    UpdateActionButton.Content = $"Tải v{ev.Manifest?.Version}";
                    break;
                case UpdateState.Downloading:
                    UpdateBanner.Visibility = Visibility.Visible;
                    UpdateBannerText.Text = ev.Message;
                    UpdateProgressBar.Visibility = Visibility.Visible;
                    UpdateProgressBar.Value = ev.ProgressPercent;
                    UpdateActionButton.IsEnabled = false;
                    UpdateActionButton.Content = $"Đang tải {ev.ProgressPercent}%";
                    break;
                case UpdateState.Downloaded:
                    TopbarUpdateButton.IsEnabled = true;
                    TopbarUpdateButton.Content = $"Cài v{ev.Manifest?.Version}";
                    UpdateBanner.Visibility = Visibility.Visible;
                    UpdateBannerText.Text = ev.Message;
                    UpdateProgressBar.Visibility = Visibility.Visible;
                    UpdateProgressBar.Value = 100;
                    UpdateActionButton.IsEnabled = true;
                    UpdateActionButton.Content = $"Khởi động lại & Cài v{ev.Manifest?.Version}";
                    break;
                case UpdateState.NotAvailable:
                case UpdateState.Error:
                    TopbarUpdateButton.IsEnabled = true;
                    TopbarUpdateButton.Content = "↻ Cập nhật";
                    if (ev.State == UpdateState.Error)
                    {
                        UpdateBanner.Visibility = Visibility.Visible;
                        UpdateBannerText.Text = ev.Message;
                        UpdateProgressBar.Visibility = Visibility.Collapsed;
                        UpdateActionButton.IsEnabled = true;
                        UpdateActionButton.Content = "Thử lại";
                    }
                    break;
            }
        });
    }

    // Home KPI & quick navigation clicks
    void KpiSaved_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => MainTabs.SelectedIndex = 1;
    void KpiDevices_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => MainTabs.SelectedIndex = 4;
    void KpiSpeed_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => MainTabs.SelectedIndex = 3;
    void KpiSecurity_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => MainTabs.SelectedIndex = 4;
    void GoManageTab_Click(object sender, RoutedEventArgs e) => MainTabs.SelectedIndex = 1;

    void UpdateBottomBar(string? transientMessage = null)
    {
        string ssid = lastContext?.ConnectedSsid ?? "Chưa kết nối";
        string speed = lastContext is not null ? $"{lastContext.LinkMbps} Mbps" : "—";
        string sec = lastContext?.Security ?? "—";
        string heal = autoHealer.IsRunning ? "Bật" : "Tắt";
        string core = $"Kết nối: {ssid}  |  Tốc độ: {speed}  |  Bảo mật: {sec}  |  Auto-Heal: {heal}";
        BottomSummaryText.Text = string.IsNullOrWhiteSpace(transientMessage) ? core : $"{core}  ·  {transientMessage}";
    }

    void SetStatus(string message) => UpdateBottomBar(message);

    async Task RefreshKpiSnapshotAsync()
    {
        try
        {
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            lastContext = ctx;
            UpdateKpiCards(ctx, null, null, false);
            UpdateBottomBar();
        }
        catch { }
    }

    async void HomeQuickConnect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string ssid || string.IsNullOrWhiteSpace(ssid)) return;
        try
        {
            var saved = NativeWifi.Profiles();
            if (saved.Any(p => string.Equals(p.Name, ssid, StringComparison.Ordinal)))
            {
                NativeWifi.ConnectExistingProfile(ssid);
                SetStatus($"Đang kết nối tới mạng đã lưu \"{ssid}\"…");
                await Task.Delay(1800);
                Scan();
                await RefreshKpiSnapshotAsync();
            }
            else
            {
                Ssid.Text = ssid;
                MainTabs.SelectedIndex = 2;
                SetStatus($"Đã điền \"{ssid}\" — nhập mật khẩu WPA2 để kết nối.");
            }
        }
        catch (Exception ex) { SetStatus(ex.Message); }
    }

    async void HomePriorityToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb || cb.Tag is not string name || !IsLoaded) return;
        bool autoOn = cb.IsChecked == true;
        var (_, msg) = await WifiAdvisor.SetProfileAutoConnectAsync(name, autoOn);
        SetStatus(msg);
    }

    async void BottomSyncToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (suppressSyncToggle || !IsLoaded) return;
        if (BottomSyncToggle.IsChecked == true)
        {
            await StartBluetoothReceiverAsync();
        }
        else
        {
            StopBluetoothReceiver();
        }
    }

    void LiveToggle_Click(object sender, RoutedEventArgs e)
    {
        if (liveTimer is not null && liveTimer.IsEnabled)
        {
            liveTimer.Stop();
            LiveToggleButton.Content = "Bật Live (2s)";
            SetStatus("Đã tắt theo dõi trực tiếp.");
            return;
        }
        livePingHistory.Clear();
        liveTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        liveTimer.Tick -= LiveTimer_Tick;
        liveTimer.Tick += LiveTimer_Tick;
        liveTimer.Start();
        LiveToggleButton.Content = "Dừng Live";
        SetStatus("Đang theo dõi sóng & Ping mỗi 2 giây…");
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
            UpdateBottomBar();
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
            SetStatus($"Đang đo sóng tại \"{room}\"…");
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            if (ctx is null) { SetStatus("Chưa kết nối Wi-Fi để ghi điểm đo."); return; }
            var lat = ctx.GatewayIp is not null ? await WifiAdvisor.MeasureGatewayLatencyAsync(ctx.GatewayIp, 5) : null;
            int pingMs = lat?.AvgMs ?? 0;
            double jitter = lat?.JitterMs ?? 0;
            string rating = WifiAdvisorLogic.RateRoomQuality(ctx.SignalPercent, pingMs, jitter);
            roomMeasurements.Add(new RoomMeasurement(room, ctx.Band, ctx.Channel, ctx.SignalPercent, ctx.LinkMbps, pingMs, jitter, rating));
            SetStatus($"Đã ghi \"{room}\": {ctx.SignalPercent}% · Ping {pingMs} ms ({rating}).");
        }
        catch (Exception ex) { SetStatus($"Lỗi ghi điểm đo: {ex.Message}"); }
        finally { RecordRoomButton.IsEnabled = true; }
    }

    void ClearRooms_Click(object sender, RoutedEventArgs e)
    {
        roomMeasurements.Clear();
        heatmapPins.Clear();
        HeatmapOverlayImage.Source = null;
        HeatmapPinsCanvas.Children.Clear();
        HeatmapHintText.Visibility = Visibility.Visible;
        SetStatus("Đã xóa bản đồ đo sóng 2D.");
    }

    void HeatmapLoadFloorplan_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new OpenFileDialog { Filter = "Ảnh sơ đồ mặt bằng (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg", Title = "Chọn ảnh sơ đồ mặt bằng nhà / văn phòng" };
            if (dlg.ShowDialog() != true) return;
            var img = new BitmapImage(new Uri(dlg.FileName));
            FloorplanImage.Source = img;
            HeatmapHintText.Visibility = Visibility.Collapsed;
            SetStatus($"Đã nạp mặt bằng {System.IO.Path.GetFileName(dlg.FileName)} — nhấp chuột lên từng phòng để đo sóng.");
        }
        catch (Exception ex) { SetStatus($"Không mở được ảnh mặt bằng: {ex.Message}"); }
    }

    async void HeatmapCanvas_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(HeatmapContainer);
        double w = Math.Max(1, HeatmapContainer.ActualWidth);
        double h = Math.Max(1, HeatmapContainer.ActualHeight);
        double nx = Math.Clamp(pos.X / w, 0.02, 0.98);
        double ny = Math.Clamp(pos.Y / h, 0.02, 0.98);
        string room = string.IsNullOrWhiteSpace(RoomNameInput.Text) ? $"Điểm #{heatmapPins.Count + 1}" : RoomNameInput.Text.Trim();
        try
        {
            SetStatus($"Đang đo sóng tại \"{room}\"…");
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            if (ctx is null) { SetStatus("Chưa kết nối Wi-Fi để chấm điểm đo."); return; }
            var lat = ctx.GatewayIp is not null ? await WifiAdvisor.MeasureGatewayLatencyAsync(ctx.GatewayIp, 3) : null;
            int pingMs = lat?.AvgMs ?? 0;
            double jitter = lat?.JitterMs ?? 0;
            string rating = WifiAdvisorLogic.RateRoomQuality(ctx.SignalPercent, pingMs, jitter);

            heatmapPins.Add(new HeatmapPin(room, nx, ny, ctx.SignalPercent, pingMs, ctx.Band, ctx.Channel));
            roomMeasurements.Add(new RoomMeasurement(room, ctx.Band, ctx.Channel, ctx.SignalPercent, ctx.LinkMbps, pingMs, jitter, rating));
            RenderHeatmap2D();
            SetStatus($"Đã chấm điểm \"{room}\" ({ctx.SignalPercent}%, Ping {pingMs} ms) lên bản đồ nhiệt 2D.");
        }
        catch (Exception ex) { SetStatus($"Lỗi chấm điểm 2D: {ex.Message}"); }
    }

    void RenderHeatmap2D()
    {
        if (heatmapPins.Count == 0) return;
        HeatmapHintText.Visibility = Visibility.Collapsed;
        const int gw = 84, gh = 48;
        byte[] pixels = new byte[gw * gh * 4];
        for (int y = 0; y < gh; y++)
        {
            double ny = (double)y / (gh - 1);
            for (int x = 0; x < gw; x++)
            {
                double nx = (double)x / (gw - 1);
                double sig = WifiCommercialLogic.InterpolateSignalIdw(heatmapPins, nx, ny);
                var (a, r, g, b) = WifiCommercialLogic.SignalToHeatmapRgba(sig);
                int idx = (y * gw + x) * 4;
                pixels[idx] = b; pixels[idx + 1] = g; pixels[idx + 2] = r; pixels[idx + 3] = a; // BGRA32
            }
        }
        var wb = new WriteableBitmap(gw, gh, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, gw, gh), pixels, gw * 4, 0);
        HeatmapOverlayImage.Source = wb;

        HeatmapPinsCanvas.Children.Clear();
        double cw = HeatmapContainer.ActualWidth > 20 ? HeatmapContainer.ActualWidth : 340;
        double ch = HeatmapContainer.ActualHeight > 20 ? HeatmapContainer.ActualHeight : 165;
        foreach (var p in heatmapPins)
        {
            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(220, 6, 20, 42)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(5, 2, 5, 2),
                Child = new TextBlock { Text = $"{p.Label} {p.SignalPercent}%", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Brushes.White }
            };
            Canvas.SetLeft(badge, Math.Clamp(p.NormX * cw - 34, 4, cw - 90));
            Canvas.SetTop(badge, Math.Clamp(p.NormY * ch - 10, 4, ch - 24));
            HeatmapPinsCanvas.Children.Add(badge);
        }
    }

    void HeatmapExportPng_Click(object sender, RoutedEventArgs e)
    {
        if (heatmapPins.Count == 0) { SetStatus("Hãy chấm ít nhất 1 điểm đo trước khi xuất ảnh PNG."); return; }
        try
        {
            var dlg = new SaveFileDialog { Filter = "PNG Image (*.png)|*.png", FileName = $"ICTC-WiFi-Heatmap-{DateTime.Now:yyyyMMdd-HHmm}.png", Title = "Xuất ảnh Bản đồ nhiệt Wi-Fi 2D" };
            if (dlg.ShowDialog() != true) return;
            int w = Math.Max(320, (int)HeatmapContainer.ActualWidth);
            int h = Math.Max(160, (int)HeatmapContainer.ActualHeight);
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(HeatmapContainer);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(dlg.FileName);
            enc.Save(fs);
            SetStatus($"Đã xuất ảnh bản đồ nhiệt 2D tới {System.IO.Path.GetFileName(dlg.FileName)}.");
        }
        catch (Exception ex) { SetStatus($"Không xuất được PNG: {ex.Message}"); }
    }

    async void TrustCurrentNetwork_Click(object sender, RoutedEventArgs e)
    {
        var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
        if (ctx is null || string.IsNullOrEmpty(ctx.ConnectedSsid)) { SetStatus("Chưa kết nối Wi-Fi để lưu mạng tin cậy."); return; }
        string? gwMac = await WifiAdvisor.GetGatewayMacAsync(ctx.GatewayIp);
        WifiAdvisor.SaveTrustedNetwork(new TrustedNetworkFingerprint(ctx.ConnectedSsid, gwMac, "Nhà / Cơ quan"));
        await CheckNetworkContextAsync(quiet: false);
    }

    async void CheckContext_Click(object sender, RoutedEventArgs e) => await CheckNetworkContextAsync(quiet: false);

    async Task CheckNetworkContextAsync(bool quiet)
    {
        try
        {
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            string? gwMac = await WifiAdvisor.GetGatewayMacAsync(ctx?.GatewayIp);
            var decision = WifiCommercialLogic.ClassifyNetworkContext(ctx?.ConnectedSsid, gwMac, WifiAdvisor.LoadTrustedNetworks());
            ContextStatusText.Text = $"{decision.Title} — {decision.Advice}";
            ContextStatusText.Foreground = new SolidColorBrush(decision.ZoneType switch
            {
                "Trusted" => Color.FromRgb(52, 211, 153),
                "Suspect" => Color.FromRgb(248, 113, 113),
                "Public" => Color.FromRgb(251, 191, 36),
                _ => Color.FromRgb(147, 178, 212)
            });
            if (!quiet || decision.ZoneType == "Suspect") SetStatus(decision.Title);
        }
        catch { }
    }

    void LoadLicenseState()
    {
        string saved = WifiAdvisor.LoadSavedLicenseKey();
        if (!string.IsNullOrEmpty(saved)) LicenseKeyInput.Text = saved;
        var info = WifiCommercialLogic.VerifyLicenseKey(saved, WifiAdvisor.OfficialLicensePublicKeySpki);
        LicenseStatusText.Text = info.IsValid ? $"✓ {info.Message}" : info.Message;
        LicenseStatusText.Foreground = new SolidColorBrush(info.IsValid ? Color.FromRgb(52, 211, 153) : Color.FromRgb(56, 189, 248));
    }

    void ActivateLicense_Click(object sender, RoutedEventArgs e)
    {
        string key = LicenseKeyInput.Text.Trim();
        var info = WifiCommercialLogic.VerifyLicenseKey(key, WifiAdvisor.OfficialLicensePublicKeySpki);
        if (info.IsValid) WifiAdvisor.SaveLicenseKey(key);
        LicenseStatusText.Text = info.IsValid ? $"✓ {info.Message}" : $"⚠ {info.Message}";
        LicenseStatusText.Foreground = new SolidColorBrush(info.IsValid ? Color.FromRgb(52, 211, 153) : Color.FromRgb(248, 113, 113));
        SetStatus(info.Message);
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
            SetStatus($"Đã xuất báo cáo tới {System.IO.Path.GetFileName(dlg.FileName)}.");
        }
        catch (Exception ex) { SetStatus($"Không xuất được báo cáo: {ex.Message}"); }
    }

    async void Mtu_Click(object sender, RoutedEventArgs e)
    {
        if (!MtuButton.IsEnabled) return;
        try
        {
            MtuButton.IsEnabled = false;
            MtuResultText.Text = "Đang tìm MTU tối ưu…";
            var res = await WifiAdvisor.FindOptimalMtuAsync();
            MtuResultText.Text = res.OptimalMtu > 0
                ? $"MTU tối ưu: {res.OptimalMtu} byte (payload {res.MaxPayload}) — {res.Advice}"
                : res.Advice;
            SetStatus(res.OptimalMtu > 0 ? $"MTU tối ưu: {res.OptimalMtu} byte." : res.Advice);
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
            LanSummaryText.Text = "Đang quét mạng nội bộ (/24) & nhận diện hãng (OUI)…";
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            lastContext = ctx;
            var rawList = await WifiAdvisor.DiscoverLanDevicesAsync(ctx?.GatewayIp);
            var trusted = WifiAdvisor.LoadTrustedLanMacs();
            var aliases = WifiAdvisor.LoadLanAliases();
            var list = WifiPowerLogic.ApplyLanAliases(WifiDefenseLogic.TagTrustedDevices(rawList, trusted), aliases);
            lastLanDevices = list;
            LanDeviceList.ItemsSource = list;
            HomeKpiDevices.Text = list.Count.ToString();
            int intruders = list.Count(d => d.Role.Contains("THIẾT BỊ LẠ"));
            LanSummaryText.Text = intruders > 0
                ? $"⚠ CẢNH BÁO: Phát hiện {intruders} THIẾT BỊ LẠ trong tổng {list.Count} thiết bị LAN!"
                : $"Phát hiện {list.Count} thiết bị LAN ({(trusted.Count > 0 ? "tất cả đều trong mốc tin cậy" : "bấm Lưu tin cậy để bật cảnh báo máy lạ")}).";
            SetStatus(intruders > 0 ? $"⚠ Radar LAN: phát hiện {intruders} thiết bị lạ!" : $"Radar LAN: {list.Count} thiết bị.");
        }
        catch (Exception ex) { LanSummaryText.Text = $"Lỗi quét LAN: {ex.Message}"; }
        finally { LanScanButton.IsEnabled = true; }
    }

    void SaveTrustedLan_Click(object sender, RoutedEventArgs e)
    {
        if (lastLanDevices.Count == 0) { SetStatus("Hãy bấm Quét LAN trước khi lưu mốc tin cậy."); return; }
        WifiAdvisor.SaveTrustedLanMacs(lastLanDevices.Select(d => d.MacAddress));
        var tagged = WifiPowerLogic.ApplyLanAliases(WifiDefenseLogic.TagTrustedDevices(lastLanDevices, WifiAdvisor.LoadTrustedLanMacs()), WifiAdvisor.LoadLanAliases());
        lastLanDevices = tagged;
        LanDeviceList.ItemsSource = tagged;
        LanSummaryText.Text = $"Đã lưu {tagged.Count} thiết bị làm mốc tin cậy. Lần quét sau sẽ báo ngay nếu có máy lạ!";
        SetStatus($"Đã lưu mốc {tagged.Count} thiết bị LAN tin cậy.");
    }

    void SaveLanAlias_Click(object sender, RoutedEventArgs e)
    {
        if (LanDeviceList.SelectedItem is not LanDevice dev) { SetStatus("Hãy chọn 1 thiết bị trong danh sách LAN trước khi đặt tên."); return; }
        string alias = LanAliasInput.Text.Trim();
        WifiAdvisor.SaveLanAlias(dev.MacAddress, alias);
        lastLanDevices = WifiPowerLogic.ApplyLanAliases(lastLanDevices, WifiAdvisor.LoadLanAliases());
        LanDeviceList.ItemsSource = lastLanDevices;
        LanAliasInput.Clear();
        SetStatus(string.IsNullOrEmpty(alias) ? $"Đã xóa tên gợi nhớ của {dev.IpAddress}." : $"Đã đặt tên \"{alias}\" cho {dev.IpAddress} ({dev.MacAddress}).");
    }

    void SubTabStream_Click(object sender, RoutedEventArgs e)
    {
        SubViewStream.Visibility = Visibility.Visible;
        SubViewFilter.Visibility = Visibility.Collapsed;
        SubTabStreamBtn.Style = (Style)FindResource("PrimaryButton");
        SubTabFilterBtn.Style = (Style)FindResource("GlassButton");
    }

    void SubTabFilter_Click(object sender, RoutedEventArgs e)
    {
        SubViewStream.Visibility = Visibility.Collapsed;
        SubViewFilter.Visibility = Visibility.Visible;
        SubTabFilterBtn.Style = (Style)FindResource("PrimaryButton");
        SubTabStreamBtn.Style = (Style)FindResource("GlassButton");
    }

    void StreamToggle_Click(object sender, RoutedEventArgs e)
    {
        if (streamTimer is not null && streamTimer.IsEnabled)
        {
            streamTimer.Stop();
            StreamToggleBtn.Content = "Bật Stream (2s)";
            SetStatus("Đã dừng Live Connection Stream.");
            return;
        }
        (prevRxBytes, prevTxBytes) = WifiAdvisor.GetWifiByteCounters();
        prevThroughputUtc = DateTime.UtcNow;
        streamTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        streamTimer.Tick -= StreamTimer_Tick;
        streamTimer.Tick += StreamTimer_Tick;
        streamTimer.Start();
        StreamToggleBtn.Content = "Dừng Stream";
        SetStatus("Đang chạy Live Connection Stream & Lưu lượng ↓Rx/↑Tx mỗi 2 giây…");
        _ = RefreshStreamOnceAsync();
    }

    async void StreamOnce_Click(object sender, RoutedEventArgs e) => await RefreshStreamOnceAsync();

    async void StreamTimer_Tick(object? sender, EventArgs e) => await RefreshStreamOnceAsync();

    async Task RefreshStreamOnceAsync()
    {
        if (streamTickBusy) return;
        streamTickBusy = true;
        try
        {
            var now = DateTime.UtcNow;
            var (rx, tx) = WifiAdvisor.GetWifiByteCounters();
            if (prevThroughputUtc != DateTime.MinValue)
            {
                double dt = Math.Max(0.2, (now - prevThroughputUtc).TotalSeconds);
                double rxRate = Math.Max(0, (rx - prevRxBytes) / dt);
                double txRate = Math.Max(0, (tx - prevTxBytes) / dt);
                LiveThroughputText.Text = $"↓ {WifiPowerLogic.FormatBitrate(rxRate)}  ·  ↑ {WifiPowerLogic.FormatBitrate(txRate)}";
            }
            prevRxBytes = rx; prevTxBytes = tx; prevThroughputUtc = now;

            var flows = await WifiAdvisor.GetActiveConnectionFlowsAsync(StreamFilterInput.Text);
            ConnectionFlowList.ItemsSource = flows;
            StreamCountText.Text = $"{flows.Count} luồng đang hoạt động";
        }
        catch { }
        finally { streamTickBusy = false; }
    }

    async void ApplyBlock_Click(object sender, RoutedEventArgs e)
    {
        if (!ApplyBlockBtn.IsEnabled) return;
        var domains = new List<string>();
        foreach (var child in ServiceBlockGrid.Children)
        {
            if (child is CheckBox cb && cb.IsChecked == true && cb.Tag is string key
                && WifiPowerLogic.ServiceDomainPresets.TryGetValue(key, out var list))
                domains.AddRange(list);
        }
        if (!string.IsNullOrWhiteSpace(CustomBlockDomainsInput.Text))
        {
            foreach (string raw in CustomBlockDomainsInput.Text.Split(new[] { ',', ';', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (WifiPowerLogic.IsValidDomain(raw)) domains.Add(raw);
        }
        if (domains.Count == 0) { BlockStatusText.Text = "Hãy tick ít nhất 1 dịch vụ hoặc nhập tên miền hợp lệ."; return; }
        if (MessageBox.Show($"Áp dụng chặn {domains.Distinct().Count()} tên miền vào vùng quản lý ICTC trong file hosts (cần xác nhận UAC)?", "Xác nhận chặn web", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            ApplyBlockBtn.IsEnabled = false;
            var (_, msg) = await WifiAdvisor.ApplyHostsBlocklistAsync(domains);
            BlockStatusText.Text = msg;
            SetStatus(msg);
        }
        finally { ApplyBlockBtn.IsEnabled = true; }
    }

    async void ClearBlock_Click(object sender, RoutedEventArgs e)
    {
        if (!ClearBlockBtn.IsEnabled) return;
        if (MessageBox.Show("Gỡ bỏ toàn bộ danh sách chặn web do ICTC thêm vào (Mở hết)?", "Xác nhận mở hết", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            ClearBlockBtn.IsEnabled = false;
            var (ok, msg) = await WifiAdvisor.ApplyHostsBlocklistAsync(Array.Empty<string>());
            if (ok)
            {
                foreach (var child in ServiceBlockGrid.Children)
                    if (child is CheckBox cb) cb.IsChecked = false;
                CustomBlockDomainsInput.Clear();
            }
            BlockStatusText.Text = msg;
            SetStatus(msg);
        }
        finally { ClearBlockBtn.IsEnabled = true; }
    }

    async void ApplySafeDns_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        var preset = WifiPowerLogic.SafeDnsPresets.FirstOrDefault(p => p.Id == id);
        if (preset is null) return;
        var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
        if (ctx is null) { SafeDnsStatusText.Text = "Chưa thấy Wi-Fi đang kết nối."; return; }
        if (MessageBox.Show($"Áp dụng {preset.Label} ({preset.PrimaryIp} / {preset.SecondaryIp}) + mã hóa DoH?\n\n{preset.Description}", "Xác nhận DNS An toàn", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var (_, msg) = await WifiAdvisor.ApplySafeDnsPresetAsync(ctx.InterfaceAlias, preset);
        SafeDnsStatusText.Text = msg;
        SetStatus(msg);
    }

    void Secret_PasswordChanged(object sender, RoutedEventArgs e)
    {
        var res = WifiDefenseLogic.EvaluatePasswordStrength(Secret.Password);
        PasswordStrengthText.Text = $"{res.Level} (~{res.EntropyBits} bit) — {res.Advice}";
        PasswordStrengthText.Foreground = new SolidColorBrush(res.Score >= 4 ? Color.FromRgb(52, 211, 153) : (res.Score == 3 ? Color.FromRgb(251, 191, 36) : Color.FromRgb(248, 113, 113)));
    }

    async void StealthLockdown_Click(object sender, RoutedEventArgs e)
    {
        if (!StealthButton.IsEnabled) return;
        string confirm = "Kích hoạt Khóa cổng & Chế độ tàng hình (cần xác nhận UAC):\n"
            + "• Bật Windows Firewall trên cả 3 lớp (Domain, Private, Public) với chế độ chặn kết nối đến\n"
            + "• Khóa cứng các cổng dễ bị xâm nhập trên mạng Public: 21, 23, 135, 139, 445 (SMB), 3389 (RDP), 5900 (VNC), 5985\n"
            + "• Bật chế độ tàng hình ICMP (chặn máy lạ quét ping phát hiện máy tính này trên Public)\n\nBạn có đồng ý không?";
        if (MessageBox.Show(confirm, "Xác nhận Khóa cổng & Tàng hình", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            StealthButton.IsEnabled = false;
            SetStatus("Đang kích hoạt Khóa cổng & Tàng hình…");
            var (ok, msg) = await WifiAdvisor.EnableStealthLockdownAsync();
            SetStatus(msg);
            if (ok) await RunSecurityAuditAsync();
        }
        finally { StealthButton.IsEnabled = true; }
    }

    void DefenseStart_Click(object sender, RoutedEventArgs e)
    {
        defenseGuard.Start((msg, isAlert) => Dispatcher.Invoke(() =>
        {
            DefenseLogText.Text = msg;
            DefenseLogText.Foreground = new SolidColorBrush(isAlert ? Color.FromRgb(248, 113, 113) : Color.FromRgb(147, 178, 212));
            if (isAlert)
            {
                HomeKpiSecurity.Text = "⚠ Cảnh báo";
                HomeKpiSecurity.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                SetStatus(msg);
            }
        }));
        DefenseStartButton.IsEnabled = false; DefenseStopButton.IsEnabled = true;
        SetStatus("Đã bật Giám sát phòng thủ nền (20s).");
    }

    void DefenseStop_Click(object sender, RoutedEventArgs e)
    {
        defenseGuard.Stop();
        DefenseStartButton.IsEnabled = true; DefenseStopButton.IsEnabled = false;
        DefenseLogText.Text = "Đã tắt Giám sát phòng thủ nền.";
        SetStatus("Đã tắt Giám sát phòng thủ nền.");
    }

    async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    async Task RefreshAsync()
    {
        if (busy) return;
        try
        {
            var list = await BluetoothTransport.PairedAsync();
            Devices.ItemsSource = list;
            if (lastLanDevices.Count == 0) HomeKpiDevices.Text = list.Count.ToString();
        }
        catch { }
    }

    void Bluetooth_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); }
        catch { SetStatus("Mở Settings → Bluetooth & devices thủ công."); }
    }

    async void Scan_Click(object sender, RoutedEventArgs e) => await ScanAsync();
    async void Profiles_Click(object sender, RoutedEventArgs e) => await ProfilesAsync();

    void Scan() => _ = ScanAsync();
    void Profiles() => _ = ProfilesAsync();

    async Task ScanAsync()
    {
        try
        {
            var list = await Task.Run(() => NativeWifi.Scan());
            HomeNetworks.ItemsSource = list;
            SetStatus(list.Count > 0 ? $"Đã quét thấy {list.Count} mạng Wi-Fi." : "Không thấy mạng Wi-Fi nào.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetStatus(ex.Message);
        }
    }

    async Task ProfilesAsync()
    {
        try
        {
            var list = await Task.Run(() => NativeWifi.Profiles());
            ProfileList.ItemsSource = list;
            HomePriorityItems.ItemsSource = list.Take(4).ToList();
            HomeKpiSaved.Text = list.Count.ToString();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetStatus(ex.Message);
        }
    }

    void HomeNetworks_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (HomeNetworks.SelectedItem is WifiNetwork network)
        {
            Ssid.Text = network.Ssid;
            MainTabs.SelectedIndex = 2;
            SetStatus($"Đã điền \"{network.Ssid}\" vào mục Chia sẻ Wi-Fi.");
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
            await RefreshKpiSnapshotAsync();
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
            SetStatus($"Đã chuyển \"{profile.Name}\" sang ưu tiên #{clamped + 1}.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetStatus(ex.Message);
        }
    }

    void ProfileTop_Click(object sender, RoutedEventArgs e) => MoveSelectedProfile(0);
    void ProfileUp_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileList.SelectedItem is not WifiProfile profile) { SetStatus("Hãy chọn một cấu hình."); return; }
        MoveSelectedProfile(profile.Priority - 2);
    }
    void ProfileDown_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileList.SelectedItem is not WifiProfile profile) { SetStatus("Hãy chọn một cấu hình."); return; }
        MoveSelectedProfile(profile.Priority);
    }
    async void ProfileAutoOn_Click(object sender, RoutedEventArgs e) => await SetSelectedAutoConnectAsync(true);
    async void ProfileAutoOff_Click(object sender, RoutedEventArgs e) => await SetSelectedAutoConnectAsync(false);
    async Task SetSelectedAutoConnectAsync(bool enabled)
    {
        if (ProfileList.SelectedItem is not WifiProfile profile) { SetStatus("Hãy chọn một cấu hình."); return; }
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
            SetStatus("Đã tạo mã QR cục bộ (không lưu ra đĩa).");
        }
        catch (ArgumentException ex) { SetStatus(ex.Message); }
        catch { SetStatus("Không tạo được mã QR."); }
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
            entries.Add(new VaultEntry(ssid, pass, "ICTC 0.6.0 Pro", DateTime.UtcNow));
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
            if (nic is null) { LinkInfo.Text = "Chưa thấy Wi-Fi đang bật."; HomeKpiSpeed.Text = "0 Mbps"; return; }
            long mbps = nic.Speed / 1_000_000;
            HomeKpiSpeed.Text = $"{mbps} Mbps";
            LinkInfo.Text = $"{mbps} Mbps · {nic.Description}";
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
            if (gateway is null) { LatencyResult.Text = "Không tìm thấy bộ định tuyến."; return; }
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
            SetStatus($"Ping {gateway}: {stats.QualityLabel}.");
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
        catch { SetStatus("Không mở được trình duyệt. Truy cập http://192.168.1.1 thủ công."); }
    }

    void UpdateKpiCards(ActiveWifiContext? ctx, LatencyStats? lat, SecurityAuditReport? sec, bool hasThreat)
    {
        if (ctx is not null)
        {
            HomeKpiSpeed.Text = $"{ctx.LinkMbps} Mbps";
            bool openNet = ctx.Security.Equals("Mở", StringComparison.OrdinalIgnoreCase);
            if (sec is null)
            {
                HomeKpiSecurity.Text = openNet ? "⚠ Mạng mở" : "✓ An toàn";
                HomeKpiSecurity.Foreground = new SolidColorBrush(openNet ? Color.FromRgb(251, 191, 36) : Color.FromRgb(52, 211, 153));
            }
        }
        if (sec is not null)
        {
            HomeKpiSecurity.Text = hasThreat ? "⚠ Cảnh báo" : (sec.PassedCount >= 4 ? "✓ An toàn" : $"⚠ {sec.PassedCount}/{sec.TotalCount}");
            HomeKpiSecurity.Foreground = new SolidColorBrush(hasThreat ? Color.FromRgb(248, 113, 113) : (sec.PassedCount >= 4 ? Color.FromRgb(52, 211, 153) : Color.FromRgb(251, 191, 36)));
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

        ChannelChartCanvas.Children.Add(new Line { X1 = 10, Y1 = h, X2 = w - 10, Y2 = h, Stroke = new SolidColorBrush(Color.FromRgb(71, 114, 168)), StrokeThickness = 1 });
        if (recommendedChannel > 0)
        {
            double rx = MapX(recommendedChannel);
            ChannelChartCanvas.Children.Add(new Line { X1 = rx, Y1 = 6, X2 = rx, Y2 = h, Stroke = new SolidColorBrush(Color.FromRgb(52, 211, 153)), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 3, 3 } });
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
            var strokeColor = isSelf ? Color.FromRgb(34, 211, 238) : Color.FromRgb(251, 146, 60);
            var fillColor = isSelf ? Color.FromArgb(80, 34, 211, 238) : Color.FromArgb(36, 251, 146, 60);
            ChannelChartCanvas.Children.Add(new System.Windows.Shapes.Path { Data = geo, Stroke = new SolidColorBrush(strokeColor), StrokeThickness = isSelf ? 2.4 : 1.2, Fill = new SolidColorBrush(fillColor) });
        }
        int[] ticks = band == "2.4 GHz" ? new[] { 1, 6, 11 } : new[] { 36, 48, 149, 161 };
        foreach (int t in ticks)
        {
            var lbl = new TextBlock { Text = t.ToString(), FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(147, 178, 212)) };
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
        LatencyChartCanvas.Children.Add(new Line { X1 = 8, Y1 = h, X2 = w - 8, Y2 = h, Stroke = new SolidColorBrush(Color.FromRgb(71, 114, 168)), StrokeThickness = 1 });
        var poly = new Polyline { Stroke = new SolidColorBrush(stats.JitterMs >= 15 ? Color.FromRgb(251, 191, 36) : Color.FromRgb(34, 211, 238)), StrokeThickness = 2.2 };
        int n = stats.Samples.Count;
        for (int i = 0; i < n; i++)
        {
            double x = 12 + (n > 1 ? (double)i / (n - 1) * (w - 24) : 0);
            double y = Math.Max(6, h - ((double)stats.Samples[i] / maxVal) * (h - 10));
            poly.Points.Add(new Point(x, y));
        }
        LatencyChartCanvas.Children.Add(poly);
        var lblMin = new TextBlock { Text = $"Min {stats.MinMs}ms", FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(147, 178, 212)) };
        Canvas.SetLeft(lblMin, 8); Canvas.SetTop(lblMin, h + 2);
        LatencyChartCanvas.Children.Add(lblMin);
        var lblMax = new TextBlock { Text = $"Max {stats.MaxMs}ms", FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(147, 178, 212)) };
        Canvas.SetLeft(lblMax, Math.Max(80, w - 65)); Canvas.SetTop(lblMax, h + 2);
        LatencyChartCanvas.Children.Add(lblMax);
    }

    async void Diagnose_Click(object sender, RoutedEventArgs e)
    {
        if (!DiagnoseButton.IsEnabled) return;
        try
        {
            DiagnoseButton.IsEnabled = false;
            SetStatus("Đang quét phổ kênh RF & đo Jitter RFC 3550…");
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            lastContext = ctx;
            if (ctx is null)
            {
                DiagSummary.Text = "Chưa thấy adapter Wi-Fi đang kết nối.";
                DiagFindings.Text = "Hãy bật Wi-Fi trước khi chạy chẩn đoán.";
                return;
            }
            var bssids = await WifiAdvisor.ScanBssidsAsync();
            var selfAp = bssids.FirstOrDefault(b => string.Equals(b.Ssid, ctx.ConnectedSsid, StringComparison.Ordinal));
            int detectedWidth = selfAp?.ChannelWidthMhz ?? (ctx.Band == "2.4 GHz" ? 20 : 80);
            var chRec = ctx.Channel > 0 ? WifiAdvisorLogic.RecommendChannel(bssids, ctx.Band, ctx.Channel, ctx.ConnectedSsid, detectedWidth) : null;
            var latency = ctx.GatewayIp is not null ? await WifiAdvisor.MeasureGatewayLatencyAsync(ctx.GatewayIp, 20) : null;
            LatencyStats? internetLatency = DualHopCheck.IsChecked == true ? await WifiAdvisor.MeasureGatewayLatencyAsync("1.1.1.1", 10) : null;
            var diag = WifiAdvisorLogic.BuildRootCauseDiagnosis(ctx.ConnectedSsid, ctx.SignalPercent, ctx.Band, ctx.Channel, ctx.LinkMbps, latency, chRec);
            var sameBandInterferers = bssids.Where(b => b.Band == ctx.Band && !string.Equals(b.Ssid, ctx.ConnectedSsid, StringComparison.Ordinal));
            var quality = WifiAdvisorLogic.ComputeLinkQuality(ctx.SignalPercent, sameBandInterferers, ctx.Channel, ctx.Band, latency);

            var findings = new List<string>(diag.Findings);
            string rssiLabel = selfAp?.RssiDbm is int realDbm ? $"{realDbm} dBm (BSS gốc)" : $"{quality.RssiDbm:0} dBm";
            findings.Insert(0, $"Chất lượng liên kết: MOS {quality.MosScore}/4.5 ({quality.Grade}) · RSSI {rssiLabel} · Độ rộng {detectedWidth} MHz · SNR {quality.SnrDb:0.#} dB.");
            if (selfAp?.WpsEnabled == true)
                findings.Insert(1, "⚠ CẢNH BÁO WPS: Phát hiện modem/router của bạn đang BẬT WPS (802.11 IE 00-50-F2-04) — nên tắt WPS trong trang quản trị modem để chống tấn công dò mã PIN!");
            if (internetLatency is not null) findings.Add("Dual-Hop: " + WifiAdvisorLogic.AnalyzeDualHop(latency, internetLatency));
            lastFindings = findings;

            DiagSummary.Text = $"MOS {quality.MosScore}/4.5 · SNR {quality.SnrDb:0.#} dB · {ctx.Band} ({detectedWidth} MHz · Ch {(ctx.Channel > 0 ? ctx.Channel.ToString() : "?")}) · {ctx.LinkMbps} Mbps";
            DiagFindings.Text = string.Join("\n", findings.Select(f => "• " + f));
            RouterChecklistText.Text = string.Join("\n", diag.RouterChecklist);
            UpdateKpiCards(ctx, latency, null, false);
            if (chRec is not null) RenderChannelChart(bssids, ctx.Band, ctx.Channel, chRec.RecommendedChannel, ctx.ConnectedSsid);
            RenderLatencyChart(latency);
            SetStatus("Chẩn đoán RF hoàn tất.");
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
            SetStatus(fastestDns is not null ? $"DNS nhanh nhất: {fastestDns.Provider} ({fastestDns.P50Ms:0.#} ms)." : "Không đo được DNS.");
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
            SetStatus("Đang quét 5 tiêu chí bảo mật, ARP Spoofing & Evil Twin…");
            var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
            lastContext = ctx;
            var report = await WifiAdvisor.AuditPublicWifiSecurityAsync(ctx);
            var (arpAlert, evilAlert) = await WifiAdvisor.RunPublicThreatScanAsync(ctx);
            var openPorts = WifiAdvisor.ScanExposedLocalPorts();
            bool anyThreat = arpAlert.HasThreat || evilAlert.HasThreat || openPorts.Any(p => p.RiskLevel == "Rất cao");
            SecurityScoreText.Text = report.Summary;
            ThreatStatusText.Text = $"• {arpAlert.Title}: {arpAlert.Detail}\n• {evilAlert.Title}: {evilAlert.Detail}";
            ThreatStatusText.Foreground = new SolidColorBrush(anyThreat ? Color.FromRgb(248, 113, 113) : Color.FromRgb(52, 211, 153));
            PortAuditText.Text = openPorts.Count == 0
                ? "✓ Quét cổng cục bộ: Không phát hiện cổng nguy hiểm (SMB/RDP/Telnet/VNC) mở ra mạng ngoài."
                : $"⚠ Phát hiện {openPorts.Count} cổng mở nhạy cảm: " + string.Join(", ", openPorts.Select(p => $"{p.Port} ({p.Service})")) + " → Nên bấm Khóa cổng & Tàng hình.";
            SecurityDetailsText.Text = string.Join("\n", report.Items.Select(i => $"{(i.Passed ? "[Đạt]" : "[Cần bật]")} {i.Name}: {i.Detail}"));
            UpdateKpiCards(ctx, null, report, anyThreat);
            SetStatus(anyThreat ? "CẢNH BÁO: Phát hiện dấu hiệu bất thường trên mạng Wi-Fi!" : "Bảo mật mạng an toàn.");
        }
        catch (Exception ex) { SetStatus($"Lỗi kiểm tra bảo mật: {ex.Message}"); }
        finally { AuditSecurityButton.IsEnabled = true; }
    }

    async void TaskMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string mode) return;
        string title = mode switch
        {
            "meeting" => "Chế độ Họp Online (Ưu tiên Zoom/Teams/Chrome/Edge · QoS DSCP 46)",
            "gaming" => "Chế độ Gaming (Ưu tiên UDP · Giảm Ping/Jitter · QoS DSCP 40)",
            _ => "Chế độ Tiêu chuẩn (Gỡ luật QoS tùy chỉnh về mặc định Windows)"
        };
        if (MessageBox.Show($"Áp dụng {title} (cần xác nhận UAC)?", "Chế độ tác vụ thông minh", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        SetStatus($"Đang áp dụng {title}…");
        var (_, msg) = await WifiAdvisor.ApplyTaskModeAsync(mode);
        SetStatus(msg);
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
        if (MessageBox.Show(confirm, "Xác nhận tối ưu nhanh", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            BoostButton.IsEnabled = false;
            SetStatus("Đang chụp Snapshot cấu hình mạng trước khi tối ưu…");
            var snapshot = await WifiAdvisor.CaptureNetworkSnapshotAsync(ctx.InterfaceAlias);
            SetStatus("Đang áp dụng tối ưu tốc độ…");
            var (ok, msg) = await WifiAdvisor.ApplySpeedBoostAsync(ctx.InterfaceAlias, useDns && fastestDns is null);
            if (ok && useDns && fastestDns is not null)
            {
                var (_, dnsMsg) = await WifiAdvisor.ApplyCustomDnsAsync(ctx.InterfaceAlias, fastestDns);
                msg = dnsMsg + " (kèm hiệu năng card Wi-Fi & TCP/RSS).";
            }
            if (ok)
            {
                SetStatus("Đang kiểm chứng kết nối sau thay đổi (tự động Rollback nếu rớt mạng)…");
                var (_, verifyNote) = await WifiAdvisor.VerifyConnectivityOrRollbackAsync(snapshot);
                msg = $"{msg} · {verifyNote}";
            }
            SetStatus(msg);
            LinkInfo_Load();
        }
        finally { BoostButton.IsEnabled = true; }
    }

    async void Rollback_Click(object sender, RoutedEventArgs e)
    {
        if (!RollbackButton.IsEnabled) return;
        if (MessageBox.Show("Hoàn tác (Rollback) cấu hình mạng về bản chụp (Snapshot) ngay trước lần thay đổi gần nhất?", "Xác nhận Rollback", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            RollbackButton.IsEnabled = false;
            var (ok, msg) = await WifiAdvisor.RollbackNetworkSnapshotAsync();
            SetStatus(msg);
            if (ok) await RunSecurityAuditAsync();
        }
        finally { RollbackButton.IsEnabled = true; }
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
            var snapshot = await WifiAdvisor.CaptureNetworkSnapshotAsync(ctx.InterfaceAlias);
            SetStatus("Đang bật Lá chắn Wi-Fi công cộng…");
            var (ok, msg) = await WifiAdvisor.EnablePublicWifiShieldAsync(ctx.InterfaceAlias);
            if (ok)
            {
                var (_, verifyNote) = await WifiAdvisor.VerifyConnectivityOrRollbackAsync(snapshot);
                msg = $"{msg} · {verifyNote}";
            }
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
        autoHealer.Start(AutoHealStrongest.IsChecked == true, msg => Dispatcher.Invoke(() => { AutoHealStatus.Text = msg; UpdateBottomBar(); }));
        AutoHealStartButton.IsEnabled = false; AutoHealStopButton.IsEnabled = true; AutoHealStrongest.IsEnabled = false;
        UpdateBottomBar("Auto-Heal đã bật");
    }

    void AutoHealStop_Click(object sender, RoutedEventArgs e)
    {
        autoHealer.Stop();
        AutoHealStartButton.IsEnabled = true; AutoHealStopButton.IsEnabled = false; AutoHealStrongest.IsEnabled = true;
        AutoHealStatus.Text = "Đã tắt giám sát Auto-Heal.";
        UpdateBottomBar("Auto-Heal đã tắt");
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
            await RefreshKpiSnapshotAsync();
        }
        catch (Exception ex) { AutoHealStatus.Text = $"Lỗi khắc phục: {ex.Message}"; }
        finally { HealNowButton.IsEnabled = true; }
    }

    void BluetoothReceiver_Status(string message) => Dispatcher.Invoke(() => { ReceiveStatus.Text = message; SetStatus(message); });

    async void ReceiveStart_Click(object sender, RoutedEventArgs e) => await StartBluetoothReceiverAsync();
    void ReceiveStop_Click(object sender, RoutedEventArgs e) => StopBluetoothReceiver();

    async Task StartBluetoothReceiverAsync()
    {
        try
        {
            BluetoothReceiver.AllowProfileUpdate = ReverseUpdate.IsChecked == true;
            BluetoothReceiver.StatusChanged -= BluetoothReceiver_Status;
            BluetoothReceiver.StatusChanged += BluetoothReceiver_Status;
            await BluetoothReceiver.StartAsync();
            ReceiveStart.IsEnabled = false; ReceiveStop.IsEnabled = true;
            suppressSyncToggle = true; BottomSyncToggle.IsChecked = true; suppressSyncToggle = false;
            ReceiveStatus.Text = BluetoothReceiver.LastStatus;
            SetStatus(BluetoothReceiver.LastStatus);
        }
        catch
        {
            suppressSyncToggle = true; BottomSyncToggle.IsChecked = false; suppressSyncToggle = false;
            ReceiveStatus.Text = "Không mở được dịch vụ đồng bộ Bluetooth.";
            SetStatus("Không mở được đồng bộ Bluetooth.");
        }
    }

    void StopBluetoothReceiver()
    {
        BluetoothReceiver.Stop();
        BluetoothReceiver.StatusChanged -= BluetoothReceiver_Status;
        ReceiveStart.IsEnabled = true; ReceiveStop.IsEnabled = false;
        suppressSyncToggle = true; BottomSyncToggle.IsChecked = false; suppressSyncToggle = false;
        ReceiveStatus.Text = BluetoothReceiver.LastStatus;
        SetStatus("Đã tắt đồng bộ đa thiết bị.");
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
