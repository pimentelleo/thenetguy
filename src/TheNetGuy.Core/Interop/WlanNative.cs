using System.Runtime.InteropServices;
using System.Text;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.Core.Interop;

public static class WlanNative
{
    private const uint WLAN_CLIENT_VERSION_VISTA = 2;
    private const uint WLAN_INTF_OPCODE_RADIO_STATE = 4;
    private const uint WLAN_INTF_OPCODE_CURRENT_CONNECTION = 7;
    private const uint WLAN_INTF_OPCODE_CHANNEL_NUMBER = 8;
    private const uint WLAN_INTF_OPCODE_RSSI = 0x10000102;
    private const uint WLAN_NOTIFICATION_SOURCE_NONE = 0x00000000;
    private const uint WLAN_NOTIFICATION_SOURCE_ACM = 0x00000008;
    private const uint WLAN_NOTIFICATION_ACM_SCAN_COMPLETE = 7;
    private const uint WLAN_NOTIFICATION_ACM_SCAN_FAIL = 8;

    private const uint ERROR_ACCESS_DENIED = 5;
    private const uint ERROR_NOT_READY = 21;
    private const uint ERROR_INVALID_STATE = 5023;
    private const uint ERROR_NDIS_DOT11_POWER_STATE_INVALID = 0x80342002;

    private const int DOT11_RADIO_STATE_ON = 1;
    private const int DOT11_RADIO_STATE_OFF = 2;

    private delegate void WlanNotificationCallback(ref WLAN_NOTIFICATION_DATA data, IntPtr context);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint dwClientVersion, IntPtr pReserved, out uint pdwNegotiatedVersion, out IntPtr phClientHandle);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr hClientHandle, IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr pMemory);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr hClientHandle, IntPtr pReserved, out IntPtr ppInterfaceList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanScan(IntPtr hClientHandle, ref Guid pInterfaceGuid, IntPtr pDot11Ssid, IntPtr pIeData, IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanRegisterNotification(
        IntPtr hClientHandle,
        uint dwNotifSource,
        [MarshalAs(UnmanagedType.Bool)] bool bIgnoreDuplicate,
        WlanNotificationCallback? funcCallback,
        IntPtr pCallbackContext,
        IntPtr pReserved,
        out uint pdwPrevNotifSource);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanGetAvailableNetworkList(IntPtr hClientHandle, ref Guid pInterfaceGuid, uint dwFlags, IntPtr pReserved, out IntPtr ppAvailableNetworkList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanGetNetworkBssList(IntPtr hClientHandle, ref Guid pInterfaceGuid, IntPtr pDot11Ssid, int dot11BssType, [MarshalAs(UnmanagedType.Bool)] bool bSecurityEnabled, IntPtr pReserved, out IntPtr ppWlanBssList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(IntPtr hClientHandle, ref Guid pInterfaceGuid, uint opCode, IntPtr pReserved, out uint pdwDataSize, out IntPtr ppData, out uint pWlanOpcodeValueType);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanSetInterface(IntPtr hClientHandle, ref Guid pInterfaceGuid, uint opCode, uint dwDataSize, IntPtr pData, IntPtr pReserved);

    [StructLayout(LayoutKind.Sequential)]
    private struct WLAN_NOTIFICATION_DATA
    {
        public uint NotificationSource;
        public uint NotificationCode;
        public Guid InterfaceGuid;
        public uint dwDataSize;
        public IntPtr pData;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_INTERFACE_INFO
    {
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strInterfaceDescription;
        public int isState;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DOT11_SSID
    {
        public uint uSSIDLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] ucSSID;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_AVAILABLE_NETWORK
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strProfileName;
        public DOT11_SSID dot11Ssid;
        public int dot11BssType;
        public uint uNumberOfBssids;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bNetworkConnectable;
        public uint wlanNotConnectableReason;
        public uint uNumberOfPhyTypes;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public uint[] dot11PhyTypes;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bMorePhyTypes;
        public uint wlanSignalQuality;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bSecurityEnabled;
        public uint dot11DefaultAuthAlgorithm;
        public uint dot11DefaultCipherAlgorithm;
        public uint dwFlags;
        public uint dwReserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WLAN_RATE_SET
    {
        public uint uRateSetLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 126)]
        public ushort[] usRateSet;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WLAN_BSS_ENTRY
    {
        public DOT11_SSID dot11Ssid;
        public uint uPhyId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] dot11Bssid;
        public int dot11BssType;
        public uint dot11BssPhyType;
        public int lRssi;
        public uint uLinkQuality;
        public byte bInRegDomain; // C BOOLEAN is 1 byte (NOT 4-byte Win32 BOOL)
        public ushort usBeaconPeriod;
        public ulong ullTimestamp;
        public ulong ullHostTimestamp;
        public ushort usCapabilityInformation;
        public uint ulChCenterFrequency; // kHz
        public WLAN_RATE_SET wlanRateSet;
        public uint ulIeOffset;
        public uint ulIeSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WLAN_ASSOCIATION_ATTRIBUTES
    {
        public DOT11_SSID dot11Ssid;
        public int dot11BssType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] dot11Bssid;
        public uint dot11PhyType;
        public uint uDot11PhyIndex;
        public uint wlanSignalQuality;
        public uint ulRxRate; // Kbps
        public uint ulTxRate; // Kbps
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WLAN_SECURITY_ATTRIBUTES
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool bSecurityEnabled;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bOneXEnabled;
        public uint dot11AuthAlgorithm;
        public uint dot11CipherAlgorithm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_CONNECTION_ATTRIBUTES
    {
        public int isState;
        public int wlanConnectionMode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strProfileName;
        public WLAN_ASSOCIATION_ATTRIBUTES wlanAssociationAttributes;
        public WLAN_SECURITY_ATTRIBUTES wlanSecurityAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WLAN_PHY_RADIO_STATE
    {
        public uint dwPhyIndex;
        public int dot11SoftwareRadioState;
        public int dot11HardwareRadioState;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WLAN_RADIO_STATE
    {
        public uint dwNumberOfPhys;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]
        public WLAN_PHY_RADIO_STATE[] PhyRadioState;
    }

    public static int GetBssEntryStructSize() => Marshal.SizeOf<WLAN_BSS_ENTRY>();

    public static WifiScanReport ScanAccessPoints(OuiLookupService oui, bool triggerRescan = true, CancellationToken ct = default)
    {
        var report = new WifiScanReport();

        uint openRes;
        IntPtr clientHandle;
        try
        {
            openRes = WlanOpenHandle(WLAN_CLIENT_VERSION_VISTA, IntPtr.Zero, out _, out clientHandle);
        }
        catch (DllNotFoundException)
        {
            report.Status = WifiScanStatus.ServiceUnavailable;
            report.Message = "Windows Wireless LAN API (wlanapi.dll) is not available on this system.";
            return report;
        }

        if (openRes != 0)
        {
            report.Status = WifiScanStatus.ServiceUnavailable;
            report.Win32ErrorCode = openRes;
            report.Message = $"WLAN AutoConfig service unavailable (Win32 error {openRes}).";
            return report;
        }

        try
        {
            uint enumErr = WlanEnumInterfaces(clientHandle, IntPtr.Zero, out IntPtr ifaceListPtr);
            if (enumErr != 0 || ifaceListPtr == IntPtr.Zero)
            {
                report.Status = WifiScanStatus.NoAdapter;
                report.Win32ErrorCode = enumErr;
                report.Message = "No Wi-Fi adapters detected.";
                return report;
            }

            try
            {
                int ifaceCount = Marshal.ReadInt32(ifaceListPtr);
                if (ifaceCount == 0)
                {
                    report.Status = WifiScanStatus.NoAdapter;
                    report.Message = "No Wi-Fi adapters found on this PC.";
                    return report;
                }

                int ifaceSize = Marshal.SizeOf<WLAN_INTERFACE_INFO>();
                IntPtr curIfacePtr = IntPtr.Add(ifaceListPtr, 8);
                var results = new List<WifiAccessPoint>();
                bool anyRadioOn = false;
                bool anySwOff = false;
                bool anyHwOff = false;
                uint lastErr = 0;

                for (int i = 0; i < ifaceCount; i++)
                {
                    var iface = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(curIfacePtr);
                    curIfacePtr = IntPtr.Add(curIfacePtr, ifaceSize);
                    Guid guid = iface.InterfaceGuid;
                    if (string.IsNullOrEmpty(report.AdapterName))
                        report.AdapterName = iface.strInterfaceDescription;

                    var (hwOff, swOff) = CheckRadioState(clientHandle, guid);
                    if (hwOff) { anyHwOff = true; continue; }
                    if (swOff) { anySwOff = true; continue; }
                    anyRadioOn = true;

                    if (triggerRescan)
                    {
                        uint scanErr = TriggerAndWaitScan(clientHandle, guid, ct);
                        if (scanErr == ERROR_ACCESS_DENIED)
                        {
                            report.Status = WifiScanStatus.LocationPermissionDenied;
                            report.Win32ErrorCode = scanErr;
                            report.Message = "Access denied scanning Wi-Fi. On Windows 11, enable Settings > Privacy & security > Location > 'Let desktop apps access your location'.";
                            return report;
                        }
                        if (scanErr == ERROR_NDIS_DOT11_POWER_STATE_INVALID || scanErr == ERROR_INVALID_STATE)
                        {
                            anySwOff = true;
                            continue;
                        }
                    }

                    var securityBySsid = new Dictionary<string, string>(StringComparer.Ordinal);
                    string? connectedBssid = null;

                    var conn = QueryCurrentConnectionInternal(clientHandle, guid, iface.strInterfaceDescription);
                    if (conn?.IsConnected == true)
                        connectedBssid = conn.Bssid;

                    if (WlanGetAvailableNetworkList(clientHandle, ref guid, 0x00000003, IntPtr.Zero, out IntPtr netListPtr) == 0 && netListPtr != IntPtr.Zero)
                    {
                        try
                        {
                            int netCount = Marshal.ReadInt32(netListPtr);
                            int netSize = Marshal.SizeOf<WLAN_AVAILABLE_NETWORK>();
                            IntPtr netPtr = IntPtr.Add(netListPtr, 8);
                            for (int n = 0; n < netCount; n++)
                            {
                                var net = Marshal.PtrToStructure<WLAN_AVAILABLE_NETWORK>(netPtr);
                                netPtr = IntPtr.Add(netPtr, netSize);
                                var ssid = DecodeSsid(net.dot11Ssid);
                                securityBySsid[ssid] = FormatSecurity(net.bSecurityEnabled, net.dot11DefaultAuthAlgorithm, net.dot11DefaultCipherAlgorithm);
                            }
                        }
                        finally { WlanFreeMemory(netListPtr); }
                    }

                    uint bssErr = WlanGetNetworkBssList(clientHandle, ref guid, IntPtr.Zero, 3, false, IntPtr.Zero, out IntPtr bssListPtr);
                    if (bssErr == ERROR_ACCESS_DENIED)
                    {
                        report.Status = WifiScanStatus.LocationPermissionDenied;
                        report.Win32ErrorCode = bssErr;
                        report.Message = "Access denied reading Wi-Fi BSSID list. On Windows 11, enable Settings > Privacy & security > Location > 'Let desktop apps access your location'.";
                        return report;
                    }
                    if (bssErr == ERROR_NDIS_DOT11_POWER_STATE_INVALID || bssErr == ERROR_INVALID_STATE || bssErr == ERROR_NOT_READY)
                    {
                        anySwOff = true;
                        lastErr = bssErr;
                        continue;
                    }
                    if (bssErr != 0)
                    {
                        lastErr = bssErr;
                        continue;
                    }

                    if (bssListPtr != IntPtr.Zero)
                    {
                        try
                        {
                            int bssCount = Marshal.ReadInt32(bssListPtr, 4);
                            int bssSize = Marshal.SizeOf<WLAN_BSS_ENTRY>();
                            IntPtr bssPtr = IntPtr.Add(bssListPtr, 8);

                            for (int b = 0; b < bssCount; b++)
                            {
                                var entry = Marshal.PtrToStructure<WLAN_BSS_ENTRY>(bssPtr);
                                var bssBasePtr = bssPtr;
                                bssPtr = IntPtr.Add(bssPtr, bssSize);

                                var ssid = DecodeSsid(entry.dot11Ssid);
                                var bssid = string.Join(":", entry.dot11Bssid.Select(x => x.ToString("X2")));
                                int freqMhz = (int)(entry.ulChCenterFrequency / 1000);
                                var (channel, band) = FrequencyToChannelAndBand(freqMhz);
                                int widthMhz = ParseChannelWidthFromIe(bssBasePtr, entry.ulIeOffset, entry.ulIeSize, band);

                                securityBySsid.TryGetValue(ssid, out var sec);
                                if (string.IsNullOrEmpty(sec))
                                    sec = (entry.usCapabilityInformation & 0x0010) != 0 ? "Protected (WPA/WPA2)" : "Open";

                                results.Add(new WifiAccessPoint
                                {
                                    Ssid = ssid,
                                    Bssid = bssid,
                                    Vendor = oui.LookupVendor(bssid),
                                    RssiDbm = entry.lRssi,
                                    SignalQuality = Math.Clamp((int)entry.uLinkQuality, 0, 100),
                                    Channel = channel,
                                    FrequencyMhz = freqMhz,
                                    Band = band,
                                    ChannelWidthMhz = widthMhz,
                                    PhyType = FormatPhyType(entry.dot11BssPhyType),
                                    Security = sec,
                                    IsConnected = string.Equals(bssid, connectedBssid, StringComparison.OrdinalIgnoreCase),
                                    InterfaceName = iface.strInterfaceDescription
                                });
                            }
                        }
                        finally { WlanFreeMemory(bssListPtr); }
                    }
                }

                report.AccessPoints = results
                    .GroupBy(ap => ap.Bssid, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.OrderByDescending(x => x.IsConnected).ThenByDescending(x => x.RssiDbm).First())
                    .OrderByDescending(x => x.IsConnected)
                    .ThenByDescending(x => x.RssiDbm)
                    .ToList();

                if (report.AccessPoints.Count == 0 && !anyRadioOn)
                {
                    if (anyHwOff)
                    {
                        report.Status = WifiScanStatus.HardwareRadioOff;
                        report.Message = $"Wi-Fi hardware switch is OFF on '{report.AdapterName}'.";
                    }
                    else if (anySwOff)
                    {
                        report.Status = WifiScanStatus.SoftwareRadioOff;
                        report.Message = $"Wi-Fi radio is turned OFF on '{report.AdapterName}'.";
                    }
                }
                else if (report.AccessPoints.Count == 0 && lastErr != 0)
                {
                    report.Status = WifiScanStatus.Error;
                    report.Win32ErrorCode = lastErr;
                    report.Message = $"WLAN scan failed (Win32 error 0x{lastErr:X}).";
                }
            }
            finally { WlanFreeMemory(ifaceListPtr); }
        }
        finally
        {
            WlanCloseHandle(clientHandle, IntPtr.Zero);
        }

        return report;
    }

    public static (bool Success, string? Error) TryEnableSoftwareRadio()
    {
        uint openRes = WlanOpenHandle(WLAN_CLIENT_VERSION_VISTA, IntPtr.Zero, out _, out IntPtr clientHandle);
        if (openRes != 0)
            return (false, $"WLAN service unavailable (error {openRes}).");

        try
        {
            if (WlanEnumInterfaces(clientHandle, IntPtr.Zero, out IntPtr ifaceListPtr) != 0 || ifaceListPtr == IntPtr.Zero)
                return (false, "No Wi-Fi adapters found.");

            try
            {
                int ifaceCount = Marshal.ReadInt32(ifaceListPtr);
                int ifaceSize = Marshal.SizeOf<WLAN_INTERFACE_INFO>();
                IntPtr curPtr = IntPtr.Add(ifaceListPtr, 8);
                uint lastErr = 0;
                bool anyEnabled = false;

                for (int i = 0; i < ifaceCount; i++)
                {
                    var iface = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(curPtr);
                    curPtr = IntPtr.Add(curPtr, ifaceSize);
                    Guid guid = iface.InterfaceGuid;

                    uint physCount = 1;
                    if (WlanQueryInterface(clientHandle, ref guid, WLAN_INTF_OPCODE_RADIO_STATE, IntPtr.Zero,
                            out _, out IntPtr radioPtr, out _) == 0 && radioPtr != IntPtr.Zero)
                    {
                        try
                        {
                            var rs = Marshal.PtrToStructure<WLAN_RADIO_STATE>(radioPtr);
                            physCount = Math.Clamp(rs.dwNumberOfPhys, 1u, 64u);
                        }
                        finally { WlanFreeMemory(radioPtr); }
                    }

                    int structSize = Marshal.SizeOf<WLAN_PHY_RADIO_STATE>();
                    IntPtr setBuf = Marshal.AllocHGlobal(structSize);
                    try
                    {
                        for (uint phy = 0; phy < physCount; phy++)
                        {
                            var state = new WLAN_PHY_RADIO_STATE
                            {
                                dwPhyIndex = phy,
                                dot11SoftwareRadioState = DOT11_RADIO_STATE_ON,
                                dot11HardwareRadioState = 0
                            };
                            Marshal.StructureToPtr(state, setBuf, false);
                            uint err = WlanSetInterface(clientHandle, ref guid, WLAN_INTF_OPCODE_RADIO_STATE,
                                (uint)structSize, setBuf, IntPtr.Zero);
                            if (err == 0) anyEnabled = true;
                            else lastErr = err;
                        }
                    }
                    finally { Marshal.FreeHGlobal(setBuf); }
                }

                if (anyEnabled) return (true, null);
                return (false, lastErr == ERROR_ACCESS_DENIED
                    ? "Access denied enabling Wi-Fi radio. Please enable Wi-Fi in Windows Settings."
                    : $"Could not enable Wi-Fi radio (Win32 error {lastErr}).");
            }
            finally { WlanFreeMemory(ifaceListPtr); }
        }
        finally
        {
            WlanCloseHandle(clientHandle, IntPtr.Zero);
        }
    }

    private static uint TriggerAndWaitScan(IntPtr clientHandle, Guid ifaceGuid, CancellationToken ct)
    {
        using var scanDone = new ManualResetEventSlim(false);
        WlanNotificationCallback callback = (ref WLAN_NOTIFICATION_DATA data, IntPtr _) =>
        {
            if (data.NotificationSource == WLAN_NOTIFICATION_SOURCE_ACM &&
                data.InterfaceGuid == ifaceGuid &&
                (data.NotificationCode == WLAN_NOTIFICATION_ACM_SCAN_COMPLETE ||
                 data.NotificationCode == WLAN_NOTIFICATION_ACM_SCAN_FAIL))
            {
                scanDone.Set();
            }
        };

        bool registered = WlanRegisterNotification(clientHandle, WLAN_NOTIFICATION_SOURCE_ACM, true,
            callback, IntPtr.Zero, IntPtr.Zero, out _) == 0;

        try
        {
            uint err = WlanScan(clientHandle, ref ifaceGuid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (err != 0)
                return err;

            if (registered)
            {
                try { scanDone.Wait(TimeSpan.FromMilliseconds(4000), ct); }
                catch (OperationCanceledException) { }
            }
            else
            {
                Thread.Sleep(1500);
            }

            GC.KeepAlive(callback);
            return 0;
        }
        finally
        {
            if (registered)
                _ = WlanRegisterNotification(clientHandle, WLAN_NOTIFICATION_SOURCE_NONE, true, null, IntPtr.Zero, IntPtr.Zero, out _);
        }
    }

    private static (bool HardwareOff, bool SoftwareOff) CheckRadioState(IntPtr clientHandle, Guid guid)
    {
        if (WlanQueryInterface(clientHandle, ref guid, WLAN_INTF_OPCODE_RADIO_STATE, IntPtr.Zero,
                out _, out IntPtr dataPtr, out _) != 0 || dataPtr == IntPtr.Zero)
            return (false, false);

        try
        {
            var radio = Marshal.PtrToStructure<WLAN_RADIO_STATE>(dataPtr);
            int count = (int)Math.Min(radio.dwNumberOfPhys, 64u);
            if (count == 0) return (false, false);

            bool allHwOff = true;
            bool allSwOff = true;
            for (int i = 0; i < count; i++)
            {
                if (radio.PhyRadioState[i].dot11HardwareRadioState != DOT11_RADIO_STATE_OFF) allHwOff = false;
                if (radio.PhyRadioState[i].dot11SoftwareRadioState != DOT11_RADIO_STATE_OFF) allSwOff = false;
            }
            return (allHwOff, allSwOff);
        }
        finally { WlanFreeMemory(dataPtr); }
    }

    public static WifiConnectionSnapshot? GetCurrentConnection()
    {
        try
        {
            if (WlanOpenHandle(WLAN_CLIENT_VERSION_VISTA, IntPtr.Zero, out _, out IntPtr clientHandle) != 0)
                return null;

            try
            {
                if (WlanEnumInterfaces(clientHandle, IntPtr.Zero, out IntPtr ifaceListPtr) != 0 || ifaceListPtr == IntPtr.Zero)
                    return null;

                try
                {
                    int ifaceCount = Marshal.ReadInt32(ifaceListPtr);
                    int ifaceSize = Marshal.SizeOf<WLAN_INTERFACE_INFO>();
                    IntPtr curIfacePtr = IntPtr.Add(ifaceListPtr, 8);

                    for (int i = 0; i < ifaceCount; i++)
                    {
                        var iface = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(curIfacePtr);
                        curIfacePtr = IntPtr.Add(curIfacePtr, ifaceSize);

                        var snap = QueryCurrentConnectionInternal(clientHandle, iface.InterfaceGuid, iface.strInterfaceDescription);
                        if (snap?.IsConnected == true)
                            return snap;
                    }
                }
                finally { WlanFreeMemory(ifaceListPtr); }
            }
            finally { WlanCloseHandle(clientHandle, IntPtr.Zero); }
        }
        catch { /* non-WiFi machine */ }

        return null;
    }

    private static WifiConnectionSnapshot? QueryCurrentConnectionInternal(IntPtr clientHandle, Guid guid, string interfaceName)
    {
        if (WlanQueryInterface(clientHandle, ref guid, WLAN_INTF_OPCODE_CURRENT_CONNECTION, IntPtr.Zero,
                out _, out IntPtr dataPtr, out _) != 0 || dataPtr == IntPtr.Zero)
            return null;

        try
        {
            var attr = Marshal.PtrToStructure<WLAN_CONNECTION_ATTRIBUTES>(dataPtr);
            if (attr.isState != 1) // wlan_interface_state_connected == 1
                return new WifiConnectionSnapshot { IsConnected = false, InterfaceName = interfaceName };

            int quality = (int)attr.wlanAssociationAttributes.wlanSignalQuality;
            int rssi = (quality / 2) - 100;
            if (WlanQueryInterface(clientHandle, ref guid, WLAN_INTF_OPCODE_RSSI, IntPtr.Zero,
                    out uint rssiSize, out IntPtr rssiPtr, out _) == 0 && rssiPtr != IntPtr.Zero && rssiSize >= 4)
            {
                try { rssi = Marshal.ReadInt32(rssiPtr); }
                finally { WlanFreeMemory(rssiPtr); }
            }

            int channel = 0;
            if (WlanQueryInterface(clientHandle, ref guid, WLAN_INTF_OPCODE_CHANNEL_NUMBER, IntPtr.Zero,
                    out uint chSize, out IntPtr chPtr, out _) == 0 && chPtr != IntPtr.Zero && chSize >= 4)
            {
                try { channel = Marshal.ReadInt32(chPtr); }
                finally { WlanFreeMemory(chPtr); }
            }

            var bssid = string.Join(":", attr.wlanAssociationAttributes.dot11Bssid.Select(b => b.ToString("X2")));

            return new WifiConnectionSnapshot
            {
                IsConnected = true,
                InterfaceName = interfaceName,
                Ssid = DecodeSsid(attr.wlanAssociationAttributes.dot11Ssid),
                Bssid = bssid,
                SignalQuality = quality,
                RssiDbm = rssi,
                Channel = channel,
                RxRateMbps = attr.wlanAssociationAttributes.ulRxRate / 1000.0,
                TxRateMbps = attr.wlanAssociationAttributes.ulTxRate / 1000.0,
                PhyType = FormatPhyType(attr.wlanAssociationAttributes.dot11PhyType),
                Security = FormatSecurity(attr.wlanSecurityAttributes.bSecurityEnabled,
                    attr.wlanSecurityAttributes.dot11AuthAlgorithm,
                    attr.wlanSecurityAttributes.dot11CipherAlgorithm)
            };
        }
        finally { WlanFreeMemory(dataPtr); }
    }

    public static (int Channel, string Band) FrequencyToChannelAndBand(int freqMhz)
    {
        if (freqMhz is >= 2412 and <= 2472)
            return ((freqMhz - 2407) / 5, "2.4 GHz");
        if (freqMhz == 2484)
            return (14, "2.4 GHz");
        if (freqMhz is >= 5160 and <= 5885)
            return ((freqMhz - 5000) / 5, "5 GHz");
        if (freqMhz is >= 5955 and <= 7115)
            return ((freqMhz - 5950) / 5, "6 GHz");
        return (0, freqMhz >= 5925 ? "6 GHz" : freqMhz >= 4900 ? "5 GHz" : "2.4 GHz");
    }

    private static int ParseChannelWidthFromIe(IntPtr bssEntryPtr, uint ieOffset, uint ieSize, string band)
    {
        if (ieOffset == 0 || ieSize < 4 || ieSize > 4096)
            return 20;

        try
        {
            var ieBytes = new byte[ieSize];
            Marshal.Copy(IntPtr.Add(bssEntryPtr, (int)ieOffset), ieBytes, 0, (int)ieSize);
            int width = 20;
            int idx = 0;

            while (idx + 2 <= ieBytes.Length)
            {
                byte id = ieBytes[idx];
                byte len = ieBytes[idx + 1];
                if (idx + 2 + len > ieBytes.Length) break;

                // HT Operation (61): byte 1 bits 0-1 indicate secondary channel offset (40 MHz)
                if (id == 61 && len >= 2)
                {
                    if ((ieBytes[idx + 3] & 0x03) != 0)
                        width = Math.Max(width, 40);
                }
                // VHT Operation (192): byte 0 indicates channel width (1=80 MHz, 2=160 MHz, 3=80+80)
                else if (id == 192 && len >= 1)
                {
                    byte vhtWidth = ieBytes[idx + 2];
                    if (vhtWidth == 1) width = Math.Max(width, 80);
                    else if (vhtWidth is 2 or 3) width = Math.Max(width, 160);
                }

                idx += 2 + len;
            }

            return width;
        }
        catch
        {
            return band == "2.4 GHz" ? 20 : 40;
        }
    }

    private static string DecodeSsid(DOT11_SSID ssid)
    {
        if (ssid.uSSIDLength == 0 || ssid.ucSSID is null)
            return string.Empty;
        int len = Math.Min((int)ssid.uSSIDLength, ssid.ucSSID.Length);
        return Encoding.UTF8.GetString(ssid.ucSSID, 0, len).TrimEnd('\0');
    }

    public static string FormatPhyType(uint phyType) => phyType switch
    {
        1 => "802.11 FHSS",
        2 => "802.11 DSSS",
        3 => "802.11 IR",
        4 => "802.11a",
        5 => "802.11b",
        6 => "802.11g",
        7 => "Wi-Fi 4 (802.11n)",
        8 => "Wi-Fi 5 (802.11ac)",
        9 => "802.11ad",
        10 => "Wi-Fi 6 (802.11ax)",
        11 => "Wi-Fi 7 (802.11be)",
        _ => "802.11"
    };

    public static string FormatSecurity(bool enabled, uint auth, uint cipher)
    {
        if (!enabled) return "Open";
        var authName = auth switch
        {
            1 => "Open",
            2 => "WEP Shared",
            3 => "WPA-Enterprise",
            4 => "WPA-Personal",
            5 => "RSNA",
            6 => "WPA2-Enterprise",
            7 => "WPA2-Personal",
            8 => "WPA3-Enterprise",
            9 => "WPA3-Personal (SAE)",
            10 => "OWE",
            11 => "WPA3-Enterprise 192-bit",
            _ => $"Auth({auth})"
        };
        var cipherName = cipher switch
        {
            1 => "WEP40",
            2 => "TKIP",
            4 => "AES/CCMP",
            5 => "WEP104",
            8 => "GCMP",
            9 => "GCMP-256",
            _ => string.Empty
        };
        return string.IsNullOrEmpty(cipherName) ? authName : $"{authName} ({cipherName})";
    }
}
