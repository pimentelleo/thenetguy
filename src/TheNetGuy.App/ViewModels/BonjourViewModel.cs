using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;

namespace TheNetGuy.App.ViewModels;

public sealed partial class BonjourViewModel : ObservableObject
{
    private CancellationTokenSource? _cts;
    private readonly List<BonjourServiceEntry> _all = [];

    public ObservableCollection<BonjourServiceEntry> FilteredServices { get; } = [];

    [ObservableProperty] private string _customServiceType = string.Empty;
    [ObservableProperty] private string _filterText = string.Empty;
    [ObservableProperty] private int _listenSeconds = 4;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private BonjourServiceEntry? _selectedService;

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    [RelayCommand]
    public async Task ScanAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        _all.Clear();
        FilteredServices.Clear();
        StatusText = LocalizationService.Instance["Lbl_Scanning"];
        _cts = new CancellationTokenSource();

        try
        {
            var found = await AppServices.Current.Bonjour.BrowseAsync(CustomServiceType, ListenSeconds, _cts.Token);
            _all.AddRange(found);
            ApplyFilter();
            StatusText = $"{LocalizationService.Instance["Lbl_Done"]}: {_all.Count} service(s)";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Cancelled";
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
    private void Stop() => _cts?.Cancel();

    [RelayCommand]
    private void PingSelected()
    {
        var ip = SelectedService?.PrimaryIp;
        if (!string.IsNullOrWhiteSpace(ip) && ip != "—")
            AppServices.Current.NavigateTo("Ping", ip, autoStart: true);
    }

    [RelayCommand]
    private void OpenSelectedWeb()
    {
        if (SelectedService is null || SelectedService.PrimaryIp == "—") return;
        var scheme = SelectedService.ServiceType.Contains("https", StringComparison.OrdinalIgnoreCase) ? "https" : "http";
        var portPart = SelectedService.Port > 0 ? $":{SelectedService.Port}" : "";
        AppServices.OpenUrlInBrowser($"{scheme}://{SelectedService.PrimaryIp}{portPart}");
    }

    [RelayCommand]
    private void Export() => AppServices.ExportWithDialog(_all, "bonjour_services", "TheNetGuy Bonjour/mDNS");

    private void ApplyFilter()
    {
        var q = FilterText?.Trim() ?? string.Empty;
        FilteredServices.Clear();
        foreach (var s in _all)
        {
            if (!string.IsNullOrEmpty(q) &&
                !s.ServiceType.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !s.InstanceName.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !s.Hostname.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !s.AllIpsDisplay.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredServices.Add(s);
        }
    }
}
