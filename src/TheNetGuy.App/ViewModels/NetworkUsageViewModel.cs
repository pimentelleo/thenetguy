using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;

namespace TheNetGuy.App.ViewModels;

public sealed partial class NetworkUsageViewModel : ObservableObject
{
    private readonly DispatcherTimer _timer;
    private readonly List<double> _rxKbs = [];
    private readonly List<double> _txKbs = [];

    public ObservableCollection<InterfaceUsageSnapshot> Interfaces { get; } = [];
    public ObservableCollection<DailyUsageRecord> DailyHistory { get; } = [];

    [ObservableProperty] private string _todayReceivedText = "—";
    [ObservableProperty] private string _todaySentText = "—";
    [ObservableProperty] private string _todayTotalText = "—";
    [ObservableProperty] private IReadOnlyList<double> _rxSeries = [];
    [ObservableProperty] private IReadOnlyList<double> _txSeries = [];

    public NetworkUsageViewModel()
    {
        SampleNow();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => SampleNow();
        _timer.Start();
    }

    [RelayCommand]
    public void SampleNow()
    {
        var snaps = AppServices.Current.NetworkUsage.SampleInterfaces();
        Interfaces.Clear();
        foreach (var s in snaps) Interfaces.Add(s);

        double aggRxKb = snaps.Where(s => s.IsUp).Sum(s => s.DownloadBps) / 1024.0;
        double aggTxKb = snaps.Where(s => s.IsUp).Sum(s => s.UploadBps) / 1024.0;
        _rxKbs.Add(Math.Round(aggRxKb, 1));
        _txKbs.Add(Math.Round(aggTxKb, 1));
        if (_rxKbs.Count > 60) _rxKbs.RemoveAt(0);
        if (_txKbs.Count > 60) _txKbs.RemoveAt(0);
        RxSeries = _rxKbs.ToArray();
        TxSeries = _txKbs.ToArray();

        var hist = AppServices.Current.NetworkUsage.GetDailyHistory();
        DailyHistory.Clear();
        foreach (var h in hist) DailyHistory.Add(h);

        var today = hist.FirstOrDefault(h => h.DateKey == DateTime.Today.ToString("yyyy-MM-dd"));
        TodayReceivedText = IperfIntervalResult.FormatBytes(today?.BytesReceived ?? 0);
        TodaySentText = IperfIntervalResult.FormatBytes(today?.BytesSent ?? 0);
        TodayTotalText = IperfIntervalResult.FormatBytes(today?.TotalBytes ?? 0);
    }

    [RelayCommand]
    private void ResetHistory()
    {
        AppServices.Current.NetworkUsage.ResetDailyHistory();
        DailyHistory.Clear();
        TodayReceivedText = TodaySentText = TodayTotalText = "0.00 B";
    }

    [RelayCommand]
    private void Export() => AppServices.ExportWithDialog(Interfaces, "network_usage", "TheNetGuy Network Usage");
}
