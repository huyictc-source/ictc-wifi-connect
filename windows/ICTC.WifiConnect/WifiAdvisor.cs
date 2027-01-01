using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ICTC.WifiConnect;

internal sealed record ActiveWifiContext(
    string InterfaceAlias,
    string Description,
    long LinkMbps,
    string? GatewayIp,
    string? ConnectedSsid,
    int SignalPercent,
    string Security,
    int Channel,
    string Band,
    string RadioType,
    List<string> DnsServers);

internal static class WifiAdvisor
{
    private static readonly Regex NetshChannelRx = new(@"(?:Channel|Kênh|Canal|Kanal|チャネル|채널|频道|頻道)\s*:\s*(\d{1,3})\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NetshRadioRx = new(@":\s*(802\.11[a-zA-Z0-9/]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NetshBand6Rx = new(@"\b6\s*GHz\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal static NetworkSnapshot? LastSnapshot { get; private set; }

    private static string LastSnapshotPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ICTC-WiFi-Connect", "last-snapshot.json");

    private static NetworkInterface? FindBestActiveWifiInterface()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                && n.OperationalStatus == OperationalStatus.Up
                && !n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                && !n.Description.Contains("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase)
                && !n.Description.Contains("TAP", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .ThenByDescending(n => n.Speed)
            .FirstOrDefault()
            ?? NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                    && n.OperationalStatus == OperationalStatus.Up);
    }

    internal static async Task<string> RunReadCommandAsync(string fileName, string arguments, int timeoutMs = 8000)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            }
        };
        process.Start();
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await process.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { }
            return string.Empty;
        }
        return await stdoutTask;
    }

    internal static async Task<ActiveWifiContext?> GetActiveWifiContextAsync()
    {
        var nic = FindBestActiveWifiInterface();
        if (nic is null) return null;

        var ipProps = nic.GetIPProperties();
        string? gateway = ipProps.GatewayAddresses
            .Select(g => g.Address)
            .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.ToString()
            ?? ipProps.GatewayAddresses.FirstOrDefault()?.Address.ToString();

        var dnsList = ipProps.DnsAddresses.Select(d => d.ToString()).Distinct().ToList();

        string? ssid = null;
        int signal = 0;
        string security = "Không rõ";
        try
        {
            var connected = NativeWifi.Scan().FirstOrDefault(x => x.State == "Đang kết nối");
            if (connected is not null)
            {
                ssid = connected.Ssid;
                signal = connected.SignalValue;
                security = connected.Security;
            }
        }
        catch { }

        int channel = 0;
        string radio = "802.11";
        bool is6Ghz = false;
        try
        {
            string ifaceOut = await RunReadCommandAsync("netsh", "wlan show interfaces");
            var chMatch = NetshChannelRx.Match(ifaceOut);
            if (chMatch.Success && int.TryParse(chMatch.Groups[1].Value, out int chVal)) channel = chVal;
            var rMatch = NetshRadioRx.Match(ifaceOut);
            if (rMatch.Success) radio = rMatch.Groups[1].Value.Trim();
            is6Ghz = NetshBand6Rx.IsMatch(ifaceOut);
        }
        catch { }

        return new ActiveWifiContext(
            nic.Name,
            nic.Description,
            nic.Speed / 1_000_000,
            gateway,
            ssid,
            signal,
            security,
            channel,
            WifiAdvisorLogic.BandFromChannel(channel, is6Ghz),
            radio,
            dnsList);
    }

    internal static async Task<List<BssidChannelInfo>> ScanBssidsAsync()
    {
        // Primary: Native Win32 WlanGetNetworkBssList (real RSSI dBm, Channel Width & WPS IE, locale-independent)
        try
        {
            var nativeList = await Task.Run(() => NativeWifi.GetBssList());
            if (nativeList.Count > 0) return nativeList;
        }
        catch { }

        // Fallback: Multi-locale netsh parser
        string output = await RunReadCommandAsync("netsh", "wlan show networks mode=bssid");
        return WifiAdvisorLogic.ParseNetshBssids(output);
    }

    internal static async Task<LatencyStats?> MeasureGatewayLatencyAsync(string gatewayIp, int count = 20)
    {
        if (!IPAddress.TryParse(gatewayIp, out var ip)) return null;
        var samples = new List<long>(count);
        using var ping = new Ping();
        for (int i = 0; i < count; i++)
        {
            var reply = await ping.SendPingAsync(ip, 1000);
            if (reply.Status == IPStatus.Success) samples.Add(reply.RoundtripTime);
        }
        return WifiAdvisorLogic.ComputeLatencyStats(count, samples);
    }

    internal static async Task<SecurityAuditReport> AuditPublicWifiSecurityAsync(ActiveWifiContext? ctx)
    {
        string? category = null;
        bool? publicFwOn = null;
        bool? fileSharingBlocked = null;

        if (ctx is not null && WifiAdvisorLogic.IsSafeInterfaceAlias(ctx.InterfaceAlias))
        {
            string ps = $"(Get-NetConnectionProfile -InterfaceAlias '{ctx.InterfaceAlias}' -ErrorAction SilentlyContinue).NetworkCategory";
            string catOut = await RunReadCommandAsync("powershell", $"-NoProfile -NonInteractive -Command \"{ps}\"");
            category = catOut.Trim();
            if (string.IsNullOrEmpty(category)) category = null;
        }

        string fwOut = await RunReadCommandAsync("powershell",
            "-NoProfile -NonInteractive -Command \"(Get-NetFirewallProfile -Profile Public -ErrorAction SilentlyContinue).Enabled\"");
        if (bool.TryParse(fwOut.Trim(), out bool fwEnabled)) publicFwOn = fwEnabled;

        string shareOut = await RunReadCommandAsync("powershell",
            "-NoProfile -NonInteractive -Command \"@(Get-NetFirewallRule -DisplayGroup 'File and Printer Sharing','Network Discovery' -ErrorAction SilentlyContinue | Where-Object { $_.Enabled -eq 'True' -and ($_.Profile -match 'Public|Any') }).Count\"");
        if (int.TryParse(shareOut.Trim(), out int openRules)) fileSharingBlocked = openRules == 0;

        bool secureDns = ctx is not null && WifiAdvisorLogic.IsKnownSecureDns(ctx.DnsServers);

        return WifiAdvisorLogic.EvaluateSecurity(
            ctx is not null && !string.IsNullOrEmpty(ctx.ConnectedSsid),
            ctx?.Security,
            category,
            publicFwOn,
            fileSharingBlocked,
            secureDns);
    }

    internal static async Task<(bool Ok, string Message)> RunElevatedScriptAsync(string scriptBody)
    {
        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(scriptBody));
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            });
            if (proc is null) return (false, "Không thể khởi chạy tiến trình cấu hình hệ thống.");
            await proc.WaitForExitAsync();
            return proc.ExitCode == 0
                ? (true, "Đã áp dụng thành công.")
                : (false, $"Tác vụ kết thúc với mã lỗi {proc.ExitCode}.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, "Bạn đã hủy hộp thoại xác nhận quyền quản trị (UAC). Không có thay đổi nào được áp dụng.");
        }
        catch (Exception ex)
        {
            return (false, $"Không áp dụng được thay đổi: {ex.Message}");
        }
    }

    internal static async Task<(bool Ok, string Message)> ApplyTaskModeAsync(string mode)
    {
        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        sb.AppendLine("Get-NetQosPolicy -Name 'ICTC-QoS-*' | Remove-NetQosPolicy -Confirm:$false");

        string label;
        if (mode == "meeting")
        {
            label = "Chế độ Họp Online (Ưu tiên Zoom/Teams/Meet · QoS DSCP 46)";
            sb.AppendLine("New-NetQosPolicy -Name 'ICTC-QoS-Zoom' -AppPathNameMatchCondition 'Zoom.exe' -DSCPAction 46 -NetworkProfile All");
            sb.AppendLine("New-NetQosPolicy -Name 'ICTC-QoS-Teams' -AppPathNameMatchCondition 'ms-teams.exe' -DSCPAction 46 -NetworkProfile All");
            sb.AppendLine("New-NetQosPolicy -Name 'ICTC-QoS-Chrome' -AppPathNameMatchCondition 'chrome.exe' -DSCPAction 34 -NetworkProfile All");
            sb.AppendLine("New-NetQosPolicy -Name 'ICTC-QoS-Edge' -AppPathNameMatchCondition 'msedge.exe' -DSCPAction 34 -NetworkProfile All");
            sb.AppendLine("powercfg /setacvalueindex SCHEME_CURRENT 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 0");
            sb.AppendLine("powercfg /setactive SCHEME_CURRENT");
            sb.AppendLine("ipconfig /flushdns");
        }
        else if (mode == "gaming")
        {
            label = "Chế độ Gaming (Giảm Ping/Jitter · QoS DSCP 40 + TCP RSS)";
            sb.AppendLine("New-NetQosPolicy -Name 'ICTC-QoS-UDP' -IPProtocolMatchCondition UDP -DSCPAction 40 -NetworkProfile All");
            sb.AppendLine("powercfg /setacvalueindex SCHEME_CURRENT 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 0");
            sb.AppendLine("powercfg /setdcvalueindex SCHEME_CURRENT 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 0");
            sb.AppendLine("powercfg /setactive SCHEME_CURRENT");
            sb.AppendLine("netsh int tcp set global autotuninglevel=normal");
            sb.AppendLine("netsh int tcp set global rss=enabled");
            sb.AppendLine("ipconfig /flushdns");
        }
        else
        {
            label = "Chế độ Tiêu chuẩn (Đã gỡ các luật QoS tùy chỉnh)";
        }
        sb.AppendLine("exit 0");

        var (ok, msg) = await RunElevatedScriptAsync(sb.ToString());
        return ok ? (true, $"Đã kích hoạt {label}.") : (false, msg);
    }

    internal static async Task<(bool Ok, string Message)> ApplySpeedBoostAsync(string interfaceAlias, bool useCloudflareDns)
    {
        if (!WifiAdvisorLogic.IsSafeInterfaceAlias(interfaceAlias))
            return (false, "Tên card mạng Wi-Fi không hợp lệ.");

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        // 1. Set Wi-Fi adapter power saving to Maximum Performance (AC & DC)
        sb.AppendLine("powercfg /setacvalueindex SCHEME_CURRENT 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 0");
        sb.AppendLine("powercfg /setdcvalueindex SCHEME_CURRENT 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 0");
        sb.AppendLine("powercfg /setactive SCHEME_CURRENT");
        // 2. Ensure TCP Auto-Tuning is normal & RSS enabled
        sb.AppendLine("netsh int tcp set global autotuninglevel=normal");
        sb.AppendLine("netsh int tcp set global rss=enabled");
        // 3. Fast DNS + DoH (Windows 11)
        if (useCloudflareDns)
        {
            sb.AppendLine($"Set-DnsClientServerAddress -InterfaceAlias '{interfaceAlias}' -ServerAddresses ('1.1.1.1','1.0.0.1')");
            sb.AppendLine("if (Get-Command Add-DnsClientDohServerAddress -ErrorAction SilentlyContinue) {");
            sb.AppendLine("  Add-DnsClientDohServerAddress -ServerAddress '1.1.1.1' -DohTemplate 'https://cloudflare-dns.com/dns-query' -AllowFallbackToUdp $true -AutoUpgrade $true");
            sb.AppendLine("  Add-DnsClientDohServerAddress -ServerAddress '1.0.0.1' -DohTemplate 'https://cloudflare-dns.com/dns-query' -AllowFallbackToUdp $true -AutoUpgrade $true");
            sb.AppendLine("}");
        }
        // 4. Flush DNS cache
        sb.AppendLine("ipconfig /flushdns");
        sb.AppendLine("exit 0");

        var (ok, msg) = await RunElevatedScriptAsync(sb.ToString());
        return ok
            ? (true, "Đã tối ưu tốc độ tối đa (Hiệu năng card Wi-Fi, TCP Auto-Tuning/RSS, DNS 1.1.1.1 + DoH, xóa cache DNS).")
            : (false, msg);
    }

    internal static async Task<(bool Ok, string Message)> EnablePublicWifiShieldAsync(string interfaceAlias)
    {
        if (!WifiAdvisorLogic.IsSafeInterfaceAlias(interfaceAlias))
            return (false, "Tên card mạng Wi-Fi không hợp lệ.");

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        // 1. Switch network profile to Public
        sb.AppendLine($"Set-NetConnectionProfile -InterfaceAlias '{interfaceAlias}' -NetworkCategory Public");
        // 2. Enforce strict Windows Firewall on Public profile
        sb.AppendLine("Set-NetFirewallProfile -Profile Public -Enabled True -DefaultInboundAction Block -DefaultOutboundAction Allow");
        // 3. Disable File and Printer Sharing & Network Discovery on Public profile
        sb.AppendLine("Get-NetFirewallRule -DisplayGroup 'File and Printer Sharing','Network Discovery' | Where-Object { $_.Profile -match 'Public|Any' } | Disable-NetFirewallRule");
        // 4. Set encrypted Cloudflare DNS (1.1.1.1) + DoH anti-spoofing
        sb.AppendLine($"Set-DnsClientServerAddress -InterfaceAlias '{interfaceAlias}' -ServerAddresses ('1.1.1.1','1.0.0.1')");
        sb.AppendLine("if (Get-Command Add-DnsClientDohServerAddress -ErrorAction SilentlyContinue) {");
        sb.AppendLine("  Add-DnsClientDohServerAddress -ServerAddress '1.1.1.1' -DohTemplate 'https://cloudflare-dns.com/dns-query' -AllowFallbackToUdp $true -AutoUpgrade $true");
        sb.AppendLine("  Add-DnsClientDohServerAddress -ServerAddress '1.0.0.1' -DohTemplate 'https://cloudflare-dns.com/dns-query' -AllowFallbackToUdp $true -AutoUpgrade $true");
        sb.AppendLine("}");
        sb.AppendLine("ipconfig /flushdns");
        sb.AppendLine("exit 0");

        var (ok, msg) = await RunElevatedScriptAsync(sb.ToString());
        return ok
            ? (true, "Đã bật Lá chắn Wi-Fi công cộng (Hồ sơ Public, Tường lửa chặn kết nối đến, tắt chia sẻ file, DNS mã hóa 1.1.1.1).")
            : (false, msg);
    }

    internal static async Task<(bool Ok, string Message)> RestoreHomeDefaultsAsync(string interfaceAlias)
    {
        if (!WifiAdvisorLogic.IsSafeInterfaceAlias(interfaceAlias))
            return (false, "Tên card mạng Wi-Fi không hợp lệ.");

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        sb.AppendLine($"Set-NetConnectionProfile -InterfaceAlias '{interfaceAlias}' -NetworkCategory Private");
        sb.AppendLine($"Set-DnsClientServerAddress -InterfaceAlias '{interfaceAlias}' -ResetServerAddresses");
        sb.AppendLine("ipconfig /flushdns");
        sb.AppendLine("exit 0");

        var (ok, msg) = await RunElevatedScriptAsync(sb.ToString());
        return ok
            ? (true, "Đã khôi phục chế độ mạng nhà (Hồ sơ Private + DNS tự động DHCP).")
            : (false, msg);
    }

    private static readonly (string Name, string Primary, string Secondary, string Doh)[] DnsCandidates =
    {
        ("Cloudflare", "1.1.1.1", "1.0.0.1", "https://cloudflare-dns.com/dns-query"),
        ("Google", "8.8.8.8", "8.8.4.4", "https://dns.google/dns-query"),
        ("Quad9", "9.9.9.9", "149.112.112.112", "https://dns.quad9.net/dns-query"),
        ("OpenDNS", "208.67.222.222", "208.67.220.220", "https://doh.opendns.com/dns-query")
    };

    private static string? _lastKnownGatewayIp;
    private static string? _lastKnownGatewayMac;

    // RFC 1035 minimal binary DNS A-record query for "one.one.one.one"
    private static readonly byte[] DnsProbePacket =
    {
        0x1C, 0x7C, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x03, (byte)'o', (byte)'n', (byte)'e',
        0x03, (byte)'o', (byte)'n', (byte)'e',
        0x03, (byte)'o', (byte)'n', (byte)'e',
        0x03, (byte)'o', (byte)'n', (byte)'e',
        0x00, 0x00, 0x01, 0x00, 0x01
    };

    private static async Task<double?> ProbeDnsUdpOnceAsync(IPAddress serverIp, int timeoutMs = 1000)
    {
        try
        {
            using var udp = new UdpClient();
            udp.Connect(serverIp, 53);
            var sw = Stopwatch.StartNew();
            await udp.SendAsync(DnsProbePacket, DnsProbePacket.Length);
            using var cts = new CancellationTokenSource(timeoutMs);
            var recv = await udp.ReceiveAsync(cts.Token);
            sw.Stop();
            return recv.Buffer.Length >= 12 ? sw.Elapsed.TotalMilliseconds : null;
        }
        catch { return null; }
    }

    internal static async Task<List<DnsRaceResult>> RaceDnsProvidersAsync()
    {
        var tasks = DnsCandidates.Select(async c =>
        {
            var ip = IPAddress.Parse(c.Primary);
            var timings = new List<double>();
            for (int i = 0; i < 4; i++)
            {
                double? udpMs = await ProbeDnsUdpOnceAsync(ip, 900);
                if (udpMs.HasValue) { timings.Add(udpMs.Value); continue; }
                // Fallback to TCP/443 (DoH endpoint) if UDP/53 is filtered
                var sw = Stopwatch.StartNew();
                try
                {
                    using var tcp = new TcpClient();
                    using var cts = new CancellationTokenSource(1100);
                    await tcp.ConnectAsync(ip, 443, cts.Token);
                    sw.Stop();
                    timings.Add(sw.Elapsed.TotalMilliseconds);
                }
                catch { }
            }
            bool reachable = timings.Count > 0;
            return new DnsRaceResult(
                c.Name, c.Primary, c.Secondary, c.Doh,
                WifiAdvisorLogic.Percentile(timings, 0.50),
                WifiAdvisorLogic.Percentile(timings, 0.95),
                reachable);
        });

        var results = await Task.WhenAll(tasks);
        return WifiAdvisorLogic.RankDnsResults(results);
    }

    internal static async Task<NetworkSnapshot?> CaptureNetworkSnapshotAsync(string interfaceAlias)
    {
        if (!WifiAdvisorLogic.IsSafeInterfaceAlias(interfaceAlias)) return null;
        try
        {
            string catOut = await RunReadCommandAsync("powershell",
                $"-NoProfile -NonInteractive -Command \"(Get-NetConnectionProfile -InterfaceAlias '{interfaceAlias}' -ErrorAction SilentlyContinue).NetworkCategory\"");
            string category = string.IsNullOrWhiteSpace(catOut) ? "Private" : catOut.Trim();

            var ctx = await GetActiveWifiContextAsync();
            var dnsList = ctx?.DnsServers ?? new List<string>();
            bool isDhcp = dnsList.Count == 0 || !WifiAdvisorLogic.IsKnownSecureDns(dnsList);
            var snap = new NetworkSnapshot(interfaceAlias, category, dnsList, isDhcp, DateTime.UtcNow);
            LastSnapshot = snap;
            try
            {
                string? dir = Path.GetDirectoryName(LastSnapshotPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(LastSnapshotPath, JsonSerializer.Serialize(snap));
            }
            catch { }
            return snap;
        }
        catch { return null; }
    }

    internal static NetworkSnapshot? LoadLastSnapshot()
    {
        if (LastSnapshot is not null) return LastSnapshot;
        try
        {
            if (!File.Exists(LastSnapshotPath)) return null;
            LastSnapshot = JsonSerializer.Deserialize<NetworkSnapshot>(File.ReadAllText(LastSnapshotPath));
            return LastSnapshot;
        }
        catch { return null; }
    }

    internal static async Task<(bool Ok, string Message)> RollbackNetworkSnapshotAsync(NetworkSnapshot? snap = null)
    {
        snap ??= LoadLastSnapshot();
        if (snap is null || !WifiAdvisorLogic.IsSafeInterfaceAlias(snap.InterfaceAlias))
            return (false, "Chưa có bản chụp (Snapshot) cấu hình mạng trước đó để hoàn tác.");

        string safeCat = snap.NetworkCategory is "Public" or "Private" ? snap.NetworkCategory : "Private";
        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        sb.AppendLine($"Set-NetConnectionProfile -InterfaceAlias '{snap.InterfaceAlias}' -NetworkCategory {safeCat}");
        if (snap.IsDhcpDns || snap.DnsServers.Count == 0)
            sb.AppendLine($"Set-DnsClientServerAddress -InterfaceAlias '{snap.InterfaceAlias}' -ResetServerAddresses");
        else
        {
            var validIps = snap.DnsServers.Where(s => IPAddress.TryParse(s, out _)).Take(2).ToList();
            if (validIps.Count > 0)
                sb.AppendLine($"Set-DnsClientServerAddress -InterfaceAlias '{snap.InterfaceAlias}' -ServerAddresses ({string.Join(",", validIps.Select(i => $"'{i}'"))})");
            else
                sb.AppendLine($"Set-DnsClientServerAddress -InterfaceAlias '{snap.InterfaceAlias}' -ResetServerAddresses");
        }
        sb.AppendLine("ipconfig /flushdns");
        sb.AppendLine("exit 0");

        var (ok, msg) = await RunElevatedScriptAsync(sb.ToString());
        return ok
            ? (true, $"Đã hoàn tác (Rollback) về bản chụp lúc {snap.CapturedAtUtc.ToLocalTime():HH:mm:ss} ({safeCat}, {(snap.IsDhcpDns ? "DHCP DNS" : string.Join("/", snap.DnsServers))}).")
            : (false, msg);
    }

    internal static async Task<(bool Healthy, string Note)> VerifyConnectivityOrRollbackAsync(NetworkSnapshot? snapshot)
    {
        await Task.Delay(3500);
        var ctx = await GetActiveWifiContextAsync();
        bool gwOk = false;
        if (ctx?.GatewayIp is not null)
        {
            var gwPing = await MeasureGatewayLatencyAsync(ctx.GatewayIp, 2);
            gwOk = gwPing is not null && gwPing.Received > 0;
        }
        if (gwOk) return (true, "Đã kiểm chứng sau áp dụng: kết nối mạng hoạt động ổn định.");
        if (snapshot is not null)
        {
            var (rolled, rMsg) = await RollbackNetworkSnapshotAsync(snapshot);
            return (false, rolled ? $"Phát hiện rớt mạng sau thay đổi → Tự động Rollback thành công: {rMsg}" : "Phát hiện rớt mạng, không thể tự Rollback.");
        }
        return (false, "Cảnh báo: không phản hồi Gateway sau thay đổi.");
    }

    internal static async Task<(bool Ok, string Message)> ApplyCustomDnsAsync(string interfaceAlias, DnsRaceResult dns)
    {
        if (!WifiAdvisorLogic.IsSafeInterfaceAlias(interfaceAlias))
            return (false, "Tên card mạng Wi-Fi không hợp lệ.");

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        sb.AppendLine($"Set-DnsClientServerAddress -InterfaceAlias '{interfaceAlias}' -ServerAddresses ('{dns.PrimaryIp}','{dns.SecondaryIp}')");
        sb.AppendLine("if (Get-Command Add-DnsClientDohServerAddress -ErrorAction SilentlyContinue) {");
        sb.AppendLine($"  Add-DnsClientDohServerAddress -ServerAddress '{dns.PrimaryIp}' -DohTemplate '{dns.DohTemplate}' -AllowFallbackToUdp $true -AutoUpgrade $true");
        sb.AppendLine($"  Add-DnsClientDohServerAddress -ServerAddress '{dns.SecondaryIp}' -DohTemplate '{dns.DohTemplate}' -AllowFallbackToUdp $true -AutoUpgrade $true");
        sb.AppendLine("}");
        sb.AppendLine("ipconfig /flushdns");
        sb.AppendLine("exit 0");

        var (ok, msg) = await RunElevatedScriptAsync(sb.ToString());
        return ok
            ? (true, $"Đã áp dụng DNS nhanh nhất: {dns.Provider} ({dns.PrimaryIp} / {dns.SecondaryIp}) + mã hóa DoH.")
            : (false, msg);
    }

    internal static async Task<(ThreatAlert ArpAlert, ThreatAlert EvilTwinAlert)> RunPublicThreatScanAsync(ActiveWifiContext? ctx)
    {
        string arpOut = await RunReadCommandAsync("arp", "-a", 5000);
        var entries = WifiAdvisorLogic.ParseArpTable(arpOut);
        string? prevMac = (ctx?.GatewayIp is not null && ctx.GatewayIp == _lastKnownGatewayIp) ? _lastKnownGatewayMac : null;
        var arpAlert = WifiAdvisorLogic.DetectArpSpoofing(entries, ctx?.GatewayIp, prevMac);

        if (ctx?.GatewayIp is not null)
        {
            var gwEntry = entries.FirstOrDefault(e => e.IpAddress == ctx.GatewayIp);
            if (gwEntry is not null)
            {
                _lastKnownGatewayIp = ctx.GatewayIp;
                if (!arpAlert.HasThreat) _lastKnownGatewayMac = gwEntry.MacAddress;
            }
        }

        var nearby = new List<(string Ssid, string Security, int Signal)>();
        try
        {
            nearby = NativeWifi.Scan().Select(n => (n.Ssid, n.Security, n.SignalValue)).ToList();
        }
        catch { }

        List<BssidChannelInfo>? bssids = null;
        try { bssids = await ScanBssidsAsync(); } catch { }

        var evilAlert = WifiAdvisorLogic.DetectEvilTwin(ctx?.ConnectedSsid, ctx?.Security, nearby, bssids);
        return (arpAlert, evilAlert);
    }

    internal static async Task<List<LanDevice>> DiscoverLanDevicesAsync(string? gatewayIp)
    {
        string? localIp = null;
        var nic = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                && n.OperationalStatus == OperationalStatus.Up);
        if (nic is not null)
        {
            localIp = nic.GetIPProperties().UnicastAddresses
                .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
        }

        // Fast parallel ping sweep on local /24 subnet to populate ARP table
        string? prefix = null;
        string? seedIp = gatewayIp ?? localIp;
        if (!string.IsNullOrEmpty(seedIp))
        {
            var parts = seedIp.Split('.');
            if (parts.Length == 4) prefix = $"{parts[0]}.{parts[1]}.{parts[2]}.";
        }
        if (prefix is not null)
        {
            using var sem = new SemaphoreSlim(48);
            var sweepTasks = Enumerable.Range(1, 254).Select(async i =>
            {
                await sem.WaitAsync();
                try
                {
                    using var p = new Ping();
                    await p.SendPingAsync(prefix + i, 180);
                }
                catch { }
                finally { sem.Release(); }
            });
            await Task.WhenAll(sweepTasks);
        }

        string arpOut = await RunReadCommandAsync("arp", "-a", 5000);
        var entries = WifiAdvisorLogic.ParseArpTable(arpOut);
        if (prefix is not null)
            entries = entries.Where(e => e.IpAddress.StartsWith(prefix, StringComparison.Ordinal)).ToList();

        var results = new List<LanDevice>();
        var hostTasks = entries.Select(async e =>
        {
            string host = "—";
            try
            {
                var dnsTask = Dns.GetHostEntryAsync(e.IpAddress);
                if (await Task.WhenAny(dnsTask, Task.Delay(350)) == dnsTask)
                    host = (await dnsTask).HostName;
            }
            catch { }
            string role = string.Equals(e.IpAddress, gatewayIp, StringComparison.Ordinal)
                ? "Modem / Router"
                : (string.Equals(e.IpAddress, localIp, StringComparison.Ordinal) ? "Máy này" : "Thiết bị LAN");
            string vendor = WifiAdvisorLogic.LookupOuiVendor(e.MacAddress);
            return new LanDevice(e.IpAddress, e.MacAddress, vendor, host, role);
        });

        results.AddRange(await Task.WhenAll(hostTasks));
        return results
            .OrderByDescending(d => d.Role == "Modem / Router")
            .ThenByDescending(d => d.Role == "Máy này")
            .ThenBy(d => d.IpAddress, StringComparer.Ordinal)
            .ToList();
    }

    internal static async Task<MtuDiscoveryResult> FindOptimalMtuAsync(string targetHost = "1.1.1.1")
    {
        if (!IPAddress.TryParse(targetHost, out var ip)) ip = IPAddress.Parse("1.1.1.1");
        using var ping = new Ping();
        var options = new PingOptions(64, dontFragment: true);

        // Quick reachability check at 1252 payload (MTU 1280)
        var baseReply = await ping.SendPingAsync(ip, 1000, new byte[1252], options);
        if (baseReply.Status != IPStatus.Success)
            return new MtuDiscoveryResult(0, 0, "Không đo được MTU (mạng chặn ICMP hoặc chưa có Internet).");

        int low = 1252, high = 1472, bestPayload = 1252;
        while (low <= high)
        {
            int mid = (low + high) / 2;
            var reply = await ping.SendPingAsync(ip, 1000, new byte[mid], options);
            if (reply.Status == IPStatus.Success)
            {
                bestPayload = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        int mtu = bestPayload + 28;
        string advice = mtu == 1492
            ? "Đường truyền PPPoE chuẩn (VNPT/ISP): MTU tối ưu là 1492 (không bị phân mảnh gói tin)."
            : (mtu >= 1500
                ? "Đường truyền hỗ trợ MTU chuẩn đầy đủ 1500."
                : $"MTU tối ưu đo được là {mtu} (payload {bestPayload} byte). Nên đặt MTU = {mtu} trên modem/VPN để tránh phân mảnh gói.");
        return new MtuDiscoveryResult(mtu, bestPayload, advice);
    }

    internal static List<ExposedPortInfo> ScanExposedLocalPorts()
    {
        var listeners = IPGlobalProperties.GetIPGlobalProperties()
            .GetActiveTcpListeners()
            .Select(ep => (ep.Address.ToString(), ep.Port));
        return WifiDefenseLogic.AuditExposedPorts(listeners);
    }

    internal static async Task<(bool Ok, string Message)> EnableStealthLockdownAsync()
    {
        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        sb.AppendLine("Set-NetFirewallProfile -Profile Domain,Private,Public -Enabled True -DefaultInboundAction Block -DefaultOutboundAction Allow");
        sb.AppendLine("Get-NetFirewallRule -DisplayGroup 'File and Printer Sharing','Network Discovery' | Where-Object { $_.Profile -match 'Public|Any' } | Disable-NetFirewallRule");
        sb.AppendLine("Remove-NetFirewallRule -DisplayName 'ICTC-Stealth-Block-Risky-Ports' -ErrorAction SilentlyContinue");
        sb.AppendLine("New-NetFirewallRule -DisplayName 'ICTC-Stealth-Block-Risky-Ports' -Direction Inbound -Action Block -Protocol TCP -LocalPort 21,23,135,139,445,3389,5900,5985 -Profile Public");
        sb.AppendLine("Remove-NetFirewallRule -DisplayName 'ICTC-Stealth-Block-Ping' -ErrorAction SilentlyContinue");
        sb.AppendLine("New-NetFirewallRule -DisplayName 'ICTC-Stealth-Block-Ping' -Direction Inbound -Action Block -Protocol ICMPv4 -IcmpType 8 -Profile Public");
        sb.AppendLine("exit 0");

        var (ok, msg) = await RunElevatedScriptAsync(sb.ToString());
        return ok
            ? (true, "Đã kích hoạt Khóa cổng & Tàng hình (Tường lửa 3 lớp, chặn cổng 21/23/135/139/445/3389/5900/5985 và chặn dò ping trên Public).")
            : (false, msg);
    }

    private static string TrustedLanPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ICTC-WiFi-Connect", "trusted-lan.json");

    private static string TrustedNetworksPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ICTC-WiFi-Connect", "trusted-networks.json");

    private static string LicenseKeyPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ICTC-WiFi-Connect", "license.key");

    private static string LanAliasesPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ICTC-WiFi-Connect", "lan-aliases.json");

    internal static (long RxBytes, long TxBytes) GetWifiByteCounters()
    {
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                    && n.OperationalStatus == OperationalStatus.Up);
            if (nic is null) return (0, 0);
            var stats = nic.GetIPv4Statistics();
            return (stats.BytesReceived, stats.BytesSent);
        }
        catch { return (0, 0); }
    }

    internal static async Task<List<ConnectionFlow>> GetActiveConnectionFlowsAsync(string? filter = null)
    {
        var pidMap = new Dictionary<int, string>();
        foreach (var p in Process.GetProcesses())
        {
            try { pidMap[p.Id] = p.ProcessName; } catch { }
            finally { p.Dispose(); }
        }

        // Primary: Native Win32 iphlpapi.dll GetExtendedTcpTable (zero netstat.exe process spawn, ~1ms)
        try
        {
            var nativeFlows = await Task.Run(() => Services.NativeTcpTable.GetActiveTcpFlows(pidMap, filter));
            if (nativeFlows.Count > 0) return nativeFlows;
        }
        catch { }

        string output = await RunReadCommandAsync("netstat", "-ano", 5000);
        return WifiPowerLogic.ParseNetstatOutput(output, pidMap, filter);
    }

    internal static async Task<(bool Ok, string Message)> ApplyHostsBlocklistAsync(IEnumerable<string> domains)
    {
        string hostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");
        string existing = File.Exists(hostsPath) ? await File.ReadAllTextAsync(hostsPath) : string.Empty;
        var domainList = domains.ToList();
        string updated = WifiPowerLogic.BuildUpdatedHostsContent(existing, domainList);

        string tempPath = Path.Combine(Path.GetTempPath(), $"ictc-hosts-{Guid.NewGuid():N}.tmp");
        await File.WriteAllTextAsync(tempPath, updated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string safeTemp = WifiAdvisorLogic.EscapePowerShellSingleQuote(tempPath);
        string safeHosts = WifiAdvisorLogic.EscapePowerShellSingleQuote(hostsPath);
        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"Copy-Item -LiteralPath '{safeTemp}' -Destination '{safeHosts}' -Force");
        sb.AppendLine($"Remove-Item -LiteralPath '{safeTemp}' -Force -ErrorAction SilentlyContinue");
        sb.AppendLine("ipconfig /flushdns | Out-Null");
        sb.AppendLine("exit 0");

        var (ok, msg) = await RunElevatedScriptAsync(sb.ToString());
        if (!ok) { try { File.Delete(tempPath); } catch { } return (false, msg); }
        return domainList.Count == 0
            ? (true, "Đã gỡ toàn bộ danh sách chặn web và làm mới DNS (Mở hết).")
            : (true, $"Đã áp dụng chặn {domainList.Count} tên miền/dịch vụ và làm mới DNS.");
    }

    internal static Task<(bool Ok, string Message)> ApplySafeDnsPresetAsync(string interfaceAlias, SafeDnsPreset preset) =>
        ApplyCustomDnsAsync(interfaceAlias, new DnsRaceResult(preset.Label, preset.PrimaryIp, preset.SecondaryIp, preset.DohTemplate, 0, 0, true));

    internal static Dictionary<string, string> LoadLanAliases()
    {
        try
        {
            if (!File.Exists(LanAliasesPath)) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(LanAliasesPath))
                ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch { return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
    }

    internal static void SaveLanAlias(string mac, string alias)
    {
        if (string.IsNullOrWhiteSpace(mac)) return;
        string? dir = Path.GetDirectoryName(LanAliasesPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var map = LoadLanAliases();
        string key = mac.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(alias)) map.Remove(key);
        else map[key] = alias.Trim();
        File.WriteAllText(LanAliasesPath, JsonSerializer.Serialize(map));
    }

    // Embedded ECDSA P-256 SubjectPublicKeyInfo (replace with your production signing public key before commercial launch)
    internal static readonly byte[] OfficialLicensePublicKeySpki = Convert.FromBase64String(
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEq2Ry063qI3kGBkdk9Fwd8MJx5glpFQkGuKXoFEmJ5RmaSw9lPuSWH2lYuZy3kUv+126rTMb2brDSlPvLXk9HKw==");

    internal static async Task<string?> GetGatewayMacAsync(string? gatewayIp)
    {
        if (string.IsNullOrWhiteSpace(gatewayIp)) return null;
        string arpOut = await RunReadCommandAsync("arp", "-a", 4000);
        return WifiAdvisorLogic.ParseArpTable(arpOut)
            .FirstOrDefault(e => string.Equals(e.IpAddress, gatewayIp, StringComparison.Ordinal))?.MacAddress;
    }

    internal static List<TrustedNetworkFingerprint> LoadTrustedNetworks()
    {
        try
        {
            if (!File.Exists(TrustedNetworksPath)) return new List<TrustedNetworkFingerprint>();
            return JsonSerializer.Deserialize<List<TrustedNetworkFingerprint>>(File.ReadAllText(TrustedNetworksPath)) ?? new();
        }
        catch { return new List<TrustedNetworkFingerprint>(); }
    }

    internal static void SaveTrustedNetwork(TrustedNetworkFingerprint entry)
    {
        string? dir = Path.GetDirectoryName(TrustedNetworksPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var list = LoadTrustedNetworks();
        list.RemoveAll(x => string.Equals(x.Ssid, entry.Ssid, StringComparison.Ordinal));
        list.Add(entry);
        File.WriteAllText(TrustedNetworksPath, JsonSerializer.Serialize(list));
    }

    internal static string LoadSavedLicenseKey()
    {
        try { return File.Exists(LicenseKeyPath) ? File.ReadAllText(LicenseKeyPath).Trim() : string.Empty; }
        catch { return string.Empty; }
    }

    internal static void SaveLicenseKey(string key)
    {
        string? dir = Path.GetDirectoryName(LicenseKeyPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(LicenseKeyPath, key.Trim());
    }

    internal static HashSet<string> LoadTrustedLanMacs()
    {
        try
        {
            if (!File.Exists(TrustedLanPath)) return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(TrustedLanPath)) ?? new List<string>();
            return new HashSet<string>(list.Select(m => m.Trim().ToLowerInvariant()), StringComparer.OrdinalIgnoreCase);
        }
        catch { return new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
    }

    internal static void SaveTrustedLanMacs(IEnumerable<string> macs)
    {
        string? dir = Path.GetDirectoryName(TrustedLanPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var clean = macs.Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m.Trim().ToLowerInvariant()).Distinct().ToList();
        File.WriteAllText(TrustedLanPath, JsonSerializer.Serialize(clean));
    }

    internal static void OpenRouterAdmin(string? gatewayIp)
    {
        string target = IPAddress.TryParse(gatewayIp, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            ? $"http://{ip}"
            : "http://192.168.1.1";
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    internal static async Task<(bool Ok, string Message)> SetProfileAutoConnectAsync(string profileName, bool autoConnect)
    {
        if (string.IsNullOrWhiteSpace(profileName) || profileName.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            return (false, "Tên cấu hình Wi-Fi không hợp lệ.");

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "netsh",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            }
        };
        process.StartInfo.ArgumentList.Add("wlan");
        process.StartInfo.ArgumentList.Add("set");
        process.StartInfo.ArgumentList.Add("profileparameter");
        process.StartInfo.ArgumentList.Add($"name={profileName}");
        process.StartInfo.ArgumentList.Add($"connectionmode={(autoConnect ? "auto" : "manual")}");

        process.Start();
        using var cts = new CancellationTokenSource(6000);
        try { await process.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { }
            return (false, "Hết thời gian cập nhật chế độ tự kết nối.");
        }

        return process.ExitCode == 0
            ? (true, autoConnect ? $"Đã bật tự động kết nối cho \"{profileName}\"." : $"Đã tắt tự động kết nối cho \"{profileName}\" (chỉ nối thủ công).")
            : (false, $"Không đổi được chế độ tự kết nối cho \"{profileName}\" (mã {process.ExitCode}).");
    }

    internal static async Task<(bool Healed, string Message)> HealConnectionOnceAsync(bool preferStrongest, bool forceReconnect)
    {
        var ctx = await GetActiveWifiContextAsync();
        bool needHeal = forceReconnect || ctx is null || string.IsNullOrEmpty(ctx.ConnectedSsid);
        string reason = forceReconnect ? "làm mới thủ công" : "mất kết nối Wi-Fi";

        if (!needHeal && ctx is not null && !string.IsNullOrEmpty(ctx.GatewayIp))
        {
            var quickPing = await MeasureGatewayLatencyAsync(ctx.GatewayIp, 3);
            if (quickPing is not null && quickPing.Received == 0)
            {
                needHeal = true;
                reason = "treo kết nối (mất 100% gói tới modem)";
            }
        }

        if (!needHeal)
            return (false, $"[{DateTime.Now:HH:mm:ss}] Wi-Fi \"{ctx?.ConnectedSsid}\" đang ổn định (sóng {ctx?.SignalPercent ?? 0}%).");

        var profiles = NativeWifi.Profiles().Select(p => p.Name).ToList();
        var visible = NativeWifi.Scan().Select(n => (n.Ssid, n.SignalValue)).ToList();
        var best = WifiAdvisorLogic.PickBestReconnectProfile(profiles, visible, preferStrongest);
        if (best is null)
            return (false, $"[{DateTime.Now:HH:mm:ss}] Phát hiện {reason}, nhưng không thấy mạng Wi-Fi đã lưu nào trong vùng phủ sóng.");

        if (ctx is not null && !string.IsNullOrEmpty(ctx.ConnectedSsid))
        {
            try { NativeWifi.Disconnect(); } catch { }
            await Task.Delay(1200);
        }

        NativeWifi.ConnectExistingProfile(best.ProfileName);
        try { await RunReadCommandAsync("ipconfig", "/flushdns", 4000); } catch { }

        return (true, $"[{DateTime.Now:HH:mm:ss}] Phát hiện {reason} → Đã tự nối lại \"{best.ProfileName}\" (sóng {best.SignalPercent}%) và làm mới DNS.");
    }
}

internal sealed class WifiAutoHealer
{
    private CancellationTokenSource? _cts;
    private DateTime _lastHealUtc = DateTime.MinValue;
    private readonly AutoHealStateMachine _sm = new();

    internal bool IsRunning => _cts is not null && !_cts.IsCancellationRequested;

    internal void Start(bool preferStrongest, Action<string> onStatus)
    {
        Stop();
        _sm.Reset();
        var cts = new CancellationTokenSource();
        _cts = cts;
        onStatus($"[{DateTime.Now:HH:mm:ss}] Đã bật Auto-Heal (EWMA + Hysteresis chống nhảy sóng, kiểm tra mỗi 15 giây).");

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    if ((DateTime.UtcNow - _lastHealUtc).TotalSeconds < _sm.CurrentBackoffSeconds) continue;
                    try
                    {
                        var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
                        bool connected = ctx is not null && !string.IsNullOrEmpty(ctx.ConnectedSsid);
                        bool hung = false;
                        if (connected && !string.IsNullOrEmpty(ctx!.GatewayIp))
                        {
                            var ping = await WifiAdvisor.MeasureGatewayLatencyAsync(ctx.GatewayIp, 3);
                            if (ping is not null && ping.Received == 0) hung = true;
                        }

                        var profiles = NativeWifi.Profiles().Select(p => p.Name).ToList();
                        var visible = NativeWifi.Scan().Select(n => (n.Ssid, n.SignalValue)).ToList();
                        var best = WifiAdvisorLogic.PickBestReconnectProfile(profiles, visible, preferStrongest);

                        var (shouldSwitch, reason) = _sm.EvaluateSample(connected, hung, ctx?.SignalPercent ?? 0, best, ctx?.ConnectedSsid);
                        if (!shouldSwitch)
                        {
                            onStatus($"[{DateTime.Now:HH:mm:ss}] {ctx?.ConnectedSsid ?? "Wi-Fi"}: {reason}");
                            continue;
                        }

                        if (best is null)
                        {
                            _sm.RecordOutcome(false);
                            onStatus($"[{DateTime.Now:HH:mm:ss}] Phát hiện {reason}, chưa thấy mạng đã lưu nào (thử lại sau {_sm.CurrentBackoffSeconds}s).");
                            continue;
                        }

                        if (connected)
                        {
                            try { NativeWifi.Disconnect(); } catch { }
                            await Task.Delay(1200, cts.Token);
                        }
                        NativeWifi.ConnectExistingProfile(best.ProfileName);
                        try { await WifiAdvisor.RunReadCommandAsync("ipconfig", "/flushdns", 4000); } catch { }
                        _lastHealUtc = DateTime.UtcNow;
                        _sm.RecordOutcome(true);
                        onStatus($"[{DateTime.Now:HH:mm:ss}] {reason} → Đã nối lại \"{best.ProfileName}\" (sóng {best.SignalPercent}%) & làm mới DNS.");
                    }
                    catch (OperationCanceledException) { break; }
                    catch (Exception ex)
                    {
                        _sm.RecordOutcome(false);
                        onStatus($"[{DateTime.Now:HH:mm:ss}] Lỗi Auto-Heal: {ex.Message} (backoff {_sm.CurrentBackoffSeconds}s)");
                    }
                }
            }
            catch (OperationCanceledException) { }
        }, cts.Token);
    }

    internal void Stop()
    {
        if (_cts is null) return;
        try { _cts.Cancel(); } catch { }
        try { _cts.Dispose(); } catch { }
        _cts = null;
    }
}

internal sealed class WifiDefenseGuard
{
    private CancellationTokenSource? _cts;
    internal bool IsRunning => _cts is not null && !_cts.IsCancellationRequested;

    internal void Start(Action<string, bool> onEvent)
    {
        Stop();
        var cts = new CancellationTokenSource();
        _cts = cts;
        onEvent($"[{DateTime.Now:HH:mm:ss}] Đã bật Giám sát phòng thủ nền (ARP Spoofing · Evil Twin mỗi 20s).", false);

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    try
                    {
                        var ctx = await WifiAdvisor.GetActiveWifiContextAsync();
                        var (arp, evil) = await WifiAdvisor.RunPublicThreatScanAsync(ctx);
                        if (arp.HasThreat) onEvent($"[{DateTime.Now:HH:mm:ss}] ⚠ {arp.Title}: {arp.Detail}", true);
                        if (evil.HasThreat) onEvent($"[{DateTime.Now:HH:mm:ss}] ⚠ {evil.Title}: {evil.Detail}", true);
                        if (!arp.HasThreat && !evil.HasThreat)
                            onEvent($"[{DateTime.Now:HH:mm:ss}] ✓ Quét phòng thủ định kỳ: Không có ARP Spoofing / Evil Twin.", false);
                    }
                    catch (OperationCanceledException) { break; }
                    catch (Exception ex)
                    {
                        onEvent($"[{DateTime.Now:HH:mm:ss}] Lỗi quét phòng thủ: {ex.Message}", false);
                    }
                }
            }
            catch (OperationCanceledException) { }
        }, cts.Token);
    }

    internal void Stop()
    {
        if (_cts is null) return;
        try { _cts.Cancel(); } catch { }
        try { _cts.Dispose(); } catch { }
        _cts = null;
    }
}
