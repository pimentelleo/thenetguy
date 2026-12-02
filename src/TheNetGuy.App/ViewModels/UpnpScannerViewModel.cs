using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class UpnpScannerViewModel : ObservableObject
{
    private CancellationTokenSource? _cts;

    public ObservableCollection<UpnpDeviceInfo> Devices { get; } = [];
    public IReadOnlyList<string> SearchTargets => UpnpScannerService.SearchTargets;

    [ObservableProperty] private string _selectedSearchTarget = "ssdp:all";
    [ObservableProperty] private int _listenSeconds = 4;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private UpnpDeviceInfo? _selectedDevice;

    [RelayCommand]
    public async Task ScanAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        Devices.Clear();
        StatusText = LocalizationService.Instance["Lbl_Scanning"];
        _cts = new CancellationTokenSource();

        try
        {
            var found = await AppServices.Current.Upnp.DiscoverAsync(SelectedSearchTarget, ListenSeconds, _cts.Token);
            foreach (var d in found) Devices.Add(d);
            SelectedDevice = Devices.FirstOrDefault();
            StatusText = $"{LocalizationService.Instance["Lbl_Done"]}: {Devices.Count} UPnP/DLNA device(s)";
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
    private void OpenPresentation()
    {
        var url = !string.IsNullOrWhiteSpace(SelectedDevice?.PresentationUrl)
            ? SelectedDevice.PresentationUrl
            : SelectedDevice?.LocationUrl;
        if (!string.IsNullOrWhiteSpace(url))
            AppServices.OpenUrlInBrowser(url);
    }

    [RelayCommand]
    private void PingSelected()
    {
        if (SelectedDevice is not null && !string.IsNullOrWhiteSpace(SelectedDevice.IpAddress))
            AppServices.Current.NavigateTo("Ping", SelectedDevice.IpAddress, autoStart: true);
    }

    [RelayCommand]
    private void Export() => AppServices.ExportWithDialog(Devices, "upnp_devices", "TheNetGuy UPnP Scan");
}
