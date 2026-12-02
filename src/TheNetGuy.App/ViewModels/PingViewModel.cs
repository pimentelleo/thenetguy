using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class PingViewModel : ObservableObject, ITargetReceiver
{
    private CancellationTokenSource? _cts;
    private readonly List<double> _rttHistory = [];
    private readonly List<double> _validRtts = [];

    public ObservableCollection<PingReplyEntry> Replies { get; } = [];
    public ObservableCollection<string> TargetSuggestions { get; } = [];
    public IReadOnlyList<string> Modes { get; } = ["ICMP", "TCP", "HTTP"];

    [ObservableProperty] private string _target = "8.8.8.8";
    [ObservableProperty] private string _selectedMode = "ICMP";
    [ObservableProperty] private int _tcpPort = 443;
    [ObservableProperty] private int _count = 0; // 0 = continuous
    [ObservableProperty] private int _intervalMs = 1000;
    [ObservableProperty] private int _timeoutMs = 3000;
    [ObservableProperty] private int _packetSize = 32;
    [ObservableProperty] private int _ttl = 128;
    [ObservableProperty] private bool _dontFragment;
    [ObservableProperty] private bool _httpUseGet;
    [ObservableProperty] private bool _isRunning;

    [ObservableProperty] private int _sentCount;
    [ObservableProperty] private int _receivedCount;
    [ObservableProperty] private string _lossText = "0%";
    [ObservableProperty] private string _minText = "—";
    [ObservableProperty] private string _avgText = "—";
    [ObservableProperty] private string _maxText = "—";
    [ObservableProperty] private string _jitterText = "—";
    [ObservableProperty] private IReadOnlyList<double> _chartValues = [];

    public bool IsTcpMode => SelectedMode == "TCP";
    public bool IsIcmpMode => SelectedMode == "ICMP";
    public bool IsHttpMode => SelectedMode == "HTTP";

    public PingViewModel()
    {
        RefreshSuggestions();
    }

    partial void OnSelectedModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsTcpMode));
        OnPropertyChanged(nameof(IsIcmpMode));
        OnPropertyChanged(nameof(IsHttpMode));
    }

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        Stop();
        Target = target;
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            SelectedMode = "HTTP";
        else
            SelectedMode = "ICMP";

        if (autoStart) _ = StartAsync();
    }

    private void RefreshSuggestions()
    {
        TargetSuggestions.Clear();
        foreach (var t in AppServices.Current.Settings.RecentTargets)
            TargetSuggestions.Add(t);
    }

    [RelayCommand]
    public async Task StartAsync()
    {
        if (IsRunning || string.IsNullOrWhiteSpace(Target)) return;

        AppServices.Current.AddRecentTarget(Target);
        RefreshSuggestions();

        ClearStats();
        IsRunning = true;
        _cts = new CancellationTokenSource();

        var cfg = new PingOptionsConfig
        {
            Target = Target.Trim(),
            Mode = SelectedMode switch
            {
                "TCP" => PingMode.Tcp,
                "HTTP" => PingMode.Http,
                _ => PingMode.Icmp
            },
            Count = Math.Max(0, Count),
            IntervalMs = Math.Clamp(IntervalMs, 100, 60000),
            TimeoutMs = Math.Clamp(TimeoutMs, 200, 30000),
            PacketSize = Math.Clamp(PacketSize, 8, 65500),
            Ttl = Math.Clamp(Ttl, 1, 255),
            DontFragment = DontFragment,
            TcpPort = Math.Clamp(TcpPort, 1, 65535),
            HttpUseGet = HttpUseGet
        };

        try
        {
            await foreach (var reply in AppServices.Current.Ping.RunPingAsync(cfg, _cts.Token))
            {
                Replies.Insert(0, reply);
                if (Replies.Count > 500) Replies.RemoveAt(Replies.Count - 1);

                SentCount++;
                if (reply.Success)
                {
                    ReceivedCount++;
                    _validRtts.Add(reply.RoundtripMs);
                    _rttHistory.Add(reply.RoundtripMs);
                }
                else
                {
                    _rttHistory.Add(double.NaN);
                }

                if (_rttHistory.Count > 80) _rttHistory.RemoveAt(0);
                ChartValues = _rttHistory.ToArray();
                UpdateStatistics();
            }
        }
        catch (OperationCanceledException) { }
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
    private void Clear() => ClearStats();

    [RelayCommand]
    private void Export() => AppServices.ExportWithDialog(Replies.Reverse(), "ping_results", $"Ping {Target}");

    private void ClearStats()
    {
        Replies.Clear();
        _rttHistory.Clear();
        _validRtts.Clear();
        ChartValues = [];
        SentCount = 0;
        ReceivedCount = 0;
        LossText = "0%";
        MinText = AvgText = MaxText = JitterText = "—";
    }

    private void UpdateStatistics()
    {
        double loss = SentCount == 0 ? 0 : (SentCount - ReceivedCount) / (double)SentCount * 100.0;
        LossText = $"{loss:F1}%";

        if (_validRtts.Count > 0)
        {
            MinText = $"{_validRtts.Min():F1} ms";
            AvgText = $"{_validRtts.Average():F1} ms";
            MaxText = $"{_validRtts.Max():F1} ms";
            JitterText = $"{PingService.CalculateJitter(_validRtts):F1} ms";
        }
    }
}
