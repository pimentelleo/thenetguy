using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;

namespace TheNetGuy.App.ViewModels;

public sealed partial class SubnetScannerViewModel : ObservableObject, ITargetReceiver
{
    private CancellationTokenSource? _cts;

    public ObservableCollection<string> SubnetSuggestions { get; } = [];
    public ObservableCollection<DiscoveredHost> Hosts { get; } = [];

    [ObservableProperty] private string _targetRange = "192.168.1.0/24";
    [ObservableProperty] private int _concurrency = 64;
    [ObservableProperty] private int _timeoutMs = 800;
    [ObservableProperty] private bool _resolveHostnames = true;
    [ObservableProperty] private bool _probePorts;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private int _progressValue;
    [ObservableProperty] private int _progressMax = 254;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private DiscoveredHost? _selectedHost;

    public SubnetScannerViewModel()
    {
        foreach (var s in AppServices.Current.NetworkInfo.GetLocalSubnets())
            SubnetSuggestions.Add(s);
        if (SubnetSuggestions.Count > 0)
            TargetRange = SubnetSuggestions[0];
    }

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        TargetRange = target;
        if (autoStart) _ = StartScanAsync();
    }

    [RelayCommand]
    public async Task StartScanAsync()
    {
        if (IsScanning || string.IsNullOrWhiteSpace(TargetRange)) return;

        IsScanning = true;
        Hosts.Clear();
        ProgressValue = 0;
        StatusText = LocalizationService.Instance["Lbl_Scanning"];
        _cts = new CancellationTokenSource();

        try
        {
            var localSubnets = AppServices.Current.NetworkInfo.GetLocalSubnets();
            bool isLocal = localSubnets.Any(s => s.Equals(TargetRange.Trim(), StringComparison.OrdinalIgnoreCase));

            var progress = new Progress<(int Completed, int Total, DiscoveredHost? Found)>(p =>
            {
                ProgressMax = Math.Max(1, p.Total);
                ProgressValue = p.Completed;
                if (p.Found is not null) Hosts.Add(p.Found);
                StatusText = $"{p.Completed}/{p.Total} — {Hosts.Count} active host(s)";
            });

            var results = await AppServices.Current.LanScanner.ScanRangeAsync(
                TargetRange,
                isLocalLan: isLocal,
                probeQuickPorts: ProbePorts,
                resolveHostnames: ResolveHostnames,
                concurrency: Concurrency,
                timeoutMs: TimeoutMs,
                progress: progress,
                ct: _cts.Token);

            Hosts.Clear();
            foreach (var h in results) Hosts.Add(h);
            StatusText = $"{LocalizationService.Instance["Lbl_Done"]}: {Hosts.Count} active host(s)";
        }
        catch (OperationCanceledException)
        {
            StatusText = $"Stopped — {Hosts.Count} host(s)";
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
    private void PingSelected() { if (SelectedHost is not null) AppServices.Current.NavigateTo("Ping", SelectedHost.IpAddress, autoStart: true); }

    [RelayCommand]
    private void PortScanSelected() { if (SelectedHost is not null) AppServices.Current.NavigateTo("PortScanner", SelectedHost.IpAddress, autoStart: true); }

    [RelayCommand]
    private void TracerouteSelected() { if (SelectedHost is not null) AppServices.Current.NavigateTo("Traceroute", SelectedHost.IpAddress, autoStart: true); }

    [RelayCommand]
    private void MtrSelected() { if (SelectedHost is not null) AppServices.Current.NavigateTo("Mtr", SelectedHost.IpAddress, autoStart: true); }

    [RelayCommand]
    private void WhoisSelected() { if (SelectedHost is not null) AppServices.Current.NavigateTo("Whois", SelectedHost.IpAddress, autoStart: true); }

    [RelayCommand]
    private void Export() => AppServices.ExportWithDialog(Hosts, "subnet_scan", $"Subnet Scan {TargetRange}");
}
