using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

/// <summary>
/// High-speed peer-to-peer LAN Speed Test service (TCP multi-stream Ping/Jitter + Download + Upload)
/// with built-in Server/Listener mode, live server throughput telemetry, and UDP LAN auto-discovery.
///
/// Binary wire protocol (TCP, default port 5252):
///   Header: 4-byte magic "TNG1" + 1-byte opcode
///     'H' (0x48): Hello -> server replies "TNG1" + 2-byte BE length + UTF-8 JSON metadata
///     'P' (0x50): Ping  -> server echoes every 16-byte probe frame immediately (NoDelay=true)
///     'D' (0x44): Download (Server -> Client) -> server streams 256 KB blocks at wire speed until EOF
///     'U' (0x55): Upload (Client -> Server) -> server drains 256 KB blocks until half-close, then replies 8-byte LE exact bytes received
/// </summary>
public sealed class LanSpeedTestService : IDisposable
{
    public const int DefaultPort = 5252;
    public const int DiscoveryUdpPort = 5253;

    private static readonly byte[] Magic = "TNG1"u8.ToArray();
    private static readonly byte[] DiscoveryProbeBytes = "TNG1_DISCOVER"u8.ToArray();
    private const byte OpHello = (byte)'H';
    private const byte OpPing = (byte)'P';
    private const byte OpDownload = (byte)'D';
    private const byte OpUpload = (byte)'U';
    private const int ChunkSize = 256 * 1024; // 256 KB blocks saturate 1G/2.5G/10G links cleanly

    private readonly StorageService _storage;
    private readonly string _instanceId = Guid.NewGuid().ToString("N");
    private readonly byte[] _sharedPayload;

    private CancellationTokenSource? _serverCts;
    private TcpListener? _tcpListener;
    private Task? _serverAcceptTask;
    private Task? _serverDiscoveryTask;
    private Task? _serverTelemetryTask;

    private long _serverTxWindowBytes;
    private long _serverRxWindowBytes;
    private long _serverTotalBytes;
    private int _serverCompletedSessions;
    private double _serverPeakMbps;
    private volatile string _activeClientIp = string.Empty;
    private volatile string _activePhase = "LISTENING";
    private int _activeStreamCount;

    public bool IsServerRunning { get; private set; }
    public int ListeningPort { get; private set; } = DefaultPort;
    public string InstanceId => _instanceId;

    public event Action<LanServerStatusUpdate>? ServerStatusUpdated;

    public LanSpeedTestService(StorageService storage)
    {
        _storage = storage;
        _sharedPayload = new byte[ChunkSize];
        // Deterministic non-zero pattern (avoids any NIC/VM zero-page compression artifacts)
        for (int i = 0; i < _sharedPayload.Length; i++)
            _sharedPayload[i] = (byte)((i * 31 + 17) & 0xFF);
    }

    // ========================================================================
    // Server / Listener Mode
    // ========================================================================

    public void StartServer(int port = DefaultPort, bool enableDiscovery = true)
    {
        StopServer();

        int boundPort = port == 0 ? 0 : Math.Clamp(port, 1024, 65535);
        var listener = new TcpListener(IPAddress.IPv6Any, boundPort);
        listener.Server.DualMode = true; // Accept both IPv4 and IPv6 LAN peers
        listener.Start();

        ListeningPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        _tcpListener = listener;
        _serverCts = new CancellationTokenSource();
        IsServerRunning = true;

        Interlocked.Exchange(ref _serverTxWindowBytes, 0);
        Interlocked.Exchange(ref _serverRxWindowBytes, 0);
        Interlocked.Exchange(ref _serverTotalBytes, 0);
        Interlocked.Exchange(ref _serverCompletedSessions, 0);
        Interlocked.Exchange(ref _activeStreamCount, 0);
        _serverPeakMbps = 0;
        _activeClientIp = string.Empty;
        _activePhase = "LISTENING";

        var ct = _serverCts.Token;
        _serverAcceptTask = Task.Run(() => AcceptLoopAsync(listener, ct), ct);
        _serverTelemetryTask = Task.Run(() => TelemetryLoopAsync(ct), ct);
        if (enableDiscovery)
            _serverDiscoveryTask = Task.Run(() => DiscoveryResponderLoopAsync(ListeningPort, ct), ct);

        EmitServerStatus(0, 0);
    }

    public void StopServer()
    {
        if (!IsServerRunning && _tcpListener is null)
            return;

        IsServerRunning = false;
        try { _serverCts?.Cancel(); } catch { }
        try { _tcpListener?.Stop(); } catch { }
        _tcpListener = null;

        try { _serverCts?.Dispose(); } catch { }
        _serverCts = null;

        _activeClientIp = string.Empty;
        _activePhase = "STOPPED";
        EmitServerStatus(0, 0);
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleServerClientAsync(client, ct), ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (SocketException) { }
    }

    private async Task HandleServerClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            ConfigureHighSpeedSocket(client);
            var remoteIp = FormatRemoteIp(client.Client.RemoteEndPoint);
            bool countedStream = false;

            try
            {
                await using var stream = client.GetStream();
                var header = new byte[5];
                if (!await ReadExactAsync(stream, header, ct))
                    return;

                if (!header.AsSpan(0, 4).SequenceEqual(Magic))
                    return;

                _activeClientIp = remoteIp;
                byte op = header[4];

                switch (op)
                {
                    case OpHello:
                    {
                        _activePhase = "HANDSHAKE";
                        var metaJson = JsonSerializer.SerializeToUtf8Bytes(new
                        {
                            machineName = Environment.MachineName,
                            version = AutoUpdateService.GetCurrentVersionString(),
                            port = ListeningPort,
                            instanceId = _instanceId
                        });
                        var resp = new byte[6 + metaJson.Length];
                        Magic.CopyTo(resp, 0);
                        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(4, 2), (ushort)metaJson.Length);
                        metaJson.CopyTo(resp, 6);
                        await stream.WriteAsync(resp, ct);
                        await stream.FlushAsync(ct);
                        break;
                    }

                    case OpPing:
                    {
                        _activePhase = "PING";
                        var probe = new byte[16];
                        while (!ct.IsCancellationRequested && await ReadExactAsync(stream, probe, ct))
                        {
                            await stream.WriteAsync(probe, ct);
                        }
                        break;
                    }

                    case OpDownload:
                    {
                        Interlocked.Increment(ref _activeStreamCount);
                        countedStream = true;
                        _activePhase = "SERVING DOWNLOAD";
                        while (!ct.IsCancellationRequested)
                        {
                            await stream.WriteAsync(_sharedPayload, ct);
                            Interlocked.Add(ref _serverTxWindowBytes, _sharedPayload.Length);
                            Interlocked.Add(ref _serverTotalBytes, _sharedPayload.Length);
                        }
                        break;
                    }

                    case OpUpload:
                    {
                        Interlocked.Increment(ref _activeStreamCount);
                        countedStream = true;
                        _activePhase = "RECEIVING UPLOAD";
                        var rxBuf = new byte[ChunkSize];
                        long streamTotal = 0;
                        int read;
                        while (!ct.IsCancellationRequested && (read = await stream.ReadAsync(rxBuf, ct)) > 0)
                        {
                            streamTotal += read;
                            Interlocked.Add(ref _serverRxWindowBytes, read);
                            Interlocked.Add(ref _serverTotalBytes, read);
                        }

                        // Send exact received byte count back to client for zero-buffer-skew upload accuracy
                        var ack = new byte[8];
                        BinaryPrimitives.WriteInt64LittleEndian(ack, streamTotal);
                        try
                        {
                            await stream.WriteAsync(ack, ct);
                            await stream.FlushAsync(ct);
                        }
                        catch { }
                        Interlocked.Increment(ref _serverCompletedSessions);
                        break;
                    }
                }
            }
            catch { /* normal client disconnect when test phase ends */ }
            finally
            {
                if (countedStream && Interlocked.Decrement(ref _activeStreamCount) <= 0)
                {
                    Interlocked.Exchange(ref _activeStreamCount, 0);
                    _activePhase = IsServerRunning ? "LISTENING" : "STOPPED";
                }
            }
        }
    }

    private async Task TelemetryLoopAsync(CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(250, ct);
                double dt = Math.Max(0.05, sw.Elapsed.TotalSeconds);
                sw.Restart();

                long tx = Interlocked.Exchange(ref _serverTxWindowBytes, 0);
                long rx = Interlocked.Exchange(ref _serverRxWindowBytes, 0);
                double txMbps = Math.Round((tx * 8.0) / dt / 1_000_000.0, 2);
                double rxMbps = Math.Round((rx * 8.0) / dt / 1_000_000.0, 2);
                double peak = Math.Max(txMbps, rxMbps);
                if (peak > _serverPeakMbps) _serverPeakMbps = peak;

                if (tx == 0 && rx == 0 && Volatile.Read(ref _activeStreamCount) == 0 && IsServerRunning)
                    _activePhase = "LISTENING";

                EmitServerStatus(txMbps, rxMbps);
            }
        }
        catch (OperationCanceledException) { }
    }

    private void EmitServerStatus(double txMbps, double rxMbps)
    {
        ServerStatusUpdated?.Invoke(new LanServerStatusUpdate
        {
            IsRunning = IsServerRunning,
            Port = ListeningPort,
            Phase = _activePhase,
            ActiveClientIp = _activeClientIp,
            LiveDownloadServeMbps = txMbps,
            LiveUploadReceiveMbps = rxMbps,
            PeakMbps = _serverPeakMbps,
            TotalBytesServed = Interlocked.Read(ref _serverTotalBytes),
            CompletedSessions = Volatile.Read(ref _serverCompletedSessions)
        });
    }

    private async Task DiscoveryResponderLoopAsync(int tcpPort, CancellationToken ct)
    {
        try
        {
            using var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryUdpPort));
            udp.EnableBroadcast = true;

            var replyPayload = BuildDiscoveryReplyPayload(_instanceId, Environment.MachineName, tcpPort, AutoUpdateService.GetCurrentVersionString());

            while (!ct.IsCancellationRequested)
            {
                var recv = await udp.ReceiveAsync(ct);
                if (recv.Buffer.AsSpan().SequenceEqual(DiscoveryProbeBytes))
                {
                    try
                    {
                        await udp.SendAsync(replyPayload, replyPayload.Length, recv.RemoteEndPoint);
                    }
                    catch { }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch { /* UDP 5253 might already be bound by another instance */ }
    }

    public static byte[] BuildDiscoveryReplyPayload(string instanceId, string machineName, int tcpPort, string version)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            magic = "TNG1_PEER",
            instanceId,
            machineName,
            port = tcpPort,
            version
        });
    }

    public static LanSpeedPeer? ParseDiscoveryReply(byte[] buffer, IPAddress senderIp)
    {
        try
        {
            using var doc = JsonDocument.Parse(buffer);
            var root = doc.RootElement;
            if (!root.TryGetProperty("magic", out var m) || m.GetString() != "TNG1_PEER")
                return null;

            return new LanSpeedPeer
            {
                InstanceId = root.TryGetProperty("instanceId", out var id) ? (id.GetString() ?? "") : "",
                MachineName = root.TryGetProperty("machineName", out var mn) ? (mn.GetString() ?? "") : "",
                Port = root.TryGetProperty("port", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : DefaultPort,
                Version = root.TryGetProperty("version", out var v) ? (v.GetString() ?? "") : "",
                IpAddress = senderIp.IsIPv4MappedToIPv6 ? senderIp.MapToIPv4().ToString() : senderIp.ToString(),
                DiscoveredAt = DateTime.Now
            };
        }
        catch
        {
            return null;
        }
    }

    // ========================================================================
    // Automatic LAN Peer Discovery (Client)
    // ========================================================================

    public async Task<List<LanSpeedPeer>> DiscoverPeersAsync(
        int listenMs = 1500,
        bool includeSelf = false,
        CancellationToken ct = default)
    {
        var found = new ConcurrentDictionary<string, LanSpeedPeer>(StringComparer.OrdinalIgnoreCase);
        using var listenCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        listenCts.CancelAfter(Math.Clamp(listenMs, 500, 6000));

        var localBindEndpoints = GetActiveIPv4BroadcastTargets();
        if (localBindEndpoints.Count == 0)
            localBindEndpoints.Add((IPAddress.Any, IPAddress.Broadcast));

        var tasks = localBindEndpoints.Select(async pair =>
        {
            using var udp = new UdpClient();
            try
            {
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(pair.LocalIp, 0));
                udp.EnableBroadcast = true;

                // Send discovery probe twice to beat any single-packet Wi-Fi loss
                var targets = new HashSet<IPAddress> { pair.BroadcastIp, IPAddress.Broadcast };
                if (includeSelf) targets.Add(IPAddress.Loopback);

                foreach (var targetIp in targets)
                {
                    try { await udp.SendAsync(DiscoveryProbeBytes, DiscoveryProbeBytes.Length, new IPEndPoint(targetIp, DiscoveryUdpPort)); }
                    catch { }
                }

                await Task.Delay(180, listenCts.Token);
                foreach (var targetIp in targets)
                {
                    try { await udp.SendAsync(DiscoveryProbeBytes, DiscoveryProbeBytes.Length, new IPEndPoint(targetIp, DiscoveryUdpPort)); }
                    catch { }
                }

                while (!listenCts.IsCancellationRequested)
                {
                    var recv = await udp.ReceiveAsync(listenCts.Token);
                    var peer = ParseDiscoveryReply(recv.Buffer, recv.RemoteEndPoint.Address);
                    if (peer is null) continue;
                    if (!includeSelf && string.Equals(peer.InstanceId, _instanceId, StringComparison.OrdinalIgnoreCase))
                        continue;

                    found[peer.Endpoint] = peer;
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }).ToArray();

        await Task.WhenAll(tasks);
        return found.Values
            .OrderBy(p => p.MachineName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.IpAddress, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ========================================================================
    // Client Full Speed Test (Hello -> Ping/Jitter -> Download -> Upload)
    // ========================================================================

    public async Task<SpeedTestResult> RunClientTestAsync(
        LanSpeedTestConfig config,
        Action<string, double>? onLiveSample = null,
        Action<string>? onStatusText = null,
        CancellationToken ct = default)
    {
        var (host, port) = ParseHostAndPort(config.Host, config.Port);
        if (string.IsNullOrWhiteSpace(host))
            throw new ArgumentException("Target peer IP address or hostname is required.");

        int streams = Math.Clamp(config.ParallelStreams, 1, 16);
        int durationSec = Math.Clamp(config.PhaseDurationSeconds, 2, 60);

        // Resolve IP (prefer IPv4 on LAN unless explicit IPv6 literal)
        IPAddress targetIp = await ResolvePeerAddressAsync(host, ct);

        // 1. Handshake / Hello
        onStatusText?.Invoke($"Connecting to {targetIp}:{port}...");
        var (peerName, peerVersion) = await PerformHelloAsync(targetIp, port, ct);
        string serverLabel = string.IsNullOrWhiteSpace(peerName)
            ? $"LAN: {targetIp}:{port}"
            : $"LAN: {peerName} ({targetIp}:{port})";
        onStatusText?.Invoke($"Connected to {serverLabel}");

        // 2. Ping & Jitter (12 tight TCP echo probes, discard first warmup)
        onLiveSample?.Invoke("Ping", 0);
        var (avgPing, jitter) = await MeasureLanPingAsync(targetIp, port, ms => onLiveSample?.Invoke("Ping", ms), ct);

        // 3. Multi-stream Download (Server -> Client)
        onStatusText?.Invoke($"Testing Download ({streams} streams, {durationSec}s) from {serverLabel}...");
        double downloadMbps = await MeasureLanDownloadAsync(targetIp, port, streams, durationSec,
            mbps => onLiveSample?.Invoke("Download", mbps), ct);

        // Brief 200ms pause so TCP buffers settle cleanly between Download & Upload
        await Task.Delay(200, ct);

        // 4. Multi-stream Upload (Client -> Server, verified by exact server-side byte ACK)
        onStatusText?.Invoke($"Testing Upload ({streams} streams, {durationSec}s) to {serverLabel}...");
        double uploadMbps = await MeasureLanUploadAsync(targetIp, port, streams, durationSec,
            mbps => onLiveSample?.Invoke("Upload", mbps), ct);

        var result = new SpeedTestResult
        {
            Timestamp = DateTime.Now,
            ServerName = serverLabel,
            PublicIp = targetIp.ToString(),
            Isp = string.IsNullOrWhiteSpace(peerVersion) ? "LAN Peer-to-Peer" : $"LAN Peer (v{peerVersion})",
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

    public static (string Host, int Port) ParseHostAndPort(string rawHost, int defaultPort)
    {
        var s = rawHost?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(s))
            return (string.Empty, defaultPort);

        // Handle "[ipv6]:port"
        if (s.StartsWith('['))
        {
            var close = s.IndexOf(']');
            if (close > 1)
            {
                var ipPart = s[1..close];
                if (close + 2 < s.Length && s[close + 1] == ':' && int.TryParse(s[(close + 2)..], out var p))
                    return (ipPart, Math.Clamp(p, 1, 65535));
                return (ipPart, defaultPort);
            }
        }

        // Handle "host:port" (not raw IPv6 which has multiple colons)
        int firstColon = s.IndexOf(':');
        if (firstColon > 0 && firstColon == s.LastIndexOf(':'))
        {
            if (int.TryParse(s[(firstColon + 1)..], out var p))
                return (s[..firstColon].Trim(), Math.Clamp(p, 1, 65535));
        }

        return (s, Math.Clamp(defaultPort, 1, 65535));
    }

    private static async Task<IPAddress> ResolvePeerAddressAsync(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var literal))
            return literal;

        var addrs = await Dns.GetHostAddressesAsync(host, ct);
        return addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
               ?? addrs.FirstOrDefault()
               ?? throw new InvalidOperationException($"Could not resolve peer host '{host}'.");
    }

    private static async Task<(string MachineName, string Version)> PerformHelloAsync(IPAddress ip, int port, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        using var client = new TcpClient(ip.AddressFamily);
        ConfigureHighSpeedSocket(client);
        try
        {
            await client.ConnectAsync(ip, port, cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Timed out connecting to {ip}:{port}. Check that TheNetGuy Server Mode is active on the target PC and Windows Firewall allows port {port}.");
        }
        catch (SocketException ex)
        {
            throw new InvalidOperationException($"Cannot connect to {ip}:{port} ({ex.SocketErrorCode}). Make sure Server Mode is running on the other PC.");
        }

        await using var stream = client.GetStream();
        await stream.WriteAsync(BuildHeader(OpHello), cts.Token);
        await stream.FlushAsync(cts.Token);

        var respHead = new byte[6];
        if (!await ReadExactAsync(stream, respHead, cts.Token) || !respHead.AsSpan(0, 4).SequenceEqual(Magic))
            throw new InvalidOperationException($"Host {ip}:{port} did not respond with TheNetGuy LAN Speed Test handshake.");

        ushort len = BinaryPrimitives.ReadUInt16BigEndian(respHead.AsSpan(4, 2));
        if (len == 0 || len > 8192)
            return (string.Empty, string.Empty);

        var body = new byte[len];
        if (!await ReadExactAsync(stream, body, cts.Token))
            return (string.Empty, string.Empty);

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var name = root.TryGetProperty("machineName", out var mn) ? (mn.GetString() ?? "") : "";
        var ver = root.TryGetProperty("version", out var v) ? (v.GetString() ?? "") : "";
        return (name, ver);
    }

    private static async Task<(double AvgPingMs, double JitterMs)> MeasureLanPingAsync(
        IPAddress ip, int port, Action<double> onSample, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(8));
        using var client = new TcpClient(ip.AddressFamily);
        ConfigureHighSpeedSocket(client);
        await client.ConnectAsync(ip, port, cts.Token);

        await using var stream = client.GetStream();
        await stream.WriteAsync(BuildHeader(OpPing), cts.Token);

        var sendBuf = new byte[16];
        var recvBuf = new byte[16];
        var samples = new List<double>(12);

        for (int i = 0; i < 12; i++)
        {
            ct.ThrowIfCancellationRequested();
            BinaryPrimitives.WriteInt32LittleEndian(sendBuf, i);
            long t0 = Stopwatch.GetTimestamp();
            await stream.WriteAsync(sendBuf, cts.Token);
            if (!await ReadExactAsync(stream, recvBuf, cts.Token))
                break;
            long t1 = Stopwatch.GetTimestamp();

            if (i > 0) // skip initial JIT/TCP warmup probe
            {
                double ms = Math.Round((t1 - t0) * 1000.0 / Stopwatch.Frequency, 2);
                samples.Add(ms);
                onSample(ms);
            }
            await Task.Delay(25, cts.Token);
        }

        double avg = samples.Count > 0 ? Math.Round(samples.Average(), 2) : 0;
        double jitter = PingService.CalculateJitter(samples);
        return (avg, jitter);
    }

    private static async Task<double> MeasureLanDownloadAsync(
        IPAddress ip, int port, int streams, int durationSec, Action<double> onMbps, CancellationToken ct)
    {
        long totalBytes = 0;
        long windowBytes = 0;
        using var phaseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        phaseCts.CancelAfter(TimeSpan.FromSeconds(durationSec));
        var sw = Stopwatch.StartNew();

        var workers = Enumerable.Range(0, streams).Select(async _ =>
        {
            using var client = new TcpClient(ip.AddressFamily);
            ConfigureHighSpeedSocket(client);
            await client.ConnectAsync(ip, port, phaseCts.Token);
            await using var stream = client.GetStream();
            await stream.WriteAsync(BuildHeader(OpDownload), phaseCts.Token);

            var buf = new byte[ChunkSize];
            try
            {
                int read;
                while (!phaseCts.IsCancellationRequested && (read = await stream.ReadAsync(buf, phaseCts.Token)) > 0)
                {
                    Interlocked.Add(ref totalBytes, read);
                    Interlocked.Add(ref windowBytes, read);
                }
            }
            catch (OperationCanceledException) { }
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
                onMbps(Math.Round((b * 8.0) / sec / 1_000_000.0, 2));
            }
        }, phaseCts.Token);

        try { await Task.WhenAll(workers); } catch (OperationCanceledException) { }
        try { await sampler; } catch (OperationCanceledException) { }
        sw.Stop();

        if (ct.IsCancellationRequested) ct.ThrowIfCancellationRequested();
        return sw.Elapsed.TotalSeconds > 0 ? (totalBytes * 8.0) / sw.Elapsed.TotalSeconds / 1_000_000.0 : 0;
    }

    private async Task<double> MeasureLanUploadAsync(
        IPAddress ip, int port, int streams, int durationSec, Action<double> onMbps, CancellationToken ct)
    {
        long localSentBytes = 0;
        long serverConfirmedBytes = 0;
        long windowBytes = 0;
        using var phaseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        phaseCts.CancelAfter(TimeSpan.FromSeconds(durationSec));
        var sw = Stopwatch.StartNew();

        var workers = Enumerable.Range(0, streams).Select(async _ =>
        {
            using var client = new TcpClient(ip.AddressFamily);
            ConfigureHighSpeedSocket(client);
            await client.ConnectAsync(ip, port, phaseCts.Token);
            await using var stream = client.GetStream();
            await stream.WriteAsync(BuildHeader(OpUpload), phaseCts.Token);

            long workerSent = 0;
            try
            {
                while (!phaseCts.IsCancellationRequested)
                {
                    await stream.WriteAsync(_sharedPayload, phaseCts.Token);
                    workerSent += _sharedPayload.Length;
                    Interlocked.Add(ref localSentBytes, _sharedPayload.Length);
                    Interlocked.Add(ref windowBytes, _sharedPayload.Length);
                }
            }
            catch (OperationCanceledException) { }

            // Half-close write side so server drains in-flight bytes and returns exact received byte total
            long confirmed = workerSent;
            if (!ct.IsCancellationRequested)
            {
                try
                {
                    client.Client.Shutdown(SocketShutdown.Send);
                    using var ackCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    ackCts.CancelAfter(2000);
                    var ack = new byte[8];
                    if (await ReadExactAsync(stream, ack, ackCts.Token))
                    {
                        long srvBytes = BinaryPrimitives.ReadInt64LittleEndian(ack);
                        if (srvBytes > 0) confirmed = srvBytes;
                    }
                }
                catch { }
            }
            Interlocked.Add(ref serverConfirmedBytes, confirmed);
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
                onMbps(Math.Round((b * 8.0) / sec / 1_000_000.0, 2));
            }
        }, phaseCts.Token);

        try { await Task.WhenAll(workers); } catch (OperationCanceledException) { }
        try { await sampler; } catch (OperationCanceledException) { }
        sw.Stop();

        if (ct.IsCancellationRequested) ct.ThrowIfCancellationRequested();
        long finalBytes = serverConfirmedBytes > 0 ? serverConfirmedBytes : localSentBytes;
        return sw.Elapsed.TotalSeconds > 0 ? (finalBytes * 8.0) / sw.Elapsed.TotalSeconds / 1_000_000.0 : 0;
    }

    private static byte[] BuildHeader(byte opcode) => [Magic[0], Magic[1], Magic[2], Magic[3], opcode];

    private static void ConfigureHighSpeedSocket(TcpClient client)
    {
        client.NoDelay = true;
        client.SendBufferSize = 1024 * 1024;
        client.ReceiveBufferSize = 1024 * 1024;
    }

    private static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct);
            if (n <= 0) return false;
            offset += n;
        }
        return true;
    }

    private static string FormatRemoteIp(EndPoint? ep)
    {
        if (ep is IPEndPoint ipep)
        {
            var addr = ipep.Address.IsIPv4MappedToIPv6 ? ipep.Address.MapToIPv4() : ipep.Address;
            return addr.ToString();
        }
        return ep?.ToString() ?? "Unknown";
    }

    private static List<(IPAddress LocalIp, IPAddress BroadcastIp)> GetActiveIPv4BroadcastTargets()
    {
        var list = new List<(IPAddress, IPAddress)>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up ||
                ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;

            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask is null)
                    continue;

                uint ipUint = IpCalculatorService.ToUInt32(ua.Address);
                uint maskUint = IpCalculatorService.ToUInt32(ua.IPv4Mask);
                uint bcastUint = (ipUint & maskUint) | ~maskUint;
                list.Add((ua.Address, IpCalculatorService.FromUInt32(bcastUint)));
            }
        }
        return list;
    }

    public void Dispose() => StopServer();
}
