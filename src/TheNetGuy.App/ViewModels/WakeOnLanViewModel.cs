using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class WakeOnLanViewModel : ObservableObject, ITargetReceiver
{
    public ObservableCollection<WolDevice> Devices { get; } = [];

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _macAddress = string.Empty;
    [ObservableProperty] private string _broadcastAddress = "255.255.255.255";
    [ObservableProperty] private int _port = 9;
    [ObservableProperty] private string _ipForCheck = string.Empty;
    [ObservableProperty] private string _secureOnPassword = string.Empty;
    [ObservableProperty] private string _vendorPreview = string.Empty;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private WolDevice? _selectedDevice;

    public WakeOnLanViewModel()
    {
        foreach (var d in AppServices.Current.Storage.LoadWolDevices())
            Devices.Add(d);
    }

    partial void OnMacAddressChanged(string value)
    {
        VendorPreview = AppServices.Current.Oui.LookupVendor(value);
    }

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        MacAddress = OuiLookupService.NormalizeMac(target);
        if (!string.IsNullOrWhiteSpace(secondary))
            Name = secondary;
    }

    [RelayCommand]
    private async Task SendQuickAsync()
    {
        if (string.IsNullOrWhiteSpace(MacAddress))
        {
            StatusText = "Enter a valid MAC address (e.g. AA:BB:CC:DD:EE:FF).";
            return;
        }
        try
        {
            var sent = await AppServices.Current.Wol.SendMagicPacketAsync(MacAddress, BroadcastAddress, Port, SecureOnPassword);
            StatusText = $"Magic Packet sent to {OuiLookupService.NormalizeMac(MacAddress)} via {sent} interface(s) ({BroadcastAddress}:{Port}).";
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
    }

    [RelayCommand]
    private void AddDevice()
    {
        var normMac = OuiLookupService.NormalizeMac(MacAddress);
        if (OuiLookupService.NormalizeHexOnly(normMac).Length != 12)
        {
            StatusText = "Invalid MAC address format.";
            return;
        }

        var dev = new WolDevice
        {
            Name = string.IsNullOrWhiteSpace(Name) ? normMac : Name.Trim(),
            MacAddress = normMac,
            BroadcastAddress = string.IsNullOrWhiteSpace(BroadcastAddress) ? "255.255.255.255" : BroadcastAddress.Trim(),
            Port = Port is 7 or 9 ? Port : Math.Clamp(Port, 1, 65535),
            IpForCheck = IpForCheck.Trim(),
            SecureOnPassword = SecureOnPassword.Trim(),
            Vendor = AppServices.Current.Oui.LookupVendor(normMac)
        };

        Devices.Add(dev);
        Persist();
        Name = MacAddress = IpForCheck = SecureOnPassword = string.Empty;
        StatusText = $"Saved '{dev.Name}' ({dev.MacAddress}).";
    }

    [RelayCommand]
    private async Task WakeDeviceAsync(WolDevice? device)
    {
        device ??= SelectedDevice;
        if (device is null) return;
        try
        {
            var sent = await AppServices.Current.Wol.WakeDeviceAsync(device);
            Persist();
            StatusText = $"Woke '{device.Name}' ({device.MacAddress}) via {sent} interface(s) at {DateTime.Now:HH:mm:ss}.";
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
    }

    [RelayCommand]
    private async Task WakeAllAsync()
    {
        int count = 0;
        foreach (var dev in Devices)
        {
            try
            {
                await AppServices.Current.Wol.WakeDeviceAsync(dev);
                count++;
            }
            catch { }
        }
        Persist();
        StatusText = $"Sent Magic Packets to {count} saved device(s).";
    }

    [RelayCommand]
    private void DeleteDevice(WolDevice? device)
    {
        device ??= SelectedDevice;
        if (device is null) return;
        Devices.Remove(device);
        Persist();
    }

    [RelayCommand]
    private void PingDevice(WolDevice? device)
    {
        device ??= SelectedDevice;
        if (device is not null && !string.IsNullOrWhiteSpace(device.IpForCheck))
            AppServices.Current.NavigateTo("Ping", device.IpForCheck, autoStart: true);
    }

    private void Persist() => AppServices.Current.Storage.SaveWolDevices(Devices.ToList());
}
