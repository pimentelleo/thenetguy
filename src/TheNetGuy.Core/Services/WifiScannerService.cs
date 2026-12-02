using TheNetGuy.Core.Interop;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class WifiScannerService
{
    private readonly OuiLookupService _oui;

    public WifiScannerService(OuiLookupService oui) => _oui = oui;

    public async Task<WifiScanReport> ScanAsync(bool triggerActiveScan = true, CancellationToken ct = default)
    {
        return await Task.Run(() => WlanNative.ScanAccessPoints(_oui, triggerActiveScan, ct), ct);
    }

    public Task<(bool Success, string? Error)> EnableWifiRadioAsync(CancellationToken ct = default)
        => Task.Run(WlanNative.TryEnableSoftwareRadio, ct);

    public WifiConnectionSnapshot? GetCurrentConnection() => WlanNative.GetCurrentConnection();

    /// <summary>
    /// Recommends the least-congested non-overlapping channel for 2.4 GHz (1, 6, 11), 5 GHz, or 6 GHz.
    /// </summary>
    public static int RecommendBestChannel(IEnumerable<WifiAccessPoint> aps, string band)
    {
        var bandAps = aps.Where(a => a.Band == band && a.Channel > 0).ToList();
        int[] candidates = band switch
        {
            "2.4 GHz" => [1, 6, 11],
            "6 GHz" => [5, 21, 37, 53, 69, 85, 101, 117],
            _ => [36, 40, 44, 48, 149, 153, 157, 161]
        };

        int bestChannel = candidates[0];
        double lowestScore = double.MaxValue;

        foreach (var ch in candidates)
        {
            double interference = 0;
            foreach (var ap in bandAps)
            {
                int dist = Math.Abs(ap.Channel - ch);
                double signalWeight = Math.Max(1, 100 + ap.RssiDbm); // stronger AP = more interference
                if (band == "2.4 GHz")
                {
                    if (dist == 0) interference += signalWeight * 2.0;
                    else if (dist <= 4) interference += signalWeight * (1.0 - dist / 5.0);
                }
                else
                {
                    if (dist == 0) interference += signalWeight * 2.0;
                    else if (dist <= 4) interference += signalWeight * 0.5;
                }
            }

            if (interference < lowestScore)
            {
                lowestScore = interference;
                bestChannel = ch;
            }
        }

        return bestChannel;
    }
}
