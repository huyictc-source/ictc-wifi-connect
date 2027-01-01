using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Xml.Linq;
namespace ICTC.WifiConnect;

internal sealed record WifiNetwork(string Ssid, int SignalValue, string Signal, string Security, string State)
{
    public bool IsConnected => State == "Đang kết nối";
    public string ActionLabel => IsConnected ? "✓ Đã kết nối" : "Kết nối";
    public string SecurityGlyph => Security == "Mở" ? "\uE785" : "\uE72E";
}
internal sealed record WifiProfile(int Priority, string Name) { public string PriorityLabel => $"#{Priority}"; }

internal static class NativeWifi
{
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct InterfaceInfo {
        public Guid Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Description;
        public int State;
    }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct ConnectParameters {
        public int Mode; // WLAN_CONNECTION_MODE_PROFILE = 0
        [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
        public IntPtr Ssid;
        public IntPtr Bssid;
        public int BssType; // dot11_BSS_type_infrastructure = 1
        public uint Flags;
    }
    [DllImport("wlanapi.dll")] private static extern uint WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")] private static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr ptr);
    [DllImport("wlanapi.dll", CharSet=CharSet.Unicode)] private static extern uint WlanSetProfile(IntPtr handle, ref Guid id, uint flags, string xml, string? security, [MarshalAs(UnmanagedType.Bool)] bool overwrite, IntPtr reserved, out uint reason);
    [DllImport("wlanapi.dll")] private static extern uint WlanConnect(IntPtr handle, ref Guid id, ref ConnectParameters parameters, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanQueryInterface(IntPtr handle, ref Guid id, int opcode, IntPtr reserved, out uint length, out IntPtr data, out int valueType);
    [DllImport("wlanapi.dll")] private static extern uint WlanGetAvailableNetworkList(IntPtr handle, ref Guid id, uint flags, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern uint WlanGetNetworkBssList(IntPtr handle, ref Guid id, IntPtr dot11Ssid, int dot11BssType, [MarshalAs(UnmanagedType.Bool)] bool securityEnabled, IntPtr reserved, out IntPtr bssList);
    [DllImport("wlanapi.dll", CharSet=CharSet.Unicode)] private static extern uint WlanGetProfileList(IntPtr handle, ref Guid id, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll", CharSet=CharSet.Unicode)] private static extern uint WlanDeleteProfile(IntPtr handle, ref Guid id, string name, IntPtr reserved);
    [DllImport("wlanapi.dll", CharSet=CharSet.Unicode)] private static extern uint WlanSetProfilePosition(IntPtr handle, ref Guid id, string name, uint position, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanDisconnect(IntPtr handle, ref Guid id, IntPtr reserved);
    static void Check(uint code, string operation) { if (code != 0) throw new Win32Exception((int)code, operation + " (mã Windows " + code + ")."); }
    static (IntPtr Handle, Guid Adapter) OpenAdapter()
    {
        Check(WlanOpenHandle(2,IntPtr.Zero,out _,out var handle),"Không mở được WLAN");
        try {
            Check(WlanEnumInterfaces(handle,IntPtr.Zero,out var list),"Không đọc được adapter Wi-Fi");
            Guid adapter = Guid.Empty;
            try {
                int count=Marshal.ReadInt32(list);
                int stride=Marshal.SizeOf<InterfaceInfo>();
                for (int i=0;i<count;i++){
                    var item=Marshal.PtrToStructure<InterfaceInfo>(IntPtr.Add(list,8+i*stride));
                    if(adapter==Guid.Empty || item.State==1) adapter=item.Id;
                    if(item.State==1) break;
                }
            } finally { WlanFreeMemory(list); }
            if(adapter==Guid.Empty) throw new InvalidOperationException("Không tìm thấy adapter Wi-Fi.");
            return (handle, adapter);
        } catch { WlanCloseHandle(handle,IntPtr.Zero); throw; }
    }
    internal static async Task ConnectAsync(string ssid, string pass, bool overwrite, CancellationToken ct)
    {
        // Profiles are created only from the credential entered by the user; never export existing secrets.
        var ns = (XNamespace)"http://www.microsoft.com/networking/WLAN/profile/v1";
        string name = ssid;
        var xml = new XElement(ns+"WLANProfile",
            new XElement(ns+"name",name),
            new XElement(ns+"SSIDConfig",
                new XElement(ns+"SSID",
                    new XElement(ns+"hex",Convert.ToHexString(Encoding.UTF8.GetBytes(ssid))),
                    new XElement(ns+"name",ssid))),
            new XElement(ns+"connectionType","ESS"),
            new XElement(ns+"connectionMode","auto"),
            new XElement(ns+"MSM",
                new XElement(ns+"security",
                    new XElement(ns+"authEncryption",
                        new XElement(ns+"authentication","WPA2PSK"),
                        new XElement(ns+"encryption","AES"),
                        new XElement(ns+"useOneX","false")),
                    new XElement(ns+"sharedKey",
                        new XElement(ns+"keyType","passPhrase"),
                        new XElement(ns+"protected","false"),
                        new XElement(ns+"keyMaterial",pass)))))
            .ToString(SaveOptions.DisableFormatting);
        var (handle, adapter) = OpenAdapter();
        try {
            // Per-user profile, explicitly opt-in for updating an existing profile. OS stores the key.
            uint code=WlanSetProfile(handle,ref adapter,2,xml,null,overwrite,IntPtr.Zero,out uint reason);
            if(code==183) throw new InvalidOperationException("Mạng này đã có cấu hình Windows. Chọn 'Chỉ đồng bộ điện thoại' hoặc cho phép cập nhật nếu có quyền.");
            if(code!=0) throw new InvalidOperationException($"Không lưu được cấu hình Wi-Fi (mã {code}, lý do {reason}).");
            var cp=new ConnectParameters{Mode=0,Profile=name,BssType=1};
            Check(WlanConnect(handle,ref adapter,ref cp,IntPtr.Zero),"Không yêu cầu kết nối được");
            // Query actual interface association. Does not claim internet availability.
            for(int i=0;i<30;i++){
                ct.ThrowIfCancellationRequested();
                await Task.Delay(1000,ct);
                if(IsAssociated(handle,adapter,ssid)) return;
            }
            throw new TimeoutException("Windows chưa xác nhận kết nối Wi-Fi. Kiểm tra mật khẩu, sóng và loại bảo mật.");
        } finally { WlanCloseHandle(handle,IntPtr.Zero); }
    }
    internal static List<WifiNetwork> Scan()
    {
        // Reads names/quality/auth of nearby networks; no key material is ever read.
        var (handle, adapter) = OpenAdapter();
        try {
            Check(WlanGetAvailableNetworkList(handle,ref adapter,0,IntPtr.Zero,out var list),"Không quét được mạng Wi-Fi");
            var result = new List<WifiNetwork>();
            try {
                int count=Marshal.ReadInt32(list);
                const int stride=856; // sizeof(WLAN_AVAILABLE_NETWORK) on both x86 and x64.
                for (int i=0;i<count;i++){
                    var entry=IntPtr.Add(list,8+i*stride);
                    int len=Marshal.ReadInt32(entry,512);
                    if(len<1||len>32) continue;
                    var raw=new byte[len]; Marshal.Copy(IntPtr.Add(entry,516),raw,0,len);
                    string ssid=Encoding.UTF8.GetString(raw);
                    var duplicates=result.FirstOrDefault(x=>x.Ssid==ssid);
                    if(duplicates!=null) continue;
                    int signal=Marshal.ReadInt32(entry,836);
                    int secure=Marshal.ReadInt32(entry,840);
                    int auth=Marshal.ReadInt32(entry,844);
                    int flags=Marshal.ReadInt32(entry,852);
                    string state=(flags&1)!=0?"Đang kết nối":((flags&2)!=0?"Đã lưu trong Windows":"Chưa lưu");
                    result.Add(new WifiNetwork(ssid,signal,signal.ToString()+"%",(secure!=0?AuthName(auth):"Mở"),state));
                }
            } finally { WlanFreeMemory(list); }
            return result.OrderByDescending(x=>x.State=="Đang kết nối").ThenByDescending(x=>x.SignalValue).ToList();
        } finally { WlanCloseHandle(handle,IntPtr.Zero); }
    }
    internal static List<BssidChannelInfo> GetBssList()
    {
        var (handle, adapter) = OpenAdapter();
        try
        {
            // dot11_BSS_type_any = 3; reads native RSSI (dBm), center freq (kHz), and 802.11 Information Elements (Width + WPS).
            Check(WlanGetNetworkBssList(handle, ref adapter, IntPtr.Zero, 3, false, IntPtr.Zero, out var list), "Không đọc được danh sách BSS gốc");
            var result = new List<BssidChannelInfo>();
            try
            {
                int count = Marshal.ReadInt32(list, 4);
                const int stride = 360; // sizeof(WLAN_BSS_ENTRY) on Windows x64/x86
                for (int i = 0; i < count; i++)
                {
                    IntPtr entry = IntPtr.Add(list, 8 + i * stride);
                    int ssidLen = Marshal.ReadInt32(entry, 0);
                    string ssid = "(Mạng ẩn)";
                    if (ssidLen is >= 1 and <= 32)
                    {
                        var rawSsid = new byte[ssidLen];
                        Marshal.Copy(IntPtr.Add(entry, 4), rawSsid, 0, ssidLen);
                        string decoded = Encoding.UTF8.GetString(rawSsid).TrimEnd('\0');
                        if (!string.IsNullOrWhiteSpace(decoded)) ssid = decoded;
                    }

                    var macBytes = new byte[6];
                    Marshal.Copy(IntPtr.Add(entry, 40), macBytes, 0, 6);
                    string bssid = string.Join(":", macBytes.Select(b => b.ToString("x2")));

                    int phyType = Marshal.ReadInt32(entry, 52);
                    int rssiDbm = Marshal.ReadInt32(entry, 56);
                    int linkQuality = Math.Clamp(Marshal.ReadInt32(entry, 60), 0, 100);
                    uint freqKhz = (uint)Marshal.ReadInt32(entry, 72);
                    var (channel, band) = WifiAdvisorLogic.ChannelFromFrequencyKhz(freqKhz);
                    if (channel <= 0) continue;

                    int ieOffset = Marshal.ReadInt32(entry, 352);
                    int ieSize = Marshal.ReadInt32(entry, 356);
                    var ieInfo = new BeaconIeInfo(20, false);
                    if (ieOffset >= stride && ieSize is > 0 and <= 4096)
                    {
                        var ieBytes = new byte[ieSize];
                        Marshal.Copy(IntPtr.Add(entry, ieOffset), ieBytes, 0, ieSize);
                        ieInfo = WifiAdvisorLogic.ParseBeaconInformationElements(ieBytes);
                    }

                    string radio = phyType switch
                    {
                        10 => "802.11ax",
                        8 => "802.11ac",
                        7 => "802.11n",
                        4 => "802.11a",
                        6 => "802.11g",
                        _ => "802.11"
                    };

                    result.Add(new BssidChannelInfo(ssid, bssid, linkQuality, channel, radio, band, ieInfo.ChannelWidthMhz, ieInfo.WpsEnabled, rssiDbm));
                }
            }
            finally { WlanFreeMemory(list); }
            return result;
        }
        finally { WlanCloseHandle(handle, IntPtr.Zero); }
    }

    internal static List<WifiProfile> Profiles()
    {
        var (handle, adapter) = OpenAdapter();
        try {
            Check(WlanGetProfileList(handle,ref adapter,IntPtr.Zero,out var list),"Không đọc được danh sách cấu hình Wi-Fi");
            var result = new List<WifiProfile>();
            try {
                int count=Marshal.ReadInt32(list);
                const int stride=516; // sizeof(WLAN_PROFILE_INFO): WCHAR[256] + DWORD.
                for (int i=0;i<count;i++) {
                    string? name=Marshal.PtrToStringUni(IntPtr.Add(list,8+i*stride));
                    if(!string.IsNullOrEmpty(name)) result.Add(new WifiProfile(result.Count+1,name));
                }
            } finally { WlanFreeMemory(list); }
            return result;
        } finally { WlanCloseHandle(handle,IntPtr.Zero); }
    }
    internal static void Disconnect()
    {
        var (handle, adapter) = OpenAdapter();
        try { Check(WlanDisconnect(handle,ref adapter,IntPtr.Zero),"Không ngắt kết nối được Wi-Fi"); }
        finally { WlanCloseHandle(handle,IntPtr.Zero); }
    }
    internal static void DeleteProfile(string name)
    {
        if(string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Hãy chọn một cấu hình.");
        var (handle, adapter) = OpenAdapter();
        try { Check(WlanDeleteProfile(handle,ref adapter,name,IntPtr.Zero),"Không xóa được cấu hình Wi-Fi"); }
        finally { WlanCloseHandle(handle,IntPtr.Zero); }
    }
    internal static void SetProfilePosition(string name, uint position)
    {
        if(string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Hãy chọn một cấu hình.");
        var (handle, adapter) = OpenAdapter();
        try { Check(WlanSetProfilePosition(handle,ref adapter,name,position,IntPtr.Zero),"Không thay đổi được thứ tự ưu tiên Wi-Fi"); }
        finally { WlanCloseHandle(handle,IntPtr.Zero); }
    }
    internal static void ConnectExistingProfile(string name)
    {
        if(string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Tên cấu hình không hợp lệ.");
        var (handle, adapter) = OpenAdapter();
        try {
            var cp=new ConnectParameters{Mode=0,Profile=name,BssType=1};
            Check(WlanConnect(handle,ref adapter,ref cp,IntPtr.Zero),"Không yêu cầu kết nối lại được");
        } finally { WlanCloseHandle(handle,IntPtr.Zero); }
    }
    static string AuthName(int auth) => auth switch {
        1 => "Mở",
        0x00080002 => "WPA2-Personal",
        0x00080001 => "WPA2/WPA3-Enterprise",
        0x00020000 => "WPA-Personal",
        0x00010000 => "WPA",
        _ => "WPA2/WPA3"
    };
    static bool IsAssociated(IntPtr handle, Guid id, string target)
    {
        // WLAN_CONNECTION_ATTRIBUTES begins with state, mode, WCHAR profile[256], DOT11_SSID.
        if(WlanQueryInterface(handle,ref id,7,IntPtr.Zero,out uint n,out var data,out _)!=0) return false;
        try {
            if(n<556 || Marshal.ReadInt32(data)!=1) return false;
            int len=Marshal.ReadInt32(data,520);
            if(len<1||len>32) return false;
            var raw=new byte[len];Marshal.Copy(IntPtr.Add(data,524),raw,0,len);
            return raw.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(target));
        } finally { WlanFreeMemory(data); }
    }
}
