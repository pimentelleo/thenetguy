using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed partial class WhoisService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    static WhoisService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("TheNetGuy/1.0 (+Windows)");
    }

    public async Task<WhoisResult> QueryAsync(string input, string? customServer = null, CancellationToken ct = default)
    {
        var query = PingService.ExtractHost(input).Trim();
        if (string.IsNullOrWhiteSpace(query))
            return new WhoisResult { IsSuccess = false, Error = "Domain or IP address is required." };

        var chain = new List<string>();
        try
        {
            string server = !string.IsNullOrWhiteSpace(customServer) ? customServer.Trim() : "whois.iana.org";
            string rawResponse = string.Empty;
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Follow WHOIS referrals up to 4 hops (IANA -> Registry -> Registrar / RIR)
            for (int depth = 0; depth < 4; depth++)
            {
                if (!visited.Add(server))
                    break;

                chain.Add(server);
                var resp = await QueryTcpWhoisAsync(server, query, ct);
                if (!string.IsNullOrWhiteSpace(resp))
                    rawResponse = resp;

                if (!string.IsNullOrWhiteSpace(customServer))
                    break;

                var referral = ExtractReferralServer(resp);
                if (string.IsNullOrWhiteSpace(referral) || visited.Contains(referral))
                    break;

                server = referral;
            }

            if (!string.IsNullOrWhiteSpace(rawResponse))
            {
                return new WhoisResult
                {
                    Query = query,
                    ServerUsed = chain.LastOrDefault() ?? server,
                    ServerChain = chain,
                    IsSuccess = true,
                    RawText = rawResponse,
                    SummaryFields = ParseSummaryFields(rawResponse)
                };
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Fall through to RDAP fallback (e.g., if corporate firewall blocks TCP port 43)
        }

        return await QueryRdapFallbackAsync(query, ct);
    }

    private static async Task<string> QueryTcpWhoisAsync(string server, string query, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(8000);
        using var client = new TcpClient();
        await client.ConnectAsync(server, 43, cts.Token);

        await using var stream = client.GetStream();
        var formattedQuery = server.Contains("arin.net", StringComparison.OrdinalIgnoreCase)
            ? $"n + {query}\r\n"
            : $"{query}\r\n";

        var reqBytes = Encoding.UTF8.GetBytes(formattedQuery);
        await stream.WriteAsync(reqBytes, cts.Token);
        await stream.FlushAsync(cts.Token);

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(cts.Token);
    }

    public static string? ExtractReferralServer(string response)
    {
        if (string.IsNullOrWhiteSpace(response))
            return null;

        foreach (var rawLine in response.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith('#') || line.StartsWith('%'))
                continue;

            var m = ReferralRegex().Match(line);
            if (m.Success)
            {
                var candidate = m.Groups[1].Value.Trim();
                candidate = candidate.Replace("whois://", "", StringComparison.OrdinalIgnoreCase)
                                     .Replace("http://", "", StringComparison.OrdinalIgnoreCase)
                                     .Replace("https://", "", StringComparison.OrdinalIgnoreCase)
                                     .TrimEnd('/');
                var colon = candidate.IndexOf(':');
                if (colon > 0) candidate = candidate[..colon];
                if (candidate.Contains('.') && !candidate.Contains(' '))
                    return candidate;
            }
        }
        return null;
    }

    public static List<KeyValuePair<string, string>> ParseSummaryFields(string raw)
    {
        var summary = new List<KeyValuePair<string, string>>();
        var keysOfInterest = new (string Label, string[] Patterns)[]
        {
            ("Domain / NetName", ["Domain Name:", "domain:", "NetName:", "netname:"]),
            ("Registrar / Org", ["Registrar:", "OrgName:", "org-name:", "owner:", "Organization:"]),
            ("Created", ["Creation Date:", "created:", "RegDate:"]),
            ("Updated", ["Updated Date:", "changed:", "Updated:", "last-modified:"]),
            ("Expires", ["Registry Expiry Date:", "Registrar Registration Expiration Date:", "expires:", "Expiration Date:"]),
            ("Country", ["Country:", "country:", "Registrant Country:"]),
            ("CIDR / Range", ["CIDR:", "inetnum:", "NetRange:"]),
            ("Status", ["Domain Status:", "status:"])
        };

        var lines = raw.Split('\n').Select(l => l.Trim()).ToList();
        var nameServers = new List<string>();

        foreach (var (label, patterns) in keysOfInterest)
        {
            foreach (var line in lines)
            {
                if (line.StartsWith('#') || line.StartsWith('%')) continue;
                var match = patterns.FirstOrDefault(p => line.StartsWith(p, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    var val = line[match.Length..].Trim();
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        var spaceUrl = val.IndexOf(" https://", StringComparison.OrdinalIgnoreCase);
                        if (spaceUrl > 0) val = val[..spaceUrl].Trim();
                        summary.Add(new KeyValuePair<string, string>(label, val));
                        break;
                    }
                }
            }
        }

        foreach (var line in lines)
        {
            if (line.StartsWith("Name Server:", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("nserver:", StringComparison.OrdinalIgnoreCase))
            {
                var idx = line.IndexOf(':');
                var ns = line[(idx + 1)..].Trim().Split(' ')[0].ToLowerInvariant();
                if (!string.IsNullOrWhiteSpace(ns) && !nameServers.Contains(ns))
                    nameServers.Add(ns);
            }
        }

        if (nameServers.Count > 0)
            summary.Add(new KeyValuePair<string, string>("Name Servers", string.Join(", ", nameServers.Take(6))));

        return summary;
    }

    private static async Task<WhoisResult> QueryRdapFallbackAsync(string query, CancellationToken ct)
    {
        bool isIp = IPAddress.TryParse(query, out _);
        string url = isIp ? $"https://rdap.org/ip/{query}" : $"https://rdap.org/domain/{query}";
        try
        {
            using var resp = await Http.GetAsync(url, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new WhoisResult
                {
                    Query = query,
                    UsedRdapFallback = true,
                    IsSuccess = false,
                    Error = $"WHOIS port 43 unreachable and RDAP returned HTTP {(int)resp.StatusCode}."
                };
            }

            using var doc = JsonDocument.Parse(body);
            var formatted = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
            var summary = new List<KeyValuePair<string, string>>();
            if (doc.RootElement.TryGetProperty("ldhName", out var ldh))
                summary.Add(new("Domain", ldh.GetString() ?? query));
            if (doc.RootElement.TryGetProperty("name", out var name))
                summary.Add(new("NetName", name.GetString() ?? ""));
            if (doc.RootElement.TryGetProperty("country", out var ctry))
                summary.Add(new("Country", ctry.GetString() ?? ""));
            if (doc.RootElement.TryGetProperty("events", out var events) && events.ValueKind == JsonValueKind.Array)
            {
                foreach (var ev in events.EnumerateArray())
                {
                    var action = ev.TryGetProperty("eventAction", out var a) ? a.GetString() : null;
                    var date = ev.TryGetProperty("eventDate", out var d) ? d.GetString() : null;
                    if (!string.IsNullOrEmpty(action) && !string.IsNullOrEmpty(date))
                        summary.Add(new(action, date));
                }
            }

            return new WhoisResult
            {
                Query = query,
                ServerUsed = "rdap.org (RDAP Fallback)",
                ServerChain = ["rdap.org"],
                UsedRdapFallback = true,
                IsSuccess = true,
                RawText = formatted,
                SummaryFields = summary
            };
        }
        catch (Exception ex)
        {
            return new WhoisResult
            {
                Query = query,
                UsedRdapFallback = true,
                IsSuccess = false,
                Error = ex.Message
            };
        }
    }

    [GeneratedRegex(@"^(?:refer|whois|Registrar WHOIS Server|ReferralServer)\s*:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ReferralRegex();
}
