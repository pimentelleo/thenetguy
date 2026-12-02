using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using TheNetGuy.Core.Interop;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class NetworkInfoService
{
    private readonly OuiLookupService _oui;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    static NetworkInfoService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("TheNetGuy/1.0 (+Windows)");
    }

    public NetworkInfoService(OuiLookupService oui) => _oui = oui;

    public List<NetworkAdapterInfo> GetAdapters(bool includeDown = true)
    {
        var list = new List<NetworkAdapterInfo>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            if (!includeDown && ni.OperationalStatus != OperationalStatus.Up)
                continue;

            var ipProps = ni.GetIPProperties();
            var ipv4s = new List<string>();
            var masks = new List<string>();
            var ipv6s = new List<string>();
            string primaryCidr = string.Empty;

            foreach (var ua in ipProps.UnicastAddresses)
            {
                if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    ipv4s.Add(ua.Address.ToString());
                    var mask = ua.IPv4Mask?.ToString() ?? string.Empty;
                    masks.Add(mask);
                    if (string.IsNullOrEmpty(primaryCidr) && ua.IPv4Mask is not null)
                    {
                        var prefix = IpCalculatorService.MaskToPrefixLength(ua.IPv4Mask);
                        var net = IpCalculatorService.GetNetworkAddress(ua.Address, prefix);
                        primaryCidr = $"{net}/{prefix}";
                    }
                }
                else if (ua.Address.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    ipv6s.Add(ua.Address.ToString());
                }
            }

            var gateways = ipProps.GatewayAddresses
                .Select(g => g.Address.ToString())
                .Distinct()
                .ToList();

            var dnsServers = ipProps.DnsAddresses
                .Select(d => d.ToString())
                .Distinct()
                .ToList();

            var dhcpServers = new List<string>();
            bool dhcpEnabled = false;
            int mtu = 0;

            try
            {
                var v4Props = ipProps.GetIPv4Properties();
                dhcpEnabled = v4Props.IsDhcpEnabled;
                mtu = v4Props.Mtu;
                dhcpServers = ipProps.DhcpServerAddresses.Select(a => a.ToString()).Distinct().ToList();
            }
            catch { /* IPv4 not configured on adapter */ }

            var rawMac = ni.GetPhysicalAddress().ToString();
            var mac = OuiLookupService.NormalizeMac(rawMac);

            list.Add(new NetworkAdapterInfo
            {
                Id = ni.Id,
                Name = ni.Name,
                Description = ni.Description,
                InterfaceType = ni.NetworkInterfaceType.ToString(),
                Status = ni.OperationalStatus.ToString(),
                IsUp = ni.OperationalStatus == OperationalStatus.Up,
                IsWifi = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                MacAddress = mac,
                Vendor = _oui.LookupVendor(mac),
                SpeedBitsPerSecond = ni.Speed,
                SpeedDisplay = FormatLinkSpeed(ni.Speed),
                IPv4Addresses = ipv4s,
                SubnetMasks = masks,
                IPv6Addresses = ipv6s,
                Gateways = gateways,
                DnsServers = dnsServers,
                DhcpServers = dhcpServers,
                IsDhcpEnabled = dhcpEnabled,
                Mtu = mtu,
                PrimaryCidr = primaryCidr
            });
        }

        return list
            .OrderByDescending(a => a.IsUp)
            .ThenByDescending(a => a.Gateways.Count > 0)
            .ThenByDescending(a => a.IPv4Addresses.Count > 0)
            .ThenBy(a => a.Name)
            .ToList();
    }

    public NetworkAdapterInfo? GetPrimaryActiveAdapter()
        => GetAdapters(includeDown: false).FirstOrDefault(a => a.Gateways.Count > 0 && a.IPv4Addresses.Count > 0)
           ?? GetAdapters(includeDown: false).FirstOrDefault();

    public List<string> GetLocalSubnets()
        => GetAdapters(includeDown: false)
            .Where(a => !string.IsNullOrWhiteSpace(a.PrimaryCidr))
            .Select(a => a.PrimaryCidr)
            .Distinct()
            .ToList();

    public (long ReceivedBytes, long SentBytes) GetAdapterByteTotals(string? adapterId)
    {
        var adapters = NetworkInterface.GetAllNetworkInterfaces()
            .Where(ni => ni.NetworkInterfaceType != NetworkInterfaceType.Loopback && ni.OperationalStatus == OperationalStatus.Up);

        if (!string.IsNullOrEmpty(adapterId))
            adapters = adapters.Where(ni => ni.Id == adapterId);

        long rx = 0, tx = 0;
        foreach (var ni in adapters)
        {
            try
            {
                var stats = ni.GetIPStatistics();
                rx += stats.BytesReceived;
                tx += stats.BytesSent;
            }
            catch { /* ignore transient adapter errors */ }
        }
        return (rx, tx);
    }

    public WifiConnectionSnapshot? GetCurrentWifiConnection() => WlanNative.GetCurrentConnection();

    public async Task<PublicIpInfo> GetPublicIpInfoAsync(CancellationToken ct = default)
    {
        // Primary: ipwho.is (HTTPS, free, includes ASN/ISP/geo)
        try
        {
            using var resp = await Http.GetAsync("https://ipwho.is/", ct);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                var root = doc.RootElement;
                if (root.TryGetProperty("success", out var succ) && succ.GetBoolean())
                {
                    var conn = root.TryGetProperty("connection", out var c) ? c : default;
                    var tz = root.TryGetProperty("timezone", out var t) ? t : default;
                    return new PublicIpInfo
                    {
                        IsSuccess = true,
                        Ip = GetStr(root, "ip"),
                        Country = GetStr(root, "country"),
                        CountryCode = GetStr(root, "country_code"),
                        Region = GetStr(root, "region"),
                        City = GetStr(root, "city"),
                        Latitude = root.TryGetProperty("latitude", out var lat) ? lat.GetDouble() : 0,
                        Longitude = root.TryGetProperty("longitude", out var lon) ? lon.GetDouble() : 0,
                        Isp = conn.ValueKind == JsonValueKind.Object ? GetStr(conn, "isp") : "—",
                        Organization = conn.ValueKind == JsonValueKind.Object ? GetStr(conn, "org") : "—",
                        Asn = conn.ValueKind == JsonValueKind.Object && conn.TryGetProperty("asn", out var asn) ? $"AS{asn}" : "—",
                        Timezone = tz.ValueKind == JsonValueKind.Object ? GetStr(tz, "id") : "—"
                    };
                }
            }
        }
        catch { /* try fallback */ }

        // Fallback: ip-api.com
        try
        {
            using var resp = await Http.GetAsync("http://ip-api.com/json/?fields=status,country,countryCode,regionName,city,lat,lon,timezone,isp,org,as,query", ct);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                var root = doc.RootElement;
                if (GetStr(root, "status") == "success")
                {
                    return new PublicIpInfo
                    {
                        IsSuccess = true,
                        Ip = GetStr(root, "query"),
                        Country = GetStr(root, "country"),
                        CountryCode = GetStr(root, "countryCode"),
                        Region = GetStr(root, "regionName"),
                        City = GetStr(root, "city"),
                        Latitude = root.TryGetProperty("lat", out var lat) ? lat.GetDouble() : 0,
                        Longitude = root.TryGetProperty("lon", out var lon) ? lon.GetDouble() : 0,
                        Isp = GetStr(root, "isp"),
                        Organization = GetStr(root, "org"),
                        Asn = GetStr(root, "as"),
                        Timezone = GetStr(root, "timezone")
                    };
                }
            }
        }
        catch (Exception ex)
        {
            return new PublicIpInfo { IsSuccess = false, Error = ex.Message };
        }

        // Last resort: api.ipify.org
        try
        {
            var ip = (await Http.GetStringAsync("https://api.ipify.org", ct)).Trim();
            return new PublicIpInfo { IsSuccess = true, Ip = ip };
        }
        catch (Exception ex)
        {
            return new PublicIpInfo { IsSuccess = false, Error = ex.Message };
        }
    }

    private static string GetStr(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "—") : "—";

    public static string FormatLinkSpeed(long bps)
    {
        if (bps <= 0) return "—";
        if (bps >= 1_000_000_000) return $"{bps / 1_000_000_000.0:F1} Gbps";
        if (bps >= 1_000_000) return $"{bps / 1_000_000.0:F0} Mbps";
        if (bps >= 1_000) return $"{bps / 1_000.0:F0} Kbps";
        return $"{bps} bps";
    }
}
