using System.Diagnostics;
using System.Net;
using System.Net.Http;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class SpeedTestService
{
    private const string TraceUrl = "https://speed.cloudflare.com/cdn-cgi/trace";
    private const string DownloadUrl = "https://speed.cloudflare.com/__down?bytes=25000000";
    private const string UploadUrl = "https://speed.cloudflare.com/__up";

    private readonly NetworkInfoService _infoService;
    private readonly StorageService _storage;

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(4),
        MaxConnectionsPerServer = 16,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        AutomaticDecompression = DecompressionMethods.None
    })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    static SpeedTestService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("TheNetGuy-SpeedTest/1.0");
    }

    public SpeedTestService(NetworkInfoService infoService, StorageService storage)
    {
        _infoService = infoService;
        _storage = storage;
    }

    public List<SpeedTestResult> GetHistory() => _storage.LoadSpeedTestHistory();

    public void ClearHistory() => _storage.SaveSpeedTestHistory([]);

    public static string? ParseCloudflareColo(string? traceBody)
    {
        if (string.IsNullOrWhiteSpace(traceBody))
            return null;

        foreach (var rawLine in traceBody.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (rawLine.StartsWith("colo=", StringComparison.OrdinalIgnoreCase))
            {
                var colo = rawLine["colo=".Length..].Trim();
                return string.IsNullOrEmpty(colo) ? null : colo;
            }
        }
        return null;
    }

    public async Task<SpeedTestResult> RunSpeedTestAsync(
        int parallelStreams = 4,
        int phaseDurationSeconds = 8,
        Action<string, double>? onLiveSample = null,
        CancellationToken ct = default)
    {
        using var pubIpCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        pubIpCts.CancelAfter(TimeSpan.FromSeconds(12));
        var pubIpTask = FetchPublicIpSafeAsync(pubIpCts.Token);

        // 1. Latency & Jitter via /cdn-cgi/trace (same Cloudflare Edge POP, no Worker stall)
        onLiveSample?.Invoke("Ping", 0);
        string? edgeColo = null;

        // Warmup TCP+TLS keep-alive connection (bounded to 2.5s)
        try
        {
            using var warmCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            warmCts.CancelAfter(TimeSpan.FromMilliseconds(2500));
            using var warmResp = await Http.GetAsync(TraceUrl, warmCts.Token);
            var traceText = await warmResp.Content.ReadAsStringAsync(warmCts.Token);
            edgeColo = ParseCloudflareColo(traceText);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch { /* proceed to timed probes */ }

        var pingSamples = new List<double>(6);
        for (int i = 0; i < 6; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                probeCts.CancelAfter(TimeSpan.FromSeconds(2));
                var sw = Stopwatch.StartNew();
                using var resp = await Http.GetAsync(TraceUrl, HttpCompletionOption.ResponseHeadersRead, probeCts.Token);
                // Drain small trace payload so the keep-alive socket returns cleanly to the pool
                await resp.Content.ReadAsByteArrayAsync(probeCts.Token);
                sw.Stop();

                var ms = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
                pingSamples.Add(ms);
                onLiveSample?.Invoke("Ping", ms);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Skip individual timed-out probe instead of stalling the entire speed test
            }
        }

        double avgPing = pingSamples.Count > 0 ? Math.Round(pingSamples.Average(), 1) : 0;
        double jitter = PingService.CalculateJitter(pingSamples);

        // 2. Multi-stream Download Test
        double downloadMbps = await MeasureDownloadAsync(parallelStreams, phaseDurationSeconds,
            mbps => onLiveSample?.Invoke("Download", mbps), ct);

        // 3. Multi-stream Upload Test
        double uploadMbps = await MeasureUploadAsync(Math.Min(parallelStreams, 3), Math.Min(phaseDurationSeconds, 7),
            mbps => onLiveSample?.Invoke("Upload", mbps), ct);

        // Bound remaining wait on Public IP lookup so completion is always snappy
        PublicIpInfo pubIp;
        try
        {
            pubIp = await pubIpTask.WaitAsync(TimeSpan.FromSeconds(4), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            pubIp = new PublicIpInfo();
        }

        var locationSuffix = !string.IsNullOrWhiteSpace(pubIp.City) && pubIp.City != "—"
            ? pubIp.City
            : edgeColo;

        var result = new SpeedTestResult
        {
            Timestamp = DateTime.Now,
            ServerName = string.IsNullOrWhiteSpace(locationSuffix)
                ? "Cloudflare Edge"
                : $"Cloudflare Edge ({locationSuffix})",
            PublicIp = pubIp.Ip,
            Isp = pubIp.Isp,
            PingMs = avgPing,
            JitterMs = jitter,
            DownloadMbps = Math.Round(downloadMbps, 2),
            UploadMbps = Math.Round(uploadMbps, 2)
        };

        var history = _storage.LoadSpeedTestHistory();
        history.Insert(0, result);
        if (history.Count > 100) history.RemoveRange(100, history.Count - 100);
        _storage.SaveSpeedTestHistory(history);

        return result;
    }

    private async Task<PublicIpInfo> FetchPublicIpSafeAsync(CancellationToken ct)
    {
        try
        {
            return await _infoService.GetPublicIpInfoAsync(ct);
        }
        catch
        {
            return new PublicIpInfo();
        }
    }

    private static async Task<double> MeasureDownloadAsync(
        int streams, int durationSec, Action<double> onMbps, CancellationToken ct)
    {
        long totalBytes = 0;
        long windowBytes = 0;
        using var phaseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        phaseCts.CancelAfter(TimeSpan.FromSeconds(durationSec));
        var sw = Stopwatch.StartNew();

        var workers = Enumerable.Range(0, Math.Clamp(streams, 1, 8)).Select(async _ =>
        {
            var buf = new byte[65536];
            while (!phaseCts.IsCancellationRequested)
            {
                try
                {
                    // Fast 3s TTFB/header timeout so a stalled edge worker retries immediately
                    using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(phaseCts.Token);
                    headerCts.CancelAfter(TimeSpan.FromSeconds(3));
                    using var resp = await Http.GetAsync(
                        DownloadUrl,
                        HttpCompletionOption.ResponseHeadersRead,
                        headerCts.Token);
                    await using var stream = await resp.Content.ReadAsStreamAsync(phaseCts.Token);
                    int read;
                    while ((read = await stream.ReadAsync(buf, phaseCts.Token)) > 0)
                    {
                        Interlocked.Add(ref totalBytes, read);
                        Interlocked.Add(ref windowBytes, read);
                    }
                }
                catch (OperationCanceledException) when (phaseCts.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                    try { await Task.Delay(150, phaseCts.Token); }
                    catch (OperationCanceledException) { break; }
                }
            }
        }).ToArray();

        var sampler = Task.Run(async () =>
        {
            var last = Stopwatch.StartNew();
            while (!phaseCts.IsCancellationRequested)
            {
                await Task.Delay(250, phaseCts.Token);
                long b = Interlocked.Exchange(ref windowBytes, 0);
                double sec = Math.Max(0.05, last.Elapsed.TotalSeconds);
                last.Restart();
                double instantMbps = (b * 8.0) / sec / 1_000_000.0;
                onMbps(Math.Round(instantMbps, 2));
            }
        }, phaseCts.Token);

        try { await Task.WhenAll(workers); } catch (OperationCanceledException) { }
        try { await sampler; } catch (OperationCanceledException) { }
        sw.Stop();

        return sw.Elapsed.TotalSeconds > 0 ? (totalBytes * 8.0) / sw.Elapsed.TotalSeconds / 1_000_000.0 : 0;
    }

    private static async Task<double> MeasureUploadAsync(
        int streams, int durationSec, Action<double> onMbps, CancellationToken ct)
    {
        long totalBytes = 0;
        long windowBytes = 0;
        var chunk = new byte[1_048_576]; // 1 MB chunks
        Random.Shared.NextBytes(chunk);

        using var phaseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        phaseCts.CancelAfter(TimeSpan.FromSeconds(durationSec));
        var sw = Stopwatch.StartNew();

        var workers = Enumerable.Range(0, Math.Clamp(streams, 1, 6)).Select(async _ =>
        {
            while (!phaseCts.IsCancellationRequested)
            {
                try
                {
                    using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(phaseCts.Token);
                    reqCts.CancelAfter(TimeSpan.FromSeconds(5));
                    using var content = new ProgressByteContent(chunk, written =>
                    {
                        Interlocked.Add(ref totalBytes, written);
                        Interlocked.Add(ref windowBytes, written);
                    });
                    using var resp = await Http.PostAsync(UploadUrl, content, reqCts.Token);
                }
                catch (OperationCanceledException) when (phaseCts.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                    try { await Task.Delay(150, phaseCts.Token); }
                    catch (OperationCanceledException) { break; }
                }
            }
        }).ToArray();

        var sampler = Task.Run(async () =>
        {
            var last = Stopwatch.StartNew();
            while (!phaseCts.IsCancellationRequested)
            {
                await Task.Delay(250, phaseCts.Token);
                long b = Interlocked.Exchange(ref windowBytes, 0);
                double sec = Math.Max(0.05, last.Elapsed.TotalSeconds);
                last.Restart();
                double instantMbps = (b * 8.0) / sec / 1_000_000.0;
                onMbps(Math.Round(instantMbps, 2));
            }
        }, phaseCts.Token);

        try { await Task.WhenAll(workers); } catch (OperationCanceledException) { }
        try { await sampler; } catch (OperationCanceledException) { }
        sw.Stop();

        return sw.Elapsed.TotalSeconds > 0 ? (totalBytes * 8.0) / sw.Elapsed.TotalSeconds / 1_000_000.0 : 0;
    }

    private sealed class ProgressByteContent(byte[] data, Action<int> onBytesWritten) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            const int slice = 32768;
            for (int offset = 0; offset < data.Length; offset += slice)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(slice, data.Length - offset);
                await stream.WriteAsync(data.AsMemory(offset, count), cancellationToken);
                onBytesWritten(count);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = data.Length;
            return true;
        }
    }
}
