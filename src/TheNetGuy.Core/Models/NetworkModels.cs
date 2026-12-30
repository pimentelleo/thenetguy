using System.Text.Json.Serialization;

namespace TheNetGuy.Core.Models;

// ============================================================================
// App Settings, Favorites & Saved Profiles
// ============================================================================

public sealed class AppSettings
{
    public string Language { get; set; } = string.Empty; // Empty = auto-detect Windows UI language (fallback: "en")
    public string Theme { get; set; } = "Dark";     // "Dark", "Light", "System"
    public bool MinimizeToTray { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;
    public bool StartWatcherOnLaunch { get; set; } = true;
    public bool EnableWatcherSound { get; set; } = true;
    public bool EnableWatcherNotifications { get; set; } = true;
    public string CustomIperf3Path { get; set; } = string.Empty;
    public List<string> HiddenTools { get; set; } = [];
    public List<string> RecentTargets { get; set; } =
        ["8.8.8.8", "1.1.1.1", "google.com", "cloudflare.com", "github.com"];
}

public sealed class FavoriteHost
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class SavedDeviceProfile
{
    public string MacAddress { get; set; } = string.Empty; // Normalized AA:BB:CC:DD:EE:FF
    public string CustomName { get; set; } = string.Empty;
    public string DeviceType { get; set; } = "Generic"; // Router, PC, Server, Phone, Printer, IoT, TV, NAS, Camera, Generic
    public string Notes { get; set; } = string.Empty;
    public bool IsFavorite { get; set; }
    public string LastKnownIp { get; set; } = string.Empty;
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
}

// ============================================================================
// 1. Network Info
// ============================================================================

public sealed class NetworkAdapterInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string InterfaceType { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool IsUp { get; set; }
    public bool IsWifi { get; set; }
    public string MacAddress { get; set; } = string.Empty;
    public string Vendor { get; set; } = string.Empty;
    public long SpeedBitsPerSecond { get; set; }
    public string SpeedDisplay { get; set; } = string.Empty;
    public List<string> IPv4Addresses { get; set; } = [];
    public List<string> SubnetMasks { get; set; } = [];
    public List<string> IPv4Gateways { get; set; } = [];
    public List<string> IPv4DnsServers { get; set; } = [];
    public List<string> IPv6Addresses { get; set; } = [];
    public List<string> IPv6Gateways { get; set; } = [];
    public List<string> IPv6DnsServers { get; set; } = [];
    public List<string> Gateways { get; set; } = [];
    public List<string> DnsServers { get; set; } = [];
    public List<string> DhcpServers { get; set; } = [];
    public bool IsDhcpEnabled { get; set; }
    public int Mtu { get; set; }
    public int IPv6Mtu { get; set; }
    public string PrimaryIPv4 => IPv4Addresses.FirstOrDefault() ?? "—";
    public string PrimarySubnetMask => SubnetMasks.FirstOrDefault() ?? "—";
    public string PrimaryIPv4Gateway => IPv4Gateways.FirstOrDefault() ?? "—";
    public string PrimaryIPv6 => IPv6Addresses.FirstOrDefault(a => !a.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase))
                                 ?? IPv6Addresses.FirstOrDefault() ?? "—";
    public string LinkLocalIPv6 => IPv6Addresses.FirstOrDefault(a => a.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase)) ?? "—";
    public string PrimaryIPv6Gateway => IPv6Gateways.FirstOrDefault() ?? "—";
    public string PrimaryGateway => IPv4Gateways.FirstOrDefault() ?? IPv6Gateways.FirstOrDefault() ?? Gateways.FirstOrDefault() ?? "—";
    public string PrimaryCidr { get; set; } = string.Empty;
    public int PrimaryIPv6PrefixLength { get; set; }
}

public sealed class PublicIpInfo
{
    public string Ip { get; set; } = "—";
    public string Isp { get; set; } = "—";
    public string Organization { get; set; } = "—";
    public string Asn { get; set; } = "—";
    public string City { get; set; } = "—";
    public string Region { get; set; } = "—";
    public string Country { get; set; } = "—";
    public string CountryCode { get; set; } = string.Empty;
    public string Timezone { get; set; } = "—";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public bool IsSuccess { get; set; }
    public string? Error { get; set; }
}

public sealed class TrafficSample
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public double DownloadBytesPerSec { get; set; }
    public double UploadBytesPerSec { get; set; }
    public long TotalReceivedBytes { get; set; }
    public long TotalSentBytes { get; set; }
}

// ============================================================================
// 2. Watcher
// ============================================================================

public enum WatcherCheckType
{
    Icmp,
    Tcp,
    Http
}

public enum WatcherState
{
    Unknown,
    Online,
    Offline
}

public sealed class WatcherTarget
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public WatcherCheckType CheckType { get; set; } = WatcherCheckType.Icmp;
    public int Port { get; set; } = 80;
    public int ExpectedHttpStatus { get; set; } = 200;
    public int IntervalSeconds { get; set; } = 15;
    public int TimeoutMs { get; set; } = 3000;
    public bool IsEnabled { get; set; } = true;
    public bool NotifyOnChange { get; set; } = true;
    public bool PlaySound { get; set; } = true;

    [JsonIgnore] public WatcherState State { get; set; } = WatcherState.Unknown;
    [JsonIgnore] public double LastLatencyMs { get; set; }
    [JsonIgnore] public string LastMessage { get; set; } = string.Empty;
    [JsonIgnore] public DateTime? LastCheckedAt { get; set; }
    [JsonIgnore] public DateTime? LastStateChangedAt { get; set; }
    [JsonIgnore] public int TotalChecks { get; set; }
    [JsonIgnore] public int SuccessfulChecks { get; set; }
    [JsonIgnore] public List<bool> RecentHistory { get; set; } = [];
    [JsonIgnore] public double UptimePercent => TotalChecks == 0 ? 0 : (double)SuccessfulChecks / TotalChecks * 100.0;
}

public sealed class WatcherEventLog
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string TargetId { get; set; } = string.Empty;
    public string TargetName { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public WatcherState PreviousState { get; set; }
    public WatcherState NewState { get; set; }
    public string Details { get; set; } = string.Empty;
}

// ============================================================================
// 3. LAN & Subnet Scanner
// ============================================================================

public sealed class DiscoveredHost
{
    public string IpAddress { get; set; } = string.Empty;
    public uint IpSortKey { get; set; }
    public string MacAddress { get; set; } = string.Empty;
    public string Vendor { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public string CustomName { get; set; } = string.Empty;
    public string DeviceType { get; set; } = "Generic";
    public string Notes { get; set; } = string.Empty;
    public bool IsFavorite { get; set; }
    public bool IsGateway { get; set; }
    public bool IsLocalDevice { get; set; }
    public double LatencyMs { get; set; }
    public string DiscoveryMethod { get; set; } = string.Empty;
    public List<int> OpenQuickPorts { get; set; } = [];
    public string OpenPortsDisplay => OpenQuickPorts.Count == 0 ? "—" : string.Join(", ", OpenQuickPorts);
    public string DisplayName => !string.IsNullOrWhiteSpace(CustomName)
        ? CustomName
        : (!string.IsNullOrWhiteSpace(Hostname) ? Hostname : IpAddress);
}

// ============================================================================
// 4. Ping
// ============================================================================

public enum PingMode
{
    Icmp,
    Tcp,
    Http
}

public sealed class PingOptionsConfig
{
    public string Target { get; set; } = "8.8.8.8";
    public PingMode Mode { get; set; } = PingMode.Icmp;
    public int Count { get; set; } = 0; // 0 = continuous
    public int IntervalMs { get; set; } = 1000;
    public int TimeoutMs { get; set; } = 3000;
    public int PacketSize { get; set; } = 32;
    public int Ttl { get; set; } = 128;
    public bool DontFragment { get; set; }
    public int TcpPort { get; set; } = 80;
    public bool HttpUseGet { get; set; }
}

public sealed class PingReplyEntry
{
    public int Sequence { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Address { get; set; } = string.Empty;
    public bool Success { get; set; }
    public double RoundtripMs { get; set; }
    public int Ttl { get; set; }
    public int Bytes { get; set; }
    public int? HttpStatusCode { get; set; }
    public string StatusText { get; set; } = string.Empty;
}

// ============================================================================
// 5. GeoPing
// ============================================================================

public sealed class GeoPingProbeResult
{
    public string Continent { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Network { get; set; } = string.Empty;
    public int Asn { get; set; }
    public string ResolvedAddress { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public double? MinMs { get; set; }
    public double? AvgMs { get; set; }
    public double? MaxMs { get; set; }
    public double LossPercent { get; set; }
    public string RawOutput { get; set; } = string.Empty;
    public bool IsSuccess => Status == "finished" && AvgMs.HasValue && LossPercent < 100;
}

// ============================================================================
// 6. Traceroute
// ============================================================================

public enum TracerouteProtocol
{
    Icmp,
    Tcp
}

// ============================================================================
// 6b. MTR (WinMTR — Continuous Traceroute + Ping)
// ============================================================================

public enum MtrIpVersionPreference
{
    Auto,
    IPv4,
    IPv6
}

public sealed class MtrConfig
{
    public string Target { get; set; } = "1.1.1.1";
    public TracerouteProtocol Protocol { get; set; } = TracerouteProtocol.Icmp;
    public MtrIpVersionPreference IpVersion { get; set; } = MtrIpVersionPreference.Auto;
    public int TcpPort { get; set; } = 80;
    public int MaxHops { get; set; } = 30;
    public int IntervalMs { get; set; } = 1000;
    public int TimeoutMs { get; set; } = 1500;
    public int PacketSize { get; set; } = 64;
    public bool ResolveHostnames { get; set; } = true;
    public bool EnrichGeoIp { get; set; } = true;
}

public sealed class MtrHopSnapshot
{
    public int HopNumber { get; set; }
    public string IpAddress { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public int Sent { get; set; }
    public int Received { get; set; }
    public int Lost => Math.Max(0, Sent - Received);
    public double LossPercent => Sent == 0 ? 0 : Math.Round((Sent - Received) * 100.0 / Sent, 1);
    public double? BestMs { get; set; }
    public double? AvgMs { get; set; }
    public double? WorstMs { get; set; }
    public double? LastMs { get; set; }
    public double JitterMs { get; set; }
    public string Country { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Isp { get; set; } = string.Empty;
    public string Asn { get; set; } = string.Empty;
    public bool IsPrivate { get; set; }
    public bool ReachedDestination { get; set; }
    public double[] RecentRtts { get; set; } = [];

    public string HostDisplay(bool showHostnames)
    {
        if (string.IsNullOrWhiteSpace(IpAddress))
            return "No response from host";
        if (showHostnames && !string.IsNullOrWhiteSpace(Hostname))
            return Hostname;
        return IpAddress;
    }

    public string LocationDisplay => IsPrivate
        ? "LAN / Private"
        : (string.IsNullOrWhiteSpace(Country) ? "—" : string.IsNullOrWhiteSpace(City) ? Country : $"{City}, {Country}");
}

public sealed class MtrCycleSnapshot
{
    public string TargetInput { get; set; } = string.Empty;
    public string ResolvedIp { get; set; } = string.Empty;
    public int CycleCount { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<MtrHopSnapshot> Hops { get; set; } = [];
}

public sealed class TracerouteHop
{
    public int HopNumber { get; set; }
    public string IpAddress { get; set; } = "*";
    public string Hostname { get; set; } = string.Empty;
    public double? Probe1Ms { get; set; }
    public double? Probe2Ms { get; set; }
    public double? Probe3Ms { get; set; }
    public double? AvgMs { get; set; }
    public double LossPercent { get; set; }
    public string Country { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Isp { get; set; } = string.Empty;
    public string Asn { get; set; } = string.Empty;
    public bool IsPrivate { get; set; }
    public bool ReachedDestination { get; set; }

    public string LocationDisplay => IsPrivate
        ? "LAN / Private"
        : (string.IsNullOrWhiteSpace(Country) ? "—" : string.IsNullOrWhiteSpace(City) ? Country : $"{City}, {Country}");
    public string Probe1Display => Probe1Ms.HasValue ? $"{Probe1Ms:F1} ms" : "*";
    public string Probe2Display => Probe2Ms.HasValue ? $"{Probe2Ms:F1} ms" : "*";
    public string Probe3Display => Probe3Ms.HasValue ? $"{Probe3Ms:F1} ms" : "*";
    public string AvgDisplay => AvgMs.HasValue ? $"{AvgMs:F1} ms" : "*";
}

// ============================================================================
// 7. iPerf & 8. Speed Test
// ============================================================================

public sealed class IperfConfig
{
    public bool IsServerMode { get; set; }
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5201;
    public int DurationSeconds { get; set; } = 10;
    public int ParallelStreams { get; set; } = 4;
    public bool UseUdp { get; set; }
    public bool ReverseMode { get; set; }
    public int UdpTargetMbps { get; set; } = 50;
    public bool PreferExternalIperf3 { get; set; } = true;
}

public sealed class IperfIntervalResult
{
    public double StartSec { get; set; }
    public double EndSec { get; set; }
    public long BytesTransferred { get; set; }
    public double Mbps { get; set; }
    public double? JitterMs { get; set; }
    public double? LostPercent { get; set; }
    public string Engine { get; set; } = "Native";
    public string IntervalDisplay => $"{StartSec:F1} - {EndSec:F1} s";
    public string TransferDisplay => FormatBytes(BytesTransferred);

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double val = bytes;
        int idx = 0;
        while (val >= 1024 && idx < units.Length - 1)
        {
            val /= 1024;
            idx++;
        }
        return $"{val:F2} {units[idx]}";
    }
}

public sealed class SpeedTestResult
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string ServerName { get; set; } = "Cloudflare Edge";
    public string PublicIp { get; set; } = "—";
    public string Isp { get; set; } = "—";
    public double PingMs { get; set; }
    public double JitterMs { get; set; }
    public double DownloadMbps { get; set; }
    public double UploadMbps { get; set; }
}

public sealed class LanSpeedPeer
{
    public string InstanceId { get; set; } = string.Empty;
    public string MachineName { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public int Port { get; set; } = 5252;
    public string Version { get; set; } = string.Empty;
    public DateTime DiscoveredAt { get; set; } = DateTime.Now;

    public string Endpoint => $"{IpAddress}:{Port}";
    public string DisplayLabel => string.IsNullOrWhiteSpace(MachineName)
        ? Endpoint
        : $"{MachineName} ({Endpoint})";
}

public sealed class LanSpeedTestConfig
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 5252;
    public int ParallelStreams { get; set; } = 4;
    public int PhaseDurationSeconds { get; set; } = 6;
}

public sealed class LanServerStatusUpdate
{
    public bool IsRunning { get; set; }
    public int Port { get; set; }
    public string Phase { get; set; } = "IDLE";
    public string ActiveClientIp { get; set; } = string.Empty;
    public double LiveDownloadServeMbps { get; set; } // Server TX (client downloading)
    public double LiveUploadReceiveMbps { get; set; } // Server RX (client uploading)
    public double PeakMbps { get; set; }
    public long TotalBytesServed { get; set; }
    public int CompletedSessions { get; set; }
}

// ============================================================================
// 9. Port Scanner
// ============================================================================

public sealed class PortScanEntry
{
    public int Port { get; set; }
    public string Protocol { get; set; } = "TCP";
    public bool IsOpen { get; set; }
    public string State => IsOpen ? "Open" : "Closed";
    public string ServiceName { get; set; } = string.Empty;
    public double ResponseMs { get; set; }
    public string Banner { get; set; } = string.Empty;
}

// ============================================================================
// 10. Whois
// ============================================================================

public sealed class WhoisResult
{
    public string Query { get; set; } = string.Empty;
    public string ServerUsed { get; set; } = string.Empty;
    public bool UsedRdapFallback { get; set; }
    public bool IsSuccess { get; set; }
    public string RawText { get; set; } = string.Empty;
    public string? Error { get; set; }
    public List<KeyValuePair<string, string>> SummaryFields { get; set; } = [];
    public List<string> ServerChain { get; set; } = [];
}

// ============================================================================
// 11. UPnP / DLNA
// ============================================================================

public sealed class UpnpDeviceInfo
{
    public string IpAddress { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;
    public string Manufacturer { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public string ModelNumber { get; set; } = string.Empty;
    public string DeviceType { get; set; } = string.Empty;
    public string Udn { get; set; } = string.Empty;
    public string LocationUrl { get; set; } = string.Empty;
    public string PresentationUrl { get; set; } = string.Empty;
    public string ServerHeader { get; set; } = string.Empty;
    public string SearchTarget { get; set; } = string.Empty;
    public List<string> Services { get; set; } = [];
    public string ServicesSummary => Services.Count == 0 ? "—" : string.Join(", ", Services.Take(4));
}

// ============================================================================
// 12. Bonjour / mDNS
// ============================================================================

public sealed class BonjourServiceEntry
{
    public string ServiceType { get; set; } = string.Empty;
    public string InstanceName { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public List<string> IpAddresses { get; set; } = [];
    public int Port { get; set; }
    public Dictionary<string, string> TxtRecords { get; set; } = [];
    public string PrimaryIp => IpAddresses.FirstOrDefault() ?? "—";
    public string AllIpsDisplay => IpAddresses.Count == 0 ? "—" : string.Join(", ", IpAddresses);
    public string TxtDisplay => TxtRecords.Count == 0
        ? "—"
        : string.Join("; ", TxtRecords.Select(kv => string.IsNullOrEmpty(kv.Value) ? kv.Key : $"{kv.Key}={kv.Value}"));
}

// ============================================================================
// 13. Wi-Fi Scanner
// ============================================================================

public enum WifiScanStatus
{
    Ok,
    NoAdapter,
    ServiceUnavailable,
    SoftwareRadioOff,
    HardwareRadioOff,
    LocationPermissionDenied,
    Error
}

public sealed class WifiScanReport
{
    public WifiScanStatus Status { get; set; } = WifiScanStatus.Ok;
    public string AdapterName { get; set; } = string.Empty;
    public string? Message { get; set; }
    public uint Win32ErrorCode { get; set; }
    public List<WifiAccessPoint> AccessPoints { get; set; } = [];
}

public sealed class WifiAccessPoint
{
    public string Ssid { get; set; } = string.Empty;
    public bool IsHidden => string.IsNullOrWhiteSpace(Ssid);
    public string DisplaySsid => IsHidden ? "<Hidden Network>" : Ssid;
    public string Bssid { get; set; } = string.Empty;
    public string Vendor { get; set; } = string.Empty;
    public int RssiDbm { get; set; }
    public int SignalQuality { get; set; }
    public int Channel { get; set; }
    public int FrequencyMhz { get; set; }
    public string Band { get; set; } = "2.4 GHz";
    public int ChannelWidthMhz { get; set; } = 20;
    public string PhyType { get; set; } = string.Empty;
    public string Security { get; set; } = string.Empty;
    public bool IsConnected { get; set; }
    public string InterfaceName { get; set; } = string.Empty;
}

public sealed class WifiConnectionSnapshot
{
    public bool IsConnected { get; set; }
    public string InterfaceName { get; set; } = string.Empty;
    public string Ssid { get; set; } = string.Empty;
    public string Bssid { get; set; } = string.Empty;
    public int SignalQuality { get; set; }
    public int RssiDbm { get; set; }
    public int Channel { get; set; }
    public int FrequencyMhz { get; set; }
    public string Band { get; set; } = string.Empty;
    public double RxRateMbps { get; set; }
    public double TxRateMbps { get; set; }
    public string Security { get; set; } = string.Empty;
    public string PhyType { get; set; } = string.Empty;
}

// ============================================================================
// 15. DNS Lookup
// ============================================================================

public sealed class DnsRecordEntry
{
    public string Name { get; set; } = string.Empty;
    public string RecordType { get; set; } = string.Empty;
    public int Ttl { get; set; }
    public string Value { get; set; } = string.Empty;
    public int? Priority { get; set; }
}

public sealed class DnsLookupResult
{
    public string Query { get; set; } = string.Empty;
    public string QueryType { get; set; } = string.Empty;
    public string NameServer { get; set; } = string.Empty;
    public double DurationMs { get; set; }
    public bool IsSuccess { get; set; }
    public bool IsAuthoritative { get; set; }
    public bool RecursionAvailable { get; set; }
    public string ResponseCode { get; set; } = string.Empty;
    public string? Error { get; set; }
    public List<DnsRecordEntry> Records { get; set; } = [];
}

// ============================================================================
// 16. Wake on LAN
// ============================================================================

public sealed class WolDevice
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
    public string BroadcastAddress { get; set; } = "255.255.255.255";
    public int Port { get; set; } = 9;
    public string IpForCheck { get; set; } = string.Empty;
    public string SecureOnPassword { get; set; } = string.Empty;
    public string Vendor { get; set; } = string.Empty;
    public DateTime? LastWokenAt { get; set; }
}

// ============================================================================
// 17. IP Calculator
// ============================================================================

public sealed class IPv4CalculationResult
{
    public bool IsValid { get; set; }
    public string? Error { get; set; }
    public string InputIp { get; set; } = string.Empty;
    public int PrefixLength { get; set; }
    public string CidrNotation { get; set; } = string.Empty;
    public string SubnetMask { get; set; } = string.Empty;
    public string WildcardMask { get; set; } = string.Empty;
    public string NetworkAddress { get; set; } = string.Empty;
    public string BroadcastAddress { get; set; } = string.Empty;
    public string FirstUsableHost { get; set; } = string.Empty;
    public string LastUsableHost { get; set; } = string.Empty;
    public ulong TotalAddresses { get; set; }
    public ulong UsableHosts { get; set; }
    public string IpClass { get; set; } = string.Empty;
    public string AddressScope { get; set; } = string.Empty;
    public string IpBinary { get; set; } = string.Empty;
    public string MaskBinary { get; set; } = string.Empty;
    public string NetworkBinary { get; set; } = string.Empty;
    public string IpHex { get; set; } = string.Empty;
    public uint IpDecimal { get; set; }
}

public sealed class SubnetSplitEntry
{
    public int Index { get; set; }
    public string Cidr { get; set; } = string.Empty;
    public string Network { get; set; } = string.Empty;
    public string FirstHost { get; set; } = string.Empty;
    public string LastHost { get; set; } = string.Empty;
    public string Broadcast { get; set; } = string.Empty;
    public ulong UsableHosts { get; set; }
}

public sealed class IPv6CalculationResult
{
    public bool IsValid { get; set; }
    public string? Error { get; set; }
    public string CompressedAddress { get; set; } = string.Empty;
    public string ExpandedAddress { get; set; } = string.Empty;
    public int PrefixLength { get; set; }
    public string NetworkPrefix { get; set; } = string.Empty;
    public string FirstAddress { get; set; } = string.Empty;
    public string LastAddress { get; set; } = string.Empty;
    public string TotalAddressesDisplay { get; set; } = string.Empty;
    public string AddressScope { get; set; } = string.Empty;
    public string ReverseDnsZone { get; set; } = string.Empty;
}

// ============================================================================
// 18. Connections (Netstat)
// ============================================================================

public sealed class ActiveConnectionEntry
{
    public string Protocol { get; set; } = "TCP";
    public string LocalAddress { get; set; } = string.Empty;
    public int LocalPort { get; set; }
    public string RemoteAddress { get; set; } = string.Empty;
    public int RemotePort { get; set; }
    public string State { get; set; } = string.Empty;
    public int ProcessId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string LocalEndpoint => $"{LocalAddress}:{LocalPort}";
    public string RemoteEndpoint => Protocol.StartsWith("UDP") ? "*:*" : $"{RemoteAddress}:{RemotePort}";
}

// ============================================================================
// 19. Network Usage
// ============================================================================

public sealed class InterfaceUsageSnapshot
{
    public string InterfaceId { get; set; } = string.Empty;
    public string InterfaceName { get; set; } = string.Empty;
    public string InterfaceType { get; set; } = string.Empty;
    public bool IsUp { get; set; }
    public long BytesReceived { get; set; }
    public long BytesSent { get; set; }
    public long TotalBytes => BytesReceived + BytesSent;
    public double DownloadBps { get; set; }
    public double UploadBps { get; set; }
    public long PacketsReceived { get; set; }
    public long PacketsSent { get; set; }
    public long ErrorsAndDiscards { get; set; }

    public string ReceivedDisplay => IperfIntervalResult.FormatBytes(BytesReceived);
    public string SentDisplay => IperfIntervalResult.FormatBytes(BytesSent);
    public string TotalDisplay => IperfIntervalResult.FormatBytes(TotalBytes);
    public string DownloadRateDisplay => $"{IperfIntervalResult.FormatBytes((long)DownloadBps)}/s";
    public string UploadRateDisplay => $"{IperfIntervalResult.FormatBytes((long)UploadBps)}/s";
}

public sealed class DailyUsageRecord
{
    public string DateKey { get; set; } = DateTime.Today.ToString("yyyy-MM-dd");
    public long BytesReceived { get; set; }
    public long BytesSent { get; set; }
    public long TotalBytes => BytesReceived + BytesSent;
}
