using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class TracerouteService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };

    public async IAsyncEnumerable<TracerouteHop> RunTracerouteAsync(
        string target,
        TracerouteProtocol protocol = TracerouteProtocol.Icmp,
        int maxHops = 30,
        int timeoutMs = 2000,
        int tcpPort = 80,
        bool resolveHostnames = true,
        bool enrichGeoIp = true,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var host = PingService.ExtractHost(target);
        IPAddress targetIp;
        if (!IPAddress.TryParse(host, out targetIp!))
        {
            var addrs = await Dns.GetHostAddressesAsync(host, ct);
            targetIp = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                       ?? addrs.FirstOrDefault()
                       ?? throw new InvalidOperationException($"Could not resolve host '{host}'.");
        }

        var payload = new byte[32];
        Random.Shared.NextBytes(payload);

        for (int ttl = 1; ttl <= Math.Clamp(maxHops, 1, 64); ttl++)
        {
            ct.ThrowIfCancellationRequested();

            var hop = new TracerouteHop { HopNumber = ttl };
            var probeTimes = new double?[3];
            IPAddress? responder = null;
            bool reached = false;

            for (int p = 0; p < 3; p++)
            {
                ct.ThrowIfCancellationRequested();
                if (protocol == TracerouteProtocol.Tcp)
                {
                    var (addr, rtt, done) = await ProbeTcpHopAsync(targetIp, tcpPort, ttl, timeoutMs, ct);
                    if (addr is not null) responder ??= addr;
                    probeTimes[p] = rtt;
                    if (done) reached = true;
                }
                else
                {
                    var (addr, rtt, done) = await ProbeIcmpHopAsync(targetIp, ttl, timeoutMs, payload, ct);
                    if (addr is not null) responder ??= addr;
                    probeTimes[p] = rtt;
                    if (done) reached = true;
                }
            }

            hop.Probe1Ms = probeTimes[0];
            hop.Probe2Ms = probeTimes[1];
            hop.Probe3Ms = probeTimes[2];

            var validTimes = probeTimes.Where(t => t.HasValue).Select(t => t!.Value).ToList();
            hop.AvgMs = validTimes.Count > 0 ? Math.Round(validTimes.Average(), 2) : null;
            hop.LossPercent = Math.Round((3 - validTimes.Count) / 3.0 * 100.0, 0);
            hop.ReachedDestination = reached || (responder is not null && responder.Equals(targetIp));

            if (responder is not null)
            {
                hop.IpAddress = responder.ToString();
                hop.IsPrivate = IsPrivateIp(responder);

                if (resolveHostnames)
                {
                    hop.Hostname = await TryReverseDnsAsync(responder, ct);
                }

                if (enrichGeoIp && !hop.IsPrivate)
                {
                    await TryEnrichSingleGeoIpAsync(hop, ct);
                }
            }

            yield return hop;

            if (hop.ReachedDestination)
                yield break;
        }
    }

    private static async Task<(IPAddress? Responder, double? RttMs, bool Reached)> ProbeIcmpHopAsync(
        IPAddress targetIp, int ttl, int timeoutMs, byte[] payload, CancellationToken ct)
    {
        using var ping = new Ping();
        var options = new PingOptions(ttl, dontFragment: true);
        var sw = Stopwatch.StartNew();
        try
        {
            var reply = await ping.SendPingAsync(targetIp, TimeSpan.FromMilliseconds(timeoutMs), payload, options, ct);
            sw.Stop();
            if (reply.Status is IPStatus.Success or IPStatus.TtlExpired or IPStatus.TimeExceeded)
            {
                double rtt = reply.RoundtripTime > 0 ? reply.RoundtripTime : Math.Round(sw.Elapsed.TotalMilliseconds, 2);
                return (reply.Address, Math.Round(rtt, 2), reply.Status == IPStatus.Success);
            }
            return (null, null, false);
        }
        catch (OperationCanceledException) { throw; }
        catch { return (null, null, false); }
    }

    private static async Task<(IPAddress? Responder, double? RttMs, bool Reached)> ProbeTcpHopAsync(
        IPAddress targetIp, int port, int ttl, int timeoutMs, CancellationToken ct)
    {
        // First attempt TCP connect with specified TTL. If destination responds with SYN-ACK or RST, we reached it;
        // if intermediate hop expired TTL, fallback to ICMP at same TTL to identify intermediate router IP.
        using var socket = new Socket(targetIp.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.Ttl = (short)ttl;
        }
        catch { /* ignore on IPv6 if unsupported */ }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        var sw = Stopwatch.StartNew();
        try
        {
            await socket.ConnectAsync(new IPEndPoint(targetIp, port), cts.Token);
            sw.Stop();
            return (targetIp, Math.Round(sw.Elapsed.TotalMilliseconds, 2), true);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            // Destination host actively refused TCP port -> destination reached!
            sw.Stop();
            return (targetIp, Math.Round(sw.Elapsed.TotalMilliseconds, 2), true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Intermediate hop dropped SYN due to TTL expiry; query hop IP via ICMP TTL probe
            return await ProbeIcmpHopAsync(targetIp, ttl, timeoutMs, new byte[16], ct);
        }
    }

    private static async Task<string> TryReverseDnsAsync(IPAddress ip, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(1200);
            var entry = await Dns.GetHostEntryAsync(ip).WaitAsync(cts.Token);
            return string.Equals(entry.HostName, ip.ToString(), StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : entry.HostName;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static async Task TryEnrichSingleGeoIpAsync(TracerouteHop hop, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(2500);
            var json = await Http.GetStringAsync(
                $"http://ip-api.com/json/{hop.IpAddress}?fields=status,country,city,isp,as", cts.Token);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("status", out var s) && s.GetString() == "success")
            {
                hop.Country = root.TryGetProperty("country", out var c) ? (c.GetString() ?? "") : "";
                hop.City = root.TryGetProperty("city", out var ci) ? (ci.GetString() ?? "") : "";
                hop.Isp = root.TryGetProperty("isp", out var isp) ? (isp.GetString() ?? "") : "";
                hop.Asn = root.TryGetProperty("as", out var a) ? (a.GetString() ?? "") : "";
            }
        }
        catch { /* geo enrichment is best-effort */ }
    }

    public static bool IsPrivateIp(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10
                   || (b[0] == 172 && b[1] is >= 16 and <= 31)
                   || (b[0] == 192 && b[1] == 168)
                   || (b[0] == 169 && b[1] == 254)
                   || (b[0] == 100 && b[1] is >= 64 and <= 127);
        }
        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal;
    }
}
