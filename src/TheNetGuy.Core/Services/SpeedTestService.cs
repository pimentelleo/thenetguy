using System.Diagnostics;
using System.Net.Http;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class SpeedTestService
{
    private readonly NetworkInfoService _infoService;
    private readonly StorageService _storage;

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        MaxConnectionsPerServer = 16,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = TimeSpan.FromSeconds(30)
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

    public async Task<SpeedTestResult> RunSpeedTestAsync(
        int parallelStreams = 4,
        int phaseDurationSeconds = 8,
        Action<string, double>? onLiveSample = null,
        CancellationToken ct = default)
    {
        var pubIpTask = _infoService.GetPublicIpInfoAsync(ct);

        // 1. Latency & Jitter (8 lightweight probes to Cloudflare edge)
        onLiveSample?.Invoke("Ping", 0);
        var pingSamples = new List<double>();
        for (int i = 0; i < 8; i++)
        {
            ct.ThrowIfCancellationRequested();
            var sw = Stopwatch.StartNew();
            using var resp = await Http.GetAsync("https://speed.cloudflare.com/__down?bytes=0", ct);
            sw.Stop();
            if (i > 0) // skip cold TLS handshake
            {
                var ms = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
                pingSamples.Add(ms);
                onLiveSample?.Invoke("Ping", ms);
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

        var pubIp = await pubIpTask;
        var result = new SpeedTestResult
        {
            Timestamp = DateTime.Now,
            ServerName = string.IsNullOrWhiteSpace(pubIp.City) || pubIp.City == "—"
                ? "Cloudflare Edge"
                : $"Cloudflare Edge ({pubIp.City})",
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
                    using var resp = await Http.GetAsync(
                        "https://speed.cloudflare.com/__down?bytes=25000000",
                        HttpCompletionOption.ResponseHeadersRead,
                        phaseCts.Token);
                    await using var stream = await resp.Content.ReadAsStreamAsync(phaseCts.Token);
                    int read;
                    while ((read = await stream.ReadAsync(buf, phaseCts.Token)) > 0)
                    {
                        Interlocked.Add(ref totalBytes, read);
                        Interlocked.Add(ref windowBytes, read);
                    }
                }
                catch (OperationCanceledException) { break; }
                catch { await Task.Delay(200, phaseCts.Token); }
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
                    using var content = new ProgressByteContent(chunk, written =>
                    {
                        Interlocked.Add(ref totalBytes, written);
                        Interlocked.Add(ref windowBytes, written);
                    });
                    using var resp = await Http.PostAsync("https://speed.cloudflare.com/__up", content, phaseCts.Token);
                }
                catch (OperationCanceledException) { break; }
                catch { await Task.Delay(200, phaseCts.Token); }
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
        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            const int slice = 32768;
            for (int offset = 0; offset < data.Length; offset += slice)
            {
                int count = Math.Min(slice, data.Length - offset);
                await stream.WriteAsync(data.AsMemory(offset, count));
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
