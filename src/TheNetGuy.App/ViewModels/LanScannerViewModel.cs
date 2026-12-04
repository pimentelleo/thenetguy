using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;

namespace TheNetGuy.App.ViewModels;

public sealed partial class LanScannerViewModel : ObservableObject, ITargetReceiver
{
    private CancellationTokenSource? _cts;
    private readonly List<DiscoveredHost> _allHosts = [];

    public ObservableCollection<string> DetectedSubnets { get; } = [];
    public ObservableCollection<DiscoveredHost> FilteredHosts { get; } = [];
    public IReadOnlyList<string> DeviceTypes { get; } =
        ["Generic", "Router", "PC", "Server", "Phone", "Printer", "TV", "NAS", "IoT", "Camera"];

    [ObservableProperty] private string _targetSubnet = string.Empty;
    [ObservableProperty] private string _searchFilter = string.Empty;
    [ObservableProperty] private bool _probeQuickPorts = true;
    [ObservableProperty] private bool _resolveHostnames = true;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private int _progressValue;
    [ObservableProperty] private int _progressMax = 254;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private DiscoveredHost? _selectedHost;

    // Editable profile fields for SelectedHost
    [ObservableProperty] private string _editCustomName = string.Empty;
    [ObservableProperty] private string _editDeviceType = "Generic";
    [ObservableProperty] private string _editNotes = string.Empty;
    [ObservableProperty] private bool _editIsFavorite;

    public LanScannerViewModel()
    {
        RefreshLocalSubnets();
    }

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        TargetSubnet = target;
        if (autoStart) _ = StartScanAsync();
    }

    partial void OnSearchFilterChanged(string value) => ApplyFilter();

    partial void OnSelectedHostChanged(DiscoveredHost? value)
    {
        if (value is null) return;
        EditCustomName = value.CustomName;
        EditDeviceType = string.IsNullOrWhiteSpace(value.DeviceType) ? "Generic" : value.DeviceType;
        EditNotes = value.Notes;
        EditIsFavorite = value.IsFavorite;
    }

    [RelayCommand]
    public void RefreshLocalSubnets()
    {
        var saved = TargetSubnet;
        DetectedSubnets.Clear();
        foreach (var cidr in AppServices.Current.NetworkInfo.GetLocalSubnets())
            DetectedSubnets.Add(cidr);

        TargetSubnet = !string.IsNullOrWhiteSpace(saved)
            ? saved
            : (DetectedSubnets.FirstOrDefault() ?? "192.168.1.0/24");
    }

    [RelayCommand]
    public async Task StartScanAsync()
    {
        if (IsScanning || string.IsNullOrWhiteSpace(TargetSubnet)) return;

        IsScanning = true;
        _allHosts.Clear();
        FilteredHosts.Clear();
        ProgressValue = 0;
        StatusText = LocalizationService.Instance["Lbl_Scanning"];
        _cts = new CancellationTokenSource();

        try
        {
            var progress = new Progress<(int Completed, int Total, DiscoveredHost? Found)>(p =>
            {
                ProgressMax = Math.Max(1, p.Total);
                ProgressValue = p.Completed;
                if (p.Found is not null)
                {
                    _allHosts.Add(p.Found);
                    ApplyFilter();
                }
                StatusText = $"{p.Completed}/{p.Total} — {_allHosts.Count} devices";
            });

            var results = await AppServices.Current.LanScanner.ScanRangeAsync(
                TargetSubnet,
                isLocalLan: true,
                probeQuickPorts: ProbeQuickPorts,
                resolveHostnames: ResolveHostnames,
                concurrency: 64,
                timeoutMs: 750,
                progress: progress,
                ct: _cts.Token);

            _allHosts.Clear();
            _allHosts.AddRange(results);
            ApplyFilter();
            StatusText = $"{LocalizationService.Instance["Lbl_Done"]}: {_allHosts.Count} devices";
        }
        catch (OperationCanceledException)
        {
            StatusText = $"Stopped — {_allHosts.Count} devices";
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
        finally
        {
            IsScanning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void StopScan() => _cts?.Cancel();

    [RelayCommand]
    private void SaveSelectedProfile()
    {
        if (SelectedHost is null || string.IsNullOrWhiteSpace(SelectedHost.MacAddress)) return;
        SelectedHost.CustomName = EditCustomName.Trim();
        SelectedHost.DeviceType = EditDeviceType;
        SelectedHost.Notes = EditNotes.Trim();
        SelectedHost.IsFavorite = EditIsFavorite;
        AppServices.Current.LanScanner.SaveDeviceProfile(SelectedHost);
        ApplyFilter();
    }

    [RelayCommand]
    private void SendToPing() { if (SelectedHost is not null) AppServices.Current.NavigateTo("Ping", SelectedHost.IpAddress, autoStart: true); }

    [RelayCommand]
    private void SendToPortScan() { if (SelectedHost is not null) AppServices.Current.NavigateTo("PortScanner", SelectedHost.IpAddress, autoStart: true); }

    [RelayCommand]
    private void SendToTraceroute() { if (SelectedHost is not null) AppServices.Current.NavigateTo("Traceroute", SelectedHost.IpAddress, autoStart: true); }

    [RelayCommand]
    private void SendToMtr() { if (SelectedHost is not null) AppServices.Current.NavigateTo("Mtr", SelectedHost.IpAddress, autoStart: true); }

    [RelayCommand]
    private void SendToLanSpeedTest() { if (SelectedHost is not null) AppServices.Current.NavigateTo("SpeedTest", SelectedHost.IpAddress, autoStart: false); }

    [RelayCommand]
    private void SendToWol()
    {
        if (SelectedHost is not null && !string.IsNullOrWhiteSpace(SelectedHost.MacAddress))
            AppServices.Current.NavigateTo("Wol", SelectedHost.MacAddress, SelectedHost.DisplayName);
    }

    [RelayCommand]
    private void SendToWatcher()
    {
        if (SelectedHost is not null)
            AppServices.Current.NavigateTo("Watcher", SelectedHost.IpAddress, SelectedHost.DisplayName);
    }

    [RelayCommand]
    private void OpenWeb()
    {
        if (SelectedHost is null) return;
        var scheme = SelectedHost.OpenQuickPorts.Contains(443) ? "https" : "http";
        AppServices.OpenUrlInBrowser($"{scheme}://{SelectedHost.IpAddress}");
    }

    [RelayCommand]
    private void CopyIp() { if (SelectedHost is not null) Clipboard.SetText(SelectedHost.IpAddress); }

    [RelayCommand]
    private void CopyMac() { if (SelectedHost is not null && !string.IsNullOrEmpty(SelectedHost.MacAddress)) Clipboard.SetText(SelectedHost.MacAddress); }

    [RelayCommand]
    private void Export() => AppServices.ExportWithDialog(_allHosts, "lan_scan", "TheNetGuy LAN Scan");

    private void ApplyFilter()
    {
        var q = SearchFilter?.Trim() ?? string.Empty;
        var sorted = _allHosts
            .OrderByDescending(h => h.IsGateway)
            .ThenByDescending(h => h.IsFavorite)
            .ThenBy(h => h.IpSortKey);

        FilteredHosts.Clear();
        foreach (var h in sorted)
        {
            if (!string.IsNullOrEmpty(q) &&
                !h.IpAddress.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !h.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !h.MacAddress.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !h.Vendor.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredHosts.Add(h);
        }
    }
}
