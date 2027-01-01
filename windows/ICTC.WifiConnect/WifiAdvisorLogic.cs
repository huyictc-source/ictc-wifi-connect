using System.Text.RegularExpressions;

namespace ICTC.WifiConnect;

internal sealed record BssidChannelInfo(
    string Ssid,
    string Bssid,
    int SignalPercent,
    int Channel,
    string RadioType,
    string Band,
    int ChannelWidthMhz = 20,
    bool WpsEnabled = false,
    int? RssiDbm = null);

internal sealed record BeaconIeInfo(int ChannelWidthMhz, bool WpsEnabled);

internal sealed record ChannelScore(int Channel, double InterferenceScore, int SameChannelCount);

internal sealed record ChannelRecommendation(
    string Band,
    int CurrentChannel,
    int SameChannelCount,
    int RecommendedChannel,
    string Advice,
    List<ChannelScore>? Scores = null);

internal sealed record LatencyStats(
    int Sent,
    int Received,
    double LossRate,
    long MinMs,
    int AvgMs,
    long MaxMs,
    double JitterMs,
    string QualityLabel,
    List<long>? Samples = null);

internal sealed record LinkQualityMetrics(
    double RssiDbm,
    double NoiseFloorDbm,
    double SnrDb,
    double MosScore,
    string Grade);

internal sealed record NetworkSnapshot(
    string InterfaceAlias,
    string NetworkCategory,
    List<string> DnsServers,
    bool IsDhcpDns,
    DateTime CapturedAtUtc);

internal sealed record DnsRaceResult(
    string Provider,
    string PrimaryIp,
    string SecondaryIp,
    string DohTemplate,
    double P50Ms,
    double P95Ms,
    bool Reachable);

internal sealed record ArpEntry(string IpAddress, string MacAddress);

internal sealed record ThreatAlert(bool HasThreat, string Severity, string Title, string Detail);

internal sealed record LanDevice(string IpAddress, string MacAddress, string Vendor, string Hostname, string Role);

internal sealed record RoomMeasurement(
    string RoomName,
    string Band,
    int Channel,
    int SignalPercent,
    long LinkMbps,
    int PingMs,
    double JitterMs,
    string Rating);

internal sealed record MtuDiscoveryResult(int OptimalMtu, int MaxPayload, string Advice);

internal sealed record SecurityCheckItem(string Name, bool Passed, string Detail);

internal sealed record SecurityAuditReport(
    int PassedCount,
    int TotalCount,
    string OverallLevel,
    List<SecurityCheckItem> Items,
    string Summary);

internal sealed record DiagnosticSummary(
    string Headline,
    List<string> Findings,
    List<string> RouterChecklist);

internal sealed record ReconnectCandidate(string ProfileName, int SignalPercent);

internal static class WifiAdvisorLogic
{
    private static readonly int[] Channels24 = { 1, 6, 11 };
    private static readonly int[] Channels5 = { 36, 40, 44, 48, 149, 153, 157, 161 };
    private static readonly int[] Channels6Psc = { 5, 21, 37, 53, 69, 85, 101, 117, 133, 149, 165, 181, 197, 213 };
    private static readonly Regex SsidRegex = new(@"^\s*SSID\s+\d+\s*:\s*(.*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex BssidRegex = new(@"^\s*BSSID\s+\d+\s*:\s*([0-9a-fA-F:]{17})\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SignalRegex = new(@":\s*(\d{1,3})\s*%", RegexOptions.Compiled);
    private static readonly Regex RadioRegex = new(@":\s*(802\.11[a-zA-Z0-9/]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // Multi-locale channel header support (EN/VI/FR/ES/DE/JA/KO/ZH)
    private static readonly Regex ChannelRegex = new(@"(?:Channel|Kênh|Canal|Kanal|チャネル|채널|频道|頻道)\s*:\s*(\d{1,3})\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Band6Regex = new(@"\b6\s*GHz\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FallbackTrailingIntRegex = new(@":\s*(\d{1,3})\s*$", RegexOptions.Compiled);

    internal static (int Channel, string Band) ChannelFromFrequencyKhz(uint freqKhz)
    {
        uint mhz = freqKhz / 1000;
        if (mhz is >= 2412 and <= 2472) return ((int)((mhz - 2407) / 5), "2.4 GHz");
        if (mhz == 2484) return (14, "2.4 GHz");
        if (mhz is >= 5170 and <= 5885) return ((int)((mhz - 5000) / 5), "5 GHz");
        if (mhz is >= 5955 and <= 7115) return ((int)((mhz - 5950) / 5), "6 GHz");
        return (0, "Khác");
    }

    internal static BeaconIeInfo ParseBeaconInformationElements(ReadOnlySpan<byte> ieBlob)
    {
        int width = 20;
        bool wps = false;
        int i = 0;
        while (i + 2 <= ieBlob.Length)
        {
            byte id = ieBlob[i];
            byte len = ieBlob[i + 1];
            i += 2;
            if (i + len > ieBlob.Length) break;
            var payload = ieBlob.Slice(i, len);

            // Element ID 61: HT Operation IE -> Secondary Channel Offset (bits 0-1 of byte 1)
            if (id == 61 && len >= 2 && (payload[1] & 0x03) != 0 && width < 40)
                width = 40;

            // Element ID 192: VHT Operation IE -> Channel Width (byte 0: 1=80MHz, 2=160MHz, 3=80+80MHz)
            if (id == 192 && len >= 1)
            {
                if (payload[0] == 1 && width < 80) width = 80;
                else if (payload[0] is 2 or 3 && width < 160) width = 160;
            }

            // Element ID 221: Vendor Specific -> Microsoft/Wi-Fi Alliance WPS OUI 00-50-F2-04
            if (id == 221 && len >= 4 && payload[0] == 0x00 && payload[1] == 0x50 && payload[2] == 0xF2 && payload[3] == 0x04)
                wps = true;

            i += len;
        }
        return new BeaconIeInfo(width, wps);
    }

    internal static string BandFromChannel(int channel, bool is6GhzHint = false)
    {
        if (is6GhzHint && channel is >= 1 and <= 233) return "6 GHz";
        return channel switch
        {
            >= 1 and <= 14 => "2.4 GHz",
            >= 32 and <= 177 => "5 GHz",
            >= 178 and <= 233 => "6 GHz",
            _ => "Khác"
        };
    }

    internal static List<BssidChannelInfo> ParseNetshBssids(string output)
    {
        var result = new List<BssidChannelInfo>();
        if (string.IsNullOrWhiteSpace(output)) return result;

        string currentSsid = string.Empty;
        string? bssid = null;
        int signal = -1;
        int channel = 0;
        string radio = string.Empty;
        bool is6Ghz = false;
        bool sawRadio = false;

        void Flush()
        {
            if (!string.IsNullOrEmpty(bssid) && channel > 0)
            {
                result.Add(new BssidChannelInfo(
                    string.IsNullOrEmpty(currentSsid) ? "(Mạng ẩn)" : currentSsid,
                    bssid,
                    Math.Clamp(signal < 0 ? 0 : signal, 0, 100),
                    channel,
                    string.IsNullOrEmpty(radio) ? "802.11" : radio,
                    BandFromChannel(channel, is6Ghz)));
            }
            bssid = null;
            signal = -1;
            channel = 0;
            radio = string.Empty;
            is6Ghz = false;
            sawRadio = false;
        }

        foreach (string rawLine in output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
        {
            var ssidMatch = SsidRegex.Match(rawLine);
            if (ssidMatch.Success)
            {
                Flush();
                currentSsid = ssidMatch.Groups[1].Value.Trim();
                continue;
            }

            var bssidMatch = BssidRegex.Match(rawLine);
            if (bssidMatch.Success)
            {
                Flush();
                bssid = bssidMatch.Groups[1].Value.Trim().ToLowerInvariant();
                continue;
            }

            if (bssid is null) continue;

            if (Band6Regex.IsMatch(rawLine)) is6Ghz = true;

            var sigMatch = SignalRegex.Match(rawLine);
            if (sigMatch.Success && int.TryParse(sigMatch.Groups[1].Value, out int sigVal))
            {
                signal = sigVal;
                continue;
            }

            var radioMatch = RadioRegex.Match(rawLine);
            if (radioMatch.Success)
            {
                radio = radioMatch.Groups[1].Value.Trim();
                sawRadio = true;
                continue;
            }

            var chMatch = ChannelRegex.Match(rawLine);
            if (chMatch.Success && int.TryParse(chMatch.Groups[1].Value, out int chVal))
            {
                channel = chVal;
                continue;
            }

            // Locale-agnostic fallback: first bare integer 1..233 after Radio type line
            if (sawRadio && channel == 0)
            {
                var fb = FallbackTrailingIntRegex.Match(rawLine);
                if (fb.Success && int.TryParse(fb.Groups[1].Value, out int fbCh) && fbCh is >= 1 and <= 233)
                    channel = fbCh;
            }
        }

        Flush();
        return result;
    }

    internal static double SignalPercentToRssiDbm(int signalPercent) =>
        (Math.Clamp(signalPercent, 0, 100) / 2.0) - 100.0;

    internal static double SignalPercentToLinearPower(int signalPercent)
    {
        // Linear interference power relative to -95 dBm thermal noise floor
        double rssi = SignalPercentToRssiDbm(signalPercent);
        return Math.Pow(10.0, (rssi - (-95.0)) / 10.0);
    }

    internal static double SpectralOverlapWeight(int channelDiff, string band, int channelWidthMhz)
    {
        int diff = Math.Abs(channelDiff);
        if (band == "2.4 GHz")
        {
            double span = channelWidthMhz >= 40 ? 1.5 : 1.0;
            double scaled = diff / span;
            return scaled switch
            {
                <= 0.01 => 1.00,
                <= 1.0 => 0.78,
                <= 2.0 => 0.52,
                <= 3.0 => 0.28,
                <= 4.0 => 0.08,
                _ => 0.0
            };
        }
        // 5 GHz & 6 GHz: 1 channel step = 5 MHz; 20MHz=4 steps, 40MHz=8, 80MHz=16, 160MHz=32
        int halfWidthSteps = Math.Max(4, channelWidthMhz / 5);
        if (diff == 0) return 1.0;
        if (diff < halfWidthSteps) return 0.75; // Co-channel overlap inside wide channel (40/80/160 MHz)
        if (diff <= halfWidthSteps + 4) return 0.25; // Adjacent-channel skirt
        return 0.0;
    }

    internal static ChannelRecommendation RecommendChannel(
        IEnumerable<BssidChannelInfo> networks,
        string currentBand,
        int currentChannel,
        string? excludeSelfSsid = null,
        int channelWidthMhz = 0)
    {
        var allOnBand = networks.Where(n => n.Band == currentBand).ToList();
        var interferers = string.IsNullOrEmpty(excludeSelfSsid)
            ? allOnBand
            : allOnBand.Where(n => !string.Equals(n.Ssid, excludeSelfSsid, StringComparison.Ordinal)).ToList();
        int sameCount = currentChannel > 0 ? allOnBand.Count(n => n.Channel == currentChannel) : 0;

        int[]? candidates = currentBand switch
        {
            "2.4 GHz" => Channels24,
            "5 GHz" => Channels5,
            "6 GHz" => Channels6Psc,
            _ => null
        };
        if (candidates is null)
            return new ChannelRecommendation(currentBand, currentChannel, sameCount, currentChannel,
                "Chưa xác định được băng tần để gợi ý kênh.");

        int width = channelWidthMhz > 0 ? channelWidthMhz : (currentBand == "2.4 GHz" ? 20 : 80);
        var scores = new List<ChannelScore>();
        foreach (int candidate in candidates)
        {
            double score = 0;
            foreach (var net in interferers)
            {
                double w = SpectralOverlapWeight(net.Channel - candidate, currentBand, width);
                if (w > 0) score += SignalPercentToLinearPower(net.SignalPercent) * w;
            }
            int same = interferers.Count(n => n.Channel == candidate);
            // Compress linear power sum to intuitive 0..1000 RF interference index
            double index = score <= 0 ? 0 : Math.Round(10.0 * Math.Log10(1.0 + score), 1);
            scores.Add(new ChannelScore(candidate, index, same));
        }

        var best = scores.OrderBy(s => s.InterferenceScore).ThenBy(s => s.SameChannelCount).First();
        string advice = currentChannel == best.Channel && sameCount <= 2
            ? $"Kênh {currentChannel} ({currentBand}, {width} MHz) đang tối ưu nhất theo mô hình RF CCI+ACI (chỉ số nhiễu {best.InterferenceScore:0.#} dB)."
            : $"Kênh {currentChannel} ({currentBand}) đang nhiễu ({sameCount} trạm). Mô hình RF CCI+ACI ({width} MHz) gợi ý chuyển sang kênh {best.Channel} (nhiễu thấp nhất: {best.InterferenceScore:0.#} dB).";
        return new ChannelRecommendation(currentBand, currentChannel, sameCount, best.Channel, advice, scores);
    }

    internal static LinkQualityMetrics ComputeLinkQuality(
        int signalPercent,
        IEnumerable<BssidChannelInfo> sameBandInterferers,
        int currentChannel,
        string band,
        LatencyStats? latency)
    {
        double rssi = SignalPercentToRssiDbm(signalPercent);
        double intPower = 0;
        foreach (var ap in sameBandInterferers)
        {
            double w = SpectralOverlapWeight(ap.Channel - currentChannel, band, band == "2.4 GHz" ? 20 : 80);
            if (w > 0) intPower += SignalPercentToLinearPower(ap.SignalPercent) * w * 0.05;
        }
        double noiseFloor = Math.Round(-95.0 + 10.0 * Math.Log10(1.0 + intPower), 1);
        double snr = Math.Round(Math.Max(0, rssi - noiseFloor), 1);

        // ITU-T G.107 simplified E-Model R-Factor -> MOS (1.0 .. 4.5)
        double rFactor = 93.2;
        if (latency is not null)
        {
            double effectiveDelay = latency.AvgMs + latency.JitterMs * 2.0;
            rFactor -= effectiveDelay * 0.024 + (effectiveDelay > 160 ? (effectiveDelay - 160) * 0.11 : 0);
            rFactor -= latency.LossRate * 100.0 * 2.5;
        }
        if (snr < 25) rFactor -= (25 - snr) * 1.1;
        rFactor = Math.Clamp(rFactor, 0, 100);
        double mos = rFactor <= 0 ? 1.0 : Math.Round(Math.Clamp(1.0 + 0.035 * rFactor + 7e-6 * rFactor * (rFactor - 60) * (100 - rFactor), 1.0, 4.5), 2);

        string grade = mos >= 4.1 ? "Xuất sắc (Họp/Game mượt)"
            : (mos >= 3.6 ? "Tốt (Ổn định)"
            : (mos >= 3.0 ? "Trung bình (Có thể giật nhẹ)" : "Kém (Dễ rớt cuộc họp)"));
        return new LinkQualityMetrics(rssi, noiseFloor, snr, mos, grade);
    }

    internal static LatencyStats ComputeLatencyStats(int sent, IReadOnlyList<long> samples)
    {
        if (sent <= 0) sent = 1;
        int received = samples.Count;
        double lossRate = Math.Clamp((double)(sent - received) / sent, 0.0, 1.0);
        if (received == 0)
            return new LatencyStats(sent, 0, 1.0, 0, 0, 0, 0, "Không phản hồi", new List<long>());

        long min = samples.Min();
        long max = samples.Max();
        int avg = (int)Math.Round(samples.Average());
        // RFC 3550 smoothed interarrival jitter: J_i = J_{i-1} + (|D| - J_{i-1}) / 16
        double rfcJitter = 0;
        for (int i = 1; i < received; i++)
        {
            double diff = Math.Abs(samples[i] - samples[i - 1]);
            rfcJitter = i == 1 ? diff : rfcJitter + (diff - rfcJitter) / 16.0;
        }
        double jitter = Math.Round(rfcJitter, 1);

        string label = (lossRate >= 0.10 || avg >= 50 || jitter >= 20)
            ? "Kém (Chập chờn)"
            : (lossRate > 0 || avg >= 15 || jitter >= 8)
                ? "Trung bình (Có nhiễu)"
                : "Tốt (Ổn định)";

        return new LatencyStats(sent, received, lossRate, min, avg, max, jitter, label, samples.ToList());
    }

    internal static string AnalyzeDualHop(LatencyStats? gateway, LatencyStats? internet)
    {
        if (gateway is null) return "Chưa đo được Gateway nội bộ.";
        if (internet is null) return "Chỉ đo nội bộ (Gateway).";
        bool gwBad = gateway.LossRate >= 0.05 || gateway.AvgMs >= 20 || gateway.JitterMs >= 10;
        bool netBad = internet.LossRate >= 0.05 || internet.AvgMs >= 80 || internet.JitterMs >= 25;
        if (!gwBad && !netBad)
            return $"Cả Wi-Fi nội bộ ({gateway.AvgMs} ms) và đường truyền Internet ({internet.AvgMs} ms) đều ổn định.";
        if (!gwBad && netBad)
            return $"Wi-Fi trong nhà TỐT ({gateway.AvgMs} ms), nhưng Internet ra ngoài chậm/mất gói ({internet.AvgMs} ms, mất {internet.LossRate:P0}) → Khả năng cao lỗi từ đường quang / nhà mạng (ISP).";
        if (gwBad && netBad)
            return $"Cả Wi-Fi nội bộ ({gateway.AvgMs} ms, Jitter {gateway.JitterMs} ms) và Internet đều kém → Nguyên nhân gốc nằm ở sóng Wi-Fi / nhiễu kênh / cục Mesh trong nhà.";
        return $"Wi-Fi nội bộ hơi dao động ({gateway.AvgMs} ms, Jitter {gateway.JitterMs} ms) — nên tối ưu kênh sóng hoặc vị trí Mesh.";
    }

    internal static List<DnsRaceResult> RankDnsResults(IEnumerable<DnsRaceResult> results) =>
        results.OrderByDescending(r => r.Reachable).ThenBy(r => r.P50Ms).ThenBy(r => r.P95Ms).ToList();

    internal static double Percentile(IReadOnlyList<double> values, double p)
    {
        if (values.Count == 0) return 9999;
        var sorted = values.OrderBy(v => v).ToArray();
        int idx = (int)Math.Clamp(Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1);
        return Math.Round(sorted[idx], 1);
    }

    internal static List<ArpEntry> ParseArpTable(string arpOutput)
    {
        var list = new List<ArpEntry>();
        if (string.IsNullOrWhiteSpace(arpOutput)) return list;
        var rx = new Regex(@"^\s*(\d{1,3}(?:\.\d{1,3}){3})\s+([0-9a-fA-F]{2}(?:-[0-9a-fA-F]{2}){5})\s+", RegexOptions.Compiled);
        foreach (string line in arpOutput.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var m = rx.Match(line);
            if (!m.Success) continue;
            string ip = m.Groups[1].Value;
            string mac = m.Groups[2].Value.ToLowerInvariant().Replace('-', ':');
            if (mac == "ff:ff:ff:ff:ff:ff" || mac.StartsWith("01:00:5e:")) continue; // ignore broadcast/multicast
            list.Add(new ArpEntry(ip, mac));
        }
        return list;
    }

    internal static ThreatAlert DetectArpSpoofing(IReadOnlyList<ArpEntry> entries, string? gatewayIp, string? previousGatewayMac = null)
    {
        if (entries.Count == 0)
            return new ThreatAlert(false, "An toàn", "ARP Table", "Chưa có dữ liệu bảng ARP để phân tích.");

        if (!string.IsNullOrEmpty(gatewayIp))
        {
            var gw = entries.FirstOrDefault(e => e.IpAddress == gatewayIp);
            if (gw is not null && !string.IsNullOrEmpty(previousGatewayMac) && !string.Equals(gw.MacAddress, previousGatewayMac, StringComparison.OrdinalIgnoreCase))
                return new ThreatAlert(true, "Nguy hiểm", "Phát hiện đổi MAC Gateway!",
                    $"Địa chỉ MAC của modem {gatewayIp} vừa đổi đột ngột ({previousGatewayMac} → {gw.MacAddress}). Nghi ngờ tấn công ARP Spoofing / nghe lén MITM!");
        }

        var duplicateGroups = entries
            .GroupBy(e => e.MacAddress)
            .Where(g => g.Select(x => x.IpAddress).Distinct().Count() > 1)
            .ToList();

        foreach (var g in duplicateGroups)
        {
            var ips = g.Select(x => x.IpAddress).Distinct().ToList();
            if (!string.IsNullOrEmpty(gatewayIp) && ips.Contains(gatewayIp))
                return new ThreatAlert(true, "Nguy hiểm", "Cảnh báo ARP Spoofing (Trùng MAC Gateway)!",
                    $"MAC {g.Key} đang mạo danh cùng lúc nhiều IP ({string.Join(", ", ips)}) bao gồm cả Gateway {gatewayIp}!");
        }

        return new ThreatAlert(false, "An toàn", "ARP Spoofing / MITM", $"Không phát hiện giả mạo MAC trong {entries.Count} mục bảng ARP.");
    }

    internal static ThreatAlert DetectEvilTwin(
        string? connectedSsid,
        string? connectedSecurity,
        IReadOnlyList<(string Ssid, string Security, int Signal)> nearbyNetworks,
        IReadOnlyList<BssidChannelInfo>? bssidDetails = null)
    {
        if (string.IsNullOrWhiteSpace(connectedSsid))
            return new ThreatAlert(false, "An toàn", "Evil Twin / Rogue AP", "Chưa kết nối Wi-Fi.");

        bool connSecure = !string.IsNullOrEmpty(connectedSecurity)
            && !connectedSecurity.Equals("Mở", StringComparison.OrdinalIgnoreCase)
            && !connectedSecurity.Contains("Open", StringComparison.OrdinalIgnoreCase);

        if (connSecure && nearbyNetworks.Any(n => string.Equals(n.Ssid, connectedSsid, StringComparison.Ordinal)
            && (n.Security.Equals("Mở", StringComparison.OrdinalIgnoreCase)
                || n.Security.Contains("Open", StringComparison.OrdinalIgnoreCase)
                || n.Security.Contains("WEP", StringComparison.OrdinalIgnoreCase))))
        {
            return new ThreatAlert(true, "Nguy hiểm", "Nghi ngờ Wi-Fi giả mạo (Evil Twin)!",
                $"Phát hiện trạm phát cùng tên \"{connectedSsid}\" nhưng hạ cấp bảo mật xuống Mở/WEP đang phát song song!");
        }

        // OUI vendor mismatch check across same-SSID BSSIDs (detects Rogue AP from foreign vendor/IoT board)
        if (bssidDetails is not null)
        {
            var sameSsidBssids = bssidDetails
                .Where(b => string.Equals(b.Ssid, connectedSsid, StringComparison.Ordinal))
                .ToList();
            if (sameSsidBssids.Count >= 2)
            {
                var vendors = sameSsidBssids
                    .Select(b => LookupOuiVendor(b.Bssid))
                    .Where(v => v != "Thiết bị mạng" && v != "Không rõ")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (vendors.Count >= 2 && vendors.Any(v => v.Contains("Espressif") || v.Contains("MAC ngẫu nhiên")))
                {
                    return new ThreatAlert(true, "Cảnh báo", "Nghi ngờ Rogue AP (Khác hãng OUI)!",
                        $"Cùng SSID \"{connectedSsid}\" nhưng phát từ các thiết bị khác hãng ({string.Join(", ", vendors)}) — kiểm tra nguy cơ trạm phát giả mạo!");
                }
            }
        }

        return new ThreatAlert(false, "An toàn", "Evil Twin / Rogue AP", $"Không phát hiện trạm phát giả mạo hoặc hạ cấp bảo mật cho \"{connectedSsid}\".");
    }

    internal static string EscapePowerShellSingleQuote(string input) =>
        (input ?? string.Empty).Replace("'", "''");

    internal static SecurityAuditReport EvaluateSecurity(
        bool isConnected,
        string? encryption,
        string? networkCategory,
        bool? publicFirewallOn,
        bool? fileSharingBlocked,
        bool? secureDnsConfigured)
    {
        var items = new List<SecurityCheckItem>();

        bool encSafe = !isConnected || (!string.IsNullOrWhiteSpace(encryption)
            && !encryption.Equals("Mở", StringComparison.OrdinalIgnoreCase)
            && !encryption.Contains("Open", StringComparison.OrdinalIgnoreCase)
            && !encryption.Contains("WEP", StringComparison.OrdinalIgnoreCase));
        items.Add(new SecurityCheckItem(
            "Mã hóa Wi-Fi",
            encSafe,
            !isConnected
                ? "Chưa kết nối Wi-Fi."
                : (encSafe ? $"An toàn ({encryption})." : $"CẢNH BÁO: Mạng không mã hóa hoặc yếu ({encryption}) — dễ bị nghe lén!")));

        bool catPublic = string.Equals(networkCategory, "Public", StringComparison.OrdinalIgnoreCase);
        items.Add(new SecurityCheckItem(
            "Hồ sơ mạng Windows (Public)",
            catPublic,
            string.IsNullOrWhiteSpace(networkCategory)
                ? "Không đọc được hồ sơ mạng hiện tại."
                : (catPublic
                    ? "Đang đặt Public — chặn máy lạ dò tìm máy tính này."
                    : $"Đang đặt {networkCategory} — nếu dùng Wi-Fi công cộng nên chuyển sang Public.")));

        bool fwOn = publicFirewallOn == true;
        items.Add(new SecurityCheckItem(
            "Tường lửa Windows (Public)",
            fwOn,
            publicFirewallOn is null
                ? "Chưa kiểm tra được trạng thái tường lửa."
                : (fwOn ? "Đang BẬT cho mạng Public." : "Đang TẮT — cần bật ngay trước khi dùng Wi-Fi công cộng.")));

        bool shareBlocked = fileSharingBlocked == true;
        items.Add(new SecurityCheckItem(
            "Chặn chia sẻ file & dò mạng (Public)",
            shareBlocked,
            fileSharingBlocked is null
                ? "Chưa kiểm tra được quy tắc chia sẻ file."
                : (shareBlocked ? "Đã chặn chia sẻ file/máy in trên mạng Public." : "Vẫn đang mở chia sẻ file/dò mạng trên hồ sơ Public.")));

        bool dnsSafe = secureDnsConfigured == true;
        items.Add(new SecurityCheckItem(
            "DNS bảo mật (Cloudflare / Google / DoH)",
            dnsSafe,
            dnsSafe
                ? "Đang dùng DNS bảo mật (1.1.1.1 / 8.8.8.8 / 9.9.9.9)."
                : "Đang dùng DNS mặc định từ router/ISP — dễ bị giả mạo DNS ở Wi-Fi công cộng."));

        int passed = items.Count(x => x.Passed);
        string level = passed >= 5 ? "An toàn cao" : (passed >= 3 ? "Trung bình — nên gia cố" : "Rủi ro cao");
        string summary = $"Đạt {passed}/{items.Count} tiêu chí bảo mật ({level}).";
        return new SecurityAuditReport(passed, items.Count, level, items, summary);
    }

    internal static DiagnosticSummary BuildRootCauseDiagnosis(
        string? ssid,
        int signalPercent,
        string band,
        int channel,
        long linkMbps,
        LatencyStats? latency,
        ChannelRecommendation? channelRec)
    {
        var findings = new List<string>();
        if (string.IsNullOrWhiteSpace(ssid))
        {
            findings.Add("Máy tính chưa kết nối Wi-Fi. Hãy kết nối Wi-Fi trước khi chẩn đoán.");
        }
        else
        {
            if (signalPercent > 0 && signalPercent < 55)
                findings.Add($"Sóng Wi-Fi yếu ({signalPercent}%): nên kiểm tra khoảng cách tới modem/cục Mesh hoặc đổi vị trí đặt Mesh cho thoáng.");
            if (band == "2.4 GHz")
                findings.Add("Đang bám băng tần 2.4 GHz: băng tần này dễ nhiễu và tốc độ thấp. Nếu modem hỗ trợ 5 GHz, nên ưu tiên kết nối 5 GHz khi ở gần.");
            if (linkMbps > 0 && linkMbps < 100)
                findings.Add($"Tốc độ đàm phán thấp ({linkMbps} Mbps): kiểm tra độ rộng băng thông (80 MHz cho 5 GHz) và chế độ tiết kiệm điện card Wi-Fi.");
            if (channelRec is not null)
                findings.Add(channelRec.Advice);
            if (latency is not null)
            {
                if (latency.LossRate > 0)
                    findings.Add($"Mất gói {latency.LossRate:P0} tới modem: dấu hiệu rõ của nhiễu sóng nặng hoặc kết nối Mesh không dây (wireless backhaul) bị yếu.");
                else if (latency.JitterMs >= 8 || latency.AvgMs >= 15)
                    findings.Add($"Độ dao động (Jitter {latency.JitterMs} ms, trung bình {latency.AvgMs} ms) cao: mạng dễ giật/chập chờn khi họp hoặc xem video.");
                else
                    findings.Add($"Độ trễ tới modem ổn định (TB {latency.AvgMs} ms, Jitter {latency.JitterMs} ms, không mất gói).");
            }
        }

        var checklist = new List<string>
        {
            "1. Đường quang (PON/Optical Info): Kiểm tra Rx Power nằm trong khoảng -8 đến -25 dBm (nếu yếu hơn -27 dBm cần báo kỹ thuật nhà mạng).",
            "2. Wi-Fi 2.4 GHz: Đặt cố định kênh 1, 6 hoặc 11 (ít trùng nhất), độ rộng băng thông 20 MHz để giảm nhiễu.",
            "3. Wi-Fi 5 GHz: Đặt độ rộng băng thông 80 MHz, chọn kênh thoáng (36–48 hoặc 149–161) để đạt tốc độ tối đa.",
            "4. Cục Mesh nhà sau: Ưu tiên nối dây LAN (Ethernet Backhaul) từ modem chính; nếu dùng không dây, đặt Mesh ở vùng sóng còn >= 60%.",
            "5. Bảo mật Router: Dùng mã hóa WPA2-AES hoặc WPA3, tắt WPS, kiểm tra thiết bị lạ đang chiếm băng thông."
        };

        string headline = findings.Count == 0
            ? "Kết nối Wi-Fi hiện tại ổn định."
            : $"Đã phân tích {findings.Count} hạng mục trên mạng {(string.IsNullOrWhiteSpace(ssid) ? "(chưa nối)" : ssid)}.";

        return new DiagnosticSummary(headline, findings, checklist);
    }

    internal static bool IsSafeInterfaceAlias(string? alias)
    {
        if (string.IsNullOrWhiteSpace(alias) || alias.Length > 128) return false;
        foreach (char c in alias)
        {
            if (c < 0x20 || c is '\'' or '"' or ';' or '`' or '$' or '|' or '&' or '>' or '<' or '\r' or '\n')
                return false;
        }
        return true;
    }

    internal static bool IsKnownSecureDns(IEnumerable<string> dnsAddresses)
    {
        foreach (string ip in dnsAddresses)
        {
            if (ip is "1.1.1.1" or "1.0.0.1" or "8.8.8.8" or "8.8.4.4" or "9.9.9.9" or "149.112.112.112"
                or "2606:4700:4700::1111" or "2001:4860:4860::8888")
                return true;
        }
        return false;
    }

    private static readonly Dictionary<string, string> OuiTable = new(StringComparer.OrdinalIgnoreCase)
    {
        ["00:1a:11"] = "Google", ["3c:5a:b4"] = "Google", ["f4:f5:d8"] = "Google",
        ["00:1b:63"] = "Apple", ["28:cf:e9"] = "Apple", ["3c:06:30"] = "Apple", ["a4:83:e7"] = "Apple", ["f0:18:98"] = "Apple",
        ["00:16:32"] = "Samsung", ["24:4b:81"] = "Samsung", ["50:01:bb"] = "Samsung", ["8c:77:12"] = "Samsung", ["bc:72:b1"] = "Samsung",
        ["04:cf:8c"] = "Xiaomi", ["28:6c:07"] = "Xiaomi", ["64:09:80"] = "Xiaomi", ["7c:1d:d9"] = "Xiaomi", ["f8:a4:5f"] = "Xiaomi",
        ["00:1e:65"] = "Intel", ["34:02:86"] = "Intel", ["80:86:f2"] = "Intel", ["a4:c4:94"] = "Intel", ["d4:3b:04"] = "Intel",
        ["00:e0:4c"] = "Realtek", ["52:54:00"] = "QEMU/VM", ["00:50:56"] = "VMware",
        ["14:cc:20"] = "TP-Link", ["50:c7:bf"] = "TP-Link", ["b0:be:76"] = "TP-Link", ["c0:25:e9"] = "TP-Link",
        ["00:25:9e"] = "Huawei", ["48:46:fb"] = "Huawei", ["70:72:3c"] = "Huawei", ["c8:d1:5e"] = "Huawei",
        ["00:19:c6"] = "ZTE / VNPT", ["20:89:86"] = "ZTE / VNPT", ["54:22:f8"] = "ZTE / VNPT", ["cc:1a:fa"] = "ZTE / VNPT",
        ["a0:65:18"] = "VNPT Tech", ["d4:9a:a0"] = "VNPT Tech", ["e4:75:dc"] = "VNPT Tech",
        ["24:0a:c4"] = "Espressif IoT", ["30:ae:a4"] = "Espressif IoT", ["84:cc:a8"] = "Espressif IoT",
        ["04:d4:c4"] = "ASUS", ["2c:fd:a1"] = "ASUS", ["70:8b:cd"] = "ASUS",
        ["18:66:da"] = "Dell", ["3c:d9:2b"] = "HP", ["c8:5b:76"] = "Lenovo"
    };

    internal static string LookupOuiVendor(string? macAddress)
    {
        if (string.IsNullOrWhiteSpace(macAddress) || macAddress.Length < 8) return "Không rõ";
        string norm = macAddress.Trim().ToLowerInvariant().Replace('-', ':');
        string prefix = norm[..8];
        if (OuiTable.TryGetValue(prefix, out string? vendor)) return vendor;
        // Locally Administered Address (bit 1 of first octet = 1 -> 2nd hex char in 2,6,a,e)
        if (norm.Length >= 2 && norm[1] is '2' or '6' or 'a' or 'e')
            return "MAC ngẫu nhiên (Di động)";
        return "Thiết bị mạng";
    }

    internal static string RateRoomQuality(int signalPercent, int pingMs, double jitterMs)
    {
        if (signalPercent >= 70 && pingMs > 0 && pingMs <= 10 && jitterMs <= 5) return "Tuyệt vời";
        if (signalPercent >= 55 && pingMs <= 25 && jitterMs <= 12) return "Khá tốt";
        if (signalPercent >= 40) return "Trung bình (Nên tối ưu)";
        return "Yếu (Vùng lõm sóng)";
    }

    internal static string BuildDiagnosticReportMarkdown(
        string? ssid,
        string? gatewayIp,
        string band,
        int channel,
        int signalPercent,
        long linkMbps,
        string summary,
        IEnumerable<string> findings,
        IEnumerable<LanDevice> devices,
        IEnumerable<RoomMeasurement> rooms)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# BÁO CÁO CHẨN ĐOÁN WI-FI — ICTC WiFi Connect 0.5.0 Pro");
        sb.AppendLine($"- Thời gian: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"- Mạng Wi-Fi: {ssid ?? "(Chưa kết nối)"} · Gateway: {gatewayIp ?? "—"}");
        sb.AppendLine($"- Thông số: {band} (Kênh {channel}) · Sóng {signalPercent}% · Tốc độ {linkMbps} Mbps");
        sb.AppendLine();
        sb.AppendLine("## 1. Tóm tắt chẩn đoán");
        sb.AppendLine(summary);
        foreach (string f in findings) sb.AppendLine($"- {f}");
        var roomList = rooms.ToList();
        if (roomList.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## 2. Đo sóng theo phòng (Mesh Heatmap)");
            sb.AppendLine("| Vị trí | Băng tần | Kênh | Sóng | Tốc độ | Ping | Jitter | Đánh giá |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (var r in roomList)
                sb.AppendLine($"| {r.RoomName} | {r.Band} | {r.Channel} | {r.SignalPercent}% | {r.LinkMbps} Mbps | {r.PingMs} ms | {r.JitterMs} ms | {r.Rating} |");
        }
        var devList = devices.ToList();
        if (devList.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"## 3. Thiết bị đang trong mạng LAN ({devList.Count})");
            sb.AppendLine("| IP | MAC | Hãng / Loại | Tên máy | Vai trò |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var d in devList)
                sb.AppendLine($"| {d.IpAddress} | `{d.MacAddress}` | {d.Vendor} | {d.Hostname} | {d.Role} |");
        }
        return sb.ToString();
    }

    internal static int ClampProfilePosition(int targetPosition, int totalCount)
    {
        if (totalCount <= 1) return 0;
        return Math.Clamp(targetPosition, 0, totalCount - 1);
    }

    internal static ReconnectCandidate? PickBestReconnectProfile(
        IReadOnlyList<string> orderedProfiles,
        IReadOnlyList<(string Ssid, int SignalPercent)> visibleNetworks,
        bool preferStrongest)
    {
        if (orderedProfiles.Count == 0 || visibleNetworks.Count == 0) return null;

        var signalBySsid = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (ssid, sig) in visibleNetworks)
        {
            if (string.IsNullOrEmpty(ssid)) continue;
            if (!signalBySsid.TryGetValue(ssid, out int existing) || sig > existing)
                signalBySsid[ssid] = sig;
        }

        var available = new List<ReconnectCandidate>();
        foreach (string profile in orderedProfiles)
        {
            if (signalBySsid.TryGetValue(profile, out int sig))
                available.Add(new ReconnectCandidate(profile, sig));
        }
        if (available.Count == 0) return null;

        if (preferStrongest)
            return available.OrderByDescending(c => c.SignalPercent).First();

        return available.FirstOrDefault(c => c.SignalPercent >= 20) ?? available[0];
    }
}

internal sealed class AutoHealStateMachine
{
    private double? _ewmaSignal;
    private int _degradedStreak;
    private int _failureBackoffStep;
    private static readonly int[] BackoffSeconds = { 30, 60, 120, 300 };

    internal double CurrentEwmaSignal => _ewmaSignal ?? 0;
    internal int CurrentBackoffSeconds => BackoffSeconds[Math.Clamp(_failureBackoffStep, 0, BackoffSeconds.Length - 1)];

    internal void Reset()
    {
        _ewmaSignal = null;
        _degradedStreak = 0;
        _failureBackoffStep = 0;
    }

    internal (bool ShouldSwitch, string Reason) EvaluateSample(
        bool connected,
        bool gatewayHung,
        int currentSignal,
        ReconnectCandidate? bestCandidate,
        string? currentSsid)
    {
        if (!connected)
        {
            _degradedStreak = 0;
            return (true, "mất kết nối Wi-Fi");
        }
        if (gatewayHung)
        {
            _degradedStreak = 0;
            return (true, "treo kết nối (mất 100% gói tới modem)");
        }

        _ewmaSignal = _ewmaSignal is null ? currentSignal : (0.3 * currentSignal + 0.7 * _ewmaSignal.Value);

        // Hysteresis check: only roam/switch if EWMA < 45%, candidate is different & >= +15% stronger, for 3 consecutive cycles
        if (bestCandidate is not null
            && !string.Equals(bestCandidate.ProfileName, currentSsid, StringComparison.Ordinal)
            && _ewmaSignal.Value < 45.0
            && bestCandidate.SignalPercent >= _ewmaSignal.Value + 15.0)
        {
            _degradedStreak++;
            if (_degradedStreak >= 3)
            {
                _degradedStreak = 0;
                return (true, $"sóng yếu kéo dài (EWMA {_ewmaSignal.Value:0}%) → chuyển sang \"{bestCandidate.ProfileName}\" ({bestCandidate.SignalPercent}%)");
            }
            return (false, $"Sóng yếu (EWMA {_ewmaSignal.Value:0}%), chờ xác nhận chuyển mạng ({_degradedStreak}/3)…");
        }

        _degradedStreak = 0;
        return (false, $"Ổn định (EWMA sóng {_ewmaSignal.Value:0}%).");
    }

    internal void RecordOutcome(bool succeeded)
    {
        if (succeeded) _failureBackoffStep = 0;
        else _failureBackoffStep = Math.Min(_failureBackoffStep + 1, BackoffSeconds.Length - 1);
    }
}
