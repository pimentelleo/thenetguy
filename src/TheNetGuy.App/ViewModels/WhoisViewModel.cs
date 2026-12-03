using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class WhoisViewModel : ObservableObject, ITargetReceiver
{
    private CancellationTokenSource? _cts;

    public ObservableCollection<KeyValuePair<string, string>> SummaryFields { get; } = [];

    [ObservableProperty] private string _query = "github.com";
    [ObservableProperty] private string _customServer = string.Empty;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _serverChainText = string.Empty;
    [ObservableProperty] private string _rawOutput = string.Empty;
    [ObservableProperty] private string _statusText = string.Empty;

    public void ReceiveTarget(string target, string? secondary = null, bool autoStart = false)
    {
        Query = target;
        if (autoStart) _ = QueryAsync();
    }

    [RelayCommand]
    public async Task QueryAsync()
    {
        if (IsRunning || string.IsNullOrWhiteSpace(Query)) return;
        IsRunning = true;
        SummaryFields.Clear();
        RawOutput = string.Empty;
        StatusText = LocalizationService.Instance["Lbl_Running"];
        AppServices.Current.AddRecentTarget(Query);
        _cts = new CancellationTokenSource();

        try
        {
            var res = await AppServices.Current.Whois.QueryAsync(Query, CustomServer, _cts.Token);
            if (!res.IsSuccess)
            {
                StatusText = res.Error ?? "WHOIS lookup failed.";
                RawOutput = res.Error ?? string.Empty;
                return;
            }

            ServerChainText = res.ServerChain.Count > 0 ? string.Join(" → ", res.ServerChain) : res.ServerUsed;
            RawOutput = res.RawText;
            foreach (var kv in res.SummaryFields)
                SummaryFields.Add(kv);

            StatusText = $"{LocalizationService.Instance["Lbl_Done"]} ({res.ServerUsed})";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Cancelled";
        }
        finally
        {
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void CopyRaw()
    {
        if (!string.IsNullOrWhiteSpace(RawOutput))
            Clipboard.SetText(RawOutput);
    }

    [RelayCommand]
    private void Export()
    {
        AppServices.ExportWithDialog(
            SummaryFields.Select(kv => new { Field = kv.Key, kv.Value }).Append(new { Field = "RAW", Value = RawOutput }),
            "whois", $"WHOIS {Query}");
    }
}
