using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class DnsLookupViewModel : ObservableObject, ITargetReceiver
{
    private CancellationTokenSource? _cts;

    public ObservableCollection<DnsRecordEntry> Records { get; } = [];
    public IReadOnlyList<string> RecordTypes => DnsLookupService.SupportedRecordTypes;
    public IReadOnlyList<string> PresetServerLabels { get; } = DnsLookupService.PresetServers.Select(x => x.Label).ToList();

    [ObservableProperty] private string _query = "github.com";
    [ObservableProperty] private string _selectedRecordType = "ALL";
    [ObservableProperty] private string _selectedServerPreset = "Cloudflare (1.1.1.1)";
    [ObservableProperty] private string _customServerIp = string.Empty;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _summaryText = "Direct uncached DNS query";
    [ObservableProperty] private DnsRecordEntry? _selectedRecord;

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        Query = target;
        if (autoStart) _ = LookupAsync();
    }

    [RelayCommand]
    public async Task LookupAsync()
    {
        if (IsRunning || string.IsNullOrWhiteSpace(Query)) return;
        IsRunning = true;
        Records.Clear();
        SummaryText = LocalizationService.Instance["Lbl_Running"];
        AppServices.Current.AddRecentTarget(Query);
        _cts = new CancellationTokenSource();

        string? serverIp = !string.IsNullOrWhiteSpace(CustomServerIp)
            ? CustomServerIp.Trim()
            : DnsLookupService.PresetServers.FirstOrDefault(p => p.Label == SelectedServerPreset).ServerIp;

        try
        {
            var res = await AppServices.Current.Dns.LookupAsync(Query, SelectedRecordType, serverIp, 5000, _cts.Token);
            if (!res.IsSuccess)
            {
                SummaryText = $"Error ({res.ResponseCode}): {res.Error}";
                return;
            }

            foreach (var r in res.Records) Records.Add(r);
            SummaryText = $"Server: {res.NameServer}  •  {res.ResponseCode}  •  {res.Records.Count} record(s)  •  {res.DurationMs:F1} ms  (No Cache)";
        }
        catch (OperationCanceledException)
        {
            SummaryText = "Cancelled";
        }
        finally
        {
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void PingSelectedValue()
    {
        if (SelectedRecord is not null && !string.IsNullOrWhiteSpace(SelectedRecord.Value))
            AppServices.Current.NavigateTo("Ping", SelectedRecord.Value, autoStart: true);
    }

    [RelayCommand]
    private void WhoisSelectedValue()
    {
        if (SelectedRecord is not null && !string.IsNullOrWhiteSpace(SelectedRecord.Value))
            AppServices.Current.NavigateTo("Whois", SelectedRecord.Value, autoStart: true);
    }

    [RelayCommand]
    private void Export() => AppServices.ExportWithDialog(Records, "dns_lookup", $"DNS Lookup {Query}");
}
