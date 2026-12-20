namespace ICTC.WifiConnect;

internal static class QrShare
{
    // QR render of the credential the user just typed; payload is built from validated input only.
    internal static byte[] Png(string ssid, string pass)
    {
        return FromPayload(Protocol.WifiQrPayload(ssid, pass));
    }
    internal static byte[] FromPayload(string payload)
    {
        var generator = new QRCoder.QRCodeGenerator();
        var data = generator.CreateQrCode(payload, QRCoder.QRCodeGenerator.ECCLevel.M);
        var png = new QRCoder.PngByteQRCode(data);
        return png.GetGraphic(10);
    }
}
