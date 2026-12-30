using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class WifiScannerViewModel : ObservableObject
{
    private readonly DispatcherTimer _autoTimer;
    private readonly Dictionary<string, List<double>> _signalHistoryByBssid = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<WifiAccessPoint> AccessPoints { get; } = [];
    public IReadOnlyList<string> Bands { get; } = ["2.4 GHz", "5 GHz", "6 GHz"];

    [ObservableProperty] private string _selectedBand = "2.4 GHz";
    [ObservableProperty] private bool _autoRefresh = true;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string _recommendedChannelText = "—";
    [ObservableProperty] private WifiAccessPoint? _selectedAp;
    [ObservableProperty] private IReadOnlyList<WifiAccessPoint> _chartAccessPoints = [];
    [ObservableProperty] private IReadOnlyList<double> _selectedApSignalHistory = [];
    [ObservableProperty] private string _trackedApLabel = "RSSI";

    [ObservableProperty] private bool _hasWarningBanner;
    [ObservableProperty] private string _warningTitle = string.Empty;
    [ObservableProperty] private string _warningDetail = string.Empty;
    [ObservableProperty] private bool _canEnableWifiRadio;
    [ObservableProperty] private bool _showLocationSettingsButton;

    public WifiScannerViewModel()
    {
        _autoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _autoTimer.Tick += async (_, _) =>
        {
            if (AutoRefresh && !IsScanning && !HasWarningBanner)
                await ScanAsync(triggerRescan: false);
        };
        _autoTimer.Start();
        _ = ScanAsync(triggerRescan: true);
    }

    partial void OnSelectedBandChanged(string value) => UpdateRecommendations();

    partial void OnSelectedApChanged(WifiAccessPoint? value) => UpdateTrackedSignalChart();

    [RelayCommand]
    public async Task RescanAsync() => await ScanAsync(triggerRescan: true);

    [RelayCommand]
    public async Task EnableWifiRadioAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        var loc = LocalizationService.Instance;
        StatusText = loc["Msg_WifiEnablingRadio"];

        try
        {
            var (ok, err) = await AppServices.Current.Wifi.EnableWifiRadioAsync();
            if (!ok)
            {
                WarningDetail = err ?? loc["Msg_WifiEnableFailed"];
                return;
            }

            // Wait briefly for WLAN driver to power up radio before active scan
            await Task.Delay(2200);
        }
        finally
        {
            IsScanning = false;
        }

        await ScanAsync(triggerRescan: true);
    }

    [RelayCommand]
    private void OpenWifiSettings() => OpenWindowsUri("ms-settings:network-wifi");

    [RelayCommand]
    private void OpenLocationSettings() => OpenWindowsUri("ms-settings:privacy-location");

    private static void OpenWindowsUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true });
        }
        catch { }
    }

    private async Task ScanAsync(bool triggerRescan)
    {
        if (IsScanning) return;
        IsScanning = true;
        StatusText = LocalizationService.Instance["Msg_WifiScanning"];

        try
        {
            var report = await AppServices.Current.Wifi.ScanAsync(triggerRescan);
            ApplyDiagnosticBanner(report);

            var aps = report.AccessPoints;
            var prevBssid = SelectedAp?.Bssid;
            AccessPoints.Clear();
            foreach (var ap in aps)
            {
                AccessPoints.Add(ap);
                if (!_signalHistoryByBssid.TryGetValue(ap.Bssid, out var hist))
                {
                    hist = [];
                    _signalHistoryByBssid[ap.Bssid] = hist;
                }
                hist.Add(ap.RssiDbm);
                if (hist.Count > 50) hist.RemoveAt(0);
            }

            ChartAccessPoints = aps.ToArray();
            SelectedAp = AccessPoints.FirstOrDefault(a => a.Bssid == prevBssid)
                         ?? AccessPoints.FirstOrDefault(a => a.IsConnected)
                         ?? AccessPoints.FirstOrDefault();

            UpdateRecommendations();
            UpdateTrackedSignalChart();

            if (!HasWarningBanner)
            {
                var adapterPart = string.IsNullOrWhiteSpace(report.AdapterName) ? "" : $"{report.AdapterName}  •  ";
                StatusText = $"{adapterPart}{aps.Count} AP(s)  •  {DateTime.Now:HH:mm:ss}";
            }
            else
            {
                StatusText = WarningTitle;
            }
        }
        finally
        {
            IsScanning = false;
        }
    }

    private void ApplyDiagnosticBanner(WifiScanReport report)
    {
        var loc = LocalizationService.Instance;
        HasWarningBanner = report.Status != WifiScanStatus.Ok;
        CanEnableWifiRadio = report.Status == WifiScanStatus.SoftwareRadioOff;
        ShowLocationSettingsButton = report.Status == WifiScanStatus.LocationPermissionDenied;

        switch (report.Status)
        {
            case WifiScanStatus.SoftwareRadioOff:
                WarningTitle = loc.Format("Msg_WifiSwOffTitle", report.AdapterName);
                WarningDetail = loc["Msg_WifiSwOffDetail"];
                break;

            case WifiScanStatus.HardwareRadioOff:
                WarningTitle = loc.Format("Msg_WifiHwOffTitle", report.AdapterName);
                WarningDetail = loc["Msg_WifiHwOffDetail"];
                break;

            case WifiScanStatus.LocationPermissionDenied:
                WarningTitle = loc["Msg_WifiLocTitle"];
                WarningDetail = loc["Msg_WifiLocDetail"];
                break;

            case WifiScanStatus.NoAdapter:
                WarningTitle = loc["Msg_WifiNoAdapter"];
                WarningDetail = report.Message ?? string.Empty;
                break;

            case WifiScanStatus.ServiceUnavailable:
            case WifiScanStatus.Error:
                WarningTitle = loc["Msg_WifiServiceError"];
                WarningDetail = report.Message ?? string.Empty;
                break;

            default:
                WarningTitle = WarningDetail = string.Empty;
                break;
        }
    }

    private void UpdateRecommendations()
    {
        if (AccessPoints.Count == 0)
        {
            RecommendedChannelText = "—";
            return;
        }

        int best24 = WifiScannerService.RecommendBestChannel(AccessPoints, "2.4 GHz");
        int best5 = WifiScannerService.RecommendBestChannel(AccessPoints, "5 GHz");
        bool has6 = AccessPoints.Any(a => a.Band == "6 GHz");
        if (has6)
        {
            int best6 = WifiScannerService.RecommendBestChannel(AccessPoints, "6 GHz");
            RecommendedChannelText = $"2.4 GHz → Ch {best24}  |  5 GHz → Ch {best5}  |  6 GHz → Ch {best6}";
        }
        else
        {
            RecommendedChannelText = $"2.4 GHz → Ch {best24}   |   5 GHz → Ch {best5}";
        }
    }

    private void UpdateTrackedSignalChart()
    {
        var target = SelectedAp ?? AccessPoints.FirstOrDefault(a => a.IsConnected) ?? AccessPoints.FirstOrDefault();
        if (target is null)
        {
            SelectedApSignalHistory = [];
            TrackedApLabel = "RSSI";
            return;
        }

        TrackedApLabel = $"{target.DisplaySsid} (Ch {target.Channel})";
        SelectedApSignalHistory = _signalHistoryByBssid.TryGetValue(target.Bssid, out var hist)
            ? hist.ToArray()
            : [target.RssiDbm];
    }

    [RelayCommand]
    private void Export() => AppServices.ExportWithDialog(AccessPoints, "wifi_scan", "TheNetGuy Wi-Fi Scan");
}
