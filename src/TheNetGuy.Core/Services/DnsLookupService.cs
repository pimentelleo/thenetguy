using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using DnsClient;
using DnsClient.Protocol;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class DnsLookupService
{
    public static readonly IReadOnlyList<(string Label, string ServerIp)> PresetServers =
    [
        ("System Default", ""),
        ("Cloudflare (1.1.1.1)", "1.1.1.1"),
        ("Google (8.8.8.8)", "8.8.8.8"),
        ("Quad9 (9.9.9.9)", "9.9.9.9"),
        ("OpenDNS (208.67.222.222)", "208.67.222.222"),
        ("AdGuard (94.140.14.14)", "94.140.14.14")
    ];

    public static readonly IReadOnlyList<string> SupportedRecordTypes =
        ["ALL", "A", "AAAA", "CNAME", "MX", "NS", "TXT", "SOA", "PTR", "SRV", "CAA", "ANY"];

    public async Task<DnsLookupResult> LookupAsync(
        string query,
        string recordType = "A",
        string? dnsServerIp = null,
        int timeoutMs = 4000,
        CancellationToken ct = default)
    {
        var cleanQuery = PingService.ExtractHost(query);
        var normalizedType = recordType.Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(cleanQuery))
            return new DnsLookupResult { IsSuccess = false, Error = "Domain or IP is required." };

        // Auto-convert IP to reverse lookup domain when PTR is requested
        if (normalizedType == "PTR" && IPAddress.TryParse(cleanQuery, out var parsedIp))
        {
            cleanQuery = ToReverseDnsName(parsedIp);
        }

        LookupClient client;
        try
        {
            LookupClientOptions options;
            if (!string.IsNullOrWhiteSpace(dnsServerIp) && IPAddress.TryParse(dnsServerIp.Trim(), out var serverAddr))
            {
                options = new LookupClientOptions(serverAddr);
            }
            else
            {
                options = new LookupClientOptions();
            }

            // CRITICAL: Never cache DNS answers locally — always query the target server directly!
            options.UseCache = false;
            options.UseTcpFallback = true;
            options.Timeout = TimeSpan.FromMilliseconds(Math.Clamp(timeoutMs, 1000, 15000));
            options.Retries = 1;
            client = new LookupClient(options);
        }
        catch (Exception ex)
        {
            return new DnsLookupResult { Query = cleanQuery, QueryType = normalizedType, IsSuccess = false, Error = ex.Message };
        }

        var sw = Stopwatch.StartNew();
        try
        {
            if (normalizedType == "ALL")
            {
                var types = new[] { QueryType.A, QueryType.AAAA, QueryType.CNAME, QueryType.MX, QueryType.NS, QueryType.TXT, QueryType.SOA };
                var tasks = types.Select(t => client.QueryAsync(cleanQuery, t, cancellationToken: ct)).ToArray();
                var responses = await Task.WhenAll(tasks);
                sw.Stop();

                var allRecords = new List<DnsRecordEntry>();
                string serverUsed = responses.FirstOrDefault()?.NameServer?.ToString() ?? (dnsServerIp ?? "System");
                foreach (var resp in responses)
                {
                    if (!resp.HasError)
                        allRecords.AddRange(ConvertRecords(resp.Answers));
                }

                return new DnsLookupResult
                {
                    Query = cleanQuery,
                    QueryType = "ALL",
                    NameServer = serverUsed,
                    DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                    IsSuccess = true,
                    ResponseCode = "NoError",
                    Records = allRecords
                };
            }

            var qt = ParseQueryType(normalizedType);
            var response = await client.QueryAsync(cleanQuery, qt, cancellationToken: ct);
            sw.Stop();

            return new DnsLookupResult
            {
                Query = cleanQuery,
                QueryType = normalizedType,
                NameServer = response.NameServer?.ToString() ?? (dnsServerIp ?? "System"),
                DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                IsSuccess = !response.HasError,
                IsAuthoritative = response.Authorities.Count > 0,
                RecursionAvailable = response.Header.RecursionAvailable,
                ResponseCode = response.Header.ResponseCode.ToString(),
                Error = response.HasError ? response.ErrorMessage : null,
                Records = ConvertRecords(response.Answers)
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new DnsLookupResult
            {
                Query = cleanQuery,
                QueryType = normalizedType,
                NameServer = dnsServerIp ?? "System",
                DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                IsSuccess = false,
                Error = ex.Message
            };
        }
    }

    private static List<DnsRecordEntry> ConvertRecords(IReadOnlyList<DnsResourceRecord> answers)
    {
        var list = new List<DnsRecordEntry>(answers.Count);
        foreach (var rec in answers)
        {
            string value;
            int? priority = null;
            switch (rec)
            {
                case ARecord a:
                    value = a.Address.ToString();
                    break;
                case AaaaRecord aaaa:
                    value = aaaa.Address.ToString();
                    break;
                case CNameRecord cname:
                    value = cname.CanonicalName.Value;
                    break;
                case MxRecord mx:
                    priority = mx.Preference;
                    value = mx.Exchange.Value;
                    break;
                case NsRecord ns:
                    value = ns.NSDName.Value;
                    break;
                case TxtRecord txt:
                    value = string.Join(" ", txt.Text);
                    break;
                case PtrRecord ptr:
                    value = ptr.PtrDomainName.Value;
                    break;
                case SoaRecord soa:
                    value = $"MNAME={soa.MName.Value} RNAME={soa.RName.Value} Serial={soa.Serial} Refresh={soa.Refresh} Retry={soa.Retry} Expire={soa.Expire} MinTTL={soa.Minimum}";
                    break;
                case SrvRecord srv:
                    priority = srv.Priority;
                    value = $"Weight={srv.Weight} Port={srv.Port} Target={srv.Target.Value}";
                    break;
                case CaaRecord caa:
                    value = $"{caa.Flags} {caa.Tag} \"{caa.Value}\"";
                    break;
                default:
                    value = rec.ToString() ?? string.Empty;
                    break;
            }

            list.Add(new DnsRecordEntry
            {
                Name = rec.DomainName.Value.TrimEnd('.'),
                RecordType = rec.RecordType.ToString(),
                Ttl = rec.TimeToLive,
                Priority = priority,
                Value = value
            });
        }
        return list;
    }

    public static string ToReverseDnsName(IPAddress ip)
    {
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            return $"{bytes[3]}.{bytes[2]}.{bytes[1]}.{bytes[0]}.in-addr.arpa";
        }
        else
        {
            var bytes = ip.GetAddressBytes();
            var nibbles = new List<char>(64);
            for (int i = bytes.Length - 1; i >= 0; i--)
            {
                nibbles.Add(GetHexChar(bytes[i] & 0x0F));
                nibbles.Add(GetHexChar((bytes[i] >> 4) & 0x0F));
            }
            return string.Join(".", nibbles) + ".ip6.arpa";
        }
    }

    private static char GetHexChar(int n) => (char)(n < 10 ? '0' + n : 'a' + (n - 10));

    private static QueryType ParseQueryType(string type) => type switch
    {
        "A" => QueryType.A,
        "AAAA" => QueryType.AAAA,
        "CNAME" => QueryType.CNAME,
        "MX" => QueryType.MX,
        "NS" => QueryType.NS,
        "TXT" => QueryType.TXT,
        "SOA" => QueryType.SOA,
        "PTR" => QueryType.PTR,
        "SRV" => QueryType.SRV,
        "CAA" => QueryType.CAA,
        "ANY" => QueryType.ANY,
        _ => QueryType.A
    };
}
