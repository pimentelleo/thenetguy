namespace TheNetGuy.Core.Services;

public static class WellKnownPorts
{
    public static readonly IReadOnlyDictionary<int, string> Services = new Dictionary<int, string>
    {
        [20] = "FTP-Data", [21] = "FTP", [22] = "SSH", [23] = "Telnet", [25] = "SMTP",
        [37] = "Time", [42] = "WINS", [43] = "WHOIS", [53] = "DNS", [67] = "DHCP",
        [68] = "DHCP", [69] = "TFTP", [79] = "Finger", [80] = "HTTP", [88] = "Kerberos",
        [102] = "ISO-TSAP", [110] = "POP3", [111] = "RPCBind", [113] = "Ident", [119] = "NNTP",
        [123] = "NTP", [135] = "MS-RPC", [137] = "NetBIOS-NS", [138] = "NetBIOS-DGM", [139] = "NetBIOS-SSN",
        [143] = "IMAP", [161] = "SNMP", [162] = "SNMP-Trap", [179] = "BGP", [194] = "IRC",
        [389] = "LDAP", [443] = "HTTPS", [445] = "SMB", [464] = "Kerberos-PW", [465] = "SMTPS",
        [500] = "IKE/IPsec", [512] = "rexec", [513] = "rlogin", [514] = "Syslog", [515] = "LPD",
        [520] = "RIP", [546] = "DHCPv6", [547] = "DHCPv6", [548] = "AFP", [554] = "RTSP",
        [587] = "SMTP-Submission", [631] = "IPP/CUPS", [636] = "LDAPS", [873] = "rsync",
        [902] = "VMware", [989] = "FTPS-Data", [990] = "FTPS", [993] = "IMAPS", [995] = "POP3S",
        [1025] = "NFS/RPC", [1080] = "SOCKS", [1194] = "OpenVPN", [1433] = "MSSQL", [1434] = "MSSQL-Browser",
        [1521] = "Oracle-DB", [1701] = "L2TP", [1723] = "PPTP", [1812] = "RADIUS", [1883] = "MQTT",
        [1900] = "SSDP/UPnP", [2049] = "NFS", [2082] = "cPanel", [2083] = "cPanel-SSL", [2181] = "ZooKeeper",
        [2222] = "SSH-Alt", [2375] = "Docker", [2376] = "Docker-TLS", [2379] = "etcd",
        [3000] = "Dev/Grafana", [3128] = "Squid-Proxy", [3268] = "AD-GC", [3269] = "AD-GC-SSL",
        [3306] = "MySQL", [3389] = "RDP", [3478] = "STUN/TURN", [3690] = "SVN",
        [4369] = "Erlang-EPMD", [4443] = "HTTPS-Alt", [4500] = "IPsec-NAT-T", [4899] = "Radmin",
        [5000] = "UPnP/Synology/Flask", [5001] = "Synology-SSL/iPerf", [5060] = "SIP", [5061] = "SIPS",
        [5201] = "iPerf3", [5222] = "XMPP", [5353] = "mDNS/Bonjour", [5357] = "WSDAPI",
        [5432] = "PostgreSQL", [5500] = "VNC-HTTP", [5601] = "Kibana", [5672] = "AMQP/RabbitMQ",
        [5900] = "VNC", [5901] = "VNC-1", [5984] = "CouchDB", [5985] = "WinRM-HTTP", [5986] = "WinRM-HTTPS",
        [6379] = "Redis", [6443] = "Kubernetes-API", [6667] = "IRC", [6881] = "BitTorrent",
        [7000] = "AirPlay/Cassandra", [7001] = "WebLogic", [7070] = "RealServer", [7443] = "HTTPS-Alt",
        [8000] = "HTTP-Alt", [8006] = "Proxmox", [8008] = "HTTP-Alt/Cast", [8009] = "AJP/Cast",
        [8080] = "HTTP-Proxy", [8081] = "HTTP-Alt", [8086] = "InfluxDB", [8088] = "HTTP-Alt",
        [8096] = "Jellyfin/Emby", [8123] = "HomeAssistant", [8291] = "MikroTik-Winbox", [8443] = "HTTPS-Alt",
        [8883] = "MQTT-SSL", [8888] = "HTTP-Alt/Jupyter", [9000] = "SonarQube/Portainer", [9001] = "Tor/MinIO",
        [9042] = "Cassandra", [9090] = "Prometheus/Cockpit", [9092] = "Kafka", [9100] = "JetDirect-Printer",
        [9200] = "Elasticsearch", [9300] = "Elasticsearch-Node", [9418] = "Git", [9443] = "Portainer-SSL",
        [10000] = "Webmin", [11211] = "Memcached", [15672] = "RabbitMQ-UI", [25565] = "Minecraft",
        [27017] = "MongoDB", [32400] = "Plex", [51820] = "WireGuard"
    };

    public static string GetServiceName(int port)
        => Services.TryGetValue(port, out var name) ? name : "Unknown";

    public static readonly IReadOnlyDictionary<string, string> Presets = new Dictionary<string, string>
    {
        ["Common (Top 45)"] = "21,22,23,25,53,80,88,110,111,123,135,139,143,161,389,443,445,465,554,587,631,636,993,995,1433,1521,1883,2375,3000,3306,3389,5000,5201,5432,5900,5985,6379,6443,8000,8080,8443,8888,9000,9100,27017",
        ["Web & Proxies"] = "80,443,3000,3128,4443,5000,5001,7443,8000,8006,8008,8080,8081,8088,8096,8123,8443,8888,9000,9090,9443",
        ["Databases"] = "1433,1521,3306,5432,5984,6379,8086,9042,9200,11211,27017",
        ["Windows & AD"] = "53,88,135,137,139,389,445,464,636,1433,3268,3269,3389,5357,5985,5986",
        ["Remote & Admin"] = "21,22,23,3389,5900,5901,5985,5986,8006,8291,9090,10000",
        ["Well-Known (1-1024)"] = "1-1024",
        ["Full (1-65535)"] = "1-65535"
    };

    public static List<int> ParsePortSpecification(string spec)
    {
        var result = new SortedSet<int>();
        if (string.IsNullOrWhiteSpace(spec))
            return [];

        foreach (var token in spec.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = token.Trim();
            var dash = trimmed.IndexOf('-');
            if (dash > 0)
            {
                if (int.TryParse(trimmed[..dash], out var start) &&
                    int.TryParse(trimmed[(dash + 1)..], out var end))
                {
                    start = Math.Clamp(start, 1, 65535);
                    end = Math.Clamp(end, 1, 65535);
                    if (start > end) (start, end) = (end, start);
                    for (var p = start; p <= end; p++)
                        result.Add(p);
                }
            }
            else if (int.TryParse(trimmed, out var single) && single is >= 1 and <= 65535)
            {
                result.Add(single);
            }
        }

        return [.. result];
    }
}
