# TheNetGuy — PingTools but for Windows

[![CI](https://github.com/pimentelleo/thenetguy/actions/workflows/ci.yml/badge.svg)](https://github.com/pimentelleo/thenetguy/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/pimentelleo/thenetguy?label=Download%20.exe&color=0ea5e9)](https://github.com/pimentelleo/thenetguy/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

> **PingTools but for Windows** — A complete, fast, native Windows 10/11 network utilities suite built with .NET 10 & WPF Fluent UI, bringing all **PingTools Pro (Android)** features to the Windows desktop.

---

## Download

Download **`TheNetGuy-win-x64.exe`** directly from [**GitHub Releases**](https://github.com/pimentelleo/thenetguy/releases/latest) and run it — portable, self-contained single-file executable, no installation or .NET runtime required.

---

## All 20 Built-In Network Tools

| Tool | Capabilities |
|---|---|
| **Info** | Local adapters, IPv4/IPv6 switcher, CIDR, Gateway, DNS, DHCP, MAC + OUI Vendor, Public IPv4 & IPv6/ISP/ASN/GeoIP, live RX/TX Traffic & Wi-Fi RSSI (dBm) charts. |
| **Watcher** | Continuous background resource monitor (ICMP, TCP, HTTP/HTTPS), visual 30-check uptime strip, state-change event log, sound alerts, Windows notifications & System Tray mode. |
| **Local-Area Network (LAN)** | Fast concurrent LAN scanner via ICMP + Win32 `SendARP` + ARP cache + Reverse DNS + NetBIOS (UDP 137) + quick port probe + **40,300+ offline IEEE OUI vendors** + MAC-linked saved device profiles. |
| **Ping** | ICMP, TCP port handshake, and HTTP/HTTPS ping with real-time latency chart and live stats (Sent, Received, Loss %, Min/Avg/Max, Jitter). |
| **GeoPing** | Worldwide availability & latency check from distributed global probes (Globalping API) across Americas, Europe, Asia-Pacific, and custom regions. |
| **Traceroute** | ICMP and TCP traceroute with 3 probes per hop, reverse DNS, per-hop GeoIP/ASN, and hop latency chart. |
| **MTR (WinMTR)** | Continuous WinMTR-style traceroute + ping per hop (`Loss %`, `Sent`, `Recv`, `Best`, `Avrg`, `Wrst`, `Last`, `Jitter`), IPv4 & IPv6, ICMP & TCP modes, live rDNS toggle, per-hop latency chart, GeoIP/ASN, and WinMTR TXT/HTML/CSV/JSON export. |
| **iPerf** | TCP & UDP bandwidth Client & Server with a built-in native high-speed engine + automatic external `iperf3.exe` support. |
| **Speed Test** | Internet speed test (Cloudflare Edge) **+ LAN Peer-to-Peer Speed Test** between two TheNetGuy PCs on the same network (Ping, Jitter, multi-stream Download & Upload, UDP peer auto-discovery, live Server monitor, 1G/2.5G/10G auto-scaling gauge, and persistent history). |
| **Port Scanner** | High-concurrency async TCP port scanner with presets (Common, Web, Databases, Windows/AD, Remote, 1–1024, Full), service names, and Banner Grabbing. |
| **Whois** | Direct TCP port 43 WHOIS client with automatic multi-hop referral following (IANA → Registry/RIR → Registrar), structured summary cards, and RDAP fallback. |
| **UPnP / DLNA Scanner** | SSDP multicast discovery (`239.255.255.250:1900`) with XML device description parsing, services list, and 1-click presentation URL launch. |
| **Bonjour / mDNS Browser** | Pure-C# RFC 6762 / RFC 6763 DNS-SD service browser (`224.0.0.251:5353`) resolving hostnames, IPs, ports, and TXT records. |
| **Wi-Fi Scanner** | Native Windows `wlanapi.dll` scanner with SSID/BSSID, OUI vendor, RSSI dBm, 2.4 / 5 / 6 GHz bands, channel width (20/40/80/160 MHz), PHY (Wi-Fi 4/5/6/7), overlapping channel graph, signal-over-time chart, and recommended channel. |
| **Subnet Scanner** | Scan any arbitrary CIDR (`10.0.0.0/24`) or IP range (`192.168.1.1-100`). |
| **DNS Lookup** | Direct **uncached** DNS queries against your chosen server (System, Cloudflare, Google, Quad9, OpenDNS, AdGuard, or custom authoritative IP) for `A`, `AAAA`, `CNAME`, `MX`, `NS`, `TXT`, `SOA`, `PTR`, `SRV`, `CAA`, `ANY`, and `ALL`. |
| **Wake on LAN** | UDP Magic Packet sender (with SecureOn password support) across all active interfaces + saved device list. |
| **IP Calculator** | IPv4 calculator (CIDR, mask, wildcard, binary, hex, VLSM subnet splitter) and IPv6 calculator (compressed, expanded, prefix, range, `ip6.arpa`). |
| **Connections (Netstat)** | Live Windows TCP/UDP connections & listening ports via Win32 `iphlpapi.dll` with owning PID and process name. |
| **Network Usage** | Per-interface live RX/TX throughput, boot totals, error counters, and daily persisted usage tracking. |

### Extra Desktop Features
- **Built-in Auto-Updater** — checks GitHub Releases automatically, downloads the new portable `.exe`, verifies SHA-256 checksum, replaces in-place, and restarts
- **IPv4 / IPv6 Switcher** on the Info screen (separate IPv4 & IPv6 gateways, DNS, MTU, and Public IP)
- **Bilingual UI (PT-BR / EN)** with instant live toggle
- **Dark / Light / System Fluent Theme** (Windows 11 Mica)
- **Customizable Sidebar Menu** (show/hide any tool in Settings)
- **Cross-Tool Context Actions** (right-click any host/IP to send directly to Ping, Port Scanner, Traceroute, Whois, GeoPing, WoL, or Watcher)
- **Export** results to **CSV**, **JSON**, or **TXT**

---

## Build from Source

Requires [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows.

```powershell
# Run in development
dotnet run --project src\TheNetGuy.App\TheNetGuy.App.csproj

# Run tests
dotnet test -c Release

# Publish standalone single-file Windows x64 executable
dotnet publish src\TheNetGuy.App\TheNetGuy.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

## License

MIT — see [LICENSE](LICENSE).
