using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using TheNetGuy.Core.Interop;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class LanScannerService
{
    private readonly OuiLookupService _oui;
    private readonly StorageService _storage;

    private static readonly int[] QuickProbePorts = [80, 443, 445, 22, 3389, 8080];

    public LanScannerService(OuiLookupService oui, StorageService storage)
    {
        _oui = oui;
        _storage = storage;
    }

    public static List<IPAddress> ExpandTargetRange(string cidrOrRange, int maxHosts = 4096)
    {
        var input = cidrOrRange.Trim();
        var list = new List<IPAddress>();

        if (input.Contains('/'))
        {
            var parts = input.Split('/');
            if (parts.Length == 2 && IPAddress.TryParse(parts[0].Trim(), out var ip) &&
                ip.AddressFamily == AddressFamily.InterNetwork &&
                int.TryParse(parts[1].Trim(), out var prefix) && prefix is >= 0 and <= 32)
            {
                uint ipUint = IpCalculatorService.ToUInt32(ip);
                uint mask = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
                uint network = ipUint & mask;
                uint broadcast = network | ~mask;

                uint start = prefix >= 31 ? network : network + 1;
                uint end = prefix >= 31 ? broadcast : broadcast - 1;
                long count = Math.Min((long)end - start + 1, maxHosts);

                for (long i = 0; i < count; i++)
                    list.Add(IpCalculatorService.FromUInt32((uint)(start + i)));
            }
            return list;
        }

        if (input.Contains('-'))
        {
            var parts = input.Split('-');
            if (parts.Length == 2 && IPAddress.TryParse(parts[0].Trim(), out var startIp) &&
                startIp.AddressFamily == AddressFamily.InterNetwork)
            {
                IPAddress? endIp = null;
                var endPart = parts[1].Trim();
                if (endPart.Contains('.') && IPAddress.TryParse(endPart, out var parsedEnd) && parsedEnd.AddressFamily == AddressFamily.InterNetwork)
                {
                    endIp = parsedEnd;
                }
                else if (byte.TryParse(endPart, out var lastOctet))
                {
                    var b = startIp.GetAddressBytes();
                    b[3] = lastOctet;
                    endIp = new IPAddress(b);
                }

                if (endIp is not null)
                {
                    uint s = IpCalculatorService.ToUInt32(startIp);
                    uint e = IpCalculatorService.ToUInt32(endIp);
                    if (s > e) (s, e) = (e, s);
                    long count = Math.Min((long)e - s + 1, maxHosts);
                    for (long i = 0; i < count; i++)
                        list.Add(IpCalculatorService.FromUInt32((uint)(s + i)));
                }
            }
            return list;
        }

        if (IPAddress.TryParse(input, out var single) && single.AddressFamily == AddressFamily.InterNetwork)
        {
            list.Add(single);
        }
        return list;
    }

    public async Task<List<DiscoveredHost>> ScanRangeAsync(
        string cidrOrRange,
        bool isLocalLan = true,
        bool probeQuickPorts = true,
        bool resolveHostnames = true,
        int concurrency = 64,
        int timeoutMs = 800,
        IProgress<(int Completed, int Total, DiscoveredHost? Found)>? progress = null,
        CancellationToken ct = default)
    {
        var targets = ExpandTargetRange(cidrOrRange);
        if (targets.Count == 0)
            return [];

        var profiles = _storage.LoadDeviceProfiles();
        var localIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var localMacByIp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var gateways = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up))
        {
            var props = ni.GetIPProperties();
            var mac = OuiLookupService.NormalizeMac(ni.GetPhysicalAddress().ToString());
            foreach (var ua in props.UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork))
            {
                var ipStr = ua.Address.ToString();
                localIps.Add(ipStr);
                if (!string.IsNullOrEmpty(mac)) localMacByIp[ipStr] = mac;
            }
            foreach (var gw in props.GatewayAddresses.Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
                gateways.Add(gw.Address.ToString());
        }

        var initialArp = isLocalLan ? IpHelperNative.GetArpTable() : new Dictionary<string, string>();
        var discovered = new ConcurrentBag<DiscoveredHost>();
        int completed = 0;
        int total = targets.Count;

        using var sem = new SemaphoreSlim(Math.Clamp(concurrency, 4, 256));
        var tasks = targets.Select(async ip =>
        {
            await sem.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                var ipStr = ip.ToString();
                bool isLocal = localIps.Contains(ipStr);
                bool alive = isLocal;
                double rtt = 0;
                var methods = new List<string>();
                string? mac = isLocal && localMacByIp.TryGetValue(ipStr, out var lm) ? lm : null;

                if (isLocal)
                {
                    methods.Add("Local");
                }
                else
                {
                    // 1. ICMP Echo probe
                    using var ping = new Ping();
                    var sw = Stopwatch.StartNew();
                    try
                    {
                        var reply = await ping.SendPingAsync(ip, TimeSpan.FromMilliseconds(timeoutMs), new byte[16], new PingOptions(64, false), ct);
                        sw.Stop();
                        if (reply.Status == IPStatus.Success)
                        {
                            alive = true;
                            rtt = reply.RoundtripTime > 0 ? reply.RoundtripTime : Math.Round(sw.Elapsed.TotalMilliseconds, 1);
                            methods.Add("ICMP");
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch { }

                    // 2. ARP probe (discovers firewalled LAN devices even if ICMP is blocked!)
                    if (isLocalLan)
                    {
                        var swArp = Stopwatch.StartNew();
                        mac = await Task.Run(() => IpHelperNative.ResolveMacViaSendArp(ip), ct);
                        swArp.Stop();
                        if (!string.IsNullOrEmpty(mac))
                        {
                            if (!alive)
                            {
                                alive = true;
                                rtt = Math.Round(swArp.Elapsed.TotalMilliseconds, 1);
                            }
                            methods.Add("ARP");
                        }
                        else if (initialArp.TryGetValue(ipStr, out var cachedMac))
                        {
                            mac = cachedMac;
                        }
                    }

                    // 3. Fallback TCP probe if still not confirmed (useful on routed subnets where ARP is N/A and ICMP filtered)
                    if (!alive && !isLocalLan)
                    {
                        foreach (var port in new[] { 80, 443, 22, 445, 3389 })
                        {
                            if (await TryTcpConnectAsync(ip, port, Math.Min(timeoutMs, 500), ct))
                            {
                                alive = true;
                                methods.Add($"TCP/{port}");
                                break;
                            }
                        }
                    }
                }

                DiscoveredHost? hostResult = null;
                if (alive)
                {
                    var normalizedMac = OuiLookupService.NormalizeMac(mac);
                    var hostname = string.Empty;
                    if (resolveHostnames)
                    {
                        hostname = isLocal ? Dns.GetHostName() : await ResolveHostnameAsync(ip, ct);
                    }

                    var openPorts = new List<int>();
                    if (probeQuickPorts)
                    {
                        var portTasks = QuickProbePorts.Select(async p =>
                            (Port: p, Open: await TryTcpConnectAsync(ip, p, 350, ct)));
                        var portResults = await Task.WhenAll(portTasks);
                        openPorts = portResults.Where(x => x.Open).Select(x => x.Port).OrderBy(x => x).ToList();
                    }

                    var host = new DiscoveredHost
                    {
                        IpAddress = ipStr,
                        IpSortKey = IpCalculatorService.ToUInt32(ip),
                        MacAddress = normalizedMac,
                        Vendor = _oui.LookupVendor(normalizedMac),
                        Hostname = hostname,
                        IsGateway = gateways.Contains(ipStr),
                        IsLocalDevice = isLocal,
                        LatencyMs = Math.Round(rtt, 1),
                        DiscoveryMethod = string.Join("+", methods),
                        OpenQuickPorts = openPorts,
                        DeviceType = gateways.Contains(ipStr) ? "Router" : (isLocal ? "PC" : "Generic")
                    };

                    // Apply persisted saved device profile by MAC (survives DHCP IP changes!)
                    if (!string.IsNullOrEmpty(normalizedMac) && profiles.TryGetValue(normalizedMac, out var prof))
                    {
                        host.CustomName = prof.CustomName;
                        host.DeviceType = prof.DeviceType;
                        host.Notes = prof.Notes;
                        host.IsFavorite = prof.IsFavorite;
                    }

                    discovered.Add(host);
                    hostResult = host;
                }

                int done = Interlocked.Increment(ref completed);
                progress?.Report((done, total, hostResult));
            }
            finally
            {
                sem.Release();
            }
        }).ToArray();

        await Task.WhenAll(tasks);

        return discovered
            .OrderByDescending(h => h.IsGateway)
            .ThenByDescending(h => h.IsLocalDevice)
            .ThenBy(h => h.IpSortKey)
            .ToList();
    }

    public void SaveDeviceProfile(DiscoveredHost host)
    {
        if (string.IsNullOrWhiteSpace(host.MacAddress))
            return;

        var mac = OuiLookupService.NormalizeMac(host.MacAddress);
        var profiles = _storage.LoadDeviceProfiles();
        profiles[mac] = new SavedDeviceProfile
        {
            MacAddress = mac,
            CustomName = host.CustomName,
            DeviceType = host.DeviceType,
            Notes = host.Notes,
            IsFavorite = host.IsFavorite,
            LastKnownIp = host.IpAddress,
            LastSeenUtc = DateTime.UtcNow
        };
        _storage.SaveDeviceProfiles(profiles);
    }

    private static async Task<bool> TryTcpConnectAsync(IPAddress ip, int port, int timeoutMs, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(ip, port, cts.Token);
            return true;
        }
        catch { return false; }
    }

    private static async Task<string> ResolveHostnameAsync(IPAddress ip, CancellationToken ct)
    {
        // Try Reverse DNS first
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(700);
            var entry = await Dns.GetHostEntryAsync(ip).WaitAsync(cts.Token);
            if (!string.IsNullOrWhiteSpace(entry.HostName) &&
                !string.Equals(entry.HostName, ip.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return entry.HostName;
            }
        }
        catch { }

        // Fallback: NetBIOS Node Status Query (UDP 137) — finds Windows/Samba/Printer names on LAN
        return await QueryNetBiosNameAsync(ip, 450, ct) ?? string.Empty;
    }

    private static async Task<string?> QueryNetBiosNameAsync(IPAddress ip, int timeoutMs, CancellationToken ct)
    {
        // Standard RFC 1002 NBSTAT wildcard query (*)
        byte[] nbstatQuery =
        [
            0xAB, 0xCD, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x20, 0x43, 0x4B, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41,
            0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41,
            0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x00,
            0x00, 0x21, 0x00, 0x01
        ];

        using var udp = new UdpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try
        {
            await udp.SendAsync(nbstatQuery, nbstatQuery.Length, new IPEndPoint(ip, 137));
            var resp = await udp.ReceiveAsync(cts.Token);
            var buf = resp.Buffer;
            if (buf.Length < 57) return null;

            int nameCount = buf[56];
            int offset = 57;
            for (int i = 0; i < nameCount && offset + 18 <= buf.Length; i++)
            {
                var name = Encoding.ASCII.GetString(buf, offset, 15).Trim();
                byte suffix = buf[offset + 15];
                ushort flags = (ushort)((buf[offset + 16] << 8) | buf[offset + 17]);
                bool isGroup = (flags & 0x8000) != 0;
                if (!isGroup && (suffix == 0x00 || suffix == 0x20) && !string.IsNullOrWhiteSpace(name))
                    return name;
                offset += 18;
            }
        }
        catch { }

        return null;
    }
}
