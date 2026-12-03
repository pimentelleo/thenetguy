using System.Collections.Concurrent;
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

/// <summary>
/// WinMTR-compatible continuous MTR (My Traceroute) engine supporting IPv4/IPv6, ICMP & TCP modes,
/// parallel per-cycle hop probing, async reverse DNS & GeoIP enrichment, and classic WinMTR TXT/HTML reports.
/// </summary>
public sealed class MtrService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    private sealed class HopAccumulator
    {
        public int HopNumber { get; init; }
        public string IpAddress { get; set; } = string.Empty;
        public int Sent { get; set; }
        public int Received { get; set; }
        public double? BestMs { get; set; }
        public double? WorstMs { get; set; }
        public double? LastMs { get; set; }
        public double SumMs { get; set; }
        public double? PrevValidMs { get; set; }
        public double SumJitterDiff { get; set; }
        public int JitterSamples { get; set; }
        public bool ReachedDestination { get; set; }
        public List<double> RecentRtts { get; } = new(128);

        public void RecordProbe(IPAddress? responder, double? rttMs, bool reached)
        {
            Sent++;
            if (responder is not null && rttMs.HasValue)
            {
                IpAddress = responder.ToString();
                Received++;
                double rtt = Math.Round(rttMs.Value, 2);
                LastMs = rtt;
                SumMs += rtt;
                if (!BestMs.HasValue || rtt < BestMs.Value) BestMs = rtt;
                if (!WorstMs.HasValue || rtt > WorstMs.Value) WorstMs = rtt;
                if (PrevValidMs.HasValue)
                {
                    SumJitterDiff += Math.Abs(rtt - PrevValidMs.Value);
                    JitterSamples++;
                }
                PrevValidMs = rtt;
                if (reached) ReachedDestination = true;
                RecentRtts.Add(rtt);
            }
            else
            {
                RecentRtts.Add(double.NaN);
            }

            if (RecentRtts.Count > 120)
                RecentRtts.RemoveAt(0);
        }

        public void ResetStats()
        {
            Sent = 0;
            Received = 0;
            BestMs = null;
            WorstMs = null;
            LastMs = null;
            SumMs = 0;
            PrevValidMs = null;
            SumJitterDiff = 0;
            JitterSamples = 0;
            RecentRtts.Clear();
        }
    }

    private sealed class GeoInfo
    {
        public string Country { get; init; } = string.Empty;
        public string City { get; init; } = string.Empty;
        public string Isp { get; init; } = string.Empty;
        public string Asn { get; init; } = string.Empty;
    }

    private volatile int _resetRequested;

    public void RequestStatsReset() => Interlocked.Exchange(ref _resetRequested, 1);

    public async IAsyncEnumerable<MtrCycleSnapshot> RunMtrAsync(
        MtrConfig config,
        Func<bool>? getResolveHostnames = null,
        Func<bool>? getEnrichGeoIp = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        Interlocked.Exchange(ref _resetRequested, 0);

        var host = PingService.ExtractHost(config.Target);
        if (string.IsNullOrWhiteSpace(host))
            throw new InvalidOperationException("Target host or IP is required.");

        IPAddress targetIp = await ResolveTargetAsync(host, config.IpVersion, ct);
        int maxHops = Math.Clamp(config.MaxHops, 1, 64);
        int timeoutMs = Math.Clamp(config.TimeoutMs, 250, 10000);
        int intervalMs = Math.Clamp(config.IntervalMs, 250, 30000);
        var payload = new byte[Math.Clamp(config.PacketSize, 16, 1472)];
        Random.Shared.NextBytes(payload);

        var accumulators = Enumerable.Range(1, maxHops)
            .Select(ttl => new HopAccumulator { HopNumber = ttl })
            .ToArray();

        var dnsCache = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dnsInFlight = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var geoCache = new ConcurrentDictionary<string, GeoInfo>(StringComparer.OrdinalIgnoreCase);
        var geoInFlight = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        int activeHopLimit = maxHops;
        int discoveredDestHop = -1;
        int cycle = 0;
        var startedAt = DateTime.Now;

        while (!ct.IsCancellationRequested)
        {
            if (Interlocked.Exchange(ref _resetRequested, 0) == 1)
            {
                foreach (var acc in accumulators) acc.ResetStats();
                cycle = 0;
                startedAt = DateTime.Now;
            }

            cycle++;
            var cycleSw = Stopwatch.StartNew();

            // Probe TTLs 1..probeCount in parallel.
            // On cycle 1 (or if destination hasn't been reached yet), probe up to maxHops;
            // once destination is found at hop N, probe 1..N (plus re-probe N+1 every 10th cycle in case route lengthens).
            int probeCount = discoveredDestHop > 0
                ? (cycle % 10 == 0 ? Math.Min(maxHops, discoveredDestHop + 2) : discoveredDestHop)
                : activeHopLimit;

            var probeTasks = new Task<(int Ttl, IPAddress? Responder, double? RttMs, bool Reached)>[probeCount];
            for (int i = 0; i < probeCount; i++)
            {
                int ttl = i + 1;
                probeTasks[i] = ProbeHopAsync(targetIp, config.Protocol, config.TcpPort, ttl, timeoutMs, payload, ct);
            }

            var probeResults = await Task.WhenAll(probeTasks);

            int newDestHop = -1;
            int lastRespondingHop = 0;

            foreach (var pr in probeResults)
            {
                var acc = accumulators[pr.Ttl - 1];
                bool reachedTarget = pr.Reached || (pr.Responder is not null && pr.Responder.Equals(targetIp));
                acc.RecordProbe(pr.Responder, pr.RttMs, reachedTarget);

                if (pr.Responder is not null)
                {
                    lastRespondingHop = Math.Max(lastRespondingHop, pr.Ttl);
                    var ipStr = pr.Responder.ToString();

                    bool doDns = getResolveHostnames?.Invoke() ?? config.ResolveHostnames;
                    if (doDns && !dnsCache.ContainsKey(ipStr) && dnsInFlight.TryAdd(ipStr, 0))
                    {
                        _ = EnrichReverseDnsAsync(pr.Responder, ipStr, dnsCache, dnsInFlight, ct);
                    }

                    bool doGeo = getEnrichGeoIp?.Invoke() ?? config.EnrichGeoIp;
                    if (doGeo && !TracerouteService.IsPrivateIp(pr.Responder) &&
                        !geoCache.ContainsKey(ipStr) && geoInFlight.TryAdd(ipStr, 0))
                    {
                        _ = EnrichGeoIpAsync(ipStr, geoCache, geoInFlight, ct);
                    }
                }

                if (reachedTarget && newDestHop == -1)
                    newDestHop = pr.Ttl;
            }

            if (newDestHop > 0)
            {
                discoveredDestHop = newDestHop;
                activeHopLimit = newDestHop;
            }
            else if (discoveredDestHop < 0 && lastRespondingHop > 0)
            {
                // Destination didn't answer ICMP/TCP; trim endless trailing timeouts to lastResponder + 2
                activeHopLimit = Math.Min(maxHops, lastRespondingHop + 2);
            }

            int visibleHops = discoveredDestHop > 0
                ? discoveredDestHop
                : Math.Max(1, activeHopLimit);

            var hopsSnapshot = new List<MtrHopSnapshot>(visibleHops);
            for (int i = 0; i < visibleHops; i++)
            {
                var acc = accumulators[i];
                var ipStr = acc.IpAddress;
                bool hasIp = !string.IsNullOrEmpty(ipStr);
                bool isPrivate = hasIp && IPAddress.TryParse(ipStr, out var parsed) && TracerouteService.IsPrivateIp(parsed);

                dnsCache.TryGetValue(ipStr, out var resolvedName);
                geoCache.TryGetValue(ipStr, out var geo);

                hopsSnapshot.Add(new MtrHopSnapshot
                {
                    HopNumber = acc.HopNumber,
                    IpAddress = ipStr,
                    Hostname = resolvedName ?? string.Empty,
                    Sent = acc.Sent,
                    Received = acc.Received,
                    BestMs = acc.BestMs,
                    AvgMs = acc.Received > 0 ? Math.Round(acc.SumMs / acc.Received, 2) : null,
                    WorstMs = acc.WorstMs,
                    LastMs = acc.LastMs,
                    JitterMs = acc.JitterSamples > 0 ? Math.Round(acc.SumJitterDiff / acc.JitterSamples, 2) : 0,
                    Country = geo?.Country ?? string.Empty,
                    City = geo?.City ?? string.Empty,
                    Isp = geo?.Isp ?? string.Empty,
                    Asn = geo?.Asn ?? string.Empty,
                    IsPrivate = isPrivate,
                    ReachedDestination = acc.ReachedDestination || (discoveredDestHop == acc.HopNumber),
                    RecentRtts = acc.RecentRtts.ToArray()
                });
            }

            yield return new MtrCycleSnapshot
            {
                TargetInput = config.Target.Trim(),
                ResolvedIp = targetIp.ToString(),
                CycleCount = cycle,
                StartedAt = startedAt,
                UpdatedAt = DateTime.Now,
                Hops = hopsSnapshot
            };

            int waitMs = Math.Max(100, intervalMs - (int)cycleSw.ElapsedMilliseconds);
            try
            {
                await Task.Delay(waitMs, ct);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
        }
    }

    public static async Task<IPAddress> ResolveTargetAsync(string host, MtrIpVersionPreference pref, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var literal))
        {
            if (pref == MtrIpVersionPreference.IPv4 && literal.AddressFamily != AddressFamily.InterNetwork)
                throw new InvalidOperationException($"'{host}' is not an IPv4 address.");
            if (pref == MtrIpVersionPreference.IPv6 && literal.AddressFamily != AddressFamily.InterNetworkV6)
                throw new InvalidOperationException($"'{host}' is not an IPv6 address.");
            return literal;
        }

        var addrs = await Dns.GetHostAddressesAsync(host, ct);
        if (addrs.Length == 0)
            throw new InvalidOperationException($"Could not resolve host '{host}'.");

        return pref switch
        {
            MtrIpVersionPreference.IPv4 => addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                ?? throw new InvalidOperationException($"No IPv4 (A) record found for '{host}'."),
            MtrIpVersionPreference.IPv6 => addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetworkV6)
                ?? throw new InvalidOperationException($"No IPv6 (AAAA) record found for '{host}'."),
            _ => addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs[0]
        };
    }

    private static async Task<(int Ttl, IPAddress? Responder, double? RttMs, bool Reached)> ProbeHopAsync(
        IPAddress targetIp, TracerouteProtocol protocol, int tcpPort, int ttl, int timeoutMs, byte[] payload, CancellationToken ct)
    {
        if (protocol == TracerouteProtocol.Tcp)
        {
            var tcpRes = await ProbeTcpOnceAsync(targetIp, tcpPort, ttl, timeoutMs, ct);
            if (tcpRes.Reached)
                return (ttl, tcpRes.Responder, tcpRes.RttMs, true);
        }

        var icmpRes = await ProbeIcmpOnceAsync(targetIp, ttl, timeoutMs, payload, ct);
        return (ttl, icmpRes.Responder, icmpRes.RttMs, icmpRes.Reached);
    }

    private static async Task<(IPAddress? Responder, double? RttMs, bool Reached)> ProbeIcmpOnceAsync(
        IPAddress targetIp, int ttl, int timeoutMs, byte[] payload, CancellationToken ct)
    {
        using var ping = new Ping();
        // Note: PingOptions.DontFragment only applies to IPv4; on IPv6 .NET handles TTL cleanly when dontFragment is false
        var opts = new PingOptions(ttl, dontFragment: false);
        var sw = Stopwatch.StartNew();
        try
        {
            var reply = await ping.SendPingAsync(targetIp, TimeSpan.FromMilliseconds(timeoutMs), payload, opts, ct);
            sw.Stop();
            if (reply.Status is IPStatus.Success or IPStatus.TtlExpired or IPStatus.TimeExceeded)
            {
                double rtt = reply.RoundtripTime > 0 ? reply.RoundtripTime : Math.Round(sw.Elapsed.TotalMilliseconds, 2);
                return (reply.Address, rtt, reply.Status == IPStatus.Success);
            }
            return (null, null, false);
        }
        catch (OperationCanceledException) { throw; }
        catch { return (null, null, false); }
    }

    private static async Task<(IPAddress? Responder, double? RttMs, bool Reached)> ProbeTcpOnceAsync(
        IPAddress targetIp, int port, int ttl, int timeoutMs, CancellationToken ct)
    {
        using var socket = new Socket(targetIp.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try { socket.Ttl = (short)ttl; } catch { }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Math.Min(timeoutMs, 1000));
        var sw = Stopwatch.StartNew();
        try
        {
            await socket.ConnectAsync(new IPEndPoint(targetIp, Math.Clamp(port, 1, 65535)), cts.Token);
            sw.Stop();
            return (targetIp, Math.Round(sw.Elapsed.TotalMilliseconds, 2), true);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            sw.Stop();
            return (targetIp, Math.Round(sw.Elapsed.TotalMilliseconds, 2), true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return (null, null, false); }
    }

    private static async Task EnrichReverseDnsAsync(
        IPAddress ip, string ipStr,
        ConcurrentDictionary<string, string> cache,
        ConcurrentDictionary<string, byte> inFlight,
        CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(1500);
            var entry = await Dns.GetHostEntryAsync(ip).WaitAsync(cts.Token);
            if (!string.IsNullOrWhiteSpace(entry.HostName) &&
                !string.Equals(entry.HostName, ipStr, StringComparison.OrdinalIgnoreCase))
            {
                cache[ipStr] = entry.HostName;
            }
            else
            {
                cache[ipStr] = string.Empty;
            }
        }
        catch
        {
            cache[ipStr] = string.Empty;
        }
        finally
        {
            inFlight.TryRemove(ipStr, out _);
        }
    }

    private static async Task EnrichGeoIpAsync(
        string ipStr,
        ConcurrentDictionary<string, GeoInfo> cache,
        ConcurrentDictionary<string, byte> inFlight,
        CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(3000);
            var json = await Http.GetStringAsync(
                $"http://ip-api.com/json/{Uri.EscapeDataString(ipStr)}?fields=status,country,city,isp,as", cts.Token);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("status", out var s) && s.GetString() == "success")
            {
                cache[ipStr] = new GeoInfo
                {
                    Country = root.TryGetProperty("country", out var c) ? (c.GetString() ?? "") : "",
                    City = root.TryGetProperty("city", out var ci) ? (ci.GetString() ?? "") : "",
                    Isp = root.TryGetProperty("isp", out var isp) ? (isp.GetString() ?? "") : "",
                    Asn = root.TryGetProperty("as", out var a) ? (a.GetString() ?? "") : ""
                };
            }
            else
            {
                cache[ipStr] = new GeoInfo();
            }
        }
        catch
        {
            cache[ipStr] = new GeoInfo();
        }
        finally
        {
            inFlight.TryRemove(ipStr, out _);
        }
    }

    // ========================================================================
    // Classic WinMTR Report Formatters (TEXT & HTML)
    // ========================================================================

    public static string FormatWinMtrText(string target, string resolvedIp, IReadOnlyList<MtrHopSnapshot> hops, bool showHostnames = true)
    {
        var sb = new StringBuilder();
        sb.AppendLine("|------------------------------------------------------------------------------------------|");
        sb.AppendLine("|                                      WinMTR statistics                                   |");
        sb.AppendLine($"|  Target: {target} ({resolvedIp}) — {DateTime.Now:yyyy-MM-dd HH:mm:ss}".PadRight(91) + "|");
        sb.AppendLine("|                       Host              -   %  | Sent | Recv | Best | Avrg | Wrst | Last |");
        sb.AppendLine("|------------------------------------------------|------|------|------|------|------|------|");

        foreach (var h in hops)
        {
            var host = h.HostDisplay(showHostnames);
            if (host.Length > 40) host = host[..39] + "…";
            string best = h.BestMs.HasValue ? $"{h.BestMs.Value:F0}" : "-";
            string avrg = h.AvgMs.HasValue ? $"{h.AvgMs.Value:F0}" : "-";
            string wrst = h.WorstMs.HasValue ? $"{h.WorstMs.Value:F0}" : "-";
            string last = h.LastMs.HasValue ? $"{h.LastMs.Value:F0}" : "-";

            sb.AppendLine($"|{host,41} - {h.LossPercent,4:F0} | {h.Sent,4} | {h.Received,4} | {best,4} | {avrg,4} | {wrst,4} | {last,4} |");
        }

        sb.AppendLine("|________________________________________________|______|______|______|______|______|______|");
        sb.AppendLine($"   TheNetGuy MTR v{AutoUpdateService.GetCurrentVersionString()} — PingTools but for Windows");
        return sb.ToString();
    }

    public static string FormatWinMtrHtml(string target, string resolvedIp, IReadOnlyList<MtrHopSnapshot> hops, bool showHostnames = true)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html><head><meta charset=\"utf-8\"><title>WinMTR Statistics - TheNetGuy</title>");
        sb.AppendLine("<style>body{font-family:'Segoe UI',sans-serif;background:#0f172a;color:#e2e8f0;padding:20px;}table{border-collapse:collapse;width:100%;max-width:980px;background:#1e293b;border-radius:8px;overflow:hidden;}th,td{padding:8px 12px;border-bottom:1px solid #334155;text-align:right;font-family:Consolas,monospace;font-size:13px;}th:nth-child(1),td:nth-child(1),th:nth-child(2),td:nth-child(2),th:nth-child(10),td:nth-child(10){text-align:left;}th{background:#0284c7;color:#fff;font-family:'Segoe UI',sans-serif;}.loss-ok{color:#22c55e;font-weight:bold;}.loss-warn{color:#f59e0b;font-weight:bold;}.loss-bad{color:#ef4444;font-weight:bold;}caption{text-align:left;font-size:15px;font-weight:600;margin-bottom:10px;color:#38bdf8;}</style>");
        sb.AppendLine("</head><body><table>");
        sb.AppendLine($"<caption>WinMTR Statistics — {WebUtility.HtmlEncode(target)} ({WebUtility.HtmlEncode(resolvedIp)}) • {DateTime.Now:yyyy-MM-dd HH:mm:ss}</caption>");
        sb.AppendLine("<thead><tr><th>Nr</th><th>Host</th><th>Loss %</th><th>Sent</th><th>Recv</th><th>Best</th><th>Avrg</th><th>Wrst</th><th>Last</th><th>Location / ASN</th></tr></thead><tbody>");

        foreach (var h in hops)
        {
            string lossClass = h.LossPercent == 0 ? "loss-ok" : h.LossPercent < 20 ? "loss-warn" : "loss-bad";
            string host = WebUtility.HtmlEncode(h.HostDisplay(showHostnames));
            string extra = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(h.Asn) ? h.LocationDisplay : $"{h.LocationDisplay} • {h.Asn}");
            sb.AppendLine($"<tr><td>{h.HopNumber}</td><td>{host}</td><td class=\"{lossClass}\">{h.LossPercent:F1}%</td><td>{h.Sent}</td><td>{h.Received}</td><td>{(h.BestMs.HasValue ? $"{h.BestMs:F1}" : "—")}</td><td>{(h.AvgMs.HasValue ? $"{h.AvgMs:F1}" : "—")}</td><td>{(h.WorstMs.HasValue ? $"{h.WorstMs:F1}" : "—")}</td><td>{(h.LastMs.HasValue ? $"{h.LastMs:F1}" : "—")}</td><td>{extra}</td></tr>");
        }

        sb.AppendLine("</tbody></table>");
        sb.AppendLine($"<p style=\"color:#94a3b8;font-size:12px;\">Generated by TheNetGuy v{AutoUpdateService.GetCurrentVersionString()} (PingTools but for Windows)</p>");
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }
}
