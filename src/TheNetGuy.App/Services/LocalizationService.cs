using System.ComponentModel;

namespace TheNetGuy.App.Services;

public sealed class LocalizationService : INotifyPropertyChanged
{
    public static LocalizationService Instance { get; } = new();

    private string _language = "pt-BR";
    public string Language
    {
        get => _language;
        set
        {
            var norm = value.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : "pt-BR";
            if (_language == norm) return;
            _language = norm;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LanguageToggleLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
    }

    public string LanguageToggleLabel => _language == "pt-BR" ? "PT-BR" : "EN";

    public string this[string key] => Get(key);

    public string Get(string key)
    {
        var dict = _language == "en" ? En : PtBr;
        if (dict.TryGetValue(key, out var val)) return val;
        if (En.TryGetValue(key, out var fb)) return fb;
        return key;
    }

    public void ToggleLanguage() => Language = _language == "pt-BR" ? "en" : "pt-BR";

    public event PropertyChangedEventHandler? PropertyChanged;

    private static readonly Dictionary<string, string> PtBr = new()
    {
        ["App_Subtitle"] = "Utilitários de Rede",
        ["Nav_Search"] = "Filtrar ferramentas...",
        ["Nav_Info"] = "Info",
        ["Nav_Watcher"] = "Watcher",
        ["Nav_Lan"] = "Rede Local (LAN)",
        ["Nav_Ping"] = "Ping",
        ["Nav_GeoPing"] = "GeoPing",
        ["Nav_Traceroute"] = "Traceroute",
        ["Nav_Iperf"] = "iPerf",
        ["Nav_SpeedTest"] = "Speed Test",
        ["Nav_PortScanner"] = "Port Scanner",
        ["Nav_Whois"] = "Whois",
        ["Nav_Upnp"] = "Scanner UPnP",
        ["Nav_Bonjour"] = "Bonjour / mDNS",
        ["Nav_Wifi"] = "Scanner Wi-Fi",
        ["Nav_Subnet"] = "Scanner Sub-rede",
        ["Nav_Dns"] = "DNS Lookup",
        ["Nav_Wol"] = "Wake on LAN",
        ["Nav_IpCalc"] = "Calculadora IP",
        ["Nav_Connections"] = "Conexões (Netstat)",
        ["Nav_Usage"] = "Uso de Rede",
        ["Nav_Settings"] = "Configurações",

        ["Btn_Start"] = "Iniciar",
        ["Btn_Stop"] = "Parar",
        ["Btn_Scan"] = "Escanear",
        ["Btn_Refresh"] = "Atualizar",
        ["Btn_Clear"] = "Limpar",
        ["Btn_Export"] = "Exportar",
        ["Btn_Copy"] = "Copiar",
        ["Btn_Add"] = "Adicionar",
        ["Btn_Save"] = "Salvar",
        ["Btn_Delete"] = "Remover",
        ["Btn_Query"] = "Consultar",
        ["Btn_Send"] = "Enviar",
        ["Btn_Wake"] = "Acordar (WoL)",
        ["Btn_CheckNow"] = "Verificar Agora",
        ["Btn_Pause"] = "Pausar",
        ["Btn_Resume"] = "Retomar",
        ["Btn_OpenWeb"] = "Abrir Web",

        ["Lbl_Target"] = "Host / IP / URL",
        ["Lbl_Status"] = "Status",
        ["Lbl_Adapter"] = "Adaptador de Rede",
        ["Lbl_PublicIp"] = "IP Público e ISP",
        ["Lbl_LocalNet"] = "Interface Local",
        ["Lbl_LiveTraffic"] = "Tráfego em Tempo Real (KB/s)",
        ["Lbl_WifiSignal"] = "Sinal Wi-Fi Atual (dBm)",
        ["Lbl_Mode"] = "Modo",
        ["Lbl_Port"] = "Porta",
        ["Lbl_Ports"] = "Portas",
        ["Lbl_Preset"] = "Preset",
        ["Lbl_Count"] = "Contagem (0=∞)",
        ["Lbl_Interval"] = "Intervalo",
        ["Lbl_Timeout"] = "Timeout (ms)",
        ["Lbl_PacketSize"] = "Tamanho (B)",
        ["Lbl_Sent"] = "Enviados",
        ["Lbl_Received"] = "Recebidos",
        ["Lbl_Loss"] = "Perda",
        ["Lbl_Min"] = "Mín",
        ["Lbl_Avg"] = "Média",
        ["Lbl_Max"] = "Máx",
        ["Lbl_Jitter"] = "Jitter",
        ["Lbl_Ready"] = "Pronto",
        ["Lbl_Running"] = "Executando...",
        ["Lbl_Scanning"] = "Escaneando...",
        ["Lbl_Done"] = "Concluído",
        ["Lbl_Filter"] = "Filtrar...",
        ["Lbl_Server"] = "Servidor",
        ["Lbl_RecordType"] = "Tipo",
        ["Lbl_Protocol"] = "Protocolo",
        ["Lbl_Duration"] = "Duração (s)",
        ["Lbl_Streams"] = "Streams",
        ["Lbl_Reverse"] = "Reverso (Download)",
        ["Lbl_ServerMode"] = "Modo Servidor",
        ["Lbl_OpenOnly"] = "Somente Abertas",
        ["Lbl_BannerGrab"] = "Capturar Banner",
        ["Lbl_GeoIp"] = "GeoIP por Salto",
        ["Lbl_ResolveDns"] = "Resolver Hostname",
        ["Lbl_QuickPorts"] = "Sondar Portas",
        ["Lbl_Download"] = "Download",
        ["Lbl_Upload"] = "Upload",
        ["Lbl_History"] = "Histórico",
        ["Lbl_EventLog"] = "Log de Eventos",
        ["Lbl_Devices"] = "Dispositivos",
        ["Lbl_ChannelGraph"] = "Gráfico de Canais",
        ["Lbl_SignalHistory"] = "Sinal ao Longo do Tempo",
        ["Lbl_RecommendedCh"] = "Canal Recomendado",
        ["Lbl_Favorites"] = "Favoritos",
        ["Lbl_Settings_Appearance"] = "Aparência e Idioma",
        ["Lbl_Settings_Behavior"] = "Comportamento e Notificações",
        ["Lbl_Settings_Menu"] = "Menu Personalizável (Mostrar/Ocultar Ferramentas)",
        ["Lbl_Settings_Tools"] = "Ferramentas Externas e Favoritos",
        ["Lbl_Theme"] = "Tema",
        ["Lbl_Language"] = "Idioma",
        ["Lbl_MinimizeToTray"] = "Minimizar para a bandeja do sistema ao fechar",
        ["Lbl_StartWatcher"] = "Iniciar Watcher automaticamente ao abrir",
        ["Lbl_WatcherNotify"] = "Notificações do Windows quando estado mudar",
        ["Lbl_WatcherSound"] = "Alerta sonoro nas mudanças de estado",
        ["Tray_Open"] = "Abrir TheNetGuy",
        ["Tray_ToggleWatcher"] = "Pausar / Retomar Watcher",
        ["Tray_Exit"] = "Sair",
        ["Ctx_SendPing"] = "Enviar para Ping",
        ["Ctx_SendPortScan"] = "Enviar para Port Scanner",
        ["Ctx_SendTraceroute"] = "Enviar para Traceroute",
        ["Ctx_SendWhois"] = "Enviar para Whois",
        ["Ctx_SendGeoPing"] = "Enviar para GeoPing",
        ["Ctx_SendWol"] = "Enviar para Wake on LAN",
        ["Ctx_AddWatcher"] = "Monitorar no Watcher"
    };

    private static readonly Dictionary<string, string> En = new()
    {
        ["App_Subtitle"] = "Network Utilities",
        ["Nav_Search"] = "Filter tools...",
        ["Nav_Info"] = "Info",
        ["Nav_Watcher"] = "Watcher",
        ["Nav_Lan"] = "Local-Area Network",
        ["Nav_Ping"] = "Ping",
        ["Nav_GeoPing"] = "GeoPing",
        ["Nav_Traceroute"] = "Traceroute",
        ["Nav_Iperf"] = "iPerf",
        ["Nav_SpeedTest"] = "Speed Test",
        ["Nav_PortScanner"] = "Port Scanner",
        ["Nav_Whois"] = "Whois",
        ["Nav_Upnp"] = "UPnP Scanner",
        ["Nav_Bonjour"] = "Bonjour Browser",
        ["Nav_Wifi"] = "Wi-Fi Scanner",
        ["Nav_Subnet"] = "Subnet Scanner",
        ["Nav_Dns"] = "DNS Lookup",
        ["Nav_Wol"] = "Wake on LAN",
        ["Nav_IpCalc"] = "IP Calculator",
        ["Nav_Connections"] = "Connections (Netstat)",
        ["Nav_Usage"] = "Network Usage",
        ["Nav_Settings"] = "Settings",

        ["Btn_Start"] = "Start",
        ["Btn_Stop"] = "Stop",
        ["Btn_Scan"] = "Scan",
        ["Btn_Refresh"] = "Refresh",
        ["Btn_Clear"] = "Clear",
        ["Btn_Export"] = "Export",
        ["Btn_Copy"] = "Copy",
        ["Btn_Add"] = "Add",
        ["Btn_Save"] = "Save",
        ["Btn_Delete"] = "Delete",
        ["Btn_Query"] = "Query",
        ["Btn_Send"] = "Send",
        ["Btn_Wake"] = "Wake (WoL)",
        ["Btn_CheckNow"] = "Check Now",
        ["Btn_Pause"] = "Pause",
        ["Btn_Resume"] = "Resume",
        ["Btn_OpenWeb"] = "Open Web",

        ["Lbl_Target"] = "Host / IP / URL",
        ["Lbl_Status"] = "Status",
        ["Lbl_Adapter"] = "Network Adapter",
        ["Lbl_PublicIp"] = "Public IP & ISP",
        ["Lbl_LocalNet"] = "Local Interface",
        ["Lbl_LiveTraffic"] = "Real-Time Traffic (KB/s)",
        ["Lbl_WifiSignal"] = "Current Wi-Fi Signal (dBm)",
        ["Lbl_Mode"] = "Mode",
        ["Lbl_Port"] = "Port",
        ["Lbl_Ports"] = "Ports",
        ["Lbl_Preset"] = "Preset",
        ["Lbl_Count"] = "Count (0=∞)",
        ["Lbl_Interval"] = "Interval",
        ["Lbl_Timeout"] = "Timeout (ms)",
        ["Lbl_PacketSize"] = "Size (B)",
        ["Lbl_Sent"] = "Sent",
        ["Lbl_Received"] = "Received",
        ["Lbl_Loss"] = "Loss",
        ["Lbl_Min"] = "Min",
        ["Lbl_Avg"] = "Avg",
        ["Lbl_Max"] = "Max",
        ["Lbl_Jitter"] = "Jitter",
        ["Lbl_Ready"] = "Ready",
        ["Lbl_Running"] = "Running...",
        ["Lbl_Scanning"] = "Scanning...",
        ["Lbl_Done"] = "Done",
        ["Lbl_Filter"] = "Filter...",
        ["Lbl_Server"] = "Server",
        ["Lbl_RecordType"] = "Type",
        ["Lbl_Protocol"] = "Protocol",
        ["Lbl_Duration"] = "Duration (s)",
        ["Lbl_Streams"] = "Streams",
        ["Lbl_Reverse"] = "Reverse (Download)",
        ["Lbl_ServerMode"] = "Server Mode",
        ["Lbl_OpenOnly"] = "Open Only",
        ["Lbl_BannerGrab"] = "Grab Banner",
        ["Lbl_GeoIp"] = "Hop GeoIP",
        ["Lbl_ResolveDns"] = "Resolve Hostname",
        ["Lbl_QuickPorts"] = "Probe Ports",
        ["Lbl_Download"] = "Download",
        ["Lbl_Upload"] = "Upload",
        ["Lbl_History"] = "History",
        ["Lbl_EventLog"] = "Event Log",
        ["Lbl_Devices"] = "Devices",
        ["Lbl_ChannelGraph"] = "Channel Graph",
        ["Lbl_SignalHistory"] = "Signal Over Time",
        ["Lbl_RecommendedCh"] = "Recommended Channel",
        ["Lbl_Favorites"] = "Favorites",
        ["Lbl_Settings_Appearance"] = "Appearance & Language",
        ["Lbl_Settings_Behavior"] = "Behavior & Notifications",
        ["Lbl_Settings_Menu"] = "Customizable Menu (Show/Hide Tools)",
        ["Lbl_Settings_Tools"] = "External Tools & Favorites",
        ["Lbl_Theme"] = "Theme",
        ["Lbl_Language"] = "Language",
        ["Lbl_MinimizeToTray"] = "Minimize to system tray on close",
        ["Lbl_StartWatcher"] = "Auto-start Watcher on launch",
        ["Lbl_WatcherNotify"] = "Windows notifications on state changes",
        ["Lbl_WatcherSound"] = "Play sound alert on state changes",
        ["Tray_Open"] = "Open TheNetGuy",
        ["Tray_ToggleWatcher"] = "Pause / Resume Watcher",
        ["Tray_Exit"] = "Exit",
        ["Ctx_SendPing"] = "Send to Ping",
        ["Ctx_SendPortScan"] = "Send to Port Scanner",
        ["Ctx_SendTraceroute"] = "Send to Traceroute",
        ["Ctx_SendWhois"] = "Send to Whois",
        ["Ctx_SendGeoPing"] = "Send to GeoPing",
        ["Ctx_SendWol"] = "Send to Wake on LAN",
        ["Ctx_AddWatcher"] = "Monitor in Watcher"
    };
}
