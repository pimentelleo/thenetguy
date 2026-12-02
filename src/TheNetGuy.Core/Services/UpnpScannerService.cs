using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class UpnpScannerService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };

    public static readonly IReadOnlyList<string> SearchTargets =
    [
        "ssdp:all",
        "upnp:rootdevice",
        "urn:schemas-upnp-org:device:InternetGatewayDevice:1",
        "urn:schemas-upnp-org:device:MediaServer:1",
        "urn:schemas-upnp-org:device:MediaRenderer:1",
        "urn:dial-multiscreen-org:service:dial:1"
    ];

    public async Task<List<UpnpDeviceInfo>> DiscoverAsync(
        string searchTarget = "ssdp:all",
        int listenSeconds = 4,
        CancellationToken ct = default)
    {
        var rawHits = new ConcurrentDictionary<string, (string Ip, string Location, string Server, string St, string Usn)>(
            StringComparer.OrdinalIgnoreCase);

        var msearch = Encoding.ASCII.GetBytes(
            "M-SEARCH * HTTP/1.1\r\n" +
            "HOST: 239.255.255.250:1900\r\n" +
            "MAN: \"ssdp:discover\"\r\n" +
            $"MX: {Math.Clamp(listenSeconds - 1, 1, 5)}\r\n" +
            $"ST: {searchTarget}\r\n" +
            "USER-AGENT: Windows/11 UPnP/1.1 TheNetGuy/1.0\r\n\r\n");

        var localBindIps = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(u => u.Address)
            .Distinct()
            .ToList();

        if (localBindIps.Count == 0)
            localBindIps.Add(IPAddress.Any);

        var multicastEndpoint = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
        using var listenCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        listenCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(listenSeconds, 2, 12)));

        var probeTasks = localBindIps.Select(async localIp =>
        {
            using var udp = new UdpClient();
            try
            {
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(localIp, 0));
                udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 4);

                // Send twice to mitigate UDP loss
                await udp.SendAsync(msearch, msearch.Length, multicastEndpoint);
                await Task.Delay(150, listenCts.Token);
                await udp.SendAsync(msearch, msearch.Length, multicastEndpoint);

                while (!listenCts.IsCancellationRequested)
                {
                    var result = await udp.ReceiveAsync(listenCts.Token);
                    var text = Encoding.UTF8.GetString(result.Buffer);
                    var headers = ParseSsdpHeaders(text);
                    var location = headers.GetValueOrDefault("LOCATION", "");
                    var usn = headers.GetValueOrDefault("USN", "");
                    var key = !string.IsNullOrEmpty(location) ? location : $"{result.RemoteEndPoint.Address}|{usn}";
                    rawHits.TryAdd(key, (
                        result.RemoteEndPoint.Address.ToString(),
                        location,
                        headers.GetValueOrDefault("SERVER", ""),
                        headers.GetValueOrDefault("ST", searchTarget),
                        usn));
                }
            }
            catch (OperationCanceledException) { /* normal end of listen window */ }
            catch { /* interface might not support multicast */ }
        }).ToArray();

        await Task.WhenAll(probeTasks);

        // Fetch XML description for each discovered device in parallel
        var deviceTasks = rawHits.Values.Select(async hit =>
        {
            var dev = new UpnpDeviceInfo
            {
                IpAddress = hit.Ip,
                LocationUrl = hit.Location,
                ServerHeader = hit.Server,
                SearchTarget = hit.St,
                Udn = hit.Usn,
                FriendlyName = hit.Ip
            };

            if (!string.IsNullOrWhiteSpace(hit.Location))
            {
                await EnrichFromXmlDescriptionAsync(dev, ct);
            }
            return dev;
        }).ToArray();

        var devices = await Task.WhenAll(deviceTasks);
        return devices
            .GroupBy(d => !string.IsNullOrEmpty(d.Udn) ? d.Udn : d.LocationUrl, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(d => d.FriendlyName)
            .ToList();
    }

    public static Dictionary<string, string> ParseSsdpHeaders(string response)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in response.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = line.IndexOf(':');
            if (colon > 0)
            {
                var k = line[..colon].Trim();
                var v = line[(colon + 1)..].Trim();
                dict[k] = v;
            }
        }
        return dict;
    }

    private static async Task EnrichFromXmlDescriptionAsync(UpnpDeviceInfo dev, CancellationToken ct)
    {
        try
        {
            var xmlStr = await Http.GetStringAsync(dev.LocationUrl, ct);
            ParseDeviceXml(xmlStr, dev);
        }
        catch { /* device may not serve description XML */ }
    }

    public static void ParseDeviceXml(string xmlContent, UpnpDeviceInfo dev)
    {
        var doc = XDocument.Parse(xmlContent);
        var deviceEl = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "device");
        if (deviceEl is null) return;

        string GetChild(string localName)
            => deviceEl.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value.Trim() ?? string.Empty;

        var friendly = GetChild("friendlyName");
        if (!string.IsNullOrEmpty(friendly)) dev.FriendlyName = friendly;
        dev.Manufacturer = GetChild("manufacturer");
        dev.ModelName = GetChild("modelName");
        dev.ModelNumber = GetChild("modelNumber");
        dev.DeviceType = ShortenUrn(GetChild("deviceType"));
        var udn = GetChild("UDN");
        if (!string.IsNullOrEmpty(udn)) dev.Udn = udn;

        var pres = GetChild("presentationURL");
        if (!string.IsNullOrEmpty(pres))
        {
            if (Uri.TryCreate(pres, UriKind.Absolute, out _))
                dev.PresentationUrl = pres;
            else if (Uri.TryCreate(dev.LocationUrl, UriKind.Absolute, out var baseUri) &&
                     Uri.TryCreate(baseUri, pres, out var resolved))
                dev.PresentationUrl = resolved.ToString();
        }

        dev.Services = doc.Descendants()
            .Where(e => e.Name.LocalName == "serviceType")
            .Select(e => ShortenUrn(e.Value.Trim()))
            .Where(s => !string.IsNullOrEmpty(s))
            .Distinct()
            .ToList();
    }

    private static string ShortenUrn(string urn)
    {
        if (string.IsNullOrWhiteSpace(urn)) return string.Empty;
        var parts = urn.Split(':');
        return parts.Length >= 4 ? $"{parts[^2]}:v{parts[^1]}" : urn;
    }
}
