using System.Text.RegularExpressions;

namespace ICTC.WifiConnect;

internal sealed record ExposedPortInfo(int Port, string Service, string RiskLevel, string Address, string Advice);

internal sealed record PasswordStrengthResult(int Score, double EntropyBits, string Level, string Advice);

internal static class WifiDefenseLogic
{
    private static readonly Dictionary<int, (string Service, string Risk, string Advice)> RiskyPorts = new()
    {
        [21] = ("FTP (Không mã hóa)", "Cao", "Tắt dịch vụ FTP hoặc chặn cổng 21 trên tường lửa Public."),
        [23] = ("Telnet (Không mã hóa)", "Rất cao", "Tắt Telnet ngay lập tức — dữ liệu truyền dạng rõ dễ bị nghe lén."),
        [135] = ("Windows RPC", "Trung bình", "Chặn kết nối đến cổng 135 trên hồ sơ Public."),
        [139] = ("NetBIOS Session", "Cao", "Tắt File Sharing / NetBIOS trên mạng công cộng."),
        [445] = ("SMB File Sharing", "Rất cao", "Chặn cổng 445 trên Public để phòng chống ransomware & xâm nhập LAN."),
        [3389] = ("Remote Desktop (RDP)", "Rất cao", "Tắt RDP hoặc chỉ cho phép qua VPN để chống dò mật khẩu từ bên ngoài."),
        [5900] = ("VNC Remote", "Cao", "Đóng VNC hoặc giới hạn chỉ kết nối qua VPN/localhost."),
        [5985] = ("WinRM HTTP", "Trung bình", "Chặn quản trị từ xa WinRM trên hồ sơ Public.")
    };

    private static readonly string[] WeakPatterns =
    {
        "12345678", "87654321", "00000000", "11111111", "88888888", "99999999",
        "password", "qwerty", "admin", "iloveyou", "vietnam", "vnpt", "fpt", "viettel"
    };

    internal static bool IsLoopbackAddress(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return true;
        return ip is "127.0.0.1" or "::1" or "localhost";
    }

    internal static List<ExposedPortInfo> AuditExposedPorts(IEnumerable<(string Address, int Port)> listeners)
    {
        var results = new List<ExposedPortInfo>();
        var seen = new HashSet<int>();
        foreach (var (addr, port) in listeners)
        {
            if (IsLoopbackAddress(addr)) continue;
            if (!RiskyPorts.TryGetValue(port, out var meta)) continue;
            if (!seen.Add(port)) continue;
            results.Add(new ExposedPortInfo(port, meta.Service, meta.Risk, addr, meta.Advice));
        }
        return results.OrderBy(p => p.Port).ToList();
    }

    internal static List<LanDevice> TagTrustedDevices(IEnumerable<LanDevice> discovered, ISet<string> trustedMacs)
    {
        bool hasBaseline = trustedMacs.Count > 0;
        return discovered.Select(d =>
        {
            string norm = d.MacAddress.Trim().ToLowerInvariant();
            if (d.Role is "Modem / Router" or "Máy này") return d;
            if (!hasBaseline) return d;
            string role = trustedMacs.Contains(norm) ? "Tin cậy" : "⚠ THIẾT BỊ LẠ";
            return d with { Role = role };
        })
        .OrderByDescending(d => d.Role.Contains("THIẾT BỊ LẠ"))
        .ThenByDescending(d => d.Role == "Modem / Router")
        .ThenByDescending(d => d.Role == "Máy này")
        .ThenBy(d => d.IpAddress, StringComparer.Ordinal)
        .ToList();
    }

    internal static PasswordStrengthResult EvaluatePasswordStrength(string? password)
    {
        if (string.IsNullOrEmpty(password))
            return new PasswordStrengthResult(0, 0, "Chưa nhập", "Nhập mật khẩu Wi-Fi để kiểm tra độ mạnh (chỉ tính trong RAM, không lưu).");

        int pool = 0;
        bool hasLower = password.Any(char.IsLower);
        bool hasUpper = password.Any(char.IsUpper);
        bool hasDigit = password.Any(char.IsDigit);
        bool hasSymbol = password.Any(c => !char.IsLetterOrDigit(c));
        if (hasLower) pool += 26;
        if (hasUpper) pool += 26;
        if (hasDigit) pool += 10;
        if (hasSymbol) pool += 32;
        if (pool == 0) pool = 10;

        double entropy = Math.Round(password.Length * Math.Log2(pool), 1);
        string lower = password.ToLowerInvariant();
        bool hasWeakPattern = WeakPatterns.Any(p => lower.Contains(p, StringComparison.Ordinal))
            || Regex.IsMatch(password, @"^0\d{8,10}$"); // Vietnam phone number pattern

        int score = 0;
        if (password.Length >= 8) score++;
        if (password.Length >= 12) score++;
        if (password.Length >= 16) score++;
        if ((hasLower ? 1 : 0) + (hasUpper ? 1 : 0) + (hasDigit ? 1 : 0) + (hasSymbol ? 1 : 0) >= 3) score++;
        if (entropy >= 70 && !hasWeakPattern) score++;
        if (hasWeakPattern && score > 2) score = 2;

        string level = score switch
        {
            >= 5 => "Rất mạnh (Chống dò mật khẩu tốt)",
            4 => "Mạnh",
            3 => "Trung bình — nên tăng lên 14–16 ký tự",
            _ => "Yếu — dễ bị dò mật khẩu!"
        };

        string advice = hasWeakPattern
            ? "Phát hiện mẫu phổ biến hoặc số điện thoại! Hãy đổi sang mật khẩu ngẫu nhiên >= 14 ký tự gồm chữ hoa, thường, số và ký tự đặc biệt."
            : (score >= 4
                ? $"Entropy ~{entropy} bit: đủ mạnh chống tấn công từ điển ngoại tuyến (nên kết hợp WPA2-AES/WPA3 & tắt WPS trên modem)."
                : $"Entropy ~{entropy} bit còn thấp. Khuyến nghị dùng ít nhất 14–16 ký tự pha trộn chữ hoa, chữ thường, số và ký hiệu.");

        return new PasswordStrengthResult(score, entropy, level, advice);
    }
}
