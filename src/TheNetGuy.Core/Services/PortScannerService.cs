using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class PortScannerService
{
    public async Task<List<PortScanEntry>> ScanPortsAsync(
        string target,
        IReadOnlyList<int> ports,
        int concurrency = 128,
        int timeoutMs = 1000,
        bool grabBanner = true,
        IProgress<(int Completed, int Total, PortScanEntry Entry)>? progress = null,
        CancellationToken ct = default)
    {
        var host = PingService.ExtractHost(target);
        IPAddress targetIp;
        if (!IPAddress.TryParse(host, out targetIp!))
        {
            var addrs = await Dns.GetHostAddressesAsync(host, ct);
            targetIp = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                       ?? addrs.FirstOrDefault()
                       ?? throw new InvalidOperationException($"Cannot resolve '{host}'.");
        }

        var results = new ConcurrentBag<PortScanEntry>();
        int completed = 0;
        int total = ports.Count;
        using var sem = new SemaphoreSlim(Math.Clamp(concurrency, 4, 500));

        var tasks = ports.Select(async port =>
        {
            await sem.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                var entry = await ScanSinglePortAsync(targetIp, host, port, timeoutMs, grabBanner, ct);
                results.Add(entry);
                int done = Interlocked.Increment(ref completed);
                progress?.Report((done, total, entry));
            }
            finally
            {
                sem.Release();
            }
        }).ToArray();

        await Task.WhenAll(tasks);
        return results.OrderBy(r => r.Port).ToList();
    }

    private static async Task<PortScanEntry> ScanSinglePortAsync(
        IPAddress ip, string hostHeader, int port, int timeoutMs, bool grabBanner, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        using var client = new TcpClient(ip.AddressFamily);
        var sw = Stopwatch.StartNew();

        try
        {
            await client.ConnectAsync(ip, port, cts.Token);
            sw.Stop();

            string banner = string.Empty;
            if (grabBanner)
            {
                banner = await TryGrabBannerAsync(client, hostHeader, port, ct);
            }

            return new PortScanEntry
            {
                Port = port,
                Protocol = "TCP",
                IsOpen = true,
                ServiceName = WellKnownPorts.GetServiceName(port),
                ResponseMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                Banner = banner
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            sw.Stop();
            return new PortScanEntry
            {
                Port = port,
                Protocol = "TCP",
                IsOpen = false,
                ServiceName = WellKnownPorts.GetServiceName(port),
                ResponseMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1)
            };
        }
    }

    private static async Task<string> TryGrabBannerAsync(TcpClient client, string host, int port, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(600);
            var stream = client.GetStream();
            var buf = new byte[512];

            // For HTTP-like ports, send minimal HEAD request; for banner-first protocols (SSH/SMTP/FTP/etc.), read directly
            bool isHttp = port is 80 or 8000 or 8008 or 8080 or 8081 or 8088 or 8888 or 3000 or 5000 or 9000 or 9090;
            if (isHttp)
            {
                var req = Encoding.ASCII.GetBytes($"HEAD / HTTP/1.0\r\nHost: {host}\r\nUser-Agent: TheNetGuy\r\n\r\n");
                await stream.WriteAsync(req, cts.Token);
            }

            int read = await stream.ReadAsync(buf, cts.Token);
            if (read <= 0) return string.Empty;

            var text = Encoding.ASCII.GetString(buf, 0, read);
            var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            if (isHttp)
            {
                var status = lines.FirstOrDefault() ?? string.Empty;
                var server = lines.FirstOrDefault(l => l.StartsWith("Server:", StringComparison.OrdinalIgnoreCase));
                return string.IsNullOrEmpty(server) ? SanitizeBanner(status) : SanitizeBanner($"{status} | {server}");
            }

            return SanitizeBanner(lines.FirstOrDefault() ?? string.Empty);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string SanitizeBanner(string raw)
    {
        var sb = new StringBuilder(Math.Min(raw.Length, 120));
        foreach (var ch in raw)
        {
            if (ch >= 32 && ch <= 126) sb.Append(ch);
            if (sb.Length >= 120) break;
        }
        return sb.ToString().Trim();
    }
}
