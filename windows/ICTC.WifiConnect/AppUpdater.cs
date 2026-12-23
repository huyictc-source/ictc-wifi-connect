using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;

namespace ICTC.WifiConnect;

internal sealed class AppUpdater
{
    internal const string DefaultManifestUrl = "https://github.com/huyictc-source/ictc-wifi-connect/releases/latest/download/latest.json";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };
    private bool _busy;
    internal UpdateManifest? AvailableManifest { get; private set; }
    internal string? DownloadedInstallerPath { get; private set; }

    internal static string CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is null ? "1.1.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    internal static string GetManifestUrl()
    {
        try
        {
            string overrideFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ICTC-WiFi-Connect", "update-url.txt");
            if (File.Exists(overrideFile))
            {
                string custom = File.ReadAllText(overrideFile).Trim();
                if (Uri.TryCreate(custom, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                    return custom;
            }
        }
        catch { }
        return DefaultManifestUrl;
    }

    internal async Task CheckForUpdatesAsync(Action<UpdateStatusEvent> onStatus, bool silentIfUpToDate = false)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            onStatus(new UpdateStatusEvent(UpdateState.Checking, "Đang kiểm tra bản cập nhật mới…"));
            using var req = new HttpRequestMessage(HttpMethod.Get, GetManifestUrl());
            req.Headers.UserAgent.ParseAdd($"ICTC-WiFi-Connect/{CurrentVersion}");

            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                if (!silentIfUpToDate)
                    onStatus(new UpdateStatusEvent(UpdateState.Error, $"Chưa tìm thấy bản phát hành (HTTP {(int)resp.StatusCode})."));
                else
                    onStatus(new UpdateStatusEvent(UpdateState.Idle, ""));
                return;
            }

            string json = await resp.Content.ReadAsStringAsync();
            var manifest = AppUpdaterLogic.ParseManifestJson(json);
            if (manifest is null)
            {
                if (!silentIfUpToDate)
                    onStatus(new UpdateStatusEvent(UpdateState.Error, "Tệp latest.json không hợp lệ."));
                return;
            }

            if (!AppUpdaterLogic.IsNewerVersion(CurrentVersion, manifest.Version))
            {
                if (!silentIfUpToDate)
                    onStatus(new UpdateStatusEvent(UpdateState.NotAvailable, $"Bạn đang dùng phiên bản mới nhất (v{CurrentVersion})."));
                else
                    onStatus(new UpdateStatusEvent(UpdateState.Idle, ""));
                return;
            }

            AvailableManifest = manifest;
            onStatus(new UpdateStatusEvent(UpdateState.Available,
                $"Có bản cập nhật mới v{manifest.Version} (hiện tại v{CurrentVersion}).", 0, manifest));
        }
        catch (Exception ex)
        {
            if (!silentIfUpToDate)
                onStatus(new UpdateStatusEvent(UpdateState.Error, $"Không kiểm tra được cập nhật: {ex.Message}"));
        }
        finally { _busy = false; }
    }

    internal async Task DownloadAndVerifyAsync(Action<UpdateStatusEvent> onStatus)
    {
        if (_busy || AvailableManifest is null) return;
        _busy = true;
        try
        {
            var m = AvailableManifest;
            onStatus(new UpdateStatusEvent(UpdateState.Downloading, $"Đang tải bản cài đặt v{m.Version} (0%)…", 0, m));

            using var req = new HttpRequestMessage(HttpMethod.Get, m.DownloadUrl);
            req.Headers.UserAgent.ParseAdd($"ICTC-WiFi-Connect/{CurrentVersion}");
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();

            long total = resp.Content.Headers.ContentLength ?? m.Size;
            string safeName = $"ICTC-WiFi-Connect-Setup-{m.Version}.exe";
            string destPath = Path.Combine(Path.GetTempPath(), safeName);

            await using (var src = await resp.Content.ReadAsStreamAsync())
            await using (var dst = File.Create(destPath))
            {
                byte[] buffer = new byte[65536];
                long readTotal = 0;
                int lastPct = -1;
                int read;
                while ((read = await src.ReadAsync(buffer)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read));
                    readTotal += read;
                    int pct = total > 0 ? (int)Math.Clamp(readTotal * 100 / total, 0, 100) : 0;
                    if (pct != lastPct && (pct % 2 == 0 || pct == 100))
                    {
                        lastPct = pct;
                        onStatus(new UpdateStatusEvent(UpdateState.Downloading,
                            $"Đang tải bản cài đặt v{m.Version} ({pct}%)…", pct, m));
                    }
                }
            }

            byte[] downloadedBytes = await File.ReadAllBytesAsync(destPath);
            if (!AppUpdaterLogic.VerifySha512Base64(downloadedBytes, m.Sha512))
            {
                try { File.Delete(destPath); } catch { }
                onStatus(new UpdateStatusEvent(UpdateState.Error,
                    "Cảnh báo bảo mật: Mã xác thực SHA-512 không khớp! Đã hủy bản tải về."));
                return;
            }

            DownloadedInstallerPath = destPath;
            onStatus(new UpdateStatusEvent(UpdateState.Downloaded,
                $"Đã tải xong & xác thực SHA-512 cho v{m.Version}. Sẵn sàng cài đặt!", 100, m, destPath));
        }
        catch (Exception ex)
        {
            onStatus(new UpdateStatusEvent(UpdateState.Error, $"Lỗi tải bản cập nhật: {ex.Message}"));
        }
        finally { _busy = false; }
    }

    internal bool LaunchSilentInstallerAndExit()
    {
        if (string.IsNullOrWhiteSpace(DownloadedInstallerPath) || !File.Exists(DownloadedInstallerPath))
            return false;
        Process.Start(new ProcessStartInfo
        {
            FileName = DownloadedInstallerPath,
            Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS",
            UseShellExecute = true
        });
        return true;
    }
}
