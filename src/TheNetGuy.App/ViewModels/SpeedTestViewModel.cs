using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;

namespace TheNetGuy.App.ViewModels;

public sealed partial class SpeedTestViewModel : ObservableObject
{
    private CancellationTokenSource? _cts;
    private readonly List<double> _dlSamples = [];
    private readonly List<double> _ulSamples = [];

    public ObservableCollection<SpeedTestResult> History { get; } = [];

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private double _gaugeMbps;
    [ObservableProperty] private string _phaseLabel = "READY";
    [ObservableProperty] private Color _gaugeAccentColor = Color.FromRgb(14, 165, 233);
    [ObservableProperty] private string _pingText = "—";
    [ObservableProperty] private string _jitterText = "—";
    [ObservableProperty] private string _downloadText = "—";
    [ObservableProperty] private string _uploadText = "—";
    [ObservableProperty] private string _serverSummary = "Cloudflare Global Edge";
    [ObservableProperty] private IReadOnlyList<double> _downloadCurve = [];
    [ObservableProperty] private IReadOnlyList<double> _uploadCurve = [];

    public SpeedTestViewModel()
    {
        ReloadHistory();
    }

    private void ReloadHistory()
    {
        History.Clear();
        foreach (var h in AppServices.Current.SpeedTest.GetHistory())
            History.Add(h);
    }

    [RelayCommand]
    public async Task StartAsync()
    {
        if (IsRunning) return;
        IsRunning = true;
        _dlSamples.Clear();
        _ulSamples.Clear();
        DownloadCurve = [];
        UploadCurve = [];
        GaugeMbps = 0;
        PingText = JitterText = DownloadText = UploadText = "—";
        PhaseLabel = "PING";
        GaugeAccentColor = Color.FromRgb(245, 158, 11);
        _cts = new CancellationTokenSource();

        try
        {
            var result = await AppServices.Current.SpeedTest.RunSpeedTestAsync(
                parallelStreams: 4,
                phaseDurationSeconds: 8,
                onLiveSample: (phase, val) => Application.Current.Dispatcher.BeginInvoke(() =>
                {
                    PhaseLabel = phase.ToUpperInvariant();
                    if (phase == "Ping")
                    {
                        GaugeAccentColor = Color.FromRgb(245, 158, 11);
                        if (val > 0) PingText = $"{val:F1} ms";
                    }
                    else if (phase == "Download")
                    {
                        GaugeAccentColor = Color.FromRgb(14, 165, 233);
                        GaugeMbps = val;
                        DownloadText = $"{val:F1} Mbps";
                        _dlSamples.Add(val);
                        DownloadCurve = _dlSamples.ToArray();
                    }
                    else if (phase == "Upload")
                    {
                        GaugeAccentColor = Color.FromRgb(168, 85, 247);
                        GaugeMbps = val;
                        UploadText = $"{val:F1} Mbps";
                        _ulSamples.Add(val);
                        UploadCurve = _ulSamples.ToArray();
                    }
                }),
                ct: _cts.Token);

            PingText = $"{result.PingMs:F1} ms";
            JitterText = $"{result.JitterMs:F1} ms";
            DownloadText = $"{result.DownloadMbps:F2} Mbps";
            UploadText = $"{result.UploadMbps:F2} Mbps";
            GaugeMbps = result.DownloadMbps;
            GaugeAccentColor = Color.FromRgb(34, 197, 94);
            PhaseLabel = "COMPLETE";
            ServerSummary = $"{result.ServerName}  •  {result.Isp} ({result.PublicIp})";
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
}
