using System.IO;
using System.Security.Cryptography;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;
namespace ICTC.WifiConnect;

internal static class BluetoothTransport
{
    internal static async Task<IReadOnlyList<DeviceInformation>> PairedAsync()
    {
        var devices = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
        return devices.Where(x => x.Pairing.IsPaired).OrderBy(x => x.Name).ToList();
    }
    internal static async Task<byte> SendAsync(DeviceInformation info, byte[] payload, CancellationToken ct)
    {
        // Only a device the user selected and OS-paired. Authenticated + encrypted RFCOMM; no insecure fallback.
        if (!info.Pairing.IsPaired) throw new IOException("Thiết bị chưa ghép nối.");
        using var device = await BluetoothDevice.FromIdAsync(info.Id).AsTask(ct);
        if (device is null || !device.DeviceInformation.Pairing.IsPaired)
            throw new IOException("Không mở được thiết bị đã ghép nối.");
        var result = await device.GetRfcommServicesForIdAsync(RfcommServiceId.FromUuid(Protocol.ServiceId), BluetoothCacheMode.Uncached).AsTask(ct);
        if (result.Error != BluetoothError.Success || result.Services.Count == 0)
            throw new IOException("Không tìm thấy dịch vụ ICTC trên điện thoại. Hãy bật chế độ nhận.");
        using var service = result.Services[0];
        using var socket = new StreamSocket();
        await socket.ConnectAsync(service.ConnectionHostName, service.ConnectionServiceName,
            SocketProtectionLevel.BluetoothEncryptionWithAuthentication).AsTask(ct);
        using (var writer = new DataWriter(socket.OutputStream)) {
            writer.WriteBytes(payload);
            await writer.StoreAsync().AsTask(ct);
            await writer.FlushAsync().AsTask(ct);
            writer.DetachStream();
        }
        byte[] ack = new byte[6];
        using (var reader = new DataReader(socket.InputStream)) {
            uint loaded = await reader.LoadAsync(6).AsTask(ct);
            if (loaded != 6) throw new IOException("Điện thoại chưa xác nhận tiếp nhận.");
            reader.ReadBytes(ack);
            reader.DetachStream();
        }
        return Protocol.ReadStatus(ack);
    }
}
