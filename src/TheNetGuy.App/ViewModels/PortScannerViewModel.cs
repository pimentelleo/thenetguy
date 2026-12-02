using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class PortScannerViewModel : ObservableObject, ITargetReceiver
{
    private CancellationTokenSource? _cts;
    private readonly List<PortScanEntry> _allEntries = [];

    public ObservableCollection<PortScanEntry> DisplayedPorts { get; } = [];
    public IReadOnlyList<string> PresetNames { get; } = WellKnownPorts.Presets.Keys.ToList();

    [ObservableProperty] private string _target = "127.0.0.1";
    [ObservableProperty] private string _selectedPreset = "Common (Top 45)";
    [ObservableProperty] private string _portsSpec = WellKnownPorts.Presets["Common (Top 45)"];
    [ObservableProperty] private int _concurrency = 128;
    [ObservableProperty] private int _timeoutMs = 900;
    [ObservableProperty] private bool _grabBanner = true;
    [ObservableProperty] private bool _showOpenOnly = true;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private int _progressValue;
    [ObservableProperty] private int _progressMax = 100;
    [ObservableProperty] private int _openCount;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private PortScanEntry? _selectedEntry;

    partial void OnSelectedPresetChanged(string value)
    {
        if (WellKnownPorts.Presets.TryGetValue(value, out var spec))
            PortsSpec = spec;
    }

    partial void OnShowOpenOnlyChanged(bool value) => RefreshDisplayed();

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        StopScan();
        Target = target;
        if (autoStart) _ = StartScanAsync();
    }

    [RelayCommand]
    public async Task StartScanAsync()
    {
        if (IsScanning || string.IsNullOrWhiteSpace(Target)) return;

        var ports = WellKnownPorts.ParsePortSpecification(PortsSpec);
        if (ports.Count == 0)
        {
            StatusText = "No valid ports specified.";
            return;
        }

        IsScanning = true;
        _allEntries.Clear();
        DisplayedPorts.Clear();
        OpenCount = 0;
        ProgressValue = 0;
        ProgressMax = ports.Count;
        StatusText = $"{LocalizationService.Instance["Lbl_Scanning"]} ({ports.Count} ports)...";
        AppServices.Current.AddRecentTarget(Target);
        _cts = new CancellationTokenSource();

        try
        {
            var progress = new Progress<(int Completed, int Total, PortScanEntry Entry)>(p =>
            {
                ProgressValue = p.Completed;
                _allEntries.Add(p.Entry);
                if (p.Entry.IsOpen)
                {
                    OpenCount++;
                    DisplayedPorts.Add(p.Entry);
                }
                else if (!ShowOpenOnly)
                {
                    DisplayedPorts.Add(p.Entry);
                }
                StatusText = $"{p.Completed}/{p.Total} — {OpenCount} open";
            });

            var results = await AppServices.Current.PortScanner.ScanPortsAsync(
                Target, ports, Concurrency, TimeoutMs, GrabBanner, progress, _cts.Token);

            _allEntries.Clear();
            _allEntries.AddRange(results);
            OpenCount = results.Count(r => r.IsOpen);
            RefreshDisplayed();
            StatusText = $"{LocalizationService.Instance["Lbl_Done"]}: {OpenCount} open / {results.Count} scanned";
        }
        catch (OperationCanceledException)
        {
            StatusText = $"Stopped — {OpenCount} open";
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
    public void StopScan() => _cts?.Cancel();

    [RelayCommand]
    private void OpenSelectedWeb()
    {
        if (SelectedEntry is null) return;
        var scheme = SelectedEntry.Port is 443 or 8443 or 9443 or 4443 ? "https" : "http";
        AppServices.OpenUrlInBrowser($"{scheme}://{PingService.ExtractHost(Target)}:{SelectedEntry.Port}");
    }

    [RelayCommand]
    private void Export() => AppServices.ExportWithDialog(DisplayedPorts, "port_scan", $"Port Scan {Target}");

    private void RefreshDisplayed()
    {
        DisplayedPorts.Clear();
        foreach (var e in _allEntries.OrderBy(x => x.Port))
        {
            if (ShowOpenOnly && !e.IsOpen) continue;
            DisplayedPorts.Add(e);
        }
    }
}
