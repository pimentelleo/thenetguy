using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;

namespace TheNetGuy.App.ViewModels;

public sealed partial class TracerouteViewModel : ObservableObject, ITargetReceiver
{
    private CancellationTokenSource? _cts;

    public ObservableCollection<TracerouteHop> Hops { get; } = [];
    public IReadOnlyList<string> Protocols { get; } = ["ICMP", "TCP"];

    [ObservableProperty] private string _target = "1.1.1.1";
    [ObservableProperty] private string _selectedProtocol = "ICMP";
    [ObservableProperty] private int _tcpPort = 80;
    [ObservableProperty] private int _maxHops = 30;
    [ObservableProperty] private int _timeoutMs = 2000;
    [ObservableProperty] private bool _resolveHostnames = true;
    [ObservableProperty] private bool _enrichGeoIp = true;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private TracerouteHop? _selectedHop;
    [ObservableProperty] private IReadOnlyList<double> _hopLatencySeries = [];

    public bool IsTcp => SelectedProtocol == "TCP";

    partial void OnSelectedProtocolChanged(string value) => OnPropertyChanged(nameof(IsTcp));

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        Stop();
        Target = target;
        if (autoStart) _ = StartAsync();
    }

    [RelayCommand]
    public async Task StartAsync()
    {
        if (IsRunning || string.IsNullOrWhiteSpace(Target)) return;

        IsRunning = true;
        Hops.Clear();
        HopLatencySeries = [];
        StatusText = LocalizationService.Instance["Lbl_Running"];
        AppServices.Current.AddRecentTarget(Target);
        _cts = new CancellationTokenSource();

        var proto = SelectedProtocol == "TCP" ? TracerouteProtocol.Tcp : TracerouteProtocol.Icmp;
        var chart = new List<double>();

        try
        {
            await foreach (var hop in AppServices.Current.Traceroute.RunTracerouteAsync(
                               Target, proto, MaxHops, TimeoutMs, TcpPort, ResolveHostnames, EnrichGeoIp, _cts.Token))
            {
                Hops.Add(hop);
                chart.Add(hop.AvgMs ?? double.NaN);
                HopLatencySeries = chart.ToArray();
                StatusText = $"Hop {hop.HopNumber}: {hop.IpAddress}";
            }

            StatusText = $"{LocalizationService.Instance["Lbl_Done"]} ({Hops.Count} hops)";
        }
        catch (OperationCanceledException)
        {
            StatusText = $"Stopped ({Hops.Count} hops)";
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

    [RelayCommand]
    public void Stop() => _cts?.Cancel();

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
    private void Export() => AppServices.ExportWithDialog(Hops, "traceroute", $"Traceroute {Target}");
}
