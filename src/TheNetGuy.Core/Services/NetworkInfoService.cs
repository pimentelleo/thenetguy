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
    private static readonly HttpClient Http = CreateFamilyHttpClient(null);
    private static readonly HttpClient HttpV4 = CreateFamilyHttpClient(AddressFamily.InterNetwork);
    private static readonly HttpClient HttpV6 = CreateFamilyHttpClient(AddressFamily.InterNetworkV6);

    private static HttpClient CreateFamilyHttpClient(AddressFamily? family)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        };

        if (family.HasValue)
        {
            var targetFamily = family.Value;
            handler.ConnectCallback = async (ctx, ct) =>
            {
                var addrs = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, targetFamily, ct);
                if (addrs.Length == 0)
                    throw new SocketException((int)SocketError.HostNotFound);

                Exception? lastEx = null;
                foreach (var addr in addrs)
                {
                    var socket = new Socket(targetFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        await socket.ConnectAsync(addr, ctx.DnsEndPoint.Port, ct);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex)
                    {
                        socket.Dispose();
                        lastEx = ex;
                    }
                }
                throw lastEx ?? new SocketException((int)SocketError.HostUnreachable);
            };
        }

        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TheNetGuy/1.0 (+Windows)");
        return client;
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
            var ipv6Global = new List<string>();
            var ipv6LinkLocal = new List<string>();
            string primaryCidr = string.Empty;
            int primaryV6Prefix = 0;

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
                    var addrStr = ua.Address.ToString();
                    if (ua.Address.IsIPv6LinkLocal)
                    {
                        ipv6LinkLocal.Add(addrStr);
                    }
                    else
                    {
                        ipv6Global.Add(addrStr);
                        if (primaryV6Prefix == 0)
                            primaryV6Prefix = ua.PrefixLength;
                    }
                }
            }

            var ipv6s = new List<string>(ipv6Global.Count + ipv6LinkLocal.Count);
            ipv6s.AddRange(ipv6Global);
            ipv6s.AddRange(ipv6LinkLocal);

            var ipv4Gateways = ipProps.GatewayAddresses
                .Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.Any.Equals(g.Address))
                .Select(g => g.Address.ToString())
                .Distinct()
                .ToList();

            var ipv6Gateways = ipProps.GatewayAddresses
                .Where(g => g.Address.AddressFamily == AddressFamily.InterNetworkV6 && !IPAddress.IPv6Any.Equals(g.Address))
                .Select(g => g.Address.ToString())
                .Distinct()
                .ToList();

            var gateways = new List<string>(ipv4Gateways.Count + ipv6Gateways.Count);
            gateways.AddRange(ipv4Gateways);
            gateways.AddRange(ipv6Gateways);

            var ipv4Dns = ipProps.DnsAddresses
                .Where(d => d.AddressFamily == AddressFamily.InterNetwork)
                .Select(d => d.ToString())
                .Distinct()
                .ToList();

            var ipv6Dns = ipProps.DnsAddresses
                .Where(d => d.AddressFamily == AddressFamily.InterNetworkV6)
                .Select(d => d.ToString())
                .Distinct()
                .ToList();

            var dnsServers = new List<string>(ipv4Dns.Count + ipv6Dns.Count);
            dnsServers.AddRange(ipv4Dns);
            dnsServers.AddRange(ipv6Dns);

            var dhcpServers = new List<string>();
            bool dhcpEnabled = false;
            int mtu = 0;
            int ipv6Mtu = 0;

            try
            {
                var v4Props = ipProps.GetIPv4Properties();
                dhcpEnabled = v4Props.IsDhcpEnabled;
                mtu = v4Props.Mtu;
                dhcpServers = ipProps.DhcpServerAddresses.Select(a => a.ToString()).Distinct().ToList();
            }
            catch { /* IPv4 not configured on adapter */ }

            try
            {
                var v6Props = ipProps.GetIPv6Properties();
                ipv6Mtu = v6Props.Mtu;
            }
            catch { ipv6Mtu = mtu; }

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
                IPv4Gateways = ipv4Gateways,
                IPv4DnsServers = ipv4Dns,
                IPv6Addresses = ipv6s,
                IPv6Gateways = ipv6Gateways,
                IPv6DnsServers = ipv6Dns,
                Gateways = gateways,
                DnsServers = dnsServers,
                DhcpServers = dhcpServers,
                IsDhcpEnabled = dhcpEnabled,
                Mtu = mtu,
                IPv6Mtu = ipv6Mtu > 0 ? ipv6Mtu : mtu,
                PrimaryCidr = primaryCidr,
                PrimaryIPv6PrefixLength = primaryV6Prefix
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

    public Task<PublicIpInfo> GetPublicIpInfoAsync(CancellationToken ct = default)
        => GetPublicIpInfoAsync(AddressFamily.InterNetwork, ct);

    public async Task<PublicIpInfo> GetPublicIpInfoAsync(AddressFamily preferredFamily, CancellationToken ct = default)
    {
        var client = preferredFamily switch
        {
            AddressFamily.InterNetwork => HttpV4,
            AddressFamily.InterNetworkV6 => HttpV6,
            _ => Http
        };

        // 1. Primary: ipwho.is over forced IPv4 or IPv6 socket
        try
        {
            using var resp = await client.GetAsync("https://ipwho.is/", ct);
            if (resp.IsSuccessStatusCode)
            {
                var parsed = ParseIpWhoIs(await resp.Content.ReadAsStringAsync(ct));
                if (parsed is not null && MatchesFamily(parsed.Ip, preferredFamily))
                    return parsed;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { /* try fallback */ }

        // 2. Fallback for IPv4: ip-api.com
        if (preferredFamily == AddressFamily.InterNetwork)
        {
            try
            {
                using var resp = await HttpV4.GetAsync(
                    "http://ip-api.com/json/?fields=status,country,countryCode,regionName,city,lat,lon,timezone,isp,org,as,query", ct);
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
            catch (OperationCanceledException) { throw; }
            catch { /* try last resort */ }
        }

        // 3. Last resort: ipify / icanhazip for the requested family, then enrich via ipwho.is/{ip}
        string[] ipEndpoints = preferredFamily == AddressFamily.InterNetworkV6
            ? ["https://api6.ipify.org", "https://ipv6.icanhazip.com"]
            : ["https://api4.ipify.org", "https://ipv4.icanhazip.com"];

        foreach (var endpoint in ipEndpoints)
        {
            try
            {
                var ip = (await client.GetStringAsync(endpoint, ct)).Trim();
                if (!MatchesFamily(ip, preferredFamily)) continue;

                try
                {
                    using var metaResp = await Http.GetAsync($"https://ipwho.is/{Uri.EscapeDataString(ip)}", ct);
                    if (metaResp.IsSuccessStatusCode)
                    {
                        var enriched = ParseIpWhoIs(await metaResp.Content.ReadAsStringAsync(ct));
                        if (enriched is not null) return enriched;
                    }
                }
                catch { }

                return new PublicIpInfo { IsSuccess = true, Ip = ip };
            }
            catch (OperationCanceledException) { throw; }
            catch { }
        }

        return new PublicIpInfo
        {
            IsSuccess = false,
            Ip = preferredFamily == AddressFamily.InterNetworkV6 ? "No IPv6" : "Unavailable",
            Error = preferredFamily == AddressFamily.InterNetworkV6
                ? "Public IPv6 connectivity is not available on this connection."
                : "Public IPv4 connectivity is not available on this connection."
        };
    }

    private static PublicIpInfo? ParseIpWhoIs(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("success", out var succ) || !succ.GetBoolean())
            return null;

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

    private static bool MatchesFamily(string ipStr, AddressFamily family)
        => IPAddress.TryParse(ipStr, out var parsed) && parsed.AddressFamily == family;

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
