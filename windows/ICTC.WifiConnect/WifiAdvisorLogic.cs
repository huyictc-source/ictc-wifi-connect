using System.Text.RegularExpressions;

namespace ICTC.WifiConnect;

internal sealed record BssidChannelInfo(
    string Ssid,
    string Bssid,
    int SignalPercent,
    int Channel,
    string RadioType,
    string Band);

internal sealed record ChannelRecommendation(
    string Band,
    int CurrentChannel,
    int SameChannelCount,
    int RecommendedChannel,
    string Advice);

internal sealed record LatencyStats(
    int Sent,
    int Received,
    double LossRate,
    long MinMs,
    int AvgMs,
    long MaxMs,
    double JitterMs,
    string QualityLabel);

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
    private static readonly Regex SsidRegex = new(@"^\s*SSID\s+\d+\s*:\s*(.*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex BssidRegex = new(@"^\s*BSSID\s+\d+\s*:\s*([0-9a-fA-F:]{17})\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SignalRegex = new(@":\s*(\d{1,3})\s*%", RegexOptions.Compiled);
    private static readonly Regex RadioRegex = new(@":\s*(802\.11[a-zA-Z0-9/]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ChannelRegex = new(@"(?:Channel|Kênh)\s*:\s*(\d{1,3})\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal static string BandFromChannel(int channel) => channel switch
    {
        >= 1 and <= 14 => "2.4 GHz",
        >= 32 and <= 177 => "5 GHz",
        _ => "Khác"
    };

    internal static List<BssidChannelInfo> ParseNetshBssids(string output)
    {
        var result = new List<BssidChannelInfo>();
        if (string.IsNullOrWhiteSpace(output)) return result;

        string currentSsid = string.Empty;
        string? bssid = null;
        int signal = -1;
        int channel = 0;
        string radio = string.Empty;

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
                    BandFromChannel(channel)));
            }
            bssid = null;
            signal = -1;
            channel = 0;
            radio = string.Empty;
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
                continue;
            }

            var chMatch = ChannelRegex.Match(rawLine);
            if (chMatch.Success && int.TryParse(chMatch.Groups[1].Value, out int chVal))
            {
                channel = chVal;
            }
        }

        Flush();
        return result;
    }

    internal static ChannelRecommendation RecommendChannel(
        IEnumerable<BssidChannelInfo> networks,
        string currentBand,
        int currentChannel)
    {
        var list = networks.Where(n => n.Band == currentBand).ToList();
        int sameCount = currentChannel > 0 ? list.Count(n => n.Channel == currentChannel) : 0;

        if (currentBand == "2.4 GHz")
        {
            int bestCh = Channels24[0];
            int bestScore = int.MaxValue;
            foreach (int candidate in Channels24)
            {
                int score = 0;
                foreach (var net in list)
                {
                    int diff = Math.Abs(net.Channel - candidate);
                    if (diff == 0) score += 3;
                    else if (diff <= 2) score += 2;
                    else if (diff <= 4) score += 1;
                }
                if (score < bestScore)
                {
                    bestScore = score;
                    bestCh = candidate;
                }
            }

            string advice = currentChannel == bestCh && sameCount <= 2
                ? $"Kênh {currentChannel} (2.4 GHz) đang tương đối thoáng ({sameCount} trạm phát)."
                : $"Kênh {currentChannel} (2.4 GHz) có {sameCount} trạm phát cùng kênh. Gợi ý đổi sang kênh {bestCh} với băng thông 20 MHz trên modem.";
            return new ChannelRecommendation(currentBand, currentChannel, sameCount, bestCh, advice);
        }

        if (currentBand == "5 GHz")
        {
            int bestCh = Channels5[0];
            int bestCount = int.MaxValue;
            foreach (int candidate in Channels5)
            {
                int count = list.Count(n => n.Channel == candidate);
                if (count < bestCount)
                {
                    bestCount = count;
                    bestCh = candidate;
                }
            }

            string advice = currentChannel == bestCh && sameCount <= 1
                ? $"Kênh {currentChannel} (5 GHz) đang thoáng ({sameCount} trạm phát), phù hợp băng thông 80 MHz."
                : $"Kênh {currentChannel} (5 GHz) đang có {sameCount} trạm phát. Gợi ý đổi sang kênh {bestCh} (80 MHz) để tối đa tốc độ.";
            return new ChannelRecommendation(currentBand, currentChannel, sameCount, bestCh, advice);
        }

        return new ChannelRecommendation(currentBand, currentChannel, sameCount, currentChannel,
            "Chưa xác định được băng tần để gợi ý kênh.");
    }

    internal static LatencyStats ComputeLatencyStats(int sent, IReadOnlyList<long> samples)
    {
        if (sent <= 0) sent = 1;
        int received = samples.Count;
        double lossRate = Math.Clamp((double)(sent - received) / sent, 0.0, 1.0);
        if (received == 0)
            return new LatencyStats(sent, 0, 1.0, 0, 0, 0, 0, "Không phản hồi");

        long min = samples.Min();
        long max = samples.Max();
        int avg = (int)Math.Round(samples.Average());
        double jitter = 0;
        if (received > 1)
        {
            long sumDiff = 0;
            for (int i = 1; i < received; i++)
                sumDiff += Math.Abs(samples[i] - samples[i - 1]);
            jitter = Math.Round((double)sumDiff / (received - 1), 1);
        }

        string label = (lossRate >= 0.10 || avg >= 50 || jitter >= 20)
            ? "Kém (Chập chờn)"
            : (lossRate > 0 || avg >= 15 || jitter >= 8)
                ? "Trung bình (Có nhiễu)"
                : "Tốt (Ổn định)";

        return new LatencyStats(sent, received, lossRate, min, avg, max, jitter, label);
    }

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
