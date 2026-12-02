using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class IpCalculatorViewModel : ObservableObject
{
    public ObservableCollection<SubnetSplitEntry> SplitSubnets { get; } = [];

    [ObservableProperty] private string _ipv4Input = "192.168.1.10";
    [ObservableProperty] private int _ipv4Prefix = 24;
    [ObservableProperty] private int _splitTargetPrefix = 26;
    [ObservableProperty] private IPv4CalculationResult _ipv4Result = new();

    [ObservableProperty] private string _ipv6Input = "2001:db8:85a3::8a2e:370:7334";
    [ObservableProperty] private int _ipv6Prefix = 64;
    [ObservableProperty] private IPv6CalculationResult _ipv6Result = new();

    public IpCalculatorViewModel()
    {
        RecalculateIPv4();
        RecalculateIPv6();
    }

    partial void OnIpv4InputChanged(string value)
    {
        if (value.Contains('/') && int.TryParse(value.Split('/').LastOrDefault(), out var p) && p is >= 0 and <= 32)
            _ipv4Prefix = p;
        RecalculateIPv4();
    }

    partial void OnIpv4PrefixChanged(int value)
    {
        if (SplitTargetPrefix <= value && value < 32)
            SplitTargetPrefix = Math.Min(32, value + 2);
        RecalculateIPv4();
    }

    partial void OnSplitTargetPrefixChanged(int value) => RecalculateSplit();
    partial void OnIpv6InputChanged(string value) => RecalculateIPv6();
    partial void OnIpv6PrefixChanged(int value) => RecalculateIPv6();

    private void RecalculateIPv4()
    {
        Ipv4Result = IpCalculatorService.CalculateIPv4(Ipv4Input, Ipv4Prefix);
        RecalculateSplit();
    }

    private void RecalculateSplit()
    {
        SplitSubnets.Clear();
        if (!Ipv4Result.IsValid || SplitTargetPrefix <= Ipv4Result.PrefixLength) return;
        foreach (var entry in IpCalculatorService.SplitIPv4Subnet(Ipv4Result.CidrNotation, SplitTargetPrefix))
            SplitSubnets.Add(entry);
    }

    private void RecalculateIPv6()
    {
        Ipv6Result = IpCalculatorService.CalculateIPv6(Ipv6Input, Ipv6Prefix);
    }

    [RelayCommand]
    private void UseLocalIp()
    {
        var primary = AppServices.Current.NetworkInfo.GetPrimaryActiveAdapter();
        if (primary is not null && primary.PrimaryIPv4 != "—")
        {
            Ipv4Input = primary.PrimaryIPv4;
            if (!string.IsNullOrEmpty(primary.PrimaryCidr) &&
                int.TryParse(primary.PrimaryCidr.Split('/').LastOrDefault(), out var p))
                Ipv4Prefix = p;
        }
    }

    [RelayCommand]
    private void ScanCalculatedSubnet()
    {
        if (Ipv4Result.IsValid)
            AppServices.Current.NavigateTo("Subnet", Ipv4Result.CidrNotation, autoStart: true);
    }

    [RelayCommand]
    private void ExportSplits() => AppServices.ExportWithDialog(SplitSubnets, "subnet_splits", $"Subnet Split {Ipv4Result.CidrNotation}");
}
