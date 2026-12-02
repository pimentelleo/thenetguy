using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

/// <summary>
/// Dual-engine bandwidth testing service:
/// 1) Real external iperf3.exe integration (when installed/configured) for full compatibility with public/Linux/Android iPerf3 servers.
/// 2) Built-in high-speed native C# TCP/UDP Client & Server engine that works out-of-the-box with zero external binaries.
/// </summary>
public sealed partial class IperfService
{
    public static string? FindExternalIperf3(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
            return customPath;

        var appDirCandidate = Path.Combine(AppContext.BaseDirectory, "iperf3.exe");
        if (File.Exists(appDirCandidate))
            return appDirCandidate;

        var localDataCandidate = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TheNetGuy", "tools", "iperf3.exe");
        if (File.Exists(localDataCandidate))
            return localDataCandidate;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "iperf3.exe");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    public async Task RunAsync(
        IperfConfig config,
        string? customIperf3Path,
        Action<IperfIntervalResult> onInterval,
        Action<string> onLog,
        CancellationToken ct = default)
    {
        var externalExe = config.PreferExternalIperf3 ? FindExternalIperf3(customIperf3Path) : null;
        if (externalExe is not null)
        {
            onLog($"Using external iperf3: {externalExe}");
            await RunExternalIperf3Async(externalExe, config, onInterval, onLog, ct);
            return;
        }

        if (config.IsServerMode)
        {
            if (config.UseUdp)
                await RunNativeUdpServerAsync(config.Port, onInterval, onLog, ct);
            else
                await RunNativeTcpServerAsync(config.Port, onInterval, onLog, ct);
        }
        else
        {
            if (config.UseUdp)
                await RunNativeUdpClientAsync(config, onInterval, onLog, ct);
            else
                await RunNativeTcpClientAsync(config, onInterval, onLog, ct);
        }
    }

    private static async Task RunExternalIperf3Async(
        string exePath,
        IperfConfig config,
        Action<IperfIntervalResult> onInterval,
        Action<string> onLog,
        CancellationToken ct)
    {
        var args = new List<string> { "--forceflush", "-f", "m", "-p", config.Port.ToString() };
        if (config.IsServerMode)
        {
            args.Add("-s");
        }
        else
        {
            args.AddRange(["-c", config.Host, "-t", Math.Clamp(config.DurationSeconds, 1, 300).ToString(),
                           "-P", Math.Clamp(config.ParallelStreams, 1, 16).ToString()]);
            if (config.UseUdp)
                args.AddRange(["-u", "-b", $"{Math.Max(1, config.UdpTargetMbps)}M"]);
            if (config.ReverseMode)
                args.Add("-R");
        }

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = string.Join(" ", args),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch iperf3.");
        using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { } });

        var errTask = Task.Run(async () =>
        {
            while (await proc.StandardError.ReadLineAsync(ct) is { } line)
            {
                if (!string.IsNullOrWhiteSpace(line))
                    onLog($"[stderr] {line}");
            }
        }, ct);

        while (!ct.IsCancellationRequested && await proc.StandardOutput.ReadLineAsync(ct) is { } line)
        {
            onLog(line);

            var m = IperfLineRegex().Match(line);
            if (m.Success)
            {
                // When parallel streams > 1, capture [SUM] lines; when P == 1, capture stream line
                bool isSum = line.Contains("[SUM]", StringComparison.OrdinalIgnoreCase);
                if (config.ParallelStreams <= 1 || isSum || config.IsServerMode)
                {
                    if (double.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var start) &&
                        double.TryParse(m.Groups[2].Value, CultureInfo.InvariantCulture, out var end) &&
                        double.TryParse(m.Groups[3].Value, CultureInfo.InvariantCulture, out var transferVal) &&
                        double.TryParse(m.Groups[5].Value, CultureInfo.InvariantCulture, out var mbps))
                    {
                        long bytes = ConvertToBytes(transferVal, m.Groups[4].Value);
                        onInterval(new IperfIntervalResult
                        {
                            StartSec = start,
                            EndSec = end,
                            BytesTransferred = bytes,
                            Mbps = Math.Round(mbps, 2),
                            Engine = "iperf3"
                        });
                    }
                }
            }
        }

        await errTask;
        await proc.WaitForExitAsync(ct);
    }

    // ========================================================================
    // Built-in Native High-Speed TCP/UDP Throughput Engine
    // ========================================================================

    private static async Task RunNativeTcpServerAsync(
        int port,
        Action<IperfIntervalResult> onInterval,
        Action<string> onLog,
        CancellationToken ct)
    {
        var listener = new TcpListener(IPAddress.Any, port);
        listener.Start();
        onLog($"[Native Engine] TCP Server listening on 0.0.0.0:{port}...");

        long intervalBytes = 0;
        var sw = Stopwatch.StartNew();
        double lastSec = 0;

        var reporterTask = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(1000, ct);
                long b = Interlocked.Exchange(ref intervalBytes, 0);
                double nowSec = sw.Elapsed.TotalSeconds;
                if (b > 0)
                {
                    double dt = Math.Max(0.1, nowSec - lastSec);
                    onInterval(new IperfIntervalResult
                    {
                        StartSec = Math.Round(lastSec, 1),
                        EndSec = Math.Round(nowSec, 1),
                        BytesTransferred = b,
                        Mbps = Math.Round((b * 8.0) / dt / 1_000_000.0, 2),
                        Engine = "Native TCP Server"
                    });
                }
                lastSec = nowSec;
            }
        }, ct);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                onLog($"[Native Engine] Client connected: {client.Client.RemoteEndPoint}");
                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            var stream = client.GetStream();
                            var header = new byte[1];
                            int hRead = await stream.ReadAsync(header, ct);
                            if (hRead == 0) return;

                            var buf = new byte[65536];
                            if (header[0] == (byte)'R')
                            {
                                // Reverse mode: server sends data to client
                                Random.Shared.NextBytes(buf);
                                while (!ct.IsCancellationRequested)
                                {
                                    await stream.WriteAsync(buf, ct);
                                    Interlocked.Add(ref intervalBytes, buf.Length);
                                }
                            }
                            else
                            {
                                // Normal mode: server drains data sent by client
                                while (!ct.IsCancellationRequested)
                                {
                                    int n = await stream.ReadAsync(buf, ct);
                                    if (n <= 0) break;
                                    Interlocked.Add(ref intervalBytes, n);
                                }
                            }
                        }
                        catch { }
                    }
                }, ct);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            listener.Stop();
            onLog("[Native Engine] TCP Server stopped.");
            try { await reporterTask; } catch { }
        }
    }

    private static async Task RunNativeTcpClientAsync(
        IperfConfig config,
        Action<IperfIntervalResult> onInterval,
        Action<string> onLog,
        CancellationToken ct)
    {
        int streams = Math.Clamp(config.ParallelStreams, 1, 16);
        int duration = Math.Clamp(config.DurationSeconds, 1, 300);
        onLog($"[Native Engine] Connecting {streams} TCP stream(s) to {config.Host}:{config.Port} ({duration}s, {(config.ReverseMode ? "Reverse/Download" : "Upload")})...");

        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        runCts.CancelAfter(TimeSpan.FromSeconds(duration));

        long intervalBytes = 0;
        long totalBytes = 0;
        var payload = new byte[65536];
        Random.Shared.NextBytes(payload);

        var workers = Enumerable.Range(0, streams).Select(async _ =>
        {
            using var client = new TcpClient { NoDelay = true };
            await client.ConnectAsync(config.Host, config.Port, runCts.Token);
            var stream = client.GetStream();
            await stream.WriteAsync(new[] { config.ReverseMode ? (byte)'R' : (byte)'U' }, runCts.Token);

            if (config.ReverseMode)
            {
                var buf = new byte[65536];
                while (!runCts.IsCancellationRequested)
                {
                    int n = await stream.ReadAsync(buf, runCts.Token);
                    if (n <= 0) break;
                    Interlocked.Add(ref intervalBytes, n);
                    Interlocked.Add(ref totalBytes, n);
                }
            }
            else
            {
                while (!runCts.IsCancellationRequested)
                {
                    await stream.WriteAsync(payload, runCts.Token);
                    Interlocked.Add(ref intervalBytes, payload.Length);
                    Interlocked.Add(ref totalBytes, payload.Length);
                }
            }
        }).ToArray();

        var sw = Stopwatch.StartNew();
        double lastSec = 0;
        try
        {
            while (!runCts.IsCancellationRequested)
            {
                await Task.Delay(1000, runCts.Token);
                long b = Interlocked.Exchange(ref intervalBytes, 0);
                double nowSec = sw.Elapsed.TotalSeconds;
                double dt = Math.Max(0.1, nowSec - lastSec);
                double mbps = Math.Round((b * 8.0) / dt / 1_000_000.0, 2);
                var rec = new IperfIntervalResult
                {
                    StartSec = Math.Round(lastSec, 1),
                    EndSec = Math.Round(nowSec, 1),
                    BytesTransferred = b,
                    Mbps = mbps,
                    Engine = "Native TCP"
                };
                onInterval(rec);
                onLog($"[SUM] {rec.IntervalDisplay}  {rec.TransferDisplay}  {mbps:F2} Mbps");
                lastSec = nowSec;
            }
        }
        catch (OperationCanceledException) { }

        try { await Task.WhenAll(workers); } catch { }
        sw.Stop();
        double avgMbps = sw.Elapsed.TotalSeconds > 0 ? (totalBytes * 8.0) / sw.Elapsed.TotalSeconds / 1_000_000.0 : 0;
        onLog($"[DONE] Total: {IperfIntervalResult.FormatBytes(totalBytes)} | Avg: {avgMbps:F2} Mbps");
    }

    private static async Task RunNativeUdpServerAsync(
        int port,
        Action<IperfIntervalResult> onInterval,
        Action<string> onLog,
        CancellationToken ct)
    {
        using var udp = new UdpClient(port);
        onLog($"[Native Engine] UDP Server listening on 0.0.0.0:{port}...");

        long intervalBytes = 0;
        long receivedPackets = 0;
        long expectedPackets = 0;
        long lastSeq = -1;
        double jitterMs = 0;
        long lastArrivalTicks = 0;

        var sw = Stopwatch.StartNew();
        double lastSec = 0;

        var reporter = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(1000, ct);
                long b = Interlocked.Exchange(ref intervalBytes, 0);
                long rcv = Interlocked.Exchange(ref receivedPackets, 0);
                long exp = Interlocked.Exchange(ref expectedPackets, 0);
                double nowSec = sw.Elapsed.TotalSeconds;
                if (b > 0)
                {
                    double dt = Math.Max(0.1, nowSec - lastSec);
                    double loss = exp > 0 ? Math.Max(0, (exp - rcv) / (double)exp * 100.0) : 0;
                    onInterval(new IperfIntervalResult
                    {
                        StartSec = Math.Round(lastSec, 1),
                        EndSec = Math.Round(nowSec, 1),
                        BytesTransferred = b,
                        Mbps = Math.Round((b * 8.0) / dt / 1_000_000.0, 2),
                        JitterMs = Math.Round(jitterMs, 2),
                        LostPercent = Math.Round(loss, 2),
                        Engine = "Native UDP Server"
                    });
                }
                lastSec = nowSec;
            }
        }, ct);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var res = await udp.ReceiveAsync(ct);
                long nowTicks = Stopwatch.GetTimestamp();
                Interlocked.Add(ref intervalBytes, res.Buffer.Length);
                Interlocked.Increment(ref receivedPackets);

                if (res.Buffer.Length >= 8)
                {
                    long seq = BitConverter.ToInt64(res.Buffer, 0);
                    if (lastSeq >= 0 && seq > lastSeq)
                        Interlocked.Add(ref expectedPackets, seq - lastSeq);
                    else
                        Interlocked.Increment(ref expectedPackets);
                    lastSeq = seq;
                }

                if (lastArrivalTicks > 0)
                {
                    double deltaMs = (nowTicks - lastArrivalTicks) * 1000.0 / Stopwatch.Frequency;
                    jitterMs += (Math.Abs(deltaMs) - jitterMs) / 16.0;
                }
                lastArrivalTicks = nowTicks;
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            onLog("[Native Engine] UDP Server stopped.");
            try { await reporter; } catch { }
        }
    }

    private static async Task RunNativeUdpClientAsync(
        IperfConfig config,
        Action<IperfIntervalResult> onInterval,
        Action<string> onLog,
        CancellationToken ct)
    {
        int duration = Math.Clamp(config.DurationSeconds, 1, 300);
        int targetMbps = Math.Clamp(config.UdpTargetMbps, 1, 2000);
        onLog($"[Native Engine] Sending UDP datagrams to {config.Host}:{config.Port} at target {targetMbps} Mbps ({duration}s)...");

        using var udp = new UdpClient();
        udp.Connect(config.Host, config.Port);

        var datagram = new byte[1400];
        Random.Shared.NextBytes(datagram);

        long targetBytesPerSec = targetMbps * 1_000_000L / 8;
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        runCts.CancelAfter(TimeSpan.FromSeconds(duration));

        long seq = 0;
        long intervalBytes = 0;
        long totalBytes = 0;
        var sw = Stopwatch.StartNew();
        double lastSec = 0;

        var sender = Task.Run(async () =>
        {
            var pacingSw = Stopwatch.StartNew();
            long sentThisSec = 0;
            while (!runCts.IsCancellationRequested)
            {
                BitConverter.TryWriteBytes(datagram.AsSpan(0, 8), Interlocked.Increment(ref seq));
                await udp.SendAsync(datagram, runCts.Token);
                Interlocked.Add(ref intervalBytes, datagram.Length);
                Interlocked.Add(ref totalBytes, datagram.Length);
                sentThisSec += datagram.Length;

                double expectedSec = sentThisSec / (double)targetBytesPerSec;
                double actualSec = pacingSw.Elapsed.TotalSeconds;
                if (expectedSec > actualSec + 0.005)
                    await Task.Delay(TimeSpan.FromSeconds(expectedSec - actualSec), runCts.Token);
            }
        }, runCts.Token);

        try
        {
            while (!runCts.IsCancellationRequested)
            {
                await Task.Delay(1000, runCts.Token);
                long b = Interlocked.Exchange(ref intervalBytes, 0);
                double nowSec = sw.Elapsed.TotalSeconds;
                double dt = Math.Max(0.1, nowSec - lastSec);
                double mbps = Math.Round((b * 8.0) / dt / 1_000_000.0, 2);
                onInterval(new IperfIntervalResult
                {
                    StartSec = Math.Round(lastSec, 1),
                    EndSec = Math.Round(nowSec, 1),
                    BytesTransferred = b,
                    Mbps = mbps,
                    Engine = "Native UDP"
                });
                onLog($"[UDP] {lastSec:F1}-{nowSec:F1} s  {IperfIntervalResult.FormatBytes(b)}  {mbps:F2} Mbps");
                lastSec = nowSec;
            }
        }
        catch (OperationCanceledException) { }

        try { await sender; } catch { }
        onLog($"[DONE] UDP Sent: {IperfIntervalResult.FormatBytes(totalBytes)} ({seq} datagrams)");
    }

    private static long ConvertToBytes(double val, string unit) => unit.ToUpperInvariant() switch
    {
        "KBYTES" or "KB" => (long)(val * 1024),
        "MBYTES" or "MB" => (long)(val * 1024 * 1024),
        "GBYTES" or "GB" => (long)(val * 1024 * 1024 * 1024),
        _ => (long)val
    };

    [GeneratedRegex(@"(\d+\.\d+)-(\d+\.\d+)\s+sec\s+(\d+(?:\.\d+)?)\s+(\w+Bytes)\s+(\d+(?:\.\d+)?)\s+Mbits/sec", RegexOptions.IgnoreCase)]
    private static partial Regex IperfLineRegex();
}
