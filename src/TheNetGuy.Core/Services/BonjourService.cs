using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

/// <summary>
/// Pure-C# RFC 6762 / RFC 6763 mDNS (Bonjour / Zeroconf) DNS-SD service browser.
/// </summary>
public sealed class BonjourService
{
    private static readonly IPAddress MdnsMulticastV4 = IPAddress.Parse("224.0.0.251");
    private const int MdnsPort = 5353;

    public static readonly string[] DefaultServiceTypes =
    [
        "_services._dns-sd._udp.local",
        "_http._tcp.local",
        "_https._tcp.local",
        "_ssh._tcp.local",
        "_smb._tcp.local",
        "_ipp._tcp.local",
        "_printer._tcp.local",
        "_airplay._tcp.local",
        "_raop._tcp.local",
        "_googlecast._tcp.local",
        "_hap._tcp.local",
        "_spotify-connect._tcp.local",
        "_workstation._tcp.local",
        "_rdp._tcp.local",
        "_rfb._tcp.local",
        "_nvstream_dbd._tcp.local",
        "_companion-link._tcp.local",
        "_homekit._tcp.local"
    ];

    public async Task<List<BonjourServiceEntry>> BrowseAsync(
        string? customServiceType = null,
        int listenSeconds = 4,
        CancellationToken ct = default)
    {
        var queryNames = string.IsNullOrWhiteSpace(customServiceType)
            ? DefaultServiceTypes.ToList()
            : [NormalizeServiceName(customServiceType)];

        var ptrMap = new ConcurrentDictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var srvMap = new ConcurrentDictionary<string, (string Target, int Port)>(StringComparer.OrdinalIgnoreCase);
        var txtMap = new ConcurrentDictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var hostIps = new ConcurrentDictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var discoveredTypes = new ConcurrentBag<string>();

        var localBindIps = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(u => u.Address)
            .Distinct()
            .ToList();

        if (localBindIps.Count == 0)
            localBindIps.Add(IPAddress.Any);

        var mdnsEp = new IPEndPoint(MdnsMulticastV4, MdnsPort);
        using var listenCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        listenCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(listenSeconds, 2, 12)));

        var tasks = localBindIps.Select(async bindIp =>
        {
            using var udp = new UdpClient();
            try
            {
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(bindIp, 0));
                udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);

                // Send PTR queries with unicast-response bit (QU) set so we receive replies on ephemeral port
                foreach (var q in queryNames)
                {
                    var packet = BuildPtrQueryPacket(q, requestUnicastResponse: true);
                    await udp.SendAsync(packet, packet.Length, mdnsEp);
                }

                // Also send a second round for any newly discovered service types from _services._dns-sd._udp.local
                bool sentSecondary = false;
                while (!listenCts.IsCancellationRequested)
                {
                    var recv = await udp.ReceiveAsync(listenCts.Token);
                    ParseMdnsPacket(recv.Buffer, ptrMap, srvMap, txtMap, hostIps, discoveredTypes);

                    if (!sentSecondary && !discoveredTypes.IsEmpty)
                    {
                        sentSecondary = true;
                        foreach (var svcType in discoveredTypes.Distinct(StringComparer.OrdinalIgnoreCase))
                        {
                            if (!queryNames.Contains(svcType, StringComparer.OrdinalIgnoreCase))
                            {
                                var pkt = BuildPtrQueryPacket(svcType, requestUnicastResponse: true);
                                await udp.SendAsync(pkt, pkt.Length, mdnsEp);
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }).ToArray();

        await Task.WhenAll(tasks);

        // Assemble resolved BonjourServiceEntry list
        var entries = new List<BonjourServiceEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (svcType, instances) in ptrMap)
        {
            if (svcType.Equals("_services._dns-sd._udp.local", StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var fullInstance in instances)
            {
                if (!seen.Add(fullInstance)) continue;

                srvMap.TryGetValue(fullInstance, out var srv);
                txtMap.TryGetValue(fullInstance, out var txt);

                var ips = new List<string>();
                if (!string.IsNullOrEmpty(srv.Target) && hostIps.TryGetValue(srv.Target, out var ipSet))
                    ips.AddRange(ipSet.OrderBy(x => x.Contains(':'))); // IPv4 first

                var shortInstance = fullInstance.EndsWith("." + svcType, StringComparison.OrdinalIgnoreCase)
                    ? fullInstance[..^(svcType.Length + 1)]
                    : fullInstance;

                entries.Add(new BonjourServiceEntry
                {
                    ServiceType = svcType.Replace(".local", "", StringComparison.OrdinalIgnoreCase),
                    InstanceName = shortInstance,
                    Hostname = srv.Target ?? string.Empty,
                    Port = srv.Port,
                    IpAddresses = ips,
                    TxtRecords = txt ?? []
                });
            }
        }

        // Include any SRV records whose PTR wasn't explicitly echoed
        foreach (var (fullInstance, srv) in srvMap)
        {
            if (!seen.Add(fullInstance)) continue;

            var idx = fullInstance.IndexOf("._", StringComparison.Ordinal);
            var svcType = idx > 0 ? fullInstance[(idx + 1)..] : "local";
            var shortInstance = idx > 0 ? fullInstance[..idx] : fullInstance;
            txtMap.TryGetValue(fullInstance, out var txt);
            var ips = !string.IsNullOrEmpty(srv.Target) && hostIps.TryGetValue(srv.Target, out var ipSet)
                ? ipSet.OrderBy(x => x.Contains(':')).ToList()
                : [];

            entries.Add(new BonjourServiceEntry
            {
                ServiceType = svcType.Replace(".local", "", StringComparison.OrdinalIgnoreCase),
                InstanceName = shortInstance,
                Hostname = srv.Target ?? string.Empty,
                Port = srv.Port,
                IpAddresses = ips,
                TxtRecords = txt ?? []
            });
        }

        return entries.OrderBy(e => e.ServiceType).ThenBy(e => e.InstanceName).ToList();
    }

    public static byte[] BuildPtrQueryPacket(string domainName, bool requestUnicastResponse = true)
    {
        using var ms = new MemoryStream();
        // Header: ID=0, Flags=0, QDCOUNT=1, AN=0, NS=0, AR=0
        ms.Write([0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
        foreach (var label in domainName.TrimEnd('.').Split('.'))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            ms.WriteByte((byte)bytes.Length);
            ms.Write(bytes);
        }
        ms.WriteByte(0x00); // root terminator
        // QTYPE = PTR (12)
        ms.Write([0x00, 0x0C]);
        // QCLASS = IN (1) | QU bit (0x8000) if unicast response requested
        ms.Write(requestUnicastResponse ? [0x80, 0x01] : [0x00, 0x01]);
        return ms.ToArray();
    }

    public static void ParseMdnsPacket(
        byte[] packet,
        ConcurrentDictionary<string, HashSet<string>> ptrMap,
        ConcurrentDictionary<string, (string Target, int Port)> srvMap,
        ConcurrentDictionary<string, Dictionary<string, string>> txtMap,
        ConcurrentDictionary<string, HashSet<string>> hostIps,
        ConcurrentBag<string> discoveredTypes)
    {
        if (packet.Length < 12) return;

        int qdCount = (packet[4] << 8) | packet[5];
        int anCount = (packet[6] << 8) | packet[7];
        int nsCount = (packet[8] << 8) | packet[9];
        int arCount = (packet[10] << 8) | packet[11];

        int offset = 12;
        for (int i = 0; i < qdCount; i++)
        {
            if (!TryReadDnsName(packet, ref offset, out _)) return;
            offset += 4;
            if (offset > packet.Length) return;
        }

        int totalRrs = anCount + nsCount + arCount;
        for (int i = 0; i < totalRrs; i++)
        {
            if (!TryReadDnsName(packet, ref offset, out var rrName)) return;
            if (offset + 10 > packet.Length) return;

            ushort rrType = (ushort)((packet[offset] << 8) | packet[offset + 1]);
            ushort rdLen = (ushort)((packet[offset + 8] << 8) | packet[offset + 9]);
            offset += 10;

            if (offset + rdLen > packet.Length) return;
            int rdataStart = offset;

            switch (rrType)
            {
                case 12: // PTR
                {
                    int tmp = rdataStart;
                    if (TryReadDnsName(packet, ref tmp, out var ptrTarget))
                    {
                        if (rrName.Equals("_services._dns-sd._udp.local", StringComparison.OrdinalIgnoreCase))
                            discoveredTypes.Add(ptrTarget);

                        var set = ptrMap.GetOrAdd(rrName, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                        lock (set) set.Add(ptrTarget);
                    }
                    break;
                }
                case 33: // SRV
                {
                    if (rdLen >= 6)
                    {
                        int port = (packet[rdataStart + 4] << 8) | packet[rdataStart + 5];
                        int tmp = rdataStart + 6;
                        if (TryReadDnsName(packet, ref tmp, out var target))
                        {
                            srvMap[rrName] = (target, port);
                        }
                    }
                    break;
                }
                case 16: // TXT
                {
                    var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    int p = rdataStart;
                    int end = rdataStart + rdLen;
                    while (p < end)
                    {
                        int len = packet[p++];
                        if (len == 0 || p + len > end) break;
                        var kv = Encoding.UTF8.GetString(packet, p, len);
                        p += len;
                        var eq = kv.IndexOf('=');
                        if (eq > 0) dict[kv[..eq]] = kv[(eq + 1)..];
                        else dict[kv] = string.Empty;
                    }
                    txtMap[rrName] = dict;
                    break;
                }
                case 1: // A
                {
                    if (rdLen == 4)
                    {
                        var ip = new IPAddress(packet.AsSpan(rdataStart, 4)).ToString();
                        var set = hostIps.GetOrAdd(rrName, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                        lock (set) set.Add(ip);
                    }
                    break;
                }
                case 28: // AAAA
                {
                    if (rdLen == 16)
                    {
                        var ip = new IPAddress(packet.AsSpan(rdataStart, 16)).ToString();
                        var set = hostIps.GetOrAdd(rrName, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                        lock (set) set.Add(ip);
                    }
                    break;
                }
            }

            offset = rdataStart + rdLen;
        }
    }

    public static bool TryReadDnsName(byte[] packet, ref int offset, out string name)
    {
        var labels = new List<string>();
        int cur = offset;
        int jumpedBackTo = -1;
        int safety = 0;

        while (cur < packet.Length && safety++ < 64)
        {
            byte len = packet[cur];
            if (len == 0)
            {
                cur++;
                break;
            }

            if ((len & 0xC0) == 0xC0)
            {
                if (cur + 1 >= packet.Length) { name = string.Empty; return false; }
                int ptr = ((len & 0x3F) << 8) | packet[cur + 1];
                if (jumpedBackTo == -1) jumpedBackTo = cur + 2;
                cur = ptr;
            }
            else
            {
                cur++;
                if (cur + len > packet.Length) { name = string.Empty; return false; }
                labels.Add(Encoding.UTF8.GetString(packet, cur, len));
                cur += len;
            }
        }

        offset = jumpedBackTo != -1 ? jumpedBackTo : cur;
        name = string.Join(".", labels);
        return true;
    }

    private static string NormalizeServiceName(string input)
    {
        var s = input.Trim().TrimEnd('.');
        if (!s.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            s += ".local";
        return s;
    }
}
