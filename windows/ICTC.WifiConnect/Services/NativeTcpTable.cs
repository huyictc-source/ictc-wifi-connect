using System.Net;
using System.Runtime.InteropServices;

namespace ICTC.WifiConnect.Services;

internal static class NativeTcpTable
{
    private const int AfInet = 2;
    private const int TcpTableOwnerPidAll = 5;

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
        public uint OwningPid;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref int dwOutBufLen,
        bool sort,
        int ipVersion,
        int tblClass,
        uint reserved);

    private static int ConvertPort(uint networkOrderPort) =>
        ((int)(networkOrderPort & 0xFF) << 8) | (int)((networkOrderPort >> 8) & 0xFF);

    private static string StateName(uint state) => state switch
    {
        1 => "CLOSED",
        2 => "LISTENING",
        3 => "SYN_SENT",
        4 => "SYN_RCVD",
        5 => "ESTABLISHED",
        6 => "FIN_WAIT1",
        7 => "FIN_WAIT2",
        8 => "CLOSE_WAIT",
        9 => "CLOSING",
        10 => "LAST_ACK",
        11 => "TIME_WAIT",
        12 => "DELETE_TCB",
        _ => "ACTIVE"
    };

    internal static List<ConnectionFlow> GetActiveTcpFlows(IReadOnlyDictionary<int, string> pidNames, string? filter = null)
    {
        int bufLen = 0;
        _ = GetExtendedTcpTable(IntPtr.Zero, ref bufLen, true, AfInet, TcpTableOwnerPidAll, 0);
        if (bufLen <= 0) return new List<ConnectionFlow>();

        IntPtr buffer = Marshal.AllocHGlobal(bufLen);
        try
        {
            uint ret = GetExtendedTcpTable(buffer, ref bufLen, true, AfInet, TcpTableOwnerPidAll, 0);
            if (ret != 0) return new List<ConnectionFlow>();

            int count = Marshal.ReadInt32(buffer);
            int rowSize = Marshal.SizeOf<MibTcpRowOwnerPid>();
            IntPtr rowPtr = IntPtr.Add(buffer, 4);

            var list = new List<ConnectionFlow>(Math.Min(count, 128));
            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MibTcpRowOwnerPid>(IntPtr.Add(rowPtr, i * rowSize));
                if (row.RemoteAddr == 0 && row.RemotePort == 0) continue; // skip passive listening sockets

                string local = $"{new IPAddress(row.LocalAddr)}:{ConvertPort(row.LocalPort)}";
                string remote = $"{new IPAddress(row.RemoteAddr)}:{ConvertPort(row.RemotePort)}";
                string state = StateName(row.State);
                int pid = (int)row.OwningPid;
                string proc = pidNames.TryGetValue(pid, out string? n) ? n : $"PID {pid}";

                if (!string.IsNullOrWhiteSpace(filter))
                {
                    string f = filter.Trim();
                    bool match = proc.Contains(f, StringComparison.OrdinalIgnoreCase)
                        || remote.Contains(f, StringComparison.OrdinalIgnoreCase)
                        || local.Contains(f, StringComparison.OrdinalIgnoreCase)
                        || state.Contains(f, StringComparison.OrdinalIgnoreCase);
                    if (!match) continue;
                }
                list.Add(new ConnectionFlow(proc, pid, "TCP", local, remote, state));
            }

            return list
                .OrderByDescending(f => f.State == "ESTABLISHED")
                .ThenBy(f => f.ProcessName, StringComparer.OrdinalIgnoreCase)
                .Take(120)
                .ToList();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
