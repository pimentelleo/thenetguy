using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class MtrHopRow : ObservableObject
{
    private static readonly SolidColorBrush BrushOk = new(Color.FromRgb(34, 197, 94));
    private static readonly SolidColorBrush BrushWarn = new(Color.FromRgb(245, 158, 11));
    private static readonly SolidColorBrush BrushBad = new(Color.FromRgb(239, 68, 68));

    public MtrHopSnapshot Snapshot { get; private set; }
    private bool _showHostnames;

    public MtrHopRow(MtrHopSnapshot snapshot, bool showHostnames)
    {
        Snapshot = snapshot;
        _showHostnames = showHostnames;
    }

    public int HopNumber => Snapshot.HopNumber;
    public string IpAddress => string.IsNullOrWhiteSpace(Snapshot.IpAddress) ? "*" : Snapshot.IpAddress;
    public string HostDisplay => Snapshot.HostDisplay(_showHostnames);
    public string HostTooltip => string.IsNullOrWhiteSpace(Snapshot.Hostname)
        ? IpAddress
        : $"{Snapshot.Hostname} ({IpAddress})";
    public int Sent => Snapshot.Sent;
    public int Received => Snapshot.Received;
    public double LossPercent => Snapshot.LossPercent;
    public string LossDisplay => $"{Snapshot.LossPercent:F1}%";
    public Brush LossBrush => Snapshot.LossPercent == 0 ? BrushOk : Snapshot.LossPercent < 20 ? BrushWarn : BrushBad;
    public string BestDisplay => Snapshot.BestMs.HasValue ? $"{Snapshot.BestMs:F1}" : "—";
    public string AvgDisplay => Snapshot.AvgMs.HasValue ? $"{Snapshot.AvgMs:F1}" : "—";
    public string WorstDisplay => Snapshot.WorstMs.HasValue ? $"{Snapshot.WorstMs:F1}" : "—";
    public string LastDisplay => Snapshot.LastMs.HasValue ? $"{Snapshot.LastMs:F1}" : "—";
    public string JitterDisplay => Snapshot.Received >= 2 ? $"{Snapshot.JitterMs:F1}" : "—";
    public string LocationDisplay => Snapshot.LocationDisplay;
    public string AsnDisplay => string.IsNullOrWhiteSpace(Snapshot.Asn) ? "—" : Snapshot.Asn;
    public double[] RecentRtts => Snapshot.RecentRtts;

    public void UpdateFrom(MtrHopSnapshot snapshot, bool showHostnames)
    {
        Snapshot = snapshot;
        _showHostnames = showHostnames;
        OnPropertyChanged(string.Empty);
    }

    public void SetShowHostnames(bool showHostnames)
    {
        if (_showHostnames == showHostnames) return;
        _showHostnames = showHostnames;
        OnPropertyChanged(nameof(HostDisplay));
    }
}

public sealed partial class MtrViewModel : ObservableObject, ITargetReceiver
{
    private CancellationTokenSource? _cts;
    private int _selectedHopNumber = -1;

    public ObservableCollection<MtrHopRow> Hops { get; } = [];
    public ObservableCollection<string> TargetSuggestions { get; } = [];
    public IReadOnlyList<string> Protocols { get; } = ["ICMP", "TCP"];
    public IReadOnlyList<string> IpVersions { get; } = ["Auto", "IPv4", "IPv6"];

    [ObservableProperty] private string _target = "1.1.1.1";
    [ObservableProperty] private string _selectedProtocol = "ICMP";
    [ObservableProperty] private string _selectedIpVersion = "Auto";
    [ObservableProperty] private int _tcpPort = 80;
    [ObservableProperty] private int _intervalMs = 1000;
    [ObservableProperty] private int _packetSize = 64;
    [ObservableProperty] private int _maxHops = 30;
    [ObservableProperty] private int _timeoutMs = 1500;
    [ObservableProperty] private bool _resolveHostnames = true;
    [ObservableProperty] private bool _enrichGeoIp = true;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _statusText = string.Empty;

    [ObservableProperty] private string _resolvedTargetText = "—";
    [ObservableProperty] private string _cyclesSummaryText = "0";
    [ObservableProperty] private string _destAvgLastText = "—";
    [ObservableProperty] private string _worstLossText = "0.0%";

    [ObservableProperty] private MtrHopRow? _selectedHop;
    [ObservableProperty] private IReadOnlyList<double> _selectedHopChartSeries = [];
    [ObservableProperty] private string _selectedHopChartTitle = "Select a hop to inspect live latency";

    public bool IsTcp => SelectedProtocol == "TCP";

    public MtrViewModel()
    {
        RefreshSuggestions();
    }

    partial void OnSelectedProtocolChanged(string value) => OnPropertyChanged(nameof(IsTcp));

    partial void OnResolveHostnamesChanged(bool value)
    {
        foreach (var row in Hops)
            row.SetShowHostnames(value);
        UpdateSelectedHopChart();
    }

    partial void OnSelectedHopChanged(MtrHopRow? value)
    {
        if (value is not null)
            _selectedHopNumber = value.HopNumber;
        UpdateSelectedHopChart();
    }

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        Stop();
        Target = target;
        if (autoStart) _ = StartAsync();
    }

    private void RefreshSuggestions(string? promoteTarget = null)
    {
        var savedTarget = Target;

        if (!string.IsNullOrWhiteSpace(promoteTarget))
        {
            var clean = promoteTarget.Trim();
            int existingIdx = -1;
            for (int i = 0; i < TargetSuggestions.Count; i++)
            {
                if (TargetSuggestions[i].Equals(clean, StringComparison.OrdinalIgnoreCase))
                {
                    existingIdx = i;
                    break;
                }
            }

            if (existingIdx > 0)
                TargetSuggestions.Move(existingIdx, 0);
            else if (existingIdx < 0)
                TargetSuggestions.Insert(0, clean);

            while (TargetSuggestions.Count > 15)
                TargetSuggestions.RemoveAt(TargetSuggestions.Count - 1);
        }
        else if (TargetSuggestions.Count == 0)
        {
            foreach (var t in AppServices.Current.Settings.RecentTargets)
                TargetSuggestions.Add(t);
        }

        if (!string.Equals(Target, savedTarget, StringComparison.Ordinal))
            Target = savedTarget;
    }

    [RelayCommand]
    public async Task StartAsync()
    {
        var targetValue = Target?.Trim() ?? string.Empty;
        if (IsRunning || string.IsNullOrWhiteSpace(targetValue)) return;

        AppServices.Current.AddRecentTarget(targetValue);
        RefreshSuggestions(targetValue);
        Target = targetValue;

        Hops.Clear();
        _selectedHopNumber = -1;
        SelectedHopChartSeries = [];
        ResolvedTargetText = "—";
        CyclesSummaryText = "0";
        DestAvgLastText = "—";
        WorstLossText = "0.0%";
        IsRunning = true;
        StatusText = LocalizationService.Instance["Lbl_Running"];
        _cts = new CancellationTokenSource();

        var cfg = new MtrConfig
        {
            Target = targetValue,
            Protocol = SelectedProtocol == "TCP" ? TracerouteProtocol.Tcp : TracerouteProtocol.Icmp,
            IpVersion = SelectedIpVersion switch
            {
                "IPv4" => MtrIpVersionPreference.IPv4,
                "IPv6" => MtrIpVersionPreference.IPv6,
                _ => MtrIpVersionPreference.Auto
            },
            TcpPort = Math.Clamp(TcpPort, 1, 65535),
            MaxHops = Math.Clamp(MaxHops, 1, 64),
            IntervalMs = Math.Clamp(IntervalMs, 250, 30000),
            TimeoutMs = Math.Clamp(TimeoutMs, 250, 10000),
            PacketSize = Math.Clamp(PacketSize, 16, 1472),
            ResolveHostnames = ResolveHostnames,
            EnrichGeoIp = EnrichGeoIp
        };

        try
        {
            await foreach (var snap in AppServices.Current.Mtr.RunMtrAsync(
                               cfg,
                               getResolveHostnames: () => ResolveHostnames,
                               getEnrichGeoIp: () => EnrichGeoIp,
                               ct: _cts.Token))
            {
                ApplyCycleSnapshot(snap);
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = $"Stopped ({CyclesSummaryText} cycles)";
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
        finally
        {
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void ApplyCycleSnapshot(MtrCycleSnapshot snap)
    {
        ResolvedTargetText = snap.ResolvedIp;
        var elapsed = snap.UpdatedAt - snap.StartedAt;
        CyclesSummaryText = $"{snap.CycleCount} ({elapsed:mm\\:ss})";
        StatusText = $"Running • {snap.Hops.Count} hop(s) • Cycle #{snap.CycleCount}";

        // Update rows in place to preserve selection & scroll position
        for (int i = 0; i < snap.Hops.Count; i++)
        {
            var hopSnap = snap.Hops[i];
            if (i < Hops.Count)
            {
                Hops[i].UpdateFrom(hopSnap, ResolveHostnames);
            }
            else
            {
                Hops.Add(new MtrHopRow(hopSnap, ResolveHostnames));
            }
        }

        while (Hops.Count > snap.Hops.Count)
            Hops.RemoveAt(Hops.Count - 1);

        // Update summary metrics
        var destHop = snap.Hops.LastOrDefault(h => h.ReachedDestination) ?? snap.Hops.LastOrDefault();
        if (destHop is not null && destHop.AvgMs.HasValue)
            DestAvgLastText = $"{destHop.AvgMs:F1} / {destHop.LastMs:F1} ms";
        else
            DestAvgLastText = "—";

        var responding = snap.Hops.Where(h => !string.IsNullOrEmpty(h.IpAddress)).ToList();
        if (responding.Count > 0)
        {
            var worst = responding.OrderByDescending(h => h.LossPercent).First();
            WorstLossText = worst.LossPercent > 0
                ? $"{worst.LossPercent:F1}% (Hop #{worst.HopNumber})"
                : "0.0%";
        }

        // Keep track of selected hop (default to destination hop until user clicks another)
        if (_selectedHopNumber > 0)
        {
            var match = Hops.FirstOrDefault(h => h.HopNumber == _selectedHopNumber);
            if (match is not null && !ReferenceEquals(SelectedHop, match))
                SelectedHop = match;
        }
        else if (Hops.Count > 0)
        {
            SelectedHop = Hops[^1];
        }

        UpdateSelectedHopChart();
    }

    private void UpdateSelectedHopChart()
    {
        var row = SelectedHop ?? Hops.LastOrDefault();
        if (row is null)
        {
            SelectedHopChartSeries = [];
            SelectedHopChartTitle = "Select a hop to inspect live latency";
            return;
        }

        SelectedHopChartSeries = row.RecentRtts;
        SelectedHopChartTitle = $"Hop #{row.HopNumber} — {row.HostDisplay}   |   Loss {row.LossDisplay}  •  Avg {row.AvgDisplay} ms  •  Jitter {row.JitterDisplay} ms";
    }

    [RelayCommand]
    public void Stop() => _cts?.Cancel();

    [RelayCommand]
    private void ResetStats()
    {
        if (IsRunning)
        {
            AppServices.Current.Mtr.RequestStatsReset();
        }
        else
        {
            Hops.Clear();
            SelectedHopChartSeries = [];
            CyclesSummaryText = "0";
            DestAvgLastText = "—";
            WorstLossText = "0.0%";
            StatusText = LocalizationService.Instance["Lbl_Ready"];
        }
    }

    [RelayCommand]
    private void CopyWinMtrText()
    {
        if (Hops.Count == 0) return;
        var text = MtrService.FormatWinMtrText(Target, ResolvedTargetText, Hops.Select(h => h.Snapshot).ToList(), ResolveHostnames);
        Clipboard.SetText(text);
        StatusText = "Copied WinMTR TEXT report to clipboard.";
    }

    [RelayCommand]
    private void CopyWinMtrHtml()
    {
        if (Hops.Count == 0) return;
        var html = MtrService.FormatWinMtrHtml(Target, ResolvedTargetText, Hops.Select(h => h.Snapshot).ToList(), ResolveHostnames);
        Clipboard.SetText(html);
        StatusText = "Copied WinMTR HTML report to clipboard.";
    }

    [RelayCommand]
    private void Export()
    {
        if (Hops.Count == 0) return;
        var dlg = new SaveFileDialog
        {
            FileName = $"mtr_{PingService.ExtractHost(Target)}_{DateTime.Now:yyyyMMdd_HHmmss}",
            DefaultExt = ".txt",
            Filter = "WinMTR Text (*.txt)|*.txt|WinMTR HTML (*.html)|*.html|CSV (*.csv)|*.csv|JSON (*.json)|*.json"
        };

        if (dlg.ShowDialog() != true) return;

        var snapshots = Hops.Select(h => h.Snapshot).ToList();
        var ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
        if (ext == ".html")
        {
            var html = MtrService.FormatWinMtrHtml(Target, ResolvedTargetText, snapshots, ResolveHostnames);
            File.WriteAllText(dlg.FileName, html, new UTF8Encoding(true));
        }
        else if (ext == ".txt")
        {
            var txt = MtrService.FormatWinMtrText(Target, ResolvedTargetText, snapshots, ResolveHostnames);
            File.WriteAllText(dlg.FileName, txt, new UTF8Encoding(true));
        }
        else
        {
            ExportService.WriteExport(dlg.FileName, snapshots, $"WinMTR {Target}");
        }

        StatusText = $"Exported to {Path.GetFileName(dlg.FileName)}";
    }

    [RelayCommand]
    private void PingSelectedHop()
    {
        if (SelectedHop is not null && SelectedHop.IpAddress != "*")
            AppServices.Current.NavigateTo("Ping", SelectedHop.IpAddress, autoStart: true);
    }

    [RelayCommand]
    private void WhoisSelectedHop()
    {
        if (SelectedHop is not null && SelectedHop.IpAddress != "*")
            AppServices.Current.NavigateTo("Whois", SelectedHop.IpAddress, autoStart: true);
    }

    [RelayCommand]
    private void PortScanSelectedHop()
    {
        if (SelectedHop is not null && SelectedHop.IpAddress != "*")
            AppServices.Current.NavigateTo("PortScanner", SelectedHop.IpAddress, autoStart: true);
    }

    [RelayCommand]
    private void CopySelectedHopIp()
    {
        if (SelectedHop is not null && SelectedHop.IpAddress != "*")
            Clipboard.SetText(SelectedHop.IpAddress);
    }
}
