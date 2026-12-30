# Política de Privacidade / Privacy Policy — TheNetGuy

**Última atualização / Last updated:** 2026-12-30

---

## Português (PT-BR)

O **TheNetGuy** é uma suíte local de utilitários de diagnóstico de rede para Windows, distribuída sob licença MIT. A sua privacidade é respeitada integralmente:

### 1. Coleta de Dados e Telemetria
- O TheNetGuy **não coleta, não armazena em servidores remotos, não vende e não compartilha** dados pessoais, telemetria, analytics ou identificadores de uso.
- O aplicativo **não exige conta**, não exibe anúncios e não inclui SDKs de rastreamento de terceiros.

### 2. Armazenamento Local
- Todas as configurações, favoritos, perfis de dispositivos da rede local, alvos do Watcher e históricos de Speed Test e Uso de Rede são gravados **exclusivamente no seu computador**, em `%LOCALAPPDATA%\TheNetGuy` (ou na pasta virtualizada do pacote MSIX quando instalado pela Microsoft Store).

### 3. Conexões de Rede Iniciadas pelo Usuário
Algumas ferramentas realizam consultas externas **somente quando acionadas pelo usuário**:
- **Info / IP Público e GeoIP**: consulta serviços públicos de IP/GeoIP para exibir seu IP público, ISP, ASN e localização aproximada da rede.
- **Speed Test (Internet)**: conecta-se aos servidores Cloudflare Edge para medir latência, jitter, download e upload.
- **GeoPing**: envia o host/IP informado para a API pública do Globalping para executar pings a partir de sondas globais.
- **Whois**: consulta servidores WHOIS (porta TCP 43) da IANA, registros e registradores, ou serviços RDAP públicos.
- **DNS Lookup**: envia consultas diretamente ao servidor DNS escolhido por você (Sistema, Cloudflare, Google, Quad9, OpenDNS, AdGuard ou IP personalizado).
- **Atualizações (somente versão portátil GitHub/Komi-Store)**: consulta a API pública de GitHub Releases para verificar novas versões. Na versão instalada pela **Microsoft Store (MSIX)**, esse verificador fica desativado e as atualizações são gerenciadas pela própria Microsoft Store.

### 4. Permissão de Localização do Windows (Scanner Wi-Fi)
- No Windows 11, o sistema operacional exige permissão de Localização para que aplicativos de desktop enumerem redes Wi-Fi próximas (BSSIDs) via `wlanapi.dll`.
- O TheNetGuy **nunca lê, armazena nem transmite coordenadas GPS ou sua localização física** — a permissão é exigida apenas pelo Windows caso você utilize a aba **Scanner Wi-Fi**.

### 5. Contato
Dúvidas ou solicitações relacionadas à privacidade podem ser abertas em:
https://github.com/pimentelleo/thenetguy/issues

---

## English (EN)

**TheNetGuy** is a native Windows network diagnostics suite distributed under the MIT License. Your privacy is respected by design:

### 1. Data Collection & Telemetry
- TheNetGuy **does not collect, transmit to developer servers, sell, or share** any personal data, telemetry, analytics, or usage identifiers.
- The app **requires no account**, contains no ads, and bundles no third-party tracking SDKs.

### 2. Local Storage
- All settings, favorite hosts, LAN device profiles, Watcher configurations, Speed Test history, and Network Usage history are stored **exclusively on your local device** under `%LOCALAPPDATA%\TheNetGuy` (or the per-package virtualized AppData folder when installed via the Microsoft Store).

### 3. User-Initiated Network Requests
Certain tools contact external services **only when explicitly used by you**:
- **Info / Public IP & GeoIP**: queries public IP/GeoIP lookup endpoints to display your public IP, ISP, ASN, and approximate network region.
- **Speed Test (Internet)**: connects to Cloudflare Edge endpoints to measure ping, jitter, download, and upload throughput.
- **GeoPing**: sends the target host/IP you enter to the public Globalping API to run probes from worldwide locations.
- **Whois**: queries IANA, registry, and registrar WHOIS servers (TCP port 43) or public RDAP endpoints.
- **DNS Lookup**: queries the DNS server you select (System, Cloudflare, Google, Quad9, OpenDNS, AdGuard, or custom IP).
- **Updates (portable GitHub/Komi-Store builds only)**: checks the public GitHub Releases API for new versions. In **Microsoft Store (MSIX)** installations, the built-in updater is disabled and updates are managed exclusively by the Microsoft Store.

### 4. Windows Location Permission (Wi-Fi Scanner)
- On Windows 11, the operating system requires desktop apps to have Location permission in order to enumerate nearby Wi-Fi BSSIDs via `wlanapi.dll`.
- TheNetGuy **never reads, stores, or transmits GPS coordinates or physical location data** — the permission is only required by Windows if you use the **Wi-Fi Scanner** tool.

### 5. Contact
For privacy questions or inquiries, please open an issue at:
https://github.com/pimentelleo/thenetguy/issues
