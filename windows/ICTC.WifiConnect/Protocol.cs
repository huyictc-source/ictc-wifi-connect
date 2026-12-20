using System.IO;
using System.Text;
namespace ICTC.WifiConnect;

internal static class Protocol
{
    internal static readonly Guid ServiceId = Guid.Parse("928a7d42-68be-4d29-9ee0-4a0c1bc0c631");
    static readonly UTF8Encoding Utf8 = new(false, true);
    internal static byte[] Encode(string ssid, string pass)
    {
        var s = Utf8.GetBytes(ssid);
        if (s.Length is < 1 or > 32 || ssid.Any(char.IsControl))
            throw new ArgumentException("SSID phải có 1–32 byte UTF-8 và không chứa ký tự điều khiển.");
        if (pass.Length is < 8 or > 63 || pass.Any(c => c < 32 || c > 126))
            throw new ArgumentException("Mật khẩu WPA2 phải có 8–63 ký tự ASCII in được.");
        var frame = new byte[8 + s.Length + pass.Length];
        frame[0] = 73; frame[1] = 67; frame[2] = 87; frame[3] = 67;
        frame[4] = 1; frame[5] = 1;
        frame[6] = (byte)s.Length; frame[7] = (byte)pass.Length;
        s.CopyTo(frame, 8);
        Encoding.ASCII.GetBytes(pass.AsSpan(), frame.AsSpan(8+s.Length));
        return frame;
    }
    internal static byte ReadStatus(byte[] ack)
    {
        if (ack.Length != 6 || ack[0] != 73 || ack[1] != 67 || ack[2] != 87 || ack[3] != 67 || ack[4] != 1 || ack[5] > 3)
            throw new IOException("Phản hồi không đúng giao thức ICTC.");
        return ack[5];
    }
    internal static (string Ssid, string Pass) Decode(byte[] frame)
    {
        // Used only for frames arriving over the authenticated, encrypted RFCOMM link.
        if (frame.Length < 8 || frame[0] != 73 || frame[1] != 67 || frame[2] != 87 || frame[3] != 67 || frame[4] != 1 || frame[5] != 1)
            throw new ArgumentException("Dữ liệu nhận không đúng giao thức ICTC.");
        int s=frame[6], p=frame[7];
        if (s<1||s>32||p<8||p>63||frame.Length!=8+s+p)
            throw new ArgumentException("Khung dữ liệu nhận có độ dài không hợp lệ.");
        var ssidRaw=new byte[s]; Array.Copy(frame,8,ssidRaw,0,s);
        var passChars=new char[p];
        for(int i=0;i<p;i++){ int b=frame[8+s+i]; if(b<32||b>126) throw new ArgumentException("Mật khẩu nhận được có ký tự không hợp lệ."); passChars[i]=(char)b; }
        var utf8=new UTF8Encoding(false,true);
        string ssid; try { ssid=utf8.GetString(ssidRaw); } catch(DecoderFallbackException){ throw new ArgumentException("Tên mạng nhận được không phải UTF-8 hợp lệ."); }
        if(ssid.Any(char.IsControl)) throw new ArgumentException("Tên mạng nhận được có ký tự điều khiển.");
        return (ssid,new string(passChars));
    }
    internal static byte[] Ack(byte status) => new byte[]{73,67,87,67,1,status};
    internal static string WifiQrPayload(string ssid, string pass)
    {
        // Same validation as the Bluetooth frame; QR stays WPA/WPA2 passphrase form.
        Encode(ssid, pass);
        return "WIFI:T:WPA;S:" + Escape(ssid) + ";P:" + Escape(pass) + ";;";
    }
    internal static string Escape(string value)
    {
        var sb = new StringBuilder(value.Length + 8);
        foreach (var c in value) {
            if (c is '\\' or ';' or ',' or ':' or '"') sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }
}
