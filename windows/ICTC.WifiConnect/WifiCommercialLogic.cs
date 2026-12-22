using System.Security.Cryptography;
using System.Text;

namespace ICTC.WifiConnect;

internal sealed record HeatmapPin(
    string Label,
    double NormX,
    double NormY,
    int SignalPercent,
    int PingMs,
    string Band,
    int Channel);

internal sealed record TrustedNetworkFingerprint(string Ssid, string? GatewayMac, string ZoneName);

internal sealed record NetworkContextDecision(string ZoneType, string Title, string Advice);

internal sealed record LicenseInfo(bool IsValid, string Tier, string Owner, DateTime? ExpiresUtc, string Message);

internal static class WifiCommercialLogic
{
    // Inverse Distance Weighting (IDW) spatial interpolation for 2D Wi-Fi Floorplan Heatmap
    internal static double InterpolateSignalIdw(IReadOnlyList<HeatmapPin> pins, double x, double y, double power = 2.0)
    {
        if (pins.Count == 0) return 0;
        double weightedSum = 0;
        double weightTotal = 0;
        foreach (var p in pins)
        {
            double dx = x - p.NormX;
            double dy = y - p.NormY;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist < 0.0005) return p.SignalPercent;
            double w = 1.0 / Math.Pow(dist, power);
            weightedSum += w * p.SignalPercent;
            weightTotal += w;
        }
        return Math.Clamp(weightTotal > 0 ? weightedSum / weightTotal : 0, 0, 100);
    }

    internal static (byte A, byte R, byte G, byte B) SignalToHeatmapRgba(double signalPercent)
    {
        double s = Math.Clamp(signalPercent, 0, 100);
        // 0..50: Red (239,68,68) -> Amber (245,158,11)
        // 50..100: Amber (245,158,11) -> Emerald (16,185,129)
        if (s < 50.0)
        {
            double t = s / 50.0;
            byte r = (byte)(239 + (245 - 239) * t);
            byte g = (byte)(68 + (158 - 68) * t);
            byte b = (byte)(68 + (11 - 68) * t);
            return (135, r, g, b);
        }
        else
        {
            double t = (s - 50.0) / 50.0;
            byte r = (byte)(245 + (16 - 245) * t);
            byte g = (byte)(158 + (185 - 158) * t);
            byte b = (byte)(11 + (129 - 11) * t);
            return (135, r, g, b);
        }
    }

    internal static NetworkContextDecision ClassifyNetworkContext(
        string? ssid,
        string? gatewayMac,
        IReadOnlyList<TrustedNetworkFingerprint> trustedNetworks)
    {
        if (string.IsNullOrWhiteSpace(ssid))
            return new NetworkContextDecision("Offline", "Chưa kết nối Wi-Fi", "Không có kết nối Wi-Fi hoạt động.");

        string normMac = (gatewayMac ?? string.Empty).Trim().ToLowerInvariant();
        var sameSsid = trustedNetworks
            .Where(t => string.Equals(t.Ssid, ssid, StringComparison.Ordinal))
            .ToList();

        if (sameSsid.Count == 0)
            return new NetworkContextDecision("Public", $"Mạng công cộng / Lạ ({ssid})",
                "Mạng này chưa nằm trong danh sách Nhà/Cơ quan tin cậy — khuyến nghị bật Lá chắn Wi-Fi công cộng & Khóa cổng tàng hình.");

        bool macMatch = sameSsid.Any(t =>
            string.IsNullOrWhiteSpace(t.GatewayMac)
            || string.IsNullOrWhiteSpace(normMac)
            || string.Equals(t.GatewayMac.Trim(), normMac, StringComparison.OrdinalIgnoreCase));

        if (macMatch)
        {
            string zone = sameSsid[0].ZoneName;
            return new NetworkContextDecision("Trusted", $"Mạng tin cậy · {zone} ({ssid})",
                "Đã xác thực đúng dấu vân tay mạng tin cậy (SSID + MAC Modem).");
        }

        return new NetworkContextDecision("Suspect", $"CẢNH BÁO: Trùng tên \"{ssid}\" nhưng khác MAC Modem!",
            $"MAC Modem hiện tại ({normMac}) không khớp với modem tin cậy đã lưu — có thể đang ở mạng khác trùng tên hoặc Wi-Fi giả mạo!");
    }

    internal static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static byte[] Base64UrlDecode(string input)
    {
        string s = input.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }
        return Convert.FromBase64String(s);
    }

    internal static string SignLicenseKey(string tier, string owner, DateTime expiresUtc, byte[] pkcs8PrivateKey)
    {
        string payloadText = $"{tier.Trim().ToUpperInvariant()}|{owner.Trim()}|{expiresUtc:yyyy-MM-dd}";
        byte[] payloadBytes = Encoding.UTF8.GetBytes(payloadText);
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportPkcs8PrivateKey(pkcs8PrivateKey, out _);
        byte[] sig = ecdsa.SignData(payloadBytes, HashAlgorithmName.SHA256);
        return $"ICTC1.{Base64UrlEncode(payloadBytes)}.{Base64UrlEncode(sig)}";
    }

    internal static LicenseInfo VerifyLicenseKey(string? licenseKey, byte[] spkiPublicKey, DateTime? nowUtc = null)
    {
        if (string.IsNullOrWhiteSpace(licenseKey))
            return new LicenseInfo(false, "TRIAL", "Người dùng dùng thử", null, "Chưa kích hoạt mã bản quyền (đang mở khóa dùng thử PRO).");

        try
        {
            var parts = licenseKey.Trim().Split('.');
            if (parts.Length != 3 || parts[0] != "ICTC1")
                return new LicenseInfo(false, "TRIAL", "—", null, "Định dạng mã bản quyền không hợp lệ (phải bắt đầu bằng ICTC1.).");

            byte[] payloadBytes = Base64UrlDecode(parts[1]);
            byte[] sigBytes = Base64UrlDecode(parts[2]);

            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(spkiPublicKey, out _);
            if (!ecdsa.VerifyData(payloadBytes, sigBytes, HashAlgorithmName.SHA256))
                return new LicenseInfo(false, "TRIAL", "—", null, "Chữ ký số ECDSA không hợp lệ.");

            string[] fields = Encoding.UTF8.GetString(payloadBytes).Split('|');
            if (fields.Length != 3 || !DateTime.TryParse(fields[2], out DateTime exp))
                return new LicenseInfo(false, "TRIAL", "—", null, "Dữ liệu bản quyền không đúng cấu trúc.");

            DateTime current = nowUtc ?? DateTime.UtcNow;
            if (exp.Date < current.Date)
                return new LicenseInfo(false, "EXPIRED", fields[1], exp, $"Bản quyền {fields[0]} của {fields[1]} đã hết hạn ngày {exp:yyyy-MM-dd}.");

            return new LicenseInfo(true, fields[0], fields[1], exp, $"Đã kích hoạt bản quyền {fields[0]} cho {fields[1]} (hạn {exp:yyyy-MM-dd}).");
        }
        catch
        {
            return new LicenseInfo(false, "TRIAL", "—", null, "Không thể xác thực mã bản quyền.");
        }
    }
}
