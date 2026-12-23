using System.Security.Cryptography;
using System.Text.Json;

namespace ICTC.WifiConnect;

internal sealed record UpdateManifest(
    string Version,
    string FileName,
    string DownloadUrl,
    string Sha512,
    long Size,
    string? ReleaseNotes,
    string? ReleaseDate);

internal enum UpdateState
{
    Idle,
    Checking,
    Available,
    Downloading,
    Downloaded,
    NotAvailable,
    Error
}

internal sealed record UpdateStatusEvent(
    UpdateState State,
    string Message,
    int ProgressPercent = 0,
    UpdateManifest? Manifest = null,
    string? DownloadedInstallerPath = null);

internal static class AppUpdaterLogic
{
    internal static bool IsNewerVersion(string? currentVersion, string? remoteVersion)
    {
        if (!TryParseSemVer(currentVersion, out var cur) || !TryParseSemVer(remoteVersion, out var rem))
            return false;
        return rem > cur;
    }

    internal static bool TryParseSemVer(string? raw, out Version parsed)
    {
        parsed = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        int dash = s.IndexOf('-');
        if (dash >= 0) s = s[..dash];
        int space = s.IndexOf(' ');
        if (space >= 0) s = s[..space];
        return Version.TryParse(s, out parsed!);
    }

    internal static string ComputeSha512Base64(byte[] data) =>
        Convert.ToBase64String(SHA512.HashData(data));

    internal static bool VerifySha512Base64(byte[] data, string? expectedBase64)
    {
        if (string.IsNullOrWhiteSpace(expectedBase64)) return false;
        string actual = ComputeSha512Base64(data);
        return CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(actual),
            System.Text.Encoding.ASCII.GetBytes(expectedBase64.Trim()));
    }

    internal static UpdateManifest? ParseManifestJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var m = JsonSerializer.Deserialize<UpdateManifest>(json, opts);
            if (m is null || string.IsNullOrWhiteSpace(m.Version) || string.IsNullOrWhiteSpace(m.DownloadUrl) || string.IsNullOrWhiteSpace(m.Sha512))
                return null;
            if (!Uri.TryCreate(m.DownloadUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                return null;
            return m;
        }
        catch { return null; }
    }
}
