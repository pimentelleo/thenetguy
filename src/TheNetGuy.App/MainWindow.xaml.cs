using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TheNetGuy.App.Services;
using TheNetGuy.App.ViewModels;
using TheNetGuy.App.Views;
using Wpf.Ui.Controls;

namespace TheNetGuy.App;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _vm;
    private readonly TrayService _tray;
    private readonly DispatcherTimer _statusTimer;
    private bool _isExplicitExit;

    public MainWindow()
    {
        InitializeComponent();

        _vm = new MainViewModel(CreateToolView);
        DataContext = _vm;

        _tray = new TrayService(
            showWindow: () => Dispatcher.Invoke(() =>
            {
                Show();
                WindowState = WindowState.Normal;
                Activate();
            }),
            exitApp: () => Dispatcher.Invoke(() =>
            {
                _isExplicitExit = true;
                _tray?.Dispose();
                Close();
                Application.Current.Shutdown();
            }));

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _statusTimer.Tick += (_, _) => _vm.UpdateStatusBar();
        _statusTimer.Start();

        AppServices.Current.RestartForUpdateRequested += OnRestartForUpdateRequested;
    }

    public void StartBackgroundUpdateCheck() => _ = _vm.CheckForUpdatesQuietlyAsync();

    private void LanguageButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement btn) return;

        var menu = new ContextMenu { PlacementTarget = btn };
        var active = LocalizationService.Instance.Language;

        foreach (var lang in LocalizationService.Instance.SupportedLanguages)
        {
            var code = lang.Code;
            var item = new System.Windows.Controls.MenuItem
            {
                Header = lang.NativeName,
                IsCheckable = true,
                IsChecked = string.Equals(code, active, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += (_, _) => _vm.SetLanguageCommand.Execute(code);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private void OnRestartForUpdateRequested()
    {
        Dispatcher.Invoke(() =>
        {
            ForceClose();
            Application.Current.Shutdown(0);
        });
    }

    private static UserControl CreateToolView(string key) => key switch
    {
        "Info" => new InfoView(),
        "Watcher" => new WatcherView(),
        "Lan" => new LanScannerView(),
        "Ping" => new PingView(),
        "GeoPing" => new GeoPingView(),
        "Traceroute" => new TracerouteView(),
        "Mtr" => new MtrView(),
        "Iperf" => new IperfView(),
        "SpeedTest" => new SpeedTestView(),
        "PortScanner" => new PortScannerView(),
        "Whois" => new WhoisView(),
        "Upnp" => new UpnpScannerView(),
        "Bonjour" => new BonjourView(),
        "Wifi" => new WifiScannerView(),
        "Subnet" => new SubnetScannerView(),
        "Dns" => new DnsLookupView(),
        "Wol" => new WakeOnLanView(),
        "IpCalc" => new IpCalculatorView(),
        "Connections" => new ConnectionsView(),
        "Usage" => new NetworkUsageView(),
        "Settings" => new SettingsView(),
        _ => new InfoView()
    };

    public List<string> VerifyAllViews()
    {
        var keys = _vm.AllNavItems.Select(x => x.Key).ToList();
        foreach (var key in keys)
        {
            _vm.SelectTool(key);
            UpdateLayout();
        }
        return keys;
    }

    public List<string> RunLayoutAudit(string? screenshotDir = null)
        => UiLayoutAuditor.AuditWindow(this, _vm, screenshotDir);

    public Task<string> VerifyMtrAndPingAsync()
        => UiLayoutAuditor.VerifyMtrAndPingComboBoxBehaviorAsync(this, _vm);

    public void ForceClose()
    {
        AppServices.Current.RestartForUpdateRequested -= OnRestartForUpdateRequested;
        _isExplicitExit = true;
        _statusTimer.Stop();
        _tray.Dispose();
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExplicitExit && AppServices.Current.Settings.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            _tray.ShowBalloon("TheNetGuy", LocalizationService.Instance["Tray_MinimizedToTray"]);
            return;
        }

        _statusTimer.Stop();
        _tray.Dispose();
        base.OnClosing(e);
        if (!_isExplicitExit)
            Application.Current.Shutdown();
    }
}