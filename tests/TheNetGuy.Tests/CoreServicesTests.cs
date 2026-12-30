using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using TheNetGuy.Core.Interop;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.Tests;

public sealed class CoreServicesTests
{
    [Fact]
    public void IpCalculator_IPv4_StandardAndEdgeCases()
    {
        var r24 = IpCalculatorService.CalculateIPv4("192.168.10.42/24");
        Assert.True(r24.IsValid);
        Assert.Equal("192.168.10.0/24", r24.CidrNotation);
        Assert.Equal("192.168.10.0", r24.NetworkAddress);
        Assert.Equal("192.168.10.255", r24.BroadcastAddress);
        Assert.Equal("192.168.10.1", r24.FirstUsableHost);
        Assert.Equal("192.168.10.254", r24.LastUsableHost);
        Assert.Equal(256UL, r24.TotalAddresses);
        Assert.Equal(254UL, r24.UsableHosts);
        Assert.Equal("255.255.255.0", r24.SubnetMask);
        Assert.Equal("0.0.0.255", r24.WildcardMask);
        Assert.Contains("Private", r24.AddressScope);

        // RFC 3021 /31 point-to-point
        var r31 = IpCalculatorService.CalculateIPv4("10.0.0.0", 31);
        Assert.Equal(2UL, r31.UsableHosts);
        Assert.Equal("10.0.0.0", r31.FirstUsableHost);
        Assert.Equal("10.0.0.1", r31.LastUsableHost);

        // /32 host route
        var r32 = IpCalculatorService.CalculateIPv4("8.8.8.8/32");
        Assert.Equal(1UL, r32.UsableHosts);
        Assert.Contains("Public", r32.AddressScope);

        // Split /24 into /26 (4 subnets)
        var splits = IpCalculatorService.SplitIPv4Subnet("192.168.1.0/24", 26);
        Assert.Equal(4, splits.Count);
        Assert.Equal("192.168.1.0/26", splits[0].Cidr);
        Assert.Equal("192.168.1.192/26", splits[3].Cidr);
        Assert.Equal(62UL, splits[0].UsableHosts);
    }

    [Fact]
    public void IpCalculator_IPv6_CalculatesExpandedRangeAndScope()
    {
        var r = IpCalculatorService.CalculateIPv6("2001:db8:85a3::8a2e:370:7334/64");
        Assert.True(r.IsValid);
        Assert.Equal("2001:0db8:85a3:0000:0000:8a2e:0370:7334", r.ExpandedAddress);
        Assert.Equal("2001:db8:85a3::/64", r.NetworkPrefix);
        Assert.Equal("2001:db8:85a3::", r.FirstAddress);
        Assert.Equal("2001:db8:85a3:0:ffff:ffff:ffff:ffff", r.LastAddress);
        Assert.Contains("Global Unicast", r.AddressScope);
        Assert.EndsWith(".ip6.arpa", r.ReverseDnsZone);
    }

    [Fact]
    public void OuiLookup_LoadsEmbeddedFullDatabaseAndDetectsRandomizedMac()
    {
        var oui = new OuiLookupService();
        Assert.True(oui.EntryCount > 30000, $"Expected >30,000 OUI entries, got {oui.EntryCount}");

        Assert.Equal("AA:BB:CC:DD:EE:FF", OuiLookupService.NormalizeMac("aa-bb-cc-dd-ee-ff"));
        // VMware well-known OUI 00:50:56
        Assert.Contains("VMware", oui.LookupVendor("00:50:56:12:34:56"), StringComparison.OrdinalIgnoreCase);
        // Locally administered bit set (0x02) on unallocated prefix -> Private / Randomized MAC
        Assert.Equal("Private / Randomized MAC", oui.LookupVendor("02:DE:AD:BE:EF:01"));
    }

    [Fact]
    public void WakeOnLan_BuildsValid102And108ByteMagicPackets()
    {
        var pkt = WakeOnLanService.BuildMagicPacket("AA:BB:CC:DD:EE:FF");
        Assert.Equal(102, pkt.Length);
        Assert.All(pkt[..6], b => Assert.Equal(0xFF, b));
        for (int i = 0; i < 16; i++)
        {
            Assert.Equal(0xAA, pkt[6 + i * 6]);
            Assert.Equal(0xFF, pkt[6 + i * 6 + 5]);
        }

        var securePkt = WakeOnLanService.BuildMagicPacket("AA-BB-CC-DD-EE-FF", "01:02:03:04:05:06");
        Assert.Equal(108, securePkt.Length);
        Assert.Equal(0x06, securePkt[107]);

        Assert.Throws<ArgumentException>(() => WakeOnLanService.BuildMagicPacket("INVALID"));
    }

    [Fact]
    public void WellKnownPorts_ParsesComplexSpecs()
    {
        var ports = WellKnownPorts.ParsePortSpecification("443, 80, 8000-8002, 80, 22");
        Assert.Equal([22, 80, 443, 8000, 8001, 8002], ports);
        Assert.Equal("HTTPS", WellKnownPorts.GetServiceName(443));
        Assert.Equal("iPerf3", WellKnownPorts.GetServiceName(5201));
    }

    [Fact]
    public void LanScanner_ExpandsCidrAndRange()
    {
        var cidr = LanScannerService.ExpandTargetRange("192.168.5.0/29");
        Assert.Equal(6, cidr.Count);
        Assert.Equal("192.168.5.1", cidr[0].ToString());
        Assert.Equal("192.168.5.6", cidr[^1].ToString());

        var range = LanScannerService.ExpandTargetRange("10.0.0.10-15");
        Assert.Equal(6, range.Count);
        Assert.Equal("10.0.0.15", range[^1].ToString());
    }

    [Fact]
    public void Whois_ExtractsReferralAndSummaryFields()
    {
        const string ianaResp = "% IANA WHOIS\nrefer:        whois.verisign-grs.com\ndomain:       COM\n";
        Assert.Equal("whois.verisign-grs.com", WhoisService.ExtractReferralServer(ianaResp));

        const string sample = """
            Domain Name: EXAMPLE.COM
            Registrar: Example Registrar Inc.
            Creation Date: 1995-08-14T04:00:00Z
            Name Server: NS1.EXAMPLE.COM
            Name Server: NS2.EXAMPLE.COM
            """;
        var fields = WhoisService.ParseSummaryFields(sample);
        Assert.Contains(fields, kv => kv.Key.Contains("Registrar") && kv.Value == "Example Registrar Inc.");
        Assert.Contains(fields, kv => kv.Key == "Name Servers" && kv.Value.Contains("ns1.example.com"));

        Assert.Equal("google.com", WhoisService.NormalizeWhoisQuery("https://www.google.com/search?q=1"));
        Assert.Equal("uol.com.br", WhoisService.NormalizeWhoisQuery("www.uol.com.br."));
        Assert.Equal("8.8.8.8", WhoisService.NormalizeWhoisQuery("8.8.8.8"));
    }

    [Fact]
    public void Upnp_ParsesSsdpHeadersAndXmlDescription()
    {
        const string ssdp = "HTTP/1.1 200 OK\r\nLOCATION: http://192.168.1.1:5000/rootDesc.xml\r\nSERVER: Linux UPnP/1.0\r\nST: upnp:rootdevice\r\n";
        var headers = UpnpScannerService.ParseSsdpHeaders(ssdp);
        Assert.Equal("http://192.168.1.1:5000/rootDesc.xml", headers["LOCATION"]);

        var dev = new UpnpDeviceInfo { LocationUrl = headers["LOCATION"] };
        const string xml = """
            <root xmlns="urn:schemas-upnp-org:device-1-0">
              <device>
                <deviceType>urn:schemas-upnp-org:device:InternetGatewayDevice:1</deviceType>
                <friendlyName>Home Fiber Router</friendlyName>
                <manufacturer>AcmeNet</manufacturer>
                <modelName>AX6000</modelName>
                <presentationURL>/admin</presentationURL>
                <serviceList>
                  <service><serviceType>urn:schemas-upnp-org:service:WANIPConnection:1</serviceType></service>
                </serviceList>
              </device>
            </root>
            """;
        UpnpScannerService.ParseDeviceXml(xml, dev);
        Assert.Equal("Home Fiber Router", dev.FriendlyName);
        Assert.Equal("AcmeNet", dev.Manufacturer);
        Assert.Equal("http://192.168.1.1:5000/admin", dev.PresentationUrl);
        Assert.Contains("WANIPConnection:v1", dev.Services);
    }

    [Fact]
    public void Bonjour_BuildsQueryAndParsesCompressedResponse()
    {
        var query = BonjourService.BuildPtrQueryPacket("_http._tcp.local", requestUnicastResponse: true);
        Assert.True(query.Length > 20);
        Assert.Equal(0x80, query[^2]); // QU bit set

        // Build minimal mDNS response with 1 A record for "printer.local" -> 192.168.1.50
        using var ms = new MemoryStream();
        ms.Write([0x00, 0x00, 0x84, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00]); // ANCOUNT=1
        ms.WriteByte(7); ms.Write(Encoding.ASCII.GetBytes("printer"));
        ms.WriteByte(5); ms.Write(Encoding.ASCII.GetBytes("local"));
        ms.WriteByte(0);
        ms.Write([0x00, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00, 0x78, 0x00, 0x04]); // TYPE A, RDLEN 4
        ms.Write([192, 168, 1, 50]);

        var hostIps = new ConcurrentDictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        BonjourService.ParseMdnsPacket(ms.ToArray(), new(), new(), new(), hostIps, new());
        Assert.True(hostIps.TryGetValue("printer.local", out var ips));
        Assert.Contains("192.168.1.50", ips);
    }

    [Fact]
    public void Wifi_FrequencyConversionAndChannelRecommendation()
    {
        Assert.Equal(360, WlanNative.GetBssEntryStructSize());
        Assert.Equal((6, "2.4 GHz"), WlanNative.FrequencyToChannelAndBand(2437));
        Assert.Equal((36, "5 GHz"), WlanNative.FrequencyToChannelAndBand(5180));
        Assert.Equal((149, "5 GHz"), WlanNative.FrequencyToChannelAndBand(5745));
        Assert.Equal((5, "6 GHz"), WlanNative.FrequencyToChannelAndBand(5975));

        var crowded = new List<WifiAccessPoint>
        {
            new() { Band = "2.4 GHz", Channel = 1, RssiDbm = -45 },
            new() { Band = "2.4 GHz", Channel = 6, RssiDbm = -50 }
        };
        Assert.Equal(11, WifiScannerService.RecommendBestChannel(crowded, "2.4 GHz"));
    }

    [Fact]
    public async Task PingAndPortScanner_VerifyLoopbackAndBannerGrab()
    {
        var ping = new PingService();
        var icmp = await ping.PingIcmpOnceAsync("127.0.0.1");
        Assert.True(icmp.Success);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int openPort = ((IPEndPoint)listener.LocalEndpoint).Port;

        var acceptTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes("SSH-2.0-TheNetGuyTest\r\n"));
        });

        var scanner = new PortScannerService();
        var scanRes = await scanner.ScanPortsAsync("127.0.0.1", [openPort], concurrency: 4, timeoutMs: 1500, grabBanner: true);
        await acceptTask;

        Assert.Single(scanRes);
        Assert.True(scanRes[0].IsOpen);
        Assert.Contains("SSH-2.0-TheNetGuyTest", scanRes[0].Banner);
    }

    [Fact]
    public async Task Iperf_NativeLoopbackTcpThroughput()
    {
        // Pick an ephemeral free port
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        var iperf = new IperfService();
        using var serverCts = new CancellationTokenSource();
        var serverTask = iperf.RunAsync(
            new IperfConfig { IsServerMode = true, Port = port, PreferExternalIperf3 = false },
            null, _ => { }, _ => { }, serverCts.Token);

        await Task.Delay(250);

        var intervals = new List<IperfIntervalResult>();
        await iperf.RunAsync(
            new IperfConfig { IsServerMode = false, Host = "127.0.0.1", Port = port, DurationSeconds = 2, ParallelStreams = 2, PreferExternalIperf3 = false },
            null, r => intervals.Add(r), _ => { });

        serverCts.Cancel();
        try { await serverTask; } catch { }

        Assert.NotEmpty(intervals);
        Assert.True(intervals.Sum(i => i.BytesTransferred) > 0);
        Assert.True(intervals.Max(i => i.Mbps) > 0);
    }

    [Fact]
    public async Task Connections_ReturnsLiveWindowsConnectionsWithPids()
    {
        var svc = new ConnectionsService();
        var list = await svc.GetActiveConnectionsAsync();
        Assert.NotEmpty(list);
        Assert.Contains(list, c => c.Protocol is "TCP" or "TCPv6" or "UDP" or "UDPv6");
    }

    [Fact]
    public void NetworkAdapterInfo_SeparatesIPv4AndIPv6GatewaysAndDns()
    {
        var adapter = new NetworkAdapterInfo
        {
            IPv4Addresses = ["192.168.100.5"],
            IPv4Gateways = ["192.168.100.1"],
            IPv4DnsServers = ["170.84.39.253", "170.84.39.254"],
            IPv6Addresses = ["2804:3180:10c0:1217::5", "fe80::1234%11"],
            IPv6Gateways = ["fe80::1%11"],
            IPv6DnsServers = ["fe80::1%11"]
        };

        Assert.Equal("192.168.100.1", adapter.PrimaryGateway);
        Assert.Equal("192.168.100.1", adapter.PrimaryIPv4Gateway);
        Assert.Equal("fe80::1%11", adapter.PrimaryIPv6Gateway);
        Assert.Equal("2804:3180:10c0:1217::5", adapter.PrimaryIPv6);
        Assert.Equal("fe80::1234%11", adapter.LinkLocalIPv6);

        var infoSvc = new NetworkInfoService(new OuiLookupService());
        var liveAdapters = infoSvc.GetAdapters(includeDown: false);
        foreach (var a in liveAdapters)
        {
            Assert.All(a.IPv4Gateways, g => Assert.DoesNotContain(':', g));
            Assert.All(a.IPv6Gateways, g => Assert.Contains(':', g));
            Assert.All(a.IPv4DnsServers, d => Assert.DoesNotContain(':', d));
            Assert.All(a.IPv6DnsServers, d => Assert.Contains(':', d));
        }
    }

    [Fact]
    public void AutoUpdate_ParsesSemVerReleaseJsonAndSha256Sums()
    {
        Assert.True(AutoUpdateService.TryParseSemVer("v1.2.3+abc123", out var v));
        Assert.Equal(new Version(1, 2, 3), v);

        const string sampleRelease = """
            {
              "tag_name": "v1.2.0",
              "name": "TheNetGuy v1.2.0",
              "body": "- Added auto updater",
              "html_url": "https://github.com/pimentelleo/thenetguy/releases/tag/v1.2.0",
              "published_at": "2026-12-03T12:00:00Z",
              "assets": [
                {
                  "name": "TheNetGuy-win-x64.exe",
                  "size": 78900000,
                  "digest": "sha256:abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789",
                  "browser_download_url": "https://github.com/pimentelleo/thenetguy/releases/download/v1.2.0/TheNetGuy-win-x64.exe"
                },
                {
                  "name": "SHA256SUMS.txt",
                  "browser_download_url": "https://github.com/pimentelleo/thenetguy/releases/download/v1.2.0/SHA256SUMS.txt"
                }
              ]
            }
            """;

        var newer = AutoUpdateService.ParseLatestReleaseJson(sampleRelease, new Version(1, 1, 0));
        Assert.True(newer.IsSuccess);
        Assert.True(newer.IsUpdateAvailable);
        Assert.Equal("1.2.0", newer.LatestVersion);
        Assert.Equal("abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789", newer.ExpectedSha256);

        var same = AutoUpdateService.ParseLatestReleaseJson(sampleRelease, new Version(1, 2, 0));
        Assert.True(same.IsSuccess);
        Assert.False(same.IsUpdateAvailable);

        const string sums = "9d9f3a71e23c7d8789ec05b327ba7e25fce6af7523b51e16d3e2f2a6a9cbcbd7  TheNetGuy-win-x64.exe\n";
        Assert.Equal("9d9f3a71e23c7d8789ec05b327ba7e25fce6af7523b51e16d3e2f2a6a9cbcbd7",
            AutoUpdateService.ParseSha256Sums(sums, "TheNetGuy-win-x64.exe"));
    }

    [Fact]
    public async Task Mtr_RunsLoopbackCyclesResetsStatsAndFormatsWinMtrReports()
    {
        var svc = new MtrService();
        var cfg = new MtrConfig
        {
            Target = "127.0.0.1",
            Protocol = TracerouteProtocol.Icmp,
            IpVersion = MtrIpVersionPreference.IPv4,
            MaxHops = 5,
            IntervalMs = 250,
            TimeoutMs = 1000,
            ResolveHostnames = false,
            EnrichGeoIp = false
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        MtrCycleSnapshot? lastSnap = null;
        int cycles = 0;

        await foreach (var snap in svc.RunMtrAsync(cfg, ct: cts.Token))
        {
            lastSnap = snap;
            cycles++;
            if (cycles == 2)
                svc.RequestStatsReset();
            if (cycles >= 3)
                break;
        }

        Assert.NotNull(lastSnap);
        Assert.Equal("127.0.0.1", lastSnap!.ResolvedIp);
        Assert.Single(lastSnap.Hops);
        Assert.Equal(1, lastSnap.Hops[0].HopNumber);
        Assert.Equal("127.0.0.1", lastSnap.Hops[0].IpAddress);
        Assert.Equal(1, lastSnap.Hops[0].Sent); // reset occurred after cycle 2
        Assert.Equal(1, lastSnap.Hops[0].Received);
        Assert.Equal(0.0, lastSnap.Hops[0].LossPercent);
        Assert.True(lastSnap.Hops[0].ReachedDestination);

        var txt = MtrService.FormatWinMtrText("127.0.0.1", "127.0.0.1", lastSnap.Hops, showHostnames: false);
        Assert.Contains("WinMTR statistics", txt);
        Assert.Contains("127.0.0.1", txt);

        var html = MtrService.FormatWinMtrHtml("127.0.0.1", "127.0.0.1", lastSnap.Hops, showHostnames: false);
        Assert.Contains("<table", html);
        Assert.Contains("loss-ok", html);
        Assert.Contains("127.0.0.1", html);
    }

    [Fact]
    public async Task LanSpeedTest_FullEndToEndClientServerAndDiscovery()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "TheNetGuyLanSpeedTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new StorageService(tmpDir);
            using var serverSvc = new LanSpeedTestService(store);
            using var clientSvc = new LanSpeedTestService(store);

            var serverUpdates = new List<LanServerStatusUpdate>();
            serverSvc.ServerStatusUpdated += u => { lock (serverUpdates) serverUpdates.Add(u); };

            // Bind ephemeral TCP port (0) + UDP discovery
            serverSvc.StartServer(port: 0, enableDiscovery: true);
            Assert.True(serverSvc.IsServerRunning);
            Assert.True(serverSvc.ListeningPort > 0);

            // Verify host:port parsing
            Assert.Equal(("192.168.1.50", 5252), LanSpeedTestService.ParseHostAndPort("192.168.1.50", 5252));
            Assert.Equal(("192.168.1.50", 6000), LanSpeedTestService.ParseHostAndPort("192.168.1.50:6000", 5252));
            Assert.Equal(("::1", 5252), LanSpeedTestService.ParseHostAndPort("[::1]:5252", 5252));

            // Verify UDP discovery payload parsing + live discovery
            var payload = LanSpeedTestService.BuildDiscoveryReplyPayload("inst1", "TEST-PC", serverSvc.ListeningPort, "1.3.0");
            var parsedPeer = LanSpeedTestService.ParseDiscoveryReply(payload, IPAddress.Parse("192.168.100.25"));
            Assert.NotNull(parsedPeer);
            Assert.Equal("TEST-PC", parsedPeer!.MachineName);
            Assert.Equal("192.168.100.25", parsedPeer.IpAddress);
            Assert.Equal(serverSvc.ListeningPort, parsedPeer.Port);

            var discovered = await clientSvc.DiscoverPeersAsync(listenMs: 800, includeSelf: true);
            Assert.Contains(discovered, p => p.Port == serverSvc.ListeningPort);

            // Run full Ping/Jitter + Download + Upload peer-to-peer test over loopback
            var phasesSeen = new HashSet<string>();
            var res = await clientSvc.RunClientTestAsync(
                new LanSpeedTestConfig
                {
                    Host = "127.0.0.1",
                    Port = serverSvc.ListeningPort,
                    ParallelStreams = 2,
                    PhaseDurationSeconds = 2
                },
                onLiveSample: (phase, _) => { lock (phasesSeen) phasesSeen.Add(phase); });

            Assert.Contains("LAN:", res.ServerName);
            Assert.Contains(Environment.MachineName, res.ServerName);
            Assert.True(res.PingMs >= 0);
            Assert.True(res.DownloadMbps > 10, $"Expected high loopback Download Mbps, got {res.DownloadMbps}");
            Assert.True(res.UploadMbps > 10, $"Expected high loopback Upload Mbps, got {res.UploadMbps}");
            Assert.Contains("Ping", phasesSeen);
            Assert.Contains("Download", phasesSeen);
            Assert.Contains("Upload", phasesSeen);

            // Verify history persisted
            var history = store.LoadSpeedTestHistory();
            Assert.Single(history);
            Assert.Equal(res.ServerName, history[0].ServerName);

            // Verify server telemetry observed real traffic
            lock (serverUpdates)
            {
                Assert.Contains(serverUpdates, u => u.TotalBytesServed > 0);
            }

            serverSvc.StopServer();
            Assert.False(serverSvc.IsServerRunning);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Fact]
    public void ExportAndStorage_RoundTrip()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "TheNetGuyTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new StorageService(tmpDir);
            var settings = new AppSettings { Language = "en", Theme = "Light" };
            store.SaveSettings(settings);
            var loaded = store.LoadSettings();
            Assert.Equal("en", loaded.Language);
            Assert.Equal("Light", loaded.Theme);

            var csv = ExportService.ToCsv(new[] { new { Name = "Host, \"A\"", Ip = "10.0.0.1" } });
            Assert.Contains("\"Host, \"\"A\"\"\",10.0.0.1", csv);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Fact]
    public void PackageIdentity_EvaluatesWin32StatusCodesAndDetectsUnpackagedTestHost()
    {
        Assert.True(PackageIdentityNative.EvaluatePackagedStatus(PackageIdentityNative.ERROR_SUCCESS));
        Assert.True(PackageIdentityNative.EvaluatePackagedStatus(PackageIdentityNative.ERROR_INSUFFICIENT_BUFFER));
        Assert.False(PackageIdentityNative.EvaluatePackagedStatus(PackageIdentityNative.APPMODEL_ERROR_NO_PACKAGE));
        Assert.False(PackageIdentityNative.IsRunningAsPackagedMsix());
        Assert.False(PackageIdentityNative.TryGetCurrentPackageFullName(out var fullName));
        Assert.Null(fullName);
    }

    [Fact]
    public void LocalizationCatalog_EmbedsAll14LanguagesWithCompleteKeysAndValidCultureDetection()
    {
        Assert.Equal(14, LocalizationCatalog.SupportedLanguages.Count);
        var enDict = LocalizationCatalog.GetDictionary("en");
        Assert.True(enDict.Count >= 140, $"Expected >=140 keys in en.json, got {enDict.Count}");

        foreach (var lang in LocalizationCatalog.SupportedLanguages)
        {
            var dict = LocalizationCatalog.GetDictionary(lang.Code);
            foreach (var (key, enVal) in enDict)
            {
                Assert.True(dict.TryGetValue(key, out var val), $"Locale '{lang.Code}' is missing key '{key}'.");
                Assert.False(string.IsNullOrWhiteSpace(val), $"Locale '{lang.Code}' has empty value for key '{key}'.");

                for (int p = 0; p < 3; p++)
                {
                    var token = "{" + p + "}";
                    Assert.Equal(enVal.Contains(token), val.Contains(token));
                }
            }
        }

        Assert.Equal("pt-BR", LocalizationCatalog.NormalizeLanguage("pt-PT"));
        Assert.Equal("es", LocalizationCatalog.NormalizeLanguage("es-MX"));
        Assert.Equal("zh-Hant", LocalizationCatalog.NormalizeLanguage("zh-TW"));
        Assert.Equal("zh-Hant", LocalizationCatalog.NormalizeLanguage("zh-HK"));
        Assert.Equal("zh-Hans", LocalizationCatalog.NormalizeLanguage("zh-CN"));
        Assert.Equal("fr", LocalizationCatalog.NormalizeLanguage("fr-CA"));
        Assert.Equal("de", LocalizationCatalog.NormalizeLanguage("de-AT"));
        Assert.Equal("ja", LocalizationCatalog.NormalizeLanguage("ja-JP"));
        Assert.Equal("ko", LocalizationCatalog.NormalizeLanguage("ko-KR"));
        Assert.Equal("en", LocalizationCatalog.NormalizeLanguage("sv-SE"));
        Assert.Contains(LocalizationCatalog.SupportedLanguages, l => l.Code == LocalizationCatalog.NormalizeLanguage(""));
    }

    [Fact]
    public void SpeedTest_ParsesCloudflareTraceColo()
    {
        const string sample = "fl=21f45\nh=speed.cloudflare.com\nip=177.10.20.30\ncolo=GRU\nloc=BR\n";
        Assert.Equal("GRU", SpeedTestService.ParseCloudflareColo(sample));
        Assert.Null(SpeedTestService.ParseCloudflareColo("ip=1.2.3.4\nloc=US\n"));
        Assert.Null(SpeedTestService.ParseCloudflareColo(null));
    }
}
