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
        bool pt = LocalizationService.Instance.Language == "pt-BR";
        StatusText = pt ? "Ligando rádio Wi-Fi..." : "Enabling Wi-Fi radio...";

        try
        {
            var (ok, err) = await AppServices.Current.Wifi.EnableWifiRadioAsync();
            if (!ok)
            {
                WarningDetail = err ?? (pt
                    ? "Não foi possível ligar o Wi-Fi automaticamente. Abra as Configurações do Windows."
                    : "Could not enable Wi-Fi automatically. Please open Windows Settings.");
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
        bool pt = LocalizationService.Instance.Language == "pt-BR";
        StatusText = pt ? "Escaneando redes Wi-Fi..." : "Scanning Wi-Fi networks...";

        try
        {
            var report = await AppServices.Current.Wifi.ScanAsync(triggerRescan);
            ApplyDiagnosticBanner(report, pt);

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

    private void ApplyDiagnosticBanner(WifiScanReport report, bool pt)
    {
        HasWarningBanner = report.Status != WifiScanStatus.Ok;
        CanEnableWifiRadio = report.Status == WifiScanStatus.SoftwareRadioOff;
        ShowLocationSettingsButton = report.Status == WifiScanStatus.LocationPermissionDenied;

        switch (report.Status)
        {
            case WifiScanStatus.SoftwareRadioOff:
                WarningTitle = pt
                    ? $"Wi-Fi está desligado ({report.AdapterName})"
                    : $"Wi-Fi is turned OFF ({report.AdapterName})";
                WarningDetail = pt
                    ? "O rádio de software do adaptador Wi-Fi está desativado no Windows. Clique em 'Ligar Wi-Fi' para ativar e escanear."
                    : "Your Wi-Fi adapter's software radio is disabled in Windows. Click 'Enable Wi-Fi' to turn it on and scan.";
                break;

            case WifiScanStatus.HardwareRadioOff:
                WarningTitle = pt
                    ? $"Chave física do Wi-Fi desligada ({report.AdapterName})"
                    : $"Wi-Fi hardware switch is OFF ({report.AdapterName})";
                WarningDetail = pt
                    ? "Ative a tecla/chave física de Wi-Fi do computador e clique em Escanear."
                    : "Turn on your PC's physical Wi-Fi switch or Fn key, then click Scan.";
                break;

            case WifiScanStatus.LocationPermissionDenied:
                WarningTitle = pt
                    ? "Permissão de Localização do Windows necessária (Windows 11)"
                    : "Windows Location Permission Required (Windows 11)";
                WarningDetail = pt
                    ? "O Windows 11 exige permissão de Localização para apps desktop lerem redes Wi-Fi próximas (BSSID). Abra Config. Localização e ative 'Permitir que apps da área de trabalho acessem sua localização'."
                    : "Windows 11 requires Location Services for desktop apps to scan nearby Wi-Fi BSSIDs. Open Location Settings and enable 'Let desktop apps access your location'.";
                break;

            case WifiScanStatus.NoAdapter:
                WarningTitle = pt ? "Nenhum adaptador Wi-Fi encontrado" : "No Wi-Fi adapter found";
                WarningDetail = report.Message ?? string.Empty;
                break;

            case WifiScanStatus.ServiceUnavailable:
            case WifiScanStatus.Error:
                WarningTitle = pt ? "Erro ao acessar o serviço Wi-Fi (WLAN AutoConfig)" : "Error accessing Windows WLAN service";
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
