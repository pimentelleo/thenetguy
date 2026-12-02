using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;

namespace TheNetGuy.App.ViewModels;

public sealed partial class WatcherTargetRow : ObservableObject
{
    public WatcherTarget Model { get; }
    public WatcherTargetRow(WatcherTarget model) => Model = model;

    public string Id => Model.Id;
    public string Name => string.IsNullOrWhiteSpace(Model.Name) ? Model.Host : Model.Name;
    public string Host => Model.Host;
    public string TypeBadge => Model.CheckType == WatcherCheckType.Tcp
        ? $"TCP:{Model.Port}"
        : Model.CheckType == WatcherCheckType.Http ? $"HTTP ({Model.ExpectedHttpStatus})" : "ICMP";
    public WatcherState State => Model.State;
    public string StateText => Model.State.ToString().ToUpperInvariant();
    public string LatencyText => Model.State == WatcherState.Online ? $"{Model.LastLatencyMs:F1} ms" : "—";
    public string UptimeText => Model.TotalChecks == 0 ? "—" : $"{Model.UptimePercent:F1}%";
    public string LastCheckText => Model.LastCheckedAt?.ToString("HH:mm:ss") ?? "—";
    public string LastMessage => Model.LastMessage;
    public int IntervalSeconds => Model.IntervalSeconds;
    public bool IsEnabled => Model.IsEnabled;
    public IReadOnlyList<bool> HistorySnapshot => Model.RecentHistory.ToArray();

    public void Refresh()
    {
        OnPropertyChanged(string.Empty);
    }
}

public sealed partial class WatcherViewModel : ObservableObject, ITargetReceiver
{
    public ObservableCollection<WatcherTargetRow> Targets { get; } = [];
    public ObservableCollection<WatcherEventLog> EventLogs { get; } = [];

    public IReadOnlyList<string> CheckTypes { get; } = ["ICMP", "TCP", "HTTP"];

    [ObservableProperty] private string _newName = string.Empty;
    [ObservableProperty] private string _newHost = string.Empty;
    [ObservableProperty] private string _selectedCheckType = "ICMP";
    [ObservableProperty] private int _newPort = 443;
    [ObservableProperty] private int _newExpectedHttp = 200;
    [ObservableProperty] private int _newIntervalSeconds = 15;
    [ObservableProperty] private bool _isWatcherRunning;
    [ObservableProperty] private int _onlineCount;
    [ObservableProperty] private int _offlineCount;

    public WatcherViewModel()
    {
        ReloadFromService();
        IsWatcherRunning = AppServices.Current.Watcher.IsRunning;

        AppServices.Current.Watcher.TargetUpdated += target =>
        {
            Application.Current.Dispatcher.BeginInvoke(() =>
            {
                var row = Targets.FirstOrDefault(r => r.Id == target.Id);
                if (row is not null) row.Refresh();
                else Targets.Add(new WatcherTargetRow(target));
                UpdateCounts();
            });
        };

        AppServices.Current.Watcher.StateChanged += ev =>
        {
            Application.Current.Dispatcher.BeginInvoke(() =>
            {
                EventLogs.Insert(0, ev);
                while (EventLogs.Count > 200) EventLogs.RemoveAt(EventLogs.Count - 1);
            });
        };
    }

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        NewHost = target;
        NewName = string.IsNullOrWhiteSpace(secondary) ? target : secondary;
        SelectedCheckType = target.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "HTTP" : "ICMP";
    }

    private void ReloadFromService()
    {
        Targets.Clear();
        foreach (var t in AppServices.Current.Watcher.GetTargets())
            Targets.Add(new WatcherTargetRow(t));

        EventLogs.Clear();
        foreach (var ev in AppServices.Current.Watcher.GetEventLogs())
            EventLogs.Add(ev);

        UpdateCounts();
    }

    private void UpdateCounts()
    {
        OnlineCount = Targets.Count(t => t.State == WatcherState.Online);
        OfflineCount = Targets.Count(t => t.State == WatcherState.Offline);
        IsWatcherRunning = AppServices.Current.Watcher.IsRunning;
    }

    [RelayCommand]
    private void AddTarget()
    {
        if (string.IsNullOrWhiteSpace(NewHost)) return;
        var type = SelectedCheckType switch
        {
            "TCP" => WatcherCheckType.Tcp,
            "HTTP" => WatcherCheckType.Http,
            _ => WatcherCheckType.Icmp
        };

        var target = new WatcherTarget
        {
            Name = string.IsNullOrWhiteSpace(NewName) ? NewHost.Trim() : NewName.Trim(),
            Host = NewHost.Trim(),
            CheckType = type,
            Port = Math.Clamp(NewPort, 1, 65535),
            ExpectedHttpStatus = Math.Clamp(NewExpectedHttp, 100, 599),
            IntervalSeconds = Math.Clamp(NewIntervalSeconds, 3, 3600),
            IsEnabled = true
        };

        AppServices.Current.Watcher.AddOrUpdateTarget(target);
        if (!AppServices.Current.Watcher.IsRunning)
            AppServices.Current.Watcher.Start();
        IsWatcherRunning = AppServices.Current.Watcher.IsRunning;

        NewName = string.Empty;
        NewHost = string.Empty;
        _ = AppServices.Current.Watcher.CheckTargetAsync(target);
    }

    [RelayCommand]
    private void ToggleRunning()
    {
        if (AppServices.Current.Watcher.IsRunning)
            AppServices.Current.Watcher.Stop();
        else
            AppServices.Current.Watcher.Start();
        IsWatcherRunning = AppServices.Current.Watcher.IsRunning;
    }

    [RelayCommand]
    private async Task CheckAllNowAsync()
    {
        await AppServices.Current.Watcher.CheckAllNowAsync();
    }

    [RelayCommand]
    private void DeleteTarget(WatcherTargetRow? row)
    {
        if (row is null) return;
        AppServices.Current.Watcher.RemoveTarget(row.Id);
        Targets.Remove(row);
        UpdateCounts();
    }

    [RelayCommand]
    private void ToggleTargetEnabled(WatcherTargetRow? row)
    {
        if (row is null) return;
        row.Model.IsEnabled = !row.Model.IsEnabled;
        AppServices.Current.Watcher.AddOrUpdateTarget(row.Model);
        row.Refresh();
    }

    [RelayCommand]
    private void PingTarget(WatcherTargetRow? row)
    {
        if (row is not null)
            AppServices.Current.NavigateTo("Ping", row.Host, autoStart: true);
    }

    [RelayCommand]
    private void ClearLogs()
    {
        AppServices.Current.Watcher.ClearEventLogs();
        EventLogs.Clear();
    }

    [RelayCommand]
    private void ExportLogs()
    {
        AppServices.ExportWithDialog(EventLogs, "watcher_events", "TheNetGuy Watcher Events");
    }
}
