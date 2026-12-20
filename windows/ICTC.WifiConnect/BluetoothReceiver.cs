using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;
namespace ICTC.WifiConnect;

// Reverse path: phone sends the credential over the same authenticated/encrypted RFCOMM UUID.
internal static class BluetoothReceiver
{
    static RfcommServiceProvider? provider;
    static StreamSocketListener? listener;
    static volatile bool running;
    internal static volatile string LastStatus = "Chưa bật nhận từ điện thoại.";
    internal static event Action<string>? StatusChanged;
    internal static bool Running => running;
    internal static bool AllowProfileUpdate;
    static void Report(string message) { LastStatus = message; StatusChanged?.Invoke(message); }
    internal static async Task StartAsync()
    {
        if (running) return;
        provider = await RfcommServiceProvider.CreateAsync(RfcommServiceId.FromUuid(Protocol.ServiceId));
        listener = new StreamSocketListener();
        listener.ConnectionReceived += OnConnection;
        await listener.BindServiceNameAsync(provider.ServiceId.AsString(),
            SocketProtectionLevel.BluetoothEncryptionWithAuthentication);
        provider.StartAdvertising(listener);
        running = true;
        Report("Đang chờ điện thoại đã ghép nối gửi Wi-Fi…");
    }
    internal static void Stop()
    {
        running = false;
        try { provider?.StopAdvertising(); } catch { }
        try { listener?.Dispose(); } catch { }
        provider = null; listener = null;
        Report("Đã dừng nhận từ điện thoại.");
    }
    static async void OnConnection(StreamSocketListener sender, StreamSocketListenerConnectionReceivedEventArgs args)
    {
        using var socket = args.Socket;
        byte status = 1;
        byte[]? payload = null;
        try {
            using var reader = new DataReader(socket.InputStream);
            uint header = await reader.LoadAsync(8).AsTask();
            if (header != 8) { Report("Kết nối từ điện thoại không đủ dữ liệu."); return; }
            var head = new byte[8]; reader.ReadBytes(head);
            int total = 8 + head[6] + head[7];
            if (total is < 16 or > 103) throw new ArgumentException("Khung nhận có độ dài không hợp lệ.");
            uint rest = await reader.LoadAsync((uint)(total - 8)).AsTask();
            if (rest != total - 8) throw new ArgumentException("Khung nhận bị cắt.");
            payload = new byte[total];
            Array.Copy(head, payload, 8);
            var tail = new byte[total - 8];
            reader.ReadBytes(tail);
            Array.Copy(tail, 0, payload, 8, tail.Length);
            reader.DetachStream();
            var (ssid, pass) = Protocol.Decode(payload);
            Report($"Đã nhận Wi-Fi \"{ssid}\" từ điện thoại. Đang kết nối Windows…");
            using var wlanTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            await NativeWifi.ConnectAsync(ssid, pass, AllowProfileUpdate, wlanTimeout.Token);
            status = 0;
            Report($"Windows đã nhận và kết nối Wi-Fi \"{ssid}\".");
        } catch (ArgumentException ex) { status = 1; Report(ex.Message); }
        catch (OperationCanceledException) { status = 3; Report("Hết thời gian kết nối Wi-Fi từ điện thoại."); }
        catch (TimeoutException ex) { status = 3; Report(ex.Message); }
        catch { status = 3; Report("Không hoàn thành nhận Wi-Fi từ điện thoại. Kiểm tra Bluetooth, adapter Wi-Fi và quyền Windows."); }
        finally {
            try {
                using var writer = new DataWriter(socket.OutputStream);
                writer.WriteBytes(Protocol.Ack(status));
                await writer.StoreAsync(); await writer.FlushAsync(); writer.DetachStream();
            } catch { }
            if (payload != null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(payload);
        }
    }
}
