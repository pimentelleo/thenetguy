using Microsoft.Win32;
using TheNetGuy.Core.Interop;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.Services;

public sealed record ToolNavigationRequest(string ToolKey, string? Target = null, string? Secondary = null, bool AutoStart = false);

public sealed class AppServices
{
    public static AppServices Current { get; } = new();

    public const string PrivacyPolicyUrl = "https://github.com/pimentelleo/thenetguy/blob/main/PRIVACY.md";

    public bool IsStorePackaged { get; }

    public StorageService Storage { get; }
    public OuiLookupService Oui { get; }
    public NetworkInfoService NetworkInfo { get; }
    public PingService Ping { get; }
    public TracerouteService Traceroute { get; }
    public MtrService Mtr { get; }
    public GeoPingService GeoPing { get; }
    public DnsLookupService Dns { get; }
    public WhoisService Whois { get; }
    public LanScannerService LanScanner { get; }
    public PortScannerService PortScanner { get; }
    public UpnpScannerService Upnp { get; }
    public BonjourService Bonjour { get; }
    public WifiScannerService Wifi { get; }
    public WatcherService Watcher { get; }
    public IperfService Iperf { get; }
    public SpeedTestService SpeedTest { get; }
    public LanSpeedTestService LanSpeedTest { get; }
    public WakeOnLanService Wol { get; }
    public ConnectionsService Connections { get; }
    public NetworkUsageService NetworkUsage { get; }
    public AutoUpdateService AutoUpdate { get; }

    public AppSettings Settings { get; set; }

    public event Action<ToolNavigationRequest>? NavigationRequested;
    public event Action? SettingsChanged;
    public event Action<string, string>? NotificationRequested;
    public event Action? RestartForUpdateRequested;

    private AppServices()
    {
        IsStorePackaged = PackageIdentityNative.IsRunningAsPackagedMsix();
        Storage = new StorageService();
        Oui = new OuiLookupService();
        NetworkInfo = new NetworkInfoService(Oui);
        Ping = new PingService();
        Traceroute = new TracerouteService();
        Mtr = new MtrService();
        GeoPing = new GeoPingService();
        Dns = new DnsLookupService();
        Whois = new WhoisService();
        LanScanner = new LanScannerService(Oui, Storage);
        PortScanner = new PortScannerService();
        Upnp = new UpnpScannerService();
        Bonjour = new BonjourService();
        Wifi = new WifiScannerService(Oui);
        Watcher = new WatcherService(Ping, Storage);
        Iperf = new IperfService();
        SpeedTest = new SpeedTestService(NetworkInfo, Storage);
        LanSpeedTest = new LanSpeedTestService(Storage);
        Wol = new WakeOnLanService();
        Connections = new ConnectionsService();
        NetworkUsage = new NetworkUsageService(Storage);
        AutoUpdate = new AutoUpdateService();

        Settings = Storage.LoadSettings();
        LocalizationService.Instance.Language = Settings.Language;
    }

    public void SaveSettings()
    {
        Storage.SaveSettings(Settings);
        SettingsChanged?.Invoke();
    }

    public void AddRecentTarget(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return;
        var clean = target.Trim();
        Settings.RecentTargets.RemoveAll(t => t.Equals(clean, StringComparison.OrdinalIgnoreCase));
        Settings.RecentTargets.Insert(0, clean);
        if (Settings.RecentTargets.Count > 15)
            Settings.RecentTargets.RemoveRange(15, Settings.RecentTargets.Count - 15);
        Storage.SaveSettings(Settings);
    }

    public void NavigateTo(string toolKey, string? target = null, string? secondary = null, bool autoStart = false)
        => NavigationRequested?.Invoke(new ToolNavigationRequest(toolKey, target, secondary, autoStart));

    public void Notify(string title, string message)
        => NotificationRequested?.Invoke(title, message);

    public void RequestRestartForUpdate()
        => RestartForUpdateRequested?.Invoke();

    public static bool ExportWithDialog<T>(IEnumerable<T> items, string defaultFileName, string title)
    {
        var dlg = new SaveFileDialog
        {
            FileName = $"{defaultFileName}_{DateTime.Now:yyyyMMdd_HHmmss}",
            DefaultExt = ".csv",
            Filter = "CSV (*.csv)|*.csv|JSON (*.json)|*.json|Text (*.txt)|*.txt"
        };

        if (dlg.ShowDialog() == true)
        {
            ExportService.WriteExport(dlg.FileName, items, title);
            return true;
        }
        return false;
    }

    public static void OpenUrlInBrowser(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            url = "http://" + url;

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch { }
    }
}
