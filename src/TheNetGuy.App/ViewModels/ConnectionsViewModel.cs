using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;

namespace TheNetGuy.App.ViewModels;

public sealed partial class ConnectionsViewModel : ObservableObject
{
    private readonly DispatcherTimer _timer;
    private List<ActiveConnectionEntry> _all = [];

    public ObservableCollection<ActiveConnectionEntry> FilteredConnections { get; } = [];
    public IReadOnlyList<string> ProtocolFilters { get; } = ["All", "TCP", "TCPv6", "UDP", "UDPv6"];
    public IReadOnlyList<string> StateFilters { get; } = ["All", "ESTABLISHED", "LISTEN", "TIME_WAIT", "CLOSE_WAIT", "SYN_SENT", "OPEN"];

    [ObservableProperty] private string _selectedProtocol = "All";
    [ObservableProperty] private string _selectedState = "All";
    [ObservableProperty] private string _searchFilter = string.Empty;
    [ObservableProperty] private bool _autoRefresh = true;
    [ObservableProperty] private string _summaryText = "—";
    [ObservableProperty] private ActiveConnectionEntry? _selectedConnection;

    public ConnectionsViewModel()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += async (_, _) =>
        {
            if (AutoRefresh) await RefreshAsync();
        };
        _timer.Start();
        _ = RefreshAsync();
    }

    partial void OnSelectedProtocolChanged(string value) => ApplyFilter();
    partial void OnSelectedStateChanged(string value) => ApplyFilter();
    partial void OnSearchFilterChanged(string value) => ApplyFilter();

    [RelayCommand]
    public async Task RefreshAsync()
    {
        _all = await AppServices.Current.Connections.GetActiveConnectionsAsync();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var q = SearchFilter?.Trim() ?? string.Empty;
        FilteredConnections.Clear();
        foreach (var c in _all)
        {
            if (SelectedProtocol != "All" && !c.Protocol.Equals(SelectedProtocol, StringComparison.OrdinalIgnoreCase))
                continue;
            if (SelectedState != "All" && !c.State.Equals(SelectedState, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrEmpty(q) &&
                !c.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !c.ProcessId.ToString().Contains(q) &&
                !c.LocalEndpoint.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !c.RemoteEndpoint.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;

            FilteredConnections.Add(c);
        }

        int est = _all.Count(c => c.State == "ESTABLISHED");
        int listen = _all.Count(c => c.State == "LISTEN");
        SummaryText = $"Total: {_all.Count}  •  ESTABLISHED: {est}  •  LISTEN: {listen}  •  Showing: {FilteredConnections.Count}";
    }

    [RelayCommand]
    private void PingRemote()
    {
        var ip = SelectedConnection?.RemoteAddress.Trim('[', ']');
        if (!string.IsNullOrWhiteSpace(ip) && ip is not "*" and not "0.0.0.0" and not "::")
            AppServices.Current.NavigateTo("Ping", ip, autoStart: true);
    }

    [RelayCommand]
    private void WhoisRemote()
    {
        var ip = SelectedConnection?.RemoteAddress.Trim('[', ']');
        if (!string.IsNullOrWhiteSpace(ip) && ip is not "*" and not "0.0.0.0" and not "::")
            AppServices.Current.NavigateTo("Whois", ip, autoStart: true);
    }

    [RelayCommand]
    private void Export() => AppServices.ExportWithDialog(FilteredConnections, "connections_netstat", "TheNetGuy Connections");
}
