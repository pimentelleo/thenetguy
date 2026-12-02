using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class GeoPingViewModel : ObservableObject, ITargetReceiver
{
    private CancellationTokenSource? _cts;

    public ObservableCollection<GeoPingProbeResult> Results { get; } = [];
    public IReadOnlyList<string> Presets { get; } = GeoPingService.LocationPresets.Keys.ToList();

    [ObservableProperty] private string _target = "cloudflare.com";
    [ObservableProperty] private string _selectedPreset = "Global (12 Regions)";
    [ObservableProperty] private string _customLocations = string.Empty;
    [ObservableProperty] private int _packets = 3;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string _reachableSummary = "—";
    [ObservableProperty] private string _fastestSummary = "—";
    [ObservableProperty] private string _slowestSummary = "—";
    [ObservableProperty] private string _globalAvgSummary = "—";

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        Target = target;
        if (autoStart) _ = RunGeoPingAsync();
    }

    [RelayCommand]
    public async Task RunGeoPingAsync()
    {
        if (IsRunning || string.IsNullOrWhiteSpace(Target)) return;

        IsRunning = true;
        Results.Clear();
        StatusText = LocalizationService.Instance["Lbl_Running"];
        ReachableSummary = FastestSummary = SlowestSummary = GlobalAvgSummary = "—";
        _cts = new CancellationTokenSource();
        AppServices.Current.AddRecentTarget(Target);

        try
        {
            var (results, error) = await AppServices.Current.GeoPing.RunGeoPingAsync(
                Target, SelectedPreset, CustomLocations, Packets, _cts.Token);

            if (!string.IsNullOrWhiteSpace(error))
            {
                StatusText = error;
                return;
            }

            foreach (var r in results) Results.Add(r);

            var ok = results.Where(r => r.IsSuccess && r.AvgMs.HasValue).ToList();
            ReachableSummary = $"{ok.Count} / {results.Count}";
            if (ok.Count > 0)
            {
                var fast = ok.OrderBy(r => r.AvgMs).First();
                var slow = ok.OrderByDescending(r => r.AvgMs).First();
                FastestSummary = $"{fast.City}, {fast.Country} ({fast.AvgMs:F1} ms)";
                SlowestSummary = $"{slow.City}, {slow.Country} ({slow.AvgMs:F1} ms)";
                GlobalAvgSummary = $"{ok.Average(r => r.AvgMs!.Value):F1} ms";
            }

            StatusText = $"{LocalizationService.Instance["Lbl_Done"]} ({results.Count} probes)";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Cancelled";
        }
        finally
        {
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void Stop() => _cts?.Cancel();

    [RelayCommand]
    private void Export() => AppServices.ExportWithDialog(Results, "geoping", $"GeoPing {Target}");
}
