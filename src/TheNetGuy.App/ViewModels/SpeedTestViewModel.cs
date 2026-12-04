using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class SpeedTestViewModel : ObservableObject, ITargetReceiver
{
    private CancellationTokenSource? _cts;
    private readonly List<double> _dlSamples = [];
    private readonly List<double> _ulSamples = [];
    private readonly List<double> _srvTxSamples = [];
    private readonly List<double> _srvRxSamples = [];

    public ObservableCollection<SpeedTestResult> History { get; } = [];
    public ObservableCollection<LanSpeedPeer> DiscoveredPeers { get; } = [];

    // Mode: Internet vs LAN (Peer-to-Peer)
    [ObservableProperty] private bool _isLanMode;
    [ObservableProperty] private bool _isLanServerRole;

    // LAN Peer-to-Peer settings
    [ObservableProperty] private string _peerHost = string.Empty;
    [ObservableProperty] private int _peerPort = LanSpeedTestService.DefaultPort;
    [ObservableProperty] private int _lanStreams = 4;
    [ObservableProperty] private int _lanDurationSeconds = 6;
    [ObservableProperty] private bool _isDiscoveringPeers;
    [ObservableProperty] private string _discoveryStatusText = string.Empty;

    // LAN Server state
    [ObservableProperty] private bool _isServerRunning;
    [ObservableProperty] private string _localEndpointDisplay = "—";
    [ObservableProperty] private string _serverLiveInfo = string.Empty;

    // Shared Gauge, Curves & Metrics
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private double _gaugeMbps;
    [ObservableProperty] private double _gaugeMaxScaleMbps = 1000.0;
    [ObservableProperty] private string _phaseLabel = "READY";
    [ObservableProperty] private Color _gaugeAccentColor = Color.FromRgb(14, 165, 233);

    [ObservableProperty] private string _metric1Label = "Ping";
    [ObservableProperty] private string _metric2Label = "Jitter";
    [ObservableProperty] private string _metric3Label = "↓ Download";
    [ObservableProperty] private string _metric4Label = "↑ Upload";

    [ObservableProperty] private string _pingText = "—";
    [ObservableProperty] private string _jitterText = "—";
    [ObservableProperty] private string _downloadText = "—";
    [ObservableProperty] private string _uploadText = "—";
    [ObservableProperty] private string _serverSummary = "Cloudflare Global Edge";
    [ObservableProperty] private IReadOnlyList<double> _downloadCurve = [];
    [ObservableProperty] private IReadOnlyList<double> _uploadCurve = [];

    public bool IsInternetMode => !IsLanMode;
    public bool IsLanClientRole => IsLanMode && !IsLanServerRole;
    public bool IsLanServerVisible => IsLanMode && IsLanServerRole;
    public bool ShowHeaderStartStop => !IsLanServerVisible;
    public bool HasDiscoveredPeers => DiscoveredPeers.Count > 0;
    public bool ShowDiscoveryRow => IsLanClientRole && (DiscoveredPeers.Count > 0 || !string.IsNullOrEmpty(DiscoveryStatusText));

    public SpeedTestViewModel()
    {
        ReloadHistory();
        RefreshLocalEndpoint();
        AppServices.Current.LanSpeedTest.ServerStatusUpdated += OnServerStatusUpdated;
        DiscoveredPeers.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasDiscoveredPeers));
            OnPropertyChanged(nameof(ShowDiscoveryRow));
        };
    }

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        IsLanMode = true;
        IsLanServerRole = false;
        PeerHost = target;
        if (autoStart && !IsRunning)
            _ = StartAsync();
    }

    partial void OnIsLanModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsInternetMode));
        OnPropertyChanged(nameof(IsLanClientRole));
        OnPropertyChanged(nameof(IsLanServerVisible));
        OnPropertyChanged(nameof(ShowHeaderStartStop));
        OnPropertyChanged(nameof(ShowDiscoveryRow));

        RefreshLocalEndpoint();
        UpdateLabelsForCurrentMode();

        if (value && !IsLanServerRole && DiscoveredPeers.Count == 0)
        {
            _ = DiscoverPeersAsync();
        }
    }

    partial void OnIsLanServerRoleChanged(bool value)
    {
        OnPropertyChanged(nameof(IsLanClientRole));
        OnPropertyChanged(nameof(IsLanServerVisible));
        OnPropertyChanged(nameof(ShowHeaderStartStop));
        OnPropertyChanged(nameof(ShowDiscoveryRow));
        RefreshLocalEndpoint();
        UpdateLabelsForCurrentMode();
    }

    partial void OnPeerPortChanged(int value) => RefreshLocalEndpoint();
    partial void OnDiscoveryStatusTextChanged(string value) => OnPropertyChanged(nameof(ShowDiscoveryRow));

    [RelayCommand]
    private void SetInternetMode() => IsLanMode = false;

    [RelayCommand]
    private void SetLanMode() => IsLanMode = true;

    [RelayCommand]
    private void SetLanClientRole() => IsLanServerRole = false;

    [RelayCommand]
    private void SetLanServerRole() => IsLanServerRole = true;

    private void UpdateLabelsForCurrentMode()
    {
        if (IsLanServerVisible)
        {
            Metric1Label = "Active Client";
            Metric2Label = "Peak Speed";
            Metric3Label = "↑ Serving DL";
            Metric4Label = "↓ Recv UL / Total";
            ServerSummary = IsServerRunning
                ? $"LAN Speed Test Server listening on {LocalEndpointDisplay}"
                : $"Server stopped — start listening so another PC can test against {Environment.MachineName}";
        }
        else
        {
            Metric1Label = "Ping";
            Metric2Label = "Jitter";
            Metric3Label = "↓ Download";
            Metric4Label = "↑ Upload";
            if (!IsRunning)
            {
                ServerSummary = IsLanMode
                    ? "LAN Peer-to-Peer — connect directly to another TheNetGuy instance"
                    : "Cloudflare Global Edge";
            }
        }
    }

    private void RefreshLocalEndpoint()
    {
        var primary = AppServices.Current.NetworkInfo.GetPrimaryActiveAdapter();
        var ip = primary?.PrimaryIPv4;
        int port = Math.Clamp(PeerPort, 1024, 65535);
        LocalEndpointDisplay = !string.IsNullOrWhiteSpace(ip) && ip != "—"
            ? $"{ip}:{port}"
            : $"127.0.0.1:{port}";
    }

    private void ReloadHistory()
    {
        History.Clear();
        foreach (var h in AppServices.Current.SpeedTest.GetHistory())
            History.Add(h);
    }

    // ========================================================================
    // LAN Peer Discovery
    // ========================================================================

    [RelayCommand]
    public async Task DiscoverPeersAsync()
    {
        if (IsDiscoveringPeers) return;
        IsDiscoveringPeers = true;
        bool pt = LocalizationService.Instance.Language == "pt-BR";
        DiscoveryStatusText = pt ? "Procurando instâncias do TheNetGuy na rede local..." : "Searching for TheNetGuy peers on LAN...";

        try
        {
            var peers = await AppServices.Current.LanSpeedTest.DiscoverPeersAsync(listenMs: 1500);
            DiscoveredPeers.Clear();
            foreach (var p in peers) DiscoveredPeers.Add(p);

            if (peers.Count > 0)
            {
                DiscoveryStatusText = pt
                    ? $"{peers.Count} peer(s) encontrado(s) — clique para selecionar:"
                    : $"Found {peers.Count} peer(s) — click to select:";

                if (string.IsNullOrWhiteSpace(PeerHost))
                    SelectPeer(peers[0]);
            }
            else
            {
                DiscoveryStatusText = pt
                    ? "Nenhum servidor encontrado automaticamente. Ative o modo Servidor no outro PC ou digite o IP."
                    : "No peers found automatically. Start Server mode on the other PC or enter its IP.";
            }
        }
        catch (Exception ex)
        {
            DiscoveryStatusText = ex.Message;
        }
        finally
        {
            IsDiscoveringPeers = false;
        }
    }

    [RelayCommand]
    private void SelectPeer(LanSpeedPeer? peer)
    {
        if (peer is null) return;
        PeerHost = peer.IpAddress;
        PeerPort = peer.Port;
    }

    // ========================================================================
    // LAN Server Mode
    // ========================================================================

    [RelayCommand]
    private void StartServer()
    {
        if (IsServerRunning) return;
        try
        {
            _srvTxSamples.Clear();
            _srvRxSamples.Clear();
            DownloadCurve = [];
            UploadCurve = [];
            GaugeMaxScaleMbps = 1000.0;
            GaugeMbps = 0;

            int port = Math.Clamp(PeerPort, 1024, 65535);
            AppServices.Current.LanSpeedTest.StartServer(port, enableDiscovery: true);
            IsServerRunning = true;
            RefreshLocalEndpoint();
            GaugeAccentColor = Color.FromRgb(34, 197, 94);
            PhaseLabel = "LISTENING";
            PingText = "Waiting...";
            JitterText = "0 Mbps";
            DownloadText = "0 Mbps";
            UploadText = "0 B";
            UpdateLabelsForCurrentMode();
        }
        catch (Exception ex)
        {
            ServerSummary = $"Failed to start server on port {PeerPort}: {ex.Message}";
        }
    }

    [RelayCommand]
    private void StopServer()
    {
        AppServices.Current.LanSpeedTest.StopServer();
        IsServerRunning = false;
        GaugeMbps = 0;
        PhaseLabel = "STOPPED";
        GaugeAccentColor = Color.FromRgb(148, 163, 184);
        UpdateLabelsForCurrentMode();
    }

    [RelayCommand]
    private void CopyLocalEndpoint()
    {
        if (!string.IsNullOrWhiteSpace(LocalEndpointDisplay) && LocalEndpointDisplay != "—")
            Clipboard.SetText(LocalEndpointDisplay);
    }

    private void OnServerStatusUpdated(LanServerStatusUpdate status)
    {
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            IsServerRunning = status.IsRunning;
            if (!IsLanServerVisible) return;

            double activeMbps = Math.Max(status.LiveDownloadServeMbps, status.LiveUploadReceiveMbps);
            if (activeMbps > GaugeMaxScaleMbps) GaugeMaxScaleMbps = activeMbps;
            GaugeMbps = activeMbps;
            PhaseLabel = status.Phase;

            GaugeAccentColor = status.Phase switch
            {
                "SERVING DOWNLOAD" => Color.FromRgb(14, 165, 233),
                "RECEIVING UPLOAD" => Color.FromRgb(168, 85, 247),
                "PING" or "HANDSHAKE" => Color.FromRgb(245, 158, 11),
                "LISTENING" => Color.FromRgb(34, 197, 94),
                _ => Color.FromRgb(148, 163, 184)
            };

            PingText = string.IsNullOrWhiteSpace(status.ActiveClientIp) ? "Waiting..." : status.ActiveClientIp;
            JitterText = FormatSpeed(status.PeakMbps);
            DownloadText = FormatSpeed(status.LiveDownloadServeMbps);
            UploadText = $"{FormatSpeed(status.LiveUploadReceiveMbps)} ({IperfIntervalResult.FormatBytes(status.TotalBytesServed)})";

            if (status.IsRunning && (status.LiveDownloadServeMbps > 0 || status.LiveUploadReceiveMbps > 0))
            {
                _srvTxSamples.Add(status.LiveDownloadServeMbps);
                _srvRxSamples.Add(status.LiveUploadReceiveMbps);
                if (_srvTxSamples.Count > 80) _srvTxSamples.RemoveAt(0);
                if (_srvRxSamples.Count > 80) _srvRxSamples.RemoveAt(0);
                DownloadCurve = _srvTxSamples.ToArray();
                UploadCurve = _srvRxSamples.ToArray();
            }

            ServerSummary = status.IsRunning
                ? (string.IsNullOrWhiteSpace(status.ActiveClientIp)
                    ? $"Listening on {LocalEndpointDisplay} (UDP auto-discovery active on port {LanSpeedTestService.DiscoveryUdpPort})"
                    : $"Listening on {LocalEndpointDisplay}  •  Last peer: {status.ActiveClientIp}  •  Total: {IperfIntervalResult.FormatBytes(status.TotalBytesServed)}")
                : "Server stopped";
        });
    }

    // ========================================================================
    // Client Speed Test (Internet OR LAN Peer-to-Peer)
    // ========================================================================

    [RelayCommand]
    public async Task StartAsync()
    {
        if (IsRunning || IsLanServerVisible) return;

        if (IsLanMode && string.IsNullOrWhiteSpace(PeerHost))
        {
            ServerSummary = LocalizationService.Instance.Language == "pt-BR"
                ? "Informe o IP da outra máquina (ou clique em Procurar Peers)."
                : "Enter the target PC's IP address (or click Find Peers).";
            return;
        }

        IsRunning = true;
        _dlSamples.Clear();
        _ulSamples.Clear();
        DownloadCurve = [];
        UploadCurve = [];
        GaugeMbps = 0;
        GaugeMaxScaleMbps = 1000.0;
        PingText = JitterText = DownloadText = UploadText = "—";
        PhaseLabel = "PING";
        GaugeAccentColor = Color.FromRgb(245, 158, 11);
        _cts = new CancellationTokenSource();

        void HandleLiveSample(string phase, double val)
        {
            Application.Current.Dispatcher.BeginInvoke(() =>
            {
                PhaseLabel = phase.ToUpperInvariant();
                if (phase == "Ping")
                {
                    GaugeAccentColor = Color.FromRgb(245, 158, 11);
                    if (val > 0) PingText = $"{val:F2} ms";
                }
                else if (phase == "Download")
                {
                    GaugeAccentColor = Color.FromRgb(14, 165, 233);
                    if (val > GaugeMaxScaleMbps) GaugeMaxScaleMbps = val;
                    GaugeMbps = val;
                    DownloadText = FormatSpeed(val);
                    _dlSamples.Add(val);
                    DownloadCurve = _dlSamples.ToArray();
                }
                else if (phase == "Upload")
                {
                    GaugeAccentColor = Color.FromRgb(168, 85, 247);
                    if (val > GaugeMaxScaleMbps) GaugeMaxScaleMbps = val;
                    GaugeMbps = val;
                    UploadText = FormatSpeed(val);
                    _ulSamples.Add(val);
                    UploadCurve = _ulSamples.ToArray();
                }
            });
        }

        try
        {
            SpeedTestResult result;
            if (IsLanMode)
            {
                var cfg = new LanSpeedTestConfig
                {
                    Host = PeerHost.Trim(),
                    Port = Math.Clamp(PeerPort, 1, 65535),
                    ParallelStreams = Math.Clamp(LanStreams, 1, 16),
                    PhaseDurationSeconds = Math.Clamp(LanDurationSeconds, 2, 60)
                };

                result = await AppServices.Current.LanSpeedTest.RunClientTestAsync(
                    cfg,
                    onLiveSample: HandleLiveSample,
                    onStatusText: msg => Application.Current.Dispatcher.BeginInvoke(() => ServerSummary = msg),
                    ct: _cts.Token);

                ServerSummary = $"{result.ServerName}  •  {result.Isp}";
            }
            else
            {
                result = await AppServices.Current.SpeedTest.RunSpeedTestAsync(
                    parallelStreams: 4,
                    phaseDurationSeconds: 8,
                    onLiveSample: HandleLiveSample,
                    ct: _cts.Token);

                ServerSummary = $"{result.ServerName}  •  {result.Isp} ({result.PublicIp})";
            }

            PingText = result.PingMs < 10 ? $"{result.PingMs:F2} ms" : $"{result.PingMs:F1} ms";
            JitterText = result.JitterMs < 10 ? $"{result.JitterMs:F2} ms" : $"{result.JitterMs:F1} ms";
            DownloadText = FormatSpeed(result.DownloadMbps);
            UploadText = FormatSpeed(result.UploadMbps);
            GaugeMbps = result.DownloadMbps;
            GaugeAccentColor = Color.FromRgb(34, 197, 94);
            PhaseLabel = "COMPLETE";
            ReloadHistory();
        }
        catch (OperationCanceledException)
        {
            PhaseLabel = "CANCELLED";
        }
        catch (Exception ex)
        {
            PhaseLabel = "ERROR";
            ServerSummary = ex.Message;
        }
        finally
        {
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    public void Stop() => _cts?.Cancel();

    [RelayCommand]
    private void ClearHistory()
    {
        AppServices.Current.SpeedTest.ClearHistory();
        History.Clear();
    }

    [RelayCommand]
    private void Export() => AppServices.ExportWithDialog(History, "speedtest_history", "TheNetGuy Speed Test History");

    public static string FormatSpeed(double mbps)
        => mbps >= 1000.0 ? $"{mbps / 1000.0:F2} Gbps" : $"{mbps:F2} Mbps";
}
