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
        var query = NormalizeWhoisQuery(input);
        if (string.IsNullOrWhiteSpace(query))
            return new WhoisResult { IsSuccess = false, Error = "Domain or IP address is required." };

        var chain = new List<string>();
        string bestResponse = string.Empty;
        string bestServer = string.Empty;

        try
        {
            string server = !string.IsNullOrWhiteSpace(customServer) ? customServer.Trim() : "whois.iana.org";
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Follow WHOIS referrals up to 4 hops (IANA -> Registry -> Registrar / RIR)
            for (int depth = 0; depth < 4; depth++)
            {
                if (!visited.Add(server))
                    break;

                string resp;
                try
                {
                    resp = await QueryTcpWhoisAsync(server, query, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // Keep earlier valid hop response (e.g. Verisign succeeded, registrar server timed out)
                    break;
                }

                chain.Add(server);
                if (!string.IsNullOrWhiteSpace(resp))
                {
                    bestResponse = resp;
                    bestServer = server;
                }

                if (!string.IsNullOrWhiteSpace(customServer))
                    break;

                var referral = ExtractReferralServer(resp);
                if (string.IsNullOrWhiteSpace(referral) || visited.Contains(referral))
                    break;

                server = referral;
            }

            if (!string.IsNullOrWhiteSpace(bestResponse) &&
                (!string.Equals(bestServer, "whois.iana.org", StringComparison.OrdinalIgnoreCase) ||
                 !string.IsNullOrWhiteSpace(customServer)))
            {
                return new WhoisResult
                {
                    Query = query,
                    ServerUsed = bestServer,
                    ServerChain = chain,
                    IsSuccess = true,
                    RawText = bestResponse,
                    SummaryFields = ParseSummaryFields(bestResponse)
                };
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Fall through to RDAP fallback (e.g., if firewall blocks TCP port 43)
        }

        var rdap = await QueryRdapFallbackAsync(query, ct);
        if (rdap.IsSuccess)
            return rdap;

        // If RDAP also failed but IANA returned something useful, return IANA's response
        if (!string.IsNullOrWhiteSpace(bestResponse))
        {
            return new WhoisResult
            {
                Query = query,
                ServerUsed = bestServer,
                ServerChain = chain,
                IsSuccess = true,
                RawText = bestResponse,
                SummaryFields = ParseSummaryFields(bestResponse)
            };
        }

        return rdap;
    }

    public static string NormalizeWhoisQuery(string input)
    {
        var q = PingService.ExtractHost(input).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(q))
            return string.Empty;

        if (!IPAddress.TryParse(q, out _) &&
            q.StartsWith("www.", StringComparison.OrdinalIgnoreCase) &&
            q.Count(c => c == '.') >= 2)
        {
            q = q[4..];
        }
        return q;
    }

    private static async Task<string> QueryTcpWhoisAsync(string server, string query, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(server, ct);
        if (addresses.Length == 0)
            throw new SocketException((int)SocketError.HostNotFound);

        // Prefer IPv4 first: many dual-stack ISPs drop TCP/43 over IPv6 while IPv4 responds in <200ms
        var ordered = addresses
            .OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
            .ToArray();

        TcpClient? connectedClient = null;
        Exception? lastConnectError = null;

        foreach (var addr in ordered)
        {
            ct.ThrowIfCancellationRequested();
            var candidate = new TcpClient(addr.AddressFamily);
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(3500);
            try
            {
                await candidate.ConnectAsync(addr, 43, connectCts.Token);
                connectedClient = candidate;
                break;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                candidate.Dispose();
                throw;
            }
            catch (Exception ex)
            {
                candidate.Dispose();
                lastConnectError = ex;
            }
        }

        if (connectedClient is null)
            throw lastConnectError ?? new TimeoutException($"Unable to connect to {server}:43.");

        using (connectedClient)
        await using (var stream = connectedClient.GetStream())
        {
            using var ioCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            ioCts.CancelAfter(6000);

            string formattedQuery = server switch
            {
                var s when s.Contains("arin.net", StringComparison.OrdinalIgnoreCase) => $"n + {query}\r\n",
                var s when s.Contains("verisign-grs.com", StringComparison.OrdinalIgnoreCase) => $"domain {query}\r\n",
                _ => $"{query}\r\n"
            };

            var reqBytes = Encoding.UTF8.GetBytes(formattedQuery);
            await stream.WriteAsync(reqBytes, ioCts.Token);
            await stream.FlushAsync(ioCts.Token);

            using var ms = new MemoryStream();
            var buf = new byte[4096];
            int read;
            while ((read = await stream.ReadAsync(buf, ioCts.Token)) > 0)
                ms.Write(buf, 0, read);

            return DecodeWhoisText(ms.ToArray());
        }
    }

    private static string DecodeWhoisText(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // Some registries (e.g. whois.registro.br) send ISO-8859-1 (Latin-1)
            return Encoding.Latin1.GetString(bytes);
        }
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
            var root = doc.RootElement;
            var formatted = JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true });
            var summary = new List<KeyValuePair<string, string>>();
            if (root.TryGetProperty("ldhName", out var ldh))
                summary.Add(new("Domain", ldh.GetString() ?? query));
            if (root.TryGetProperty("name", out var name))
                summary.Add(new("NetName", name.GetString() ?? ""));
            if (root.TryGetProperty("country", out var ctry))
                summary.Add(new("Country", ctry.GetString() ?? ""));
            if (root.TryGetProperty("events", out var events) && events.ValueKind == JsonValueKind.Array)
            {
                foreach (var ev in events.EnumerateArray())
                {
                    var action = ev.TryGetProperty("eventAction", out var a) ? a.GetString() : null;
                    var date = ev.TryGetProperty("eventDate", out var d) ? d.GetString() : null;
                    if (!string.IsNullOrEmpty(action) && !string.IsNullOrEmpty(date))
                        summary.Add(new(action, date));
                }
            }
            if (root.TryGetProperty("nameservers", out var nss) && nss.ValueKind == JsonValueKind.Array)
            {
                var nsList = nss.EnumerateArray()
                    .Select(n => n.TryGetProperty("ldhName", out var l) ? l.GetString() : null)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Take(6)
                    .ToList();
                if (nsList.Count > 0)
                    summary.Add(new("Name Servers", string.Join(", ", nsList)));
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
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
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
