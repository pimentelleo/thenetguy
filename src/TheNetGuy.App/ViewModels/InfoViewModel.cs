using System.Collections.ObjectModel;
using System.Net.Sockets;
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
    private PublicIpInfo _publicIpv4 = new();
    private PublicIpInfo _publicIpv6 = new();

    public ObservableCollection<NetworkAdapterInfo> Adapters { get; } = [];

    [ObservableProperty] private NetworkAdapterInfo? _selectedAdapter;
    [ObservableProperty] private bool _isIPv6Mode;
    [ObservableProperty] private PublicIpInfo _publicIp = new();
    [ObservableProperty] private WifiConnectionSnapshot? _wifiSnapshot;
    [ObservableProperty] private bool _isLoadingPublicIp;

    [ObservableProperty] private string _primaryIpLabel = "IPv4 / CIDR";
    [ObservableProperty] private string _primaryIpDisplay = "—";
    [ObservableProperty] private string _maskOrLinkLocalLabel = "Subnet Mask";
    [ObservableProperty] private string _maskOrLinkLocalDisplay = "—";
    [ObservableProperty] private string _gatewayDisplay = "—";
    [ObservableProperty] private string _dnsDisplay = "—";
    [ObservableProperty] private string _dhcpDisplay = "—";
    [ObservableProperty] private string _otherStackLabel = "IPv6";
    [ObservableProperty] private string _otherStackDisplay = "—";
    [ObservableProperty] private string _activeMtuDisplay = "—";

    [ObservableProperty] private string _currentRxText = "0 KB/s";
    [ObservableProperty] private string _currentTxText = "0 KB/s";
    [ObservableProperty] private string _wifiSummaryText = "—";
    [ObservableProperty] private IReadOnlyList<double> _downloadSeries = [];
    [ObservableProperty] private IReadOnlyList<double> _uploadSeries = [];
    [ObservableProperty] private IReadOnlyList<double> _wifiSeries = [];

    public bool IsIPv4Mode => !IsIPv6Mode;
    public string ActiveIpVersionBadge => IsIPv6Mode ? "IPv6" : "IPv4";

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

    partial void OnIsIPv6ModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsIPv4Mode));
        OnPropertyChanged(nameof(ActiveIpVersionBadge));
        UpdateAdapterDerivedFields(SelectedAdapter);
        PublicIp = value ? _publicIpv6 : _publicIpv4;
    }

    [RelayCommand]
    private void SetIPv4Mode() => IsIPv6Mode = false;

    [RelayCommand]
    private void SetIPv6Mode() => IsIPv6Mode = true;

    private void UpdateAdapterDerivedFields(NetworkAdapterInfo? a)
    {
        if (a is null)
        {
            PrimaryIpDisplay = MaskOrLinkLocalDisplay = GatewayDisplay = DnsDisplay = DhcpDisplay = OtherStackDisplay = ActiveMtuDisplay = "—";
            return;
        }

        if (IsIPv6Mode)
        {
            PrimaryIpLabel = "IPv6 / Prefix";
            PrimaryIpDisplay = a.PrimaryIPv6 == "—"
                ? "—"
                : (a.PrimaryIPv6PrefixLength > 0 ? $"{a.PrimaryIPv6}  (/{a.PrimaryIPv6PrefixLength})" : a.PrimaryIPv6);
            MaskOrLinkLocalLabel = "Link-Local";
            MaskOrLinkLocalDisplay = a.LinkLocalIPv6;
            GatewayDisplay = a.PrimaryIPv6Gateway;
            DnsDisplay = a.IPv6DnsServers.Count > 0 ? string.Join(", ", a.IPv6DnsServers) : "—";
            OtherStackLabel = "IPv4";
            OtherStackDisplay = a.PrimaryIPv4 == "—"
                ? "—"
                : (string.IsNullOrEmpty(a.PrimaryCidr) ? a.PrimaryIPv4 : $"{a.PrimaryIPv4}  ({a.PrimaryCidr})");
            ActiveMtuDisplay = a.IPv6Mtu > 0 ? a.IPv6Mtu.ToString() : "—";
        }
        else
        {
            PrimaryIpLabel = "IPv4 / CIDR";
            PrimaryIpDisplay = a.PrimaryIPv4 == "—"
                ? "—"
                : (string.IsNullOrEmpty(a.PrimaryCidr) ? a.PrimaryIPv4 : $"{a.PrimaryIPv4}  ({a.PrimaryCidr})");
            MaskOrLinkLocalLabel = "Subnet Mask";
            MaskOrLinkLocalDisplay = a.PrimarySubnetMask;
            GatewayDisplay = a.PrimaryIPv4Gateway;
            DnsDisplay = a.IPv4DnsServers.Count > 0 ? string.Join(", ", a.IPv4DnsServers) : "—";
            OtherStackLabel = "IPv6";
            OtherStackDisplay = a.IPv6Addresses.Count > 0 ? string.Join(", ", a.IPv6Addresses.Take(2)) : "—";
            ActiveMtuDisplay = a.Mtu > 0 ? a.Mtu.ToString() : "—";
        }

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
            var v4Task = AppServices.Current.NetworkInfo.GetPublicIpInfoAsync(AddressFamily.InterNetwork);
            var v6Task = AppServices.Current.NetworkInfo.GetPublicIpInfoAsync(AddressFamily.InterNetworkV6);
            await Task.WhenAll(v4Task, v6Task);

            _publicIpv4 = await v4Task;
            _publicIpv6 = await v6Task;
            PublicIp = IsIPv6Mode ? _publicIpv6 : _publicIpv4;
        }
        finally
        {
            IsLoadingPublicIp = false;
        }
    }

    [RelayCommand]
    private void CopyPublicIp()
    {
        if (PublicIp.IsSuccess && !string.IsNullOrWhiteSpace(PublicIp.Ip) && PublicIp.Ip != "—")
            Clipboard.SetText(PublicIp.Ip);
    }

    [RelayCommand]
    private void CopyLocalIp()
    {
        if (SelectedAdapter is null) return;
        var ip = IsIPv6Mode ? SelectedAdapter.PrimaryIPv6 : SelectedAdapter.PrimaryIPv4;
        if (!string.IsNullOrWhiteSpace(ip) && ip != "—")
            Clipboard.SetText(ip);
    }

    [RelayCommand]
    private void PingGateway()
    {
        if (SelectedAdapter is null) return;
        var gw = IsIPv6Mode ? SelectedAdapter.PrimaryIPv6Gateway : SelectedAdapter.PrimaryIPv4Gateway;
        if (!string.IsNullOrWhiteSpace(gw) && gw != "—")
            AppServices.Current.NavigateTo("Ping", gw, autoStart: true);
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
