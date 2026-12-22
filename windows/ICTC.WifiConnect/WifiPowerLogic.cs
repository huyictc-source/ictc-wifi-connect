using System.Text;
using System.Text.RegularExpressions;

namespace ICTC.WifiConnect;

internal sealed record ConnectionFlow(
    string ProcessName,
    int Pid,
    string Protocol,
    string LocalEndpoint,
    string RemoteEndpoint,
    string State);

internal sealed record SafeDnsPreset(
    string Id,
    string Label,
    string PrimaryIp,
    string SecondaryIp,
    string DohTemplate,
    string Description);

internal static class WifiPowerLogic
{
    private const string MarkerStart = "# ICTC-BLOCK-START (Managed by ICTC WiFi Connect PRO)";
    private const string MarkerEnd = "# ICTC-BLOCK-END";
    private static readonly Regex DomainRegex = new(@"^(?:[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\.)+[a-zA-Z]{2,24}$", RegexOptions.Compiled);

    internal static readonly Dictionary<string, string[]> ServiceDomainPresets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TikTok"] = new[] { "tiktok.com", "tiktokcdn.com", "musical.ly" },
        ["Facebook"] = new[] { "facebook.com", "fbcdn.net", "messenger.com" },
        ["YouTube"] = new[] { "youtube.com", "youtu.be", "googlevideo.com" },
        ["Instagram"] = new[] { "instagram.com", "cdninstagram.com" },
        ["Reddit"] = new[] { "reddit.com", "redd.it" },
        ["Discord"] = new[] { "discord.com", "discord.gg" },
        ["Netflix"] = new[] { "netflix.com", "nflxvideo.net" },
        ["Roblox"] = new[] { "roblox.com", "rbxcdn.com" },
        ["Steam"] = new[] { "steampowered.com", "steamcommunity.com" },
        ["Twitch"] = new[] { "twitch.tv" },
        ["X (Twitter)"] = new[] { "x.com", "twitter.com" },
        ["Tinder"] = new[] { "tinder.com" }
    };

    internal static readonly List<SafeDnsPreset> SafeDnsPresets = new()
    {
        new("adguard-ads", "AdGuard Chặn QC", "94.140.14.14", "94.140.15.15", "https://dns.adguard-dns.com/dns-query",
            "Chặn quảng cáo, trình theo dõi và tên miền lừa đảo."),
        new("adguard-family", "AdGuard Gia đình (18+)", "94.140.14.15", "94.140.15.16", "https://family.adguard-dns.com/dns-query",
            "Chặn quảng cáo, mã độc, nội dung 18+ và bật tìm kiếm an toàn."),
        new("cf-malware", "Cloudflare Chống mã độc", "1.1.1.2", "1.0.0.2", "https://security.cloudflare-dns.com/dns-query",
            "Tốc độ cực nhanh + tự động chặn trang mã độc/phishing."),
        new("cf-family", "Cloudflare Gia đình (18+)", "1.1.1.3", "1.0.0.3", "https://family.cloudflare-dns.com/dns-query",
            "Tốc độ cực nhanh + chặn mã độc & nội dung người lớn 18+.")
    };

    internal static bool IsValidDomain(string? domain)
    {
        if (string.IsNullOrWhiteSpace(domain)) return false;
        string d = domain.Trim().ToLowerInvariant();
        if (d.StartsWith("http://", StringComparison.Ordinal)) d = d[7..];
        if (d.StartsWith("https://", StringComparison.Ordinal)) d = d[8..];
        int slash = d.IndexOf('/');
        if (slash >= 0) d = d[..slash];
        return d.Length <= 253 && DomainRegex.IsMatch(d);
    }

    internal static string NormalizeDomain(string raw)
    {
        string d = raw.Trim().ToLowerInvariant();
        if (d.StartsWith("http://", StringComparison.Ordinal)) d = d[7..];
        if (d.StartsWith("https://", StringComparison.Ordinal)) d = d[8..];
        int slash = d.IndexOf('/');
        if (slash >= 0) d = d[..slash];
        if (d.StartsWith("www.", StringComparison.Ordinal)) d = d[4..];
        return d;
    }

    internal static string BuildUpdatedHostsContent(string existingHosts, IEnumerable<string> rawDomains)
    {
        var keptLines = new List<string>();
        bool insideBlock = false;
        foreach (string line in (existingHosts ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
        {
            if (line.TrimStart().StartsWith("# ICTC-BLOCK-START", StringComparison.Ordinal)) { insideBlock = true; continue; }
            if (line.TrimStart().StartsWith("# ICTC-BLOCK-END", StringComparison.Ordinal)) { insideBlock = false; continue; }
            if (!insideBlock) keptLines.Add(line);
        }

        // Trim trailing blank lines
        while (keptLines.Count > 0 && string.IsNullOrWhiteSpace(keptLines[^1]))
            keptLines.RemoveAt(keptLines.Count - 1);

        var validDomains = rawDomains
            .Select(NormalizeDomain)
            .Where(IsValidDomain)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var sb = new StringBuilder();
        foreach (string l in keptLines) sb.AppendLine(l);

        if (validDomains.Count > 0)
        {
            if (keptLines.Count > 0) sb.AppendLine();
            sb.AppendLine(MarkerStart);
            foreach (string d in validDomains)
            {
                sb.AppendLine($"0.0.0.0 {d}");
                sb.AppendLine($"0.0.0.0 www.{d}");
            }
            sb.AppendLine(MarkerEnd);
        }
        return sb.ToString();
    }

    internal static List<ConnectionFlow> ParseNetstatOutput(string output, IReadOnlyDictionary<int, string> pidNames, string? filter = null)
    {
        var result = new List<ConnectionFlow>();
        if (string.IsNullOrWhiteSpace(output)) return result;

        foreach (string raw in output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) continue;
            string proto = parts[0].ToUpperInvariant();
            if (proto != "TCP" && proto != "UDP") continue;

            string local = parts[1];
            string remote = parts[2];
            string state = proto == "TCP" && parts.Length >= 5 ? parts[3] : "ACTIVE";
            string pidToken = proto == "TCP" && parts.Length >= 5 ? parts[4] : parts[^1];
            if (!int.TryParse(pidToken, out int pid)) continue;
            if (remote is "0.0.0.0:0" or "[::]:0" or "*:*") continue;

            string procName = pidNames.TryGetValue(pid, out string? name) ? name : $"PID {pid}";
            if (!string.IsNullOrWhiteSpace(filter))
            {
                string f = filter.Trim();
                bool match = procName.Contains(f, StringComparison.OrdinalIgnoreCase)
                    || remote.Contains(f, StringComparison.OrdinalIgnoreCase)
                    || local.Contains(f, StringComparison.OrdinalIgnoreCase)
                    || proto.Contains(f, StringComparison.OrdinalIgnoreCase);
                if (!match) continue;
            }
            result.Add(new ConnectionFlow(procName, pid, proto, local, remote, state));
        }

        return result
            .OrderByDescending(f => f.State == "ESTABLISHED")
            .ThenBy(f => f.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Take(120)
            .ToList();
    }

    internal static string FormatBitrate(double bytesPerSecond)
    {
        double bitsPerSec = Math.Max(0, bytesPerSecond * 8.0);
        if (bitsPerSec >= 1_000_000) return $"{bitsPerSec / 1_000_000:0.##} Mbps";
        if (bitsPerSec >= 1_000) return $"{bitsPerSec / 1_000:0.#} Kbps";
        return $"{bitsPerSec:0} bps";
    }

    internal static List<LanDevice> ApplyLanAliases(IEnumerable<LanDevice> devices, IReadOnlyDictionary<string, string> aliases)
    {
        return devices.Select(d =>
        {
            string norm = d.MacAddress.Trim().ToLowerInvariant();
            if (aliases.TryGetValue(norm, out string? alias) && !string.IsNullOrWhiteSpace(alias))
                return d with { Hostname = alias };
            return d;
        }).ToList();
    }
}
