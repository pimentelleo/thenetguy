using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class IperfViewModel : ObservableObject, ITargetReceiver
{
    private CancellationTokenSource? _cts;
    private readonly List<double> _mbpsHistory = [];
    private readonly StringBuilder _logBuilder = new();

    public ObservableCollection<IperfIntervalResult> Intervals { get; } = [];
    public IReadOnlyList<string> Protocols { get; } = ["TCP", "UDP"];

    [ObservableProperty] private bool _isServerMode;
    [ObservableProperty] private string _host = "127.0.0.1";
    [ObservableProperty] private int _port = 5201;
    [ObservableProperty] private int _durationSeconds = 10;
    [ObservableProperty] private int _parallelStreams = 4;
    [ObservableProperty] private string _selectedProtocol = "TCP";
    [ObservableProperty] private bool _reverseMode;
    [ObservableProperty] private int _udpTargetMbps = 50;
    [ObservableProperty] private bool _preferExternalIperf3 = true;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _engineBadge = string.Empty;
    [ObservableProperty] private string _avgMbpsText = "—";
    [ObservableProperty] private string _peakMbpsText = "—";
    [ObservableProperty] private string _totalTransferText = "—";
    [ObservableProperty] private string _consoleLog = string.Empty;
    [ObservableProperty] private IReadOnlyList<double> _chartMbps = [];

    public bool IsUdp => SelectedProtocol == "UDP";

    public IperfViewModel()
    {
        RefreshEngineBadge();
    }

    partial void OnSelectedProtocolChanged(string value) => OnPropertyChanged(nameof(IsUdp));
    partial void OnPreferExternalIperf3Changed(bool value) => RefreshEngineBadge();

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        Host = target;
        IsServerMode = false;
    }

    public void RefreshEngineBadge()
    {
        var ext = IperfService.FindExternalIperf3(AppServices.Current.Settings.CustomIperf3Path);
        EngineBadge = ext is not null && PreferExternalIperf3
            ? $"Engine: iperf3 ({ext})"
            : "Engine: Built-in Native TCP/UDP Engine (install iperf3.exe in Settings for public iPerf3 servers)";
    }

    [RelayCommand]
    public async Task StartAsync()
    {
        if (IsRunning) return;
        RefreshEngineBadge();

        IsRunning = true;
        Intervals.Clear();
        _mbpsHistory.Clear();
        _logBuilder.Clear();
        ChartMbps = [];
        AvgMbpsText = PeakMbpsText = TotalTransferText = "—";
        ConsoleLog = string.Empty;
        _cts = new CancellationTokenSource();

        var cfg = new IperfConfig
        {
            IsServerMode = IsServerMode,
            Host = Host.Trim(),
            Port = Math.Clamp(Port, 1, 65535),
            DurationSeconds = Math.Clamp(DurationSeconds, 1, 300),
            ParallelStreams = Math.Clamp(ParallelStreams, 1, 16),
            UseUdp = SelectedProtocol == "UDP",
            ReverseMode = ReverseMode,
            UdpTargetMbps = Math.Clamp(UdpTargetMbps, 1, 2000),
            PreferExternalIperf3 = PreferExternalIperf3
        };

        try
        {
            await AppServices.Current.Iperf.RunAsync(
                cfg,
                AppServices.Current.Settings.CustomIperf3Path,
                onInterval: rec => Application.Current.Dispatcher.BeginInvoke(() =>
                {
                    Intervals.Add(rec);
                    _mbpsHistory.Add(rec.Mbps);
                    if (_mbpsHistory.Count > 120) _mbpsHistory.RemoveAt(0);
                    ChartMbps = _mbpsHistory.ToArray();
                    AvgMbpsText = $"{Intervals.Average(i => i.Mbps):F2} Mbps";
                    PeakMbpsText = $"{Intervals.Max(i => i.Mbps):F2} Mbps";
                    TotalTransferText = IperfIntervalResult.FormatBytes(Intervals.Sum(i => i.BytesTransferred));
                }),
                onLog: line => Application.Current.Dispatcher.BeginInvoke(() =>
                {
                    _logBuilder.AppendLine(line);
                    ConsoleLog = _logBuilder.ToString();
                }),
                ct: _cts.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logBuilder.AppendLine($"ERROR: {ex.Message}");
            ConsoleLog = _logBuilder.ToString();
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
    private void Export() => AppServices.ExportWithDialog(Intervals, "iperf_results", $"iPerf {Host}");
}
