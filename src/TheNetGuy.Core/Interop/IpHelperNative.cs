using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Interop;

public static class IpHelperNative
{
    private const int AF_INET = 2;
    private const int AF_INET6 = 23;
    private const int ERROR_INSUFFICIENT_BUFFER = 122;

    // ========================================================================
    // SendARP & GetIpNetTable (ARP Resolution)
    // ========================================================================

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(uint destIp, uint srcIp, byte[] macAddr, ref uint physicalAddrLen);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern int GetIpNetTable(IntPtr pIpNetTable, ref int pdwSize, bool bOrder);

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_IPNETROW
    {
        public int dwIndex;
        public int dwPhysAddrLen;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public byte[] bPhysAddr;
        public uint dwAddr;
        public int dwType; // 1=Other, 2=Invalid, 3=Dynamic, 4=Static
    }

    public static string? ResolveMacViaSendArp(IPAddress ipAddress)
    {
        if (ipAddress.AddressFamily != AddressFamily.InterNetwork)
            return null;

        var ipBytes = ipAddress.GetAddressBytes();
        uint destIp = BitConverter.ToUInt32(ipBytes, 0);
        var macBytes = new byte[6];
        uint macLen = (uint)macBytes.Length;

        int res = SendARP(destIp, 0, macBytes, ref macLen);
        if (res != 0 || macLen == 0)
            return null;

        return string.Join(":", macBytes.Take((int)macLen).Select(b => b.ToString("X2")));
    }

    public static Dictionary<string, string> GetArpTable()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int size = 0;
        int ret = GetIpNetTable(IntPtr.Zero, ref size, false);
        if (ret != ERROR_INSUFFICIENT_BUFFER || size <= 0)
            return map;

        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetIpNetTable(buffer, ref size, false) != 0)
                return map;

            int count = Marshal.ReadInt32(buffer);
            IntPtr rowPtr = IntPtr.Add(buffer, 4);
            int rowSize = Marshal.SizeOf<MIB_IPNETROW>();

            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MIB_IPNETROW>(rowPtr);
                rowPtr = IntPtr.Add(rowPtr, rowSize);

                // Only Dynamic (3) and Static (4) valid entries with 6-byte MAC
                if (row.dwType is 3 or 4 && row.dwPhysAddrLen == 6)
                {
                    var mac = string.Join(":", row.bPhysAddr.Take(6).Select(b => b.ToString("X2")));
                    if (mac is not "00:00:00:00:00:00" and not "FF:FF:FF:FF:FF:FF")
                    {
                        var ip = new IPAddress(row.dwAddr).ToString();
                        map[ip] = mac;
                    }
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return map;
    }

    // ========================================================================
    // GetExtendedTcpTable & GetExtendedUdpTable (Netstat with PIDs)
    // ========================================================================

    private enum TCP_TABLE_CLASS
    {
        TCP_TABLE_OWNER_PID_ALL = 5
    }

    private enum UDP_TABLE_CLASS
    {
        UDP_TABLE_OWNER_PID = 1
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref int pdwSize,
        bool bOrder,
        int ulAf,
        TCP_TABLE_CLASS tableClass,
        uint reserved = 0);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedUdpTable(
        IntPtr pUdpTable,
        ref int pdwSize,
        bool bOrder,
        int ulAf,
        UDP_TABLE_CLASS tableClass,
        uint reserved = 0);

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCPROW_OWNER_PID
    {
        public uint state;
        public uint localAddr;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] localPort;
        public uint remoteAddr;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] remotePort;
        public uint owningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCP6ROW_OWNER_PID
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] localAddr;
        public uint localScopeId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] localPort;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] remoteAddr;
        public uint remoteScopeId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] remotePort;
        public uint state;
        public uint owningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_UDPROW_OWNER_PID
    {
        public uint localAddr;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] localPort;
        public uint owningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_UDP6ROW_OWNER_PID
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] localAddr;
        public uint localScopeId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] localPort;
        public uint owningPid;
    }

    public static List<ActiveConnectionEntry> GetAllConnections()
    {
        var results = new List<ActiveConnectionEntry>(256);
        var processMap = BuildProcessNameMap();

        ReadTcpV4(results, processMap);
        ReadTcpV6(results, processMap);
        ReadUdpV4(results, processMap);
        ReadUdpV6(results, processMap);

        return results;
    }

    private static Dictionary<int, string> BuildProcessNameMap()
    {
        var map = new Dictionary<int, string>
        {
            [0] = "System Idle",
            [4] = "System"
        };

        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    map[proc.Id] = proc.ProcessName;
                }
                catch { /* ignore protected/exited */ }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch { /* ignore */ }

        return map;
    }

    private static string ResolveProcessName(Dictionary<int, string> map, int pid)
        => map.TryGetValue(pid, out var name) ? name : $"PID {pid}";

    private static int DecodePort(byte[] portBytes)
        => (portBytes[0] << 8) + portBytes[1];

    private static string DecodeTcpState(uint state) => state switch
    {
        1 => "CLOSED",
        2 => "LISTEN",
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
        _ => state.ToString()
    };

    private static void ReadTcpV4(List<ActiveConnectionEntry> results, Dictionary<int, string> processMap)
    {
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, true, AF_INET, TCP_TABLE_CLASS.TCP_TABLE_OWNER_PID_ALL);
        if (size <= 0) return;

        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, true, AF_INET, TCP_TABLE_CLASS.TCP_TABLE_OWNER_PID_ALL) != 0)
                return;

            int count = Marshal.ReadInt32(buf);
            IntPtr rowPtr = IntPtr.Add(buf, 4);
            int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();

            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(rowPtr);
                rowPtr = IntPtr.Add(rowPtr, rowSize);
                int pid = (int)row.owningPid;
                results.Add(new ActiveConnectionEntry
                {
                    Protocol = "TCP",
                    LocalAddress = new IPAddress(row.localAddr).ToString(),
                    LocalPort = DecodePort(row.localPort),
                    RemoteAddress = new IPAddress(row.remoteAddr).ToString(),
                    RemotePort = row.state == 2 ? 0 : DecodePort(row.remotePort),
                    State = DecodeTcpState(row.state),
                    ProcessId = pid,
                    ProcessName = ResolveProcessName(processMap, pid)
                });
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private static void ReadTcpV6(List<ActiveConnectionEntry> results, Dictionary<int, string> processMap)
    {
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, true, AF_INET6, TCP_TABLE_CLASS.TCP_TABLE_OWNER_PID_ALL);
        if (size <= 0) return;

        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, true, AF_INET6, TCP_TABLE_CLASS.TCP_TABLE_OWNER_PID_ALL) != 0)
                return;

            int count = Marshal.ReadInt32(buf);
            IntPtr rowPtr = IntPtr.Add(buf, 4);
            int rowSize = Marshal.SizeOf<MIB_TCP6ROW_OWNER_PID>();

            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MIB_TCP6ROW_OWNER_PID>(rowPtr);
                rowPtr = IntPtr.Add(rowPtr, rowSize);
                int pid = (int)row.owningPid;
                results.Add(new ActiveConnectionEntry
                {
                    Protocol = "TCPv6",
                    LocalAddress = $"[{new IPAddress(row.localAddr)}]",
                    LocalPort = DecodePort(row.localPort),
                    RemoteAddress = $"[{new IPAddress(row.remoteAddr)}]",
                    RemotePort = row.state == 2 ? 0 : DecodePort(row.remotePort),
                    State = DecodeTcpState(row.state),
                    ProcessId = pid,
                    ProcessName = ResolveProcessName(processMap, pid)
                });
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private static void ReadUdpV4(List<ActiveConnectionEntry> results, Dictionary<int, string> processMap)
    {
        int size = 0;
        GetExtendedUdpTable(IntPtr.Zero, ref size, true, AF_INET, UDP_TABLE_CLASS.UDP_TABLE_OWNER_PID);
        if (size <= 0) return;

        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedUdpTable(buf, ref size, true, AF_INET, UDP_TABLE_CLASS.UDP_TABLE_OWNER_PID) != 0)
                return;

            int count = Marshal.ReadInt32(buf);
            IntPtr rowPtr = IntPtr.Add(buf, 4);
            int rowSize = Marshal.SizeOf<MIB_UDPROW_OWNER_PID>();

            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MIB_UDPROW_OWNER_PID>(rowPtr);
                rowPtr = IntPtr.Add(rowPtr, rowSize);
                int pid = (int)row.owningPid;
                results.Add(new ActiveConnectionEntry
                {
                    Protocol = "UDP",
                    LocalAddress = new IPAddress(row.localAddr).ToString(),
                    LocalPort = DecodePort(row.localPort),
                    RemoteAddress = "*",
                    RemotePort = 0,
                    State = "OPEN",
                    ProcessId = pid,
                    ProcessName = ResolveProcessName(processMap, pid)
                });
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private static void ReadUdpV6(List<ActiveConnectionEntry> results, Dictionary<int, string> processMap)
    {
        int size = 0;
        GetExtendedUdpTable(IntPtr.Zero, ref size, true, AF_INET6, UDP_TABLE_CLASS.UDP_TABLE_OWNER_PID);
        if (size <= 0) return;

        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedUdpTable(buf, ref size, true, AF_INET6, UDP_TABLE_CLASS.UDP_TABLE_OWNER_PID) != 0)
                return;

            int count = Marshal.ReadInt32(buf);
            IntPtr rowPtr = IntPtr.Add(buf, 4);
            int rowSize = Marshal.SizeOf<MIB_UDP6ROW_OWNER_PID>();

            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MIB_UDP6ROW_OWNER_PID>(rowPtr);
                rowPtr = IntPtr.Add(rowPtr, rowSize);
                int pid = (int)row.owningPid;
                results.Add(new ActiveConnectionEntry
                {
                    Protocol = "UDPv6",
                    LocalAddress = $"[{new IPAddress(row.localAddr)}]",
                    LocalPort = DecodePort(row.localPort),
                    RemoteAddress = "*",
                    RemotePort = 0,
                    State = "OPEN",
                    ProcessId = pid,
                    ProcessName = ResolveProcessName(processMap, pid)
                });
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
}
