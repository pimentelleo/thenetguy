using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;
using Wpf.Ui.Controls;

namespace TheNetGuy.App.ViewModels;

public sealed partial class NavToolItem : ObservableObject
{
    public string Key { get; init; } = string.Empty;
    public string LocalizationKey { get; init; } = string.Empty;
    public SymbolRegular Icon { get; init; }
    public string Group { get; init; } = string.Empty;

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isVisibleInMenu = true;

    public string Title => LocalizationService.Instance[LocalizationKey];

    public void RefreshTitle() => OnPropertyChanged(nameof(Title));
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly Dictionary<string, UserControl> _viewCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, UserControl> _viewFactory;

    public ObservableCollection<NavToolItem> AllNavItems { get; } = [];
    public ObservableCollection<NavToolItem> FilteredNavItems { get; } = [];

    [ObservableProperty] private UserControl? _currentView;
    [ObservableProperty] private NavToolItem? _selectedNavItem;
    [ObservableProperty] private string _navFilter = string.Empty;
    [ObservableProperty] private string _statusAdapterSummary = "—";
    [ObservableProperty] private string _statusWatcherSummary = "Watcher: 0/0";
    [ObservableProperty] private bool _isDarkTheme = true;

    [ObservableProperty] private bool _isUpdateBannerVisible;
    [ObservableProperty] private string _updateBannerTitle = string.Empty;
    [ObservableProperty] private string _updateBannerDetail = string.Empty;
    [ObservableProperty] private bool _isDownloadingUpdate;
    [ObservableProperty] private double _updateDownloadPercent;
    private UpdateCheckResult? _availableUpdate;
    private CancellationTokenSource? _updateDownloadCts;

    public LocalizationService Loc => LocalizationService.Instance;

    public MainViewModel(Func<string, UserControl> viewFactory)
    {
        _viewFactory = viewFactory;
        IsDarkTheme = !string.Equals(AppServices.Current.Settings.Theme, "Light", StringComparison.OrdinalIgnoreCase);

        BuildNavItems();
        ApplyHiddenToolSettings();
        RefreshFilteredNav();

        LocalizationService.Instance.PropertyChanged += (_, _) =>
        {
            foreach (var item in AllNavItems) item.RefreshTitle();
            RefreshFilteredNav();
            UpdateStatusBar();
        };

        AppServices.Current.SettingsChanged += () =>
        {
            ApplyHiddenToolSettings();
            RefreshFilteredNav();
        };

        AppServices.Current.NavigationRequested += req =>
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                SelectTool(req.ToolKey, req.Target, req.Secondary, req.AutoStart);
            });
        };

        AppServices.Current.Watcher.TargetUpdated += _ =>
            Application.Current.Dispatcher.BeginInvoke(UpdateStatusBar);

        UpdateStatusBar();
        SelectTool("Info");
    }

    private void BuildNavItems()
    {
        NavToolItem[] items =
        [
            new() { Key = "Info", LocalizationKey = "Nav_Info", Icon = SymbolRegular.Info24, Group = "Monitor" },
            new() { Key = "Watcher", LocalizationKey = "Nav_Watcher", Icon = SymbolRegular.Eye24, Group = "Monitor" },
            new() { Key = "Lan", LocalizationKey = "Nav_Lan", Icon = SymbolRegular.Desktop24, Group = "Discovery" },
            new() { Key = "Ping", LocalizationKey = "Nav_Ping", Icon = SymbolRegular.Pulse24, Group = "Diagnostics" },
            new() { Key = "GeoPing", LocalizationKey = "Nav_GeoPing", Icon = SymbolRegular.Globe24, Group = "Diagnostics" },
            new() { Key = "Traceroute", LocalizationKey = "Nav_Traceroute", Icon = SymbolRegular.Map24, Group = "Diagnostics" },
            new() { Key = "Mtr", LocalizationKey = "Nav_Mtr", Icon = SymbolRegular.BranchFork24, Group = "Diagnostics" },
            new() { Key = "Iperf", LocalizationKey = "Nav_Iperf", Icon = SymbolRegular.Gauge24, Group = "Speed" },
            new() { Key = "SpeedTest", LocalizationKey = "Nav_SpeedTest", Icon = SymbolRegular.TopSpeed24, Group = "Speed" },
            new() { Key = "PortScanner", LocalizationKey = "Nav_PortScanner", Icon = SymbolRegular.Shield24, Group = "Discovery" },
            new() { Key = "Whois", LocalizationKey = "Nav_Whois", Icon = SymbolRegular.GlobeSearch24, Group = "Lookup" },
            new() { Key = "Upnp", LocalizationKey = "Nav_Upnp", Icon = SymbolRegular.Cast24, Group = "Discovery" },
            new() { Key = "Bonjour", LocalizationKey = "Nav_Bonjour", Icon = SymbolRegular.CompassNorthwest24, Group = "Discovery" },
            new() { Key = "Wifi", LocalizationKey = "Nav_Wifi", Icon = SymbolRegular.Wifi124, Group = "Discovery" },
            new() { Key = "Subnet", LocalizationKey = "Nav_Subnet", Icon = SymbolRegular.Server24, Group = "Discovery" },
            new() { Key = "Dns", LocalizationKey = "Nav_Dns", Icon = SymbolRegular.Database24, Group = "Lookup" },
            new() { Key = "Wol", LocalizationKey = "Nav_Wol", Icon = SymbolRegular.Power24, Group = "Tools" },
            new() { Key = "IpCalc", LocalizationKey = "Nav_IpCalc", Icon = SymbolRegular.Calculator24, Group = "Tools" },
            new() { Key = "Connections", LocalizationKey = "Nav_Connections", Icon = SymbolRegular.PlugConnected24, Group = "Monitor" },
            new() { Key = "Usage", LocalizationKey = "Nav_Usage", Icon = SymbolRegular.DataUsage24, Group = "Monitor" },
            new() { Key = "Settings", LocalizationKey = "Nav_Settings", Icon = SymbolRegular.Settings24, Group = "System" }
        ];

        foreach (var item in items)
            AllNavItems.Add(item);
    }

    private void ApplyHiddenToolSettings()
    {
        var hidden = new HashSet<string>(AppServices.Current.Settings.HiddenTools, StringComparer.OrdinalIgnoreCase);
        foreach (var item in AllNavItems)
        {
            item.IsVisibleInMenu = item.Key == "Settings" || !hidden.Contains(item.Key);
        }
    }

    partial void OnNavFilterChanged(string value) => RefreshFilteredNav();

    private void RefreshFilteredNav()
    {
        FilteredNavItems.Clear();
        var q = NavFilter?.Trim() ?? string.Empty;
        foreach (var item in AllNavItems)
        {
            if (item.Key == "Settings") continue; // Settings has dedicated footer button
            if (!item.IsVisibleInMenu && string.IsNullOrEmpty(q)) continue;
            if (!string.IsNullOrEmpty(q) &&
                !item.Title.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !item.Key.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredNavItems.Add(item);
        }
    }

    [RelayCommand]
    public void SelectNavItem(NavToolItem? item)
    {
        if (item is null) return;
        SelectTool(item.Key);
    }

    [RelayCommand]
    private void OpenSettings() => SelectTool("Settings");

    [RelayCommand]
    private void ToggleLanguage()
    {
        LocalizationService.Instance.ToggleLanguage();
        AppServices.Current.Settings.Language = LocalizationService.Instance.Language;
        AppServices.Current.SaveSettings();
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        IsDarkTheme = !IsDarkTheme;
        AppServices.Current.Settings.Theme = IsDarkTheme ? "Dark" : "Light";
        App.ApplyAppTheme(AppServices.Current.Settings.Theme);
        AppServices.Current.SaveSettings();
    }

    public void SelectTool(string key, string? target = null, string? secondary = null, bool autoStart = false)
    {
        var nav = AllNavItems.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (nav is not null)
        {
            foreach (var item in AllNavItems) item.IsSelected = false;
            nav.IsSelected = true;
            SelectedNavItem = nav;
        }

        if (!_viewCache.TryGetValue(key, out var view))
        {
            view = _viewFactory(key);
            _viewCache[key] = view;
        }

        CurrentView = view;

        if (!string.IsNullOrWhiteSpace(target))
        {
            if (view.DataContext is ITargetReceiver vmReceiver)
                vmReceiver.ReceiveTarget(target, secondary, autoStart);
            else if (view is ITargetReceiver viewReceiver)
                viewReceiver.ReceiveTarget(target, secondary, autoStart);
        }
    }

    public void UpdateStatusBar()
    {
        var primary = AppServices.Current.NetworkInfo.GetPrimaryActiveAdapter();
        StatusAdapterSummary = primary is not null
            ? $"{primary.Name}  •  {primary.PrimaryIPv4}  •  GW {primary.PrimaryGateway}"
            : "Offline";

        var targets = AppServices.Current.Watcher.GetTargets();
        int online = targets.Count(t => t.State == WatcherState.Online);
        int offline = targets.Count(t => t.State == WatcherState.Offline);
        var stateLabel = AppServices.Current.Watcher.IsRunning ? "ON" : "PAUSED";
        StatusWatcherSummary = $"Watcher ({stateLabel}): {online} online / {offline} offline";
    }

    public async Task CheckForUpdatesQuietlyAsync()
    {
        if (AppServices.Current.IsStorePackaged || !AppServices.Current.Settings.AutoCheckUpdates)
            return;

        try
        {
            await Task.Delay(2500);
            var res = await AppServices.Current.AutoUpdate.CheckForUpdatesAsync();
            if (res.IsSuccess && res.IsUpdateAvailable)
            {
                _availableUpdate = res;
                bool pt = LocalizationService.Instance.Language == "pt-BR";
                var sizeMb = res.AssetSizeBytes > 0 ? $" ({res.AssetSizeBytes / 1048576.0:F1} MB)" : "";
                UpdateBannerTitle = pt
                    ? $"Nova versão disponível: {res.TagName}{sizeMb}"
                    : $"New version available: {res.TagName}{sizeMb}";
                UpdateBannerDetail = pt
                    ? $"Versão atual: v{res.CurrentVersion} — clique para baixar, validar SHA-256 e reiniciar automaticamente."
                    : $"Current version: v{res.CurrentVersion} — click to download, verify SHA-256, and restart automatically.";
                IsUpdateBannerVisible = true;
            }
        }
        catch { /* background check should stay silent when offline */ }
    }

    [RelayCommand]
    private async Task InstallAvailableUpdateAsync()
    {
        if (AppServices.Current.IsStorePackaged || IsDownloadingUpdate || _availableUpdate is null) return;
        IsDownloadingUpdate = true;
        UpdateDownloadPercent = 0;
        _updateDownloadCts = new CancellationTokenSource();
        bool pt = LocalizationService.Instance.Language == "pt-BR";

        try
        {
            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                UpdateDownloadPercent = p.Percent;
                double dlMb = p.BytesDownloaded / 1048576.0;
                double totMb = p.TotalBytes / 1048576.0;
                UpdateBannerDetail = p.TotalBytes > 0
                    ? (pt ? $"Baixando atualização: {dlMb:F1} / {totMb:F1} MB ({p.Percent:F0}%)..." : $"Downloading update: {dlMb:F1} / {totMb:F1} MB ({p.Percent:F0}%)...")
                    : (pt ? $"Baixando atualização: {dlMb:F1} MB..." : $"Downloading update: {dlMb:F1} MB...");
            });

            var exePath = await AppServices.Current.AutoUpdate.DownloadAndVerifyUpdateAsync(_availableUpdate, progress, _updateDownloadCts.Token);
            UpdateBannerDetail = pt ? "SHA-256 verificado! Aplicando atualização e reiniciando..." : "SHA-256 verified! Applying update and restarting...";

            if (AutoUpdateService.LaunchSelfUpdaterAndPrepareExit(exePath, out var err))
            {
                AppServices.Current.RequestRestartForUpdate();
            }
            else
            {
                UpdateBannerDetail = err ?? "Failed to launch updater.";
            }
        }
        catch (OperationCanceledException)
        {
            UpdateBannerDetail = pt ? "Download cancelado." : "Download cancelled.";
        }
        catch (Exception ex)
        {
            UpdateBannerDetail = ex.Message;
        }
        finally
        {
            IsDownloadingUpdate = false;
            _updateDownloadCts?.Dispose();
            _updateDownloadCts = null;
        }
    }

    [RelayCommand]
    private void OpenUpdateReleaseNotes()
    {
        if (!string.IsNullOrWhiteSpace(_availableUpdate?.ReleaseUrl))
            AppServices.OpenUrlInBrowser(_availableUpdate.ReleaseUrl);
    }

    [RelayCommand]
    private void DismissUpdateBanner()
    {
        _updateDownloadCts?.Cancel();
        IsUpdateBannerVisible = false;
    }
}
