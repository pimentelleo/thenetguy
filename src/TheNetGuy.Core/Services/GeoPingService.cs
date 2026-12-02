using System.Net.Http;
using System.Text;
using System.Text.Json;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

/// <summary>
/// Worldwide availability and latency testing powered by the public Globalping probe network (api.globalping.io).
/// </summary>
public sealed class GeoPingService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    static GeoPingService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("TheNetGuy/1.0 (+Windows)");
    }

    public static readonly IReadOnlyDictionary<string, object[]> LocationPresets = new Dictionary<string, object[]>
    {
        ["Global (12 Regions)"] =
        [
            new { magic = "BR", limit = 2 },
            new { magic = "US-East", limit = 2 },
            new { magic = "US-West", limit = 1 },
            new { magic = "GB", limit = 1 },
            new { magic = "DE", limit = 1 },
            new { magic = "FR", limit = 1 },
            new { magic = "JP", limit = 1 },
            new { magic = "SG", limit = 1 },
            new { magic = "AU", limit = 1 },
            new { magic = "ZA", limit = 1 }
        ],
        ["Brazil & LATAM"] =
        [
            new { magic = "BR", limit = 4 },
            new { magic = "AR", limit = 2 },
            new { magic = "CL", limit = 2 },
            new { magic = "CO", limit = 1 },
            new { magic = "MX", limit = 2 },
            new { magic = "US", limit = 1 }
        ],
        ["North America"] =
        [
            new { magic = "US-East", limit = 3 },
            new { magic = "US-West", limit = 3 },
            new { magic = "US-Central", limit = 2 },
            new { magic = "CA", limit = 2 }
        ],
        ["Europe"] =
        [
            new { magic = "GB", limit = 2 },
            new { magic = "DE", limit = 2 },
            new { magic = "FR", limit = 2 },
            new { magic = "NL", limit = 2 },
            new { magic = "ES", limit = 1 },
            new { magic = "SE", limit = 1 }
        ],
        ["Asia & Oceania"] =
        [
            new { magic = "JP", limit = 2 },
            new { magic = "SG", limit = 2 },
            new { magic = "IN", limit = 2 },
            new { magic = "KR", limit = 2 },
            new { magic = "AU", limit = 2 }
        ]
    };

    public async Task<(List<GeoPingProbeResult> Results, string? Error)> RunGeoPingAsync(
        string target,
        string presetName = "Global (12 Regions)",
        string? customLocations = null,
        int packets = 3,
        CancellationToken ct = default)
    {
        var host = PingService.ExtractHost(target);
        if (string.IsNullOrWhiteSpace(host))
            return ([], "Target host is required.");

        object[] locations;
        if (!string.IsNullOrWhiteSpace(customLocations))
        {
            locations = customLocations
                .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries)
                .Select(loc => (object)new { magic = loc.Trim(), limit = 2 })
                .ToArray();
        }
        else if (!LocationPresets.TryGetValue(presetName, out locations!))
        {
            locations = LocationPresets["Global (12 Regions)"];
        }

        var payload = new
        {
            type = "ping",
            target = host,
            locations,
            measurementOptions = new { packets = Math.Clamp(packets, 1, 10) }
        };

        try
        {
            var json = JsonSerializer.Serialize(payload);
            using var postContent = new StringContent(json, Encoding.UTF8, "application/json");
            using var createResp = await Http.PostAsync("https://api.globalping.io/v1/measurements", postContent, ct);
            var createBody = await createResp.Content.ReadAsStringAsync(ct);

            if (!createResp.IsSuccessStatusCode)
                return ([], $"Globalping API error ({(int)createResp.StatusCode}): {ExtractErrorMessage(createBody)}");

            using var createDoc = JsonDocument.Parse(createBody);
            var measurementId = createDoc.RootElement.GetProperty("id").GetString();
            if (string.IsNullOrWhiteSpace(measurementId))
                return ([], "Invalid measurement response from Globalping.");

            // Poll until finished (max ~20 seconds)
            for (int attempt = 0; attempt < 25; attempt++)
            {
                await Task.Delay(attempt == 0 ? 700 : 800, ct);
                using var pollResp = await Http.GetAsync($"https://api.globalping.io/v1/measurements/{measurementId}", ct);
                if (!pollResp.IsSuccessStatusCode)
                    continue;

                var pollBody = await pollResp.Content.ReadAsStringAsync(ct);
                using var pollDoc = JsonDocument.Parse(pollBody);
                var root = pollDoc.RootElement;
                var status = root.TryGetProperty("status", out var st) ? st.GetString() : "in-progress";

                if (status == "finished" || attempt == 24)
                {
                    return (ParseMeasurementResults(root), null);
                }
            }

            return ([], "Measurement timed out.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ([], ex.Message);
        }
    }

    private static List<GeoPingProbeResult> ParseMeasurementResults(JsonElement root)
    {
        var list = new List<GeoPingProbeResult>();
        if (!root.TryGetProperty("results", out var resultsArr) || resultsArr.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var item in resultsArr.EnumerateArray())
        {
            var probe = item.TryGetProperty("probe", out var p) ? p : default;
            var res = item.TryGetProperty("result", out var r) ? r : default;
            var stats = res.ValueKind == JsonValueKind.Object && res.TryGetProperty("stats", out var s) ? s : default;

            var entry = new GeoPingProbeResult
            {
                Continent = GetString(probe, "continent"),
                Country = GetString(probe, "country"),
                City = GetString(probe, "city"),
                Network = GetString(probe, "network"),
                Asn = probe.ValueKind == JsonValueKind.Object && probe.TryGetProperty("asn", out var asn) && asn.ValueKind == JsonValueKind.Number ? asn.GetInt32() : 0,
                Status = GetString(res, "status"),
                ResolvedAddress = GetString(res, "resolvedAddress"),
                RawOutput = GetString(res, "rawOutput"),
                MinMs = GetNullableDouble(stats, "min"),
                AvgMs = GetNullableDouble(stats, "avg"),
                MaxMs = GetNullableDouble(stats, "max"),
                LossPercent = GetNullableDouble(stats, "loss") ?? 100.0
            };
            list.Add(entry);
        }

        return list.OrderBy(r => r.AvgMs ?? double.MaxValue).ToList();
    }

    private static string GetString(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? (v.GetString() ?? string.Empty)
            : string.Empty;

    private static double? GetNullableDouble(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? Math.Round(v.GetDouble(), 2)
            : null;

    private static string ExtractErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var msg))
                return msg.GetString() ?? body;
        }
        catch { }
        return body.Length > 200 ? body[..200] : body;
    }
}
