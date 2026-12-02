using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;

namespace TheNetGuy.App.ViewModels;

public sealed partial class InfoViewModel : ObservableObject
{
    private readonly DispatcherTimer _timer;
    private readonly List<double> _rxHistory = [];
    private readonly List<double> _txHistory = [];
    private readonly List<double> _wifiRssiHistory = [];
    private long _lastRx;
    private long _lastTx;
    private DateTime _lastSampleUtc = DateTime.MinValue;

    public ObservableCollection<NetworkAdapterInfo> Adapters { get; } = [];

    [ObservableProperty] private NetworkAdapterInfo? _selectedAdapter;
    [ObservableProperty] private PublicIpInfo _publicIp = new();
    [ObservableProperty] private WifiConnectionSnapshot? _wifiSnapshot;
    [ObservableProperty] private bool _isLoadingPublicIp;
    [ObservableProperty] private string _dnsDisplay = "—";
    [ObservableProperty] private string _ipv6Display = "—";
    [ObservableProperty] private string _dhcpDisplay = "—";
    [ObservableProperty] private string _currentRxText = "0 KB/s";
    [ObservableProperty] private string _currentTxText = "0 KB/s";
    [ObservableProperty] private string _wifiSummaryText = "—";
    [ObservableProperty] private IReadOnlyList<double> _downloadSeries = [];
    [ObservableProperty] private IReadOnlyList<double> _uploadSeries = [];
    [ObservableProperty] private IReadOnlyList<double> _wifiSeries = [];

    public InfoViewModel()
    {
        RefreshAdapters();
        _ = RefreshPublicIpAsync();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => SampleLiveMetrics();
        _timer.Start();
    }

    partial void OnSelectedAdapterChanged(NetworkAdapterInfo? value)
    {
        _lastSampleUtc = DateTime.MinValue;
        _rxHistory.Clear();
        _txHistory.Clear();
        UpdateAdapterDerivedFields(value);
    }

    private void UpdateAdapterDerivedFields(NetworkAdapterInfo? a)
    {
        if (a is null)
        {
            DnsDisplay = Ipv6Display = DhcpDisplay = "—";
            return;
        }
        DnsDisplay = a.DnsServers.Count > 0 ? string.Join(", ", a.DnsServers) : "—";
        Ipv6Display = a.IPv6Addresses.Count > 0 ? string.Join(", ", a.IPv6Addresses.Take(2)) : "—";
        DhcpDisplay = a.IsDhcpEnabled
            ? (a.DhcpServers.Count > 0 ? $"DHCP ({string.Join(", ", a.DhcpServers)})" : "DHCP Enabled")
            : "Static";
    }

    [RelayCommand]
    public void RefreshAdapters()
    {
        var prevId = SelectedAdapter?.Id;
        Adapters.Clear();
        foreach (var a in AppServices.Current.NetworkInfo.GetAdapters(includeDown: true))
            Adapters.Add(a);

        SelectedAdapter = Adapters.FirstOrDefault(a => a.Id == prevId)
                          ?? Adapters.FirstOrDefault(a => a.IsUp && a.Gateways.Count > 0)
                          ?? Adapters.FirstOrDefault();
    }

    [RelayCommand]
    public async Task RefreshPublicIpAsync()
    {
        if (IsLoadingPublicIp) return;
        IsLoadingPublicIp = true;
        try
        {
            PublicIp = await AppServices.Current.NetworkInfo.GetPublicIpInfoAsync();
        }
        finally
        {
            IsLoadingPublicIp = false;
        }
    }

    [RelayCommand]
    private void CopyPublicIp()
    {
        if (!string.IsNullOrWhiteSpace(PublicIp.Ip) && PublicIp.Ip != "—")
            Clipboard.SetText(PublicIp.Ip);
    }

    [RelayCommand]
    private void CopyLocalIp()
    {
        if (SelectedAdapter is not null && SelectedAdapter.PrimaryIPv4 != "—")
            Clipboard.SetText(SelectedAdapter.PrimaryIPv4);
    }

    [RelayCommand]
    private void PingGateway()
    {
        if (SelectedAdapter is not null && SelectedAdapter.PrimaryGateway != "—")
            AppServices.Current.NavigateTo("Ping", SelectedAdapter.PrimaryGateway, autoStart: true);
    }

    [RelayCommand]
    private void ScanLocalLan()
    {
        if (SelectedAdapter is not null && !string.IsNullOrWhiteSpace(SelectedAdapter.PrimaryCidr))
            AppServices.Current.NavigateTo("Lan", SelectedAdapter.PrimaryCidr, autoStart: true);
        else
            AppServices.Current.NavigateTo("Lan");
    }

    private void SampleLiveMetrics()
    {
        var (rx, tx) = AppServices.Current.NetworkInfo.GetAdapterByteTotals(SelectedAdapter?.Id);
        var now = DateTime.UtcNow;

        if (_lastSampleUtc != DateTime.MinValue)
        {
            double dt = Math.Max(0.2, (now - _lastSampleUtc).TotalSeconds);
            double rxKbs = Math.Max(0, (rx - _lastRx) / dt / 1024.0);
            double txKbs = Math.Max(0, (tx - _lastTx) / dt / 1024.0);

            _rxHistory.Add(Math.Round(rxKbs, 1));
            _txHistory.Add(Math.Round(txKbs, 1));
            if (_rxHistory.Count > 60) _rxHistory.RemoveAt(0);
            if (_txHistory.Count > 60) _txHistory.RemoveAt(0);

            DownloadSeries = _rxHistory.ToArray();
            UploadSeries = _txHistory.ToArray();
            CurrentRxText = rxKbs >= 1024 ? $"{rxKbs / 1024.0:F2} MB/s" : $"{rxKbs:F1} KB/s";
            CurrentTxText = txKbs >= 1024 ? $"{txKbs / 1024.0:F2} MB/s" : $"{txKbs:F1} KB/s";
        }
        _lastRx = rx;
        _lastTx = tx;
        _lastSampleUtc = now;

        var wifi = AppServices.Current.NetworkInfo.GetCurrentWifiConnection();
        WifiSnapshot = wifi;
        if (wifi?.IsConnected == true)
        {
            _wifiRssiHistory.Add(wifi.RssiDbm);
            if (_wifiRssiHistory.Count > 60) _wifiRssiHistory.RemoveAt(0);
            WifiSeries = _wifiRssiHistory.ToArray();
            WifiSummaryText = $"{wifi.Ssid}  •  {wifi.RssiDbm} dBm ({wifi.SignalQuality}%)  •  Rx {wifi.RxRateMbps:F0} / Tx {wifi.TxRateMbps:F0} Mbps  •  {wifi.PhyType}";
        }
        else
        {
            WifiSummaryText = LocalizationService.Instance.Language == "pt-BR"
                ? "Wi-Fi desconectado ou indisponível"
                : "Wi-Fi disconnected or unavailable";
        }
    }
}
