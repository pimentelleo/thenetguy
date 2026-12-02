using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class PingService
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.Zero, // Always fresh measurement for HTTP ping
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5
    });

    public async IAsyncEnumerable<PingReplyEntry> RunPingAsync(
        PingOptionsConfig config,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        int seq = 0;
        int limit = config.Count <= 0 ? int.MaxValue : config.Count;
        var payload = new byte[Math.Clamp(config.PacketSize, 8, 65500)];
        Random.Shared.NextBytes(payload);

        while (seq < limit && !ct.IsCancellationRequested)
        {
            seq++;
            var swLoop = Stopwatch.StartNew();

            PingReplyEntry entry = config.Mode switch
            {
                PingMode.Tcp => await PingTcpOnceAsync(config.Target, config.TcpPort, config.TimeoutMs, seq, ct),
                PingMode.Http => await PingHttpOnceAsync(config.Target, config.TimeoutMs, config.HttpUseGet, seq, ct),
                _ => await PingIcmpOnceAsync(config.Target, config.TimeoutMs, config.Ttl, config.DontFragment, payload, seq, ct)
            };

            yield return entry;

            if (seq >= limit || ct.IsCancellationRequested)
                break;

            var delayMs = Math.Max(50, config.IntervalMs - (int)swLoop.ElapsedMilliseconds);
            try
            {
                await Task.Delay(delayMs, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public async Task<PingReplyEntry> PingIcmpOnceAsync(
        string target,
        int timeoutMs = 3000,
        int ttl = 128,
        bool dontFragment = false,
        byte[]? payload = null,
        int seq = 1,
        CancellationToken ct = default)
    {
        payload ??= new byte[32];
        var host = ExtractHost(target);
        using var ping = new Ping();
        var opts = new PingOptions(Math.Clamp(ttl, 1, 255), dontFragment);
        var sw = Stopwatch.StartNew();

        try
        {
            var reply = await ping.SendPingAsync(host, TimeSpan.FromMilliseconds(timeoutMs), payload, opts, ct);
            sw.Stop();

            bool ok = reply.Status == IPStatus.Success;
            double rtt = ok && reply.RoundtripTime > 0 ? reply.RoundtripTime : sw.Elapsed.TotalMilliseconds;
            return new PingReplyEntry
            {
                Sequence = seq,
                Timestamp = DateTime.Now,
                Address = reply.Address?.ToString() ?? host,
                Success = ok,
                RoundtripMs = Math.Round(rtt, 2),
                Ttl = reply.Options?.Ttl ?? 0,
                Bytes = reply.Buffer?.Length ?? 0,
                StatusText = reply.Status.ToString()
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            var msg = ex.InnerException?.Message ?? ex.Message;
            return new PingReplyEntry
            {
                Sequence = seq,
                Timestamp = DateTime.Now,
                Address = host,
                Success = false,
                RoundtripMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                StatusText = msg
            };
        }
    }

    public async Task<PingReplyEntry> PingTcpOnceAsync(
        string target,
        int port,
        int timeoutMs = 3000,
        int seq = 1,
        CancellationToken ct = default)
    {
        var host = ExtractHost(target);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);

        var sw = Stopwatch.StartNew();
        using var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(host, Math.Clamp(port, 1, 65535), cts.Token);
            sw.Stop();
            var remoteIp = (tcp.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? host;
            return new PingReplyEntry
            {
                Sequence = seq,
                Timestamp = DateTime.Now,
                Address = $"{remoteIp}:{port}",
                Success = true,
                RoundtripMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                StatusText = "TCP Connected"
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            sw.Stop();
            return new PingReplyEntry
            {
                Sequence = seq,
                Timestamp = DateTime.Now,
                Address = $"{host}:{port}",
                Success = false,
                RoundtripMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                StatusText = "TimedOut"
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new PingReplyEntry
            {
                Sequence = seq,
                Timestamp = DateTime.Now,
                Address = $"{host}:{port}",
                Success = false,
                RoundtripMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                StatusText = ex.Message
            };
        }
    }

    public async Task<PingReplyEntry> PingHttpOnceAsync(
        string target,
        int timeoutMs = 5000,
        bool useGet = false,
        int seq = 1,
        CancellationToken ct = default)
    {
        var url = target.Trim();
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        using var req = new HttpRequestMessage(useGet ? HttpMethod.Get : HttpMethod.Head, url);
        req.Headers.UserAgent.ParseAdd("TheNetGuy-Ping/1.0");

        var sw = Stopwatch.StartNew();
        try
        {
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            int bytes = 0;
            if (useGet)
            {
                var data = await resp.Content.ReadAsByteArrayAsync(cts.Token);
                bytes = data.Length;
            }
            else if (resp.Content.Headers.ContentLength.HasValue)
            {
                bytes = (int)Math.Min(int.MaxValue, resp.Content.Headers.ContentLength.Value);
            }

            sw.Stop();
            int code = (int)resp.StatusCode;
            return new PingReplyEntry
            {
                Sequence = seq,
                Timestamp = DateTime.Now,
                Address = url,
                Success = code is >= 200 and < 400,
                RoundtripMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                Bytes = bytes,
                HttpStatusCode = code,
                StatusText = $"HTTP {code} {resp.ReasonPhrase}"
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            sw.Stop();
            return new PingReplyEntry
            {
                Sequence = seq,
                Timestamp = DateTime.Now,
                Address = url,
                Success = false,
                RoundtripMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                StatusText = "HTTP Timeout"
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new PingReplyEntry
            {
                Sequence = seq,
                Timestamp = DateTime.Now,
                Address = url,
                Success = false,
                RoundtripMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                StatusText = ex.InnerException?.Message ?? ex.Message
            };
        }
    }

    public static string ExtractHost(string input)
    {
        var s = input.Trim();
        if (Uri.TryCreate(s, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
            return uri.Host;
        var slash = s.IndexOf('/');
        if (slash > 0) s = s[..slash];
        return s;
    }

    public static double CalculateJitter(IReadOnlyList<double> rtts)
    {
        if (rtts.Count < 2) return 0;
        double sumDiff = 0;
        for (int i = 1; i < rtts.Count; i++)
            sumDiff += Math.Abs(rtts[i] - rtts[i - 1]);
        return Math.Round(sumDiff / (rtts.Count - 1), 2);
    }
}
