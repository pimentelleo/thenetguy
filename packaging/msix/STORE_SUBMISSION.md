# Guia de Publicação na Microsoft Store — TheNetGuy

Este guia resume tudo o que você precisa para empacotar, testar localmente (sideload) e enviar o **TheNetGuy** ao **Microsoft Partner Center** em formato **MSIX Bundle (`x64` + `ARM64`)**, mantendo as GitHub Releases / **Komi-Store** 100% intactas com o `.exe` portátil e auto-updater.

---

## 1. Preencher a Identidade do Partner Center

No **Partner Center → Gerenciamento de produto → Identidade do produto (Product Identity)**, copie os 4 valores e atualize o arquivo [`packaging/msix/store-identity.json`](store-identity.json):

```json
{
  "IdentityName": "SEU_PACKAGE_IDENTITY_NAME",
  "Publisher": "CN=XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX",
  "DisplayName": "TheNetGuy",
  "PublisherDisplayName": "Seu Nome de Publicador",
  "Description": "PingTools for Windows — Complete native network utilities suite with 20 diagnostic, discovery, monitoring, and speed test tools."
}
```

> **Importante:**
> - `IdentityName` e `Publisher` precisam coincidir **exatamente** (caractere por caractere) com o Partner Center.
> - Toda nova submissão precisa ter uma versão maior em `src\TheNetGuy.App\TheNetGuy.App.csproj` (o script converte `1.3.0` automaticamente para `1.3.0.0`).
> - A Microsoft assina o `.msixbundle` gratuitamente durante o envio no Partner Center — **não é necessário comprar certificado comercial**.

---

## 2. Testar Localmente via Sideload (Opcional, Recomendado)

Para gerar o pacote assinado com um certificado de teste local e validar o modo Microsoft Store neste PC:

```powershell
# Gera e assina o .msixbundle (x64 + arm64) em artifacts\msix\
powershell -ExecutionPolicy Bypass -File packaging\msix\Build-Msix.ps1 -SignForLocalTest
```

Em um PowerShell **como Administrador**, confie no certificado de teste gerado e instale o pacote:

```powershell
Import-Certificate -FilePath "artifacts\msix\TheNetGuy-LocalTest.cer" -CertStoreLocation Cert:\LocalMachine\TrustedPeople
Add-AppxPackage -Path "artifacts\msix\TheNetGuy_1.3.0.0_x64_arm64.msixbundle" -ForceApplicationShutdown
```

Abra **TheNetGuy** pelo Menu Iniciar e verifique em **Configurações**:
- O card de atualizações exibe **"Atualizações (Microsoft Store)"** e oculta os botões do auto-updater do GitHub.
- O rodapé "Sobre" exibe **`Microsoft Store (MSIX)`**.
- O botão **Política de Privacidade** abre `PRIVACY.md`.

Para desinstalar a versão de teste:
```powershell
Get-AppxPackage *TheNetGuy* | Remove-AppxPackage
```

---

## 3. Gerar o `.msixbundle` Final para o Partner Center

Para o envio ao Partner Center, gere o pacote **sem assinatura de teste** (ou gere via GitHub Actions em **Actions → Build Microsoft Store MSIX Bundle → Run workflow**):

```powershell
powershell -ExecutionPolicy Bypass -File packaging\msix\Build-Msix.ps1
```

Arquivo gerado para upload em **Pacotes (Packages)** no Partner Center:
- `artifacts\msix\TheNetGuy_<versão>_x64_arm64.msixbundle`

---

## 4. Textos e Campos Prontos para o Partner Center

### Categoria sugerida
- **Utilities & tools** (Utilitários e ferramentas)

### URL da Política de Privacidade (Obrigatório)
```text
https://github.com/pimentelleo/thenetguy/blob/main/PRIVACY.md
```

### Justificativa de Capacidade Restrita (`runFullTrust`) — Notas para Certificação

> **English (recommended for Microsoft certification reviewers):**
> `TheNetGuy is a native .NET 10 WPF desktop network diagnostics suite (Ping, MTR, Traceroute, LAN/Port/Wi-Fi/UPnP/mDNS Scanners, DNS Lookup, Whois, Netstat, Wake on LAN, iPerf, and Speed Test). It uses the runFullTrust capability solely because it is a Desktop Bridge WPF application calling standard Windows networking Win32 APIs (iphlpapi.dll, wlanapi.dll, ICMP/TCP/UDP sockets) and storing user settings locally in AppData. All self-update code is disabled when running with MSIX package identity; updates are managed exclusively by the Microsoft Store.`

> **Português:**
> `O TheNetGuy é uma suíte desktop nativa em .NET 10 / WPF de utilitários de diagnóstico de rede. A capacidade runFullTrust é necessária por se tratar de um aplicativo Desktop Bridge WPF que utiliza APIs Win32 padrão de rede (iphlpapi.dll, wlanapi.dll e sockets ICMP/TCP/UDP) e armazena configurações localmente. O auto-updater interno é automaticamente desativado quando instalado via MSIX, deixando todas as atualizações sob responsabilidade da Microsoft Store.`

### Ícone e Capturas de Tela da Loja
- **Ícone 300×300**: `packaging\msix\StoreListing\AppIcon_300x300.png`
- **Screenshots 1320×840**: gere atualizadas a qualquer momento com:
  ```powershell
  dotnet run --project src\TheNetGuy.App\TheNetGuy.App.csproj -c Release -- --ui-audit artifacts\store-screenshots
  ```
  Sugestão de telas para destaque na Store: `Info.png`, `Lan.png`, `Mtr.png`, `SpeedTest.png`, `Wifi.png`, `Watcher.png`, `PortScanner.png`, `Connections.png`.

### Validação WACK (Windows App Certification Kit — Opcional)
Se quiser rodar a pré-validação oficial da Microsoft antes do envio, abra o **Windows App Certification Kit** (instalado junto com o Windows SDK) e aponte para o pacote instalado via sideload.
