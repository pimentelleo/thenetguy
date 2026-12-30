using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;
using TheNetGuy.Core.Services;

namespace TheNetGuy.App.ViewModels;

public sealed partial class ToolVisibilityToggle : ObservableObject
{
    public string Key { get; init; } = string.Empty;
    public string LocalizationKey { get; init; } = string.Empty;
    public string DisplayName => LocalizationService.Instance[LocalizationKey];

    [ObservableProperty] private bool _isVisible = true;
}

public sealed partial class SettingsViewModel : ObservableObject
{
    public ObservableCollection<ToolVisibilityToggle> ToolToggles { get; } = [];
    public ObservableCollection<FavoriteHost> Favorites { get; } = [];

    public IReadOnlyList<string> Languages { get; } = ["pt-BR", "en"];
    public IReadOnlyList<string> Themes { get; } = ["Dark", "Light", "System"];

    [ObservableProperty] private string _selectedLanguage;
    [ObservableProperty] private string _selectedTheme;
    [ObservableProperty] private bool _minimizeToTray;
    [ObservableProperty] private bool _autoCheckUpdates;
    [ObservableProperty] private bool _startWatcherOnLaunch;
    [ObservableProperty] private bool _enableWatcherNotifications;
    [ObservableProperty] private bool _enableWatcherSound;
    [ObservableProperty] private string _customIperf3Path;
    [ObservableProperty] private string _newFavName = string.Empty;
    [ObservableProperty] private string _newFavAddress = string.Empty;
    [ObservableProperty] private string _newFavNotes = string.Empty;
    [ObservableProperty] private string _aboutInfo;

    [ObservableProperty] private string _currentVersionText;
    [ObservableProperty] private string _updateStatusText = string.Empty;
    [ObservableProperty] private bool _isCheckingUpdates;
    [ObservableProperty] private bool _isUpdateAvailable;
    [ObservableProperty] private bool _isDownloadingUpdate;
    [ObservableProperty] private double _updateProgressPercent;
    [ObservableProperty] private string _updateReleaseNotes = string.Empty;
    private UpdateCheckResult? _latestUpdate;

    public bool IsStorePackaged => AppServices.Current.IsStorePackaged;
    public bool ShowGitHubUpdater => !IsStorePackaged;

    public SettingsViewModel()
    {
        var s = AppServices.Current.Settings;
        _selectedLanguage = s.Language;
        _selectedTheme = s.Theme;
        _minimizeToTray = s.MinimizeToTray;
        _autoCheckUpdates = s.AutoCheckUpdates;
        _startWatcherOnLaunch = s.StartWatcherOnLaunch;
        _enableWatcherNotifications = s.EnableWatcherNotifications;
        _enableWatcherSound = s.EnableWatcherSound;
        _customIperf3Path = s.CustomIperf3Path;

        var ver = AutoUpdateService.GetCurrentVersionString();
        _currentVersionText = $"v{ver}";

        var hidden = new HashSet<string>(s.HiddenTools, StringComparer.OrdinalIgnoreCase);
        (string Key, string Loc)[] tools =
        [
            ("Info", "Nav_Info"), ("Watcher", "Nav_Watcher"), ("Lan", "Nav_Lan"),
            ("Ping", "Nav_Ping"), ("GeoPing", "Nav_GeoPing"), ("Traceroute", "Nav_Traceroute"), ("Mtr", "Nav_Mtr"),
            ("Iperf", "Nav_Iperf"), ("SpeedTest", "Nav_SpeedTest"), ("PortScanner", "Nav_PortScanner"),
            ("Whois", "Nav_Whois"), ("Upnp", "Nav_Upnp"), ("Bonjour", "Nav_Bonjour"),
            ("Wifi", "Nav_Wifi"), ("Subnet", "Nav_Subnet"), ("Dns", "Nav_Dns"),
            ("Wol", "Nav_Wol"), ("IpCalc", "Nav_IpCalc"), ("Connections", "Nav_Connections"),
            ("Usage", "Nav_Usage")
        ];

        foreach (var (k, loc) in tools)
        {
            var toggle = new ToolVisibilityToggle { Key = k, LocalizationKey = loc, IsVisible = !hidden.Contains(k) };
            toggle.PropertyChanged += (_, _) => SaveMenuVisibility();
            ToolToggles.Add(toggle);
        }

        foreach (var fav in AppServices.Current.Storage.LoadFavorites())
            Favorites.Add(fav);

        var channelLabel = IsStorePackaged ? "Microsoft Store (MSIX)" : "Portable";
        _aboutInfo = $"TheNetGuy v{ver} ({channelLabel} • .NET 10 WPF Fluent UI)  •  Embedded IEEE OUI Vendor DB: {AppServices.Current.Oui.EntryCount:N0} entries  •  Data folder: {AppServices.Current.Storage.BaseDirectory}";
    }

    partial void OnSelectedLanguageChanged(string value)
    {
        AppServices.Current.Settings.Language = value;
        LocalizationService.Instance.Language = value;
        AppServices.Current.SaveSettings();
    }

    partial void OnSelectedThemeChanged(string value)
    {
        AppServices.Current.Settings.Theme = value;
        App.ApplyAppTheme(value);
        AppServices.Current.SaveSettings();
    }

    partial void OnMinimizeToTrayChanged(bool value) { AppServices.Current.Settings.MinimizeToTray = value; AppServices.Current.SaveSettings(); }
    partial void OnAutoCheckUpdatesChanged(bool value) { AppServices.Current.Settings.AutoCheckUpdates = value; AppServices.Current.SaveSettings(); }
    partial void OnStartWatcherOnLaunchChanged(bool value) { AppServices.Current.Settings.StartWatcherOnLaunch = value; AppServices.Current.SaveSettings(); }
    partial void OnEnableWatcherNotificationsChanged(bool value) { AppServices.Current.Settings.EnableWatcherNotifications = value; AppServices.Current.SaveSettings(); }
    partial void OnEnableWatcherSoundChanged(bool value) { AppServices.Current.Settings.EnableWatcherSound = value; AppServices.Current.SaveSettings(); }
    partial void OnCustomIperf3PathChanged(string value) { AppServices.Current.Settings.CustomIperf3Path = value; AppServices.Current.SaveSettings(); }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (IsStorePackaged || IsCheckingUpdates || IsDownloadingUpdate) return;
        IsCheckingUpdates = true;
        IsUpdateAvailable = false;
        UpdateReleaseNotes = string.Empty;
        bool pt = LocalizationService.Instance.Language == "pt-BR";
        UpdateStatusText = pt ? "Consultando GitHub Releases..." : "Checking GitHub Releases...";

        try
        {
            var res = await AppServices.Current.AutoUpdate.CheckForUpdatesAsync();
            if (!res.IsSuccess)
            {
                UpdateStatusText = res.Error ?? (pt ? "Falha ao verificar atualizações." : "Failed to check for updates.");
                return;
            }

            _latestUpdate = res;
            if (res.IsUpdateAvailable)
            {
                IsUpdateAvailable = true;
                var sizeMb = res.AssetSizeBytes > 0 ? $" ({res.AssetSizeBytes / 1048576.0:F1} MB)" : "";
                UpdateStatusText = pt
                    ? $"Nova versão disponível: {res.TagName}{sizeMb}"
                    : $"New version available: {res.TagName}{sizeMb}";
                UpdateReleaseNotes = res.ReleaseNotes;
            }
            else
            {
                UpdateStatusText = pt
                    ? $"Você já está na versão mais recente ({CurrentVersionText})."
                    : $"You are already on the latest version ({CurrentVersionText}).";
            }
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    [RelayCommand]
    private async Task DownloadAndInstallUpdateAsync()
    {
        if (IsStorePackaged || IsDownloadingUpdate || _latestUpdate is null) return;
        IsDownloadingUpdate = true;
        UpdateProgressPercent = 0;
        bool pt = LocalizationService.Instance.Language == "pt-BR";

        try
        {
            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                UpdateProgressPercent = p.Percent;
                double dlMb = p.BytesDownloaded / 1048576.0;
                double totMb = p.TotalBytes / 1048576.0;
                UpdateStatusText = p.TotalBytes > 0
                    ? (pt ? $"Baixando {dlMb:F1} / {totMb:F1} MB ({p.Percent:F0}%)..." : $"Downloading {dlMb:F1} / {totMb:F1} MB ({p.Percent:F0}%)...")
                    : (pt ? $"Baixando {dlMb:F1} MB..." : $"Downloading {dlMb:F1} MB...");
            });

            var exePath = await AppServices.Current.AutoUpdate.DownloadAndVerifyUpdateAsync(_latestUpdate, progress);
            UpdateStatusText = pt ? "SHA-256 verificado! Aplicando atualização e reiniciando..." : "SHA-256 verified! Applying update and restarting...";

            if (AutoUpdateService.LaunchSelfUpdaterAndPrepareExit(exePath, out var err))
            {
                AppServices.Current.RequestRestartForUpdate();
            }
            else
            {
                UpdateStatusText = err ?? "Failed to launch updater.";
            }
        }
        catch (Exception ex)
        {
            UpdateStatusText = ex.Message;
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

    [RelayCommand]
    private void OpenReleasePage()
    {
        var url = !string.IsNullOrWhiteSpace(_latestUpdate?.ReleaseUrl)
            ? _latestUpdate.ReleaseUrl
            : $"https://github.com/{AutoUpdateService.DefaultOwner}/{AutoUpdateService.DefaultRepo}/releases";
        AppServices.OpenUrlInBrowser(url);
    }

    [RelayCommand]
    private void OpenPrivacyPolicy() => AppServices.OpenUrlInBrowser(AppServices.PrivacyPolicyUrl);

    private void SaveMenuVisibility()
    {
        AppServices.Current.Settings.HiddenTools = ToolToggles.Where(t => !t.IsVisible).Select(t => t.Key).ToList();
        AppServices.Current.SaveSettings();
    }

    [RelayCommand]
    private void BrowseIperf3()
    {
        var dlg = new OpenFileDialog { Filter = "iperf3 executable (iperf3.exe)|iperf3.exe|Executables (*.exe)|*.exe" };
        if (dlg.ShowDialog() == true)
            CustomIperf3Path = dlg.FileName;
    }

    [RelayCommand]
    private void AddFavorite()
    {
        if (string.IsNullOrWhiteSpace(NewFavAddress)) return;
        Favorites.Add(new FavoriteHost
        {
            Name = string.IsNullOrWhiteSpace(NewFavName) ? NewFavAddress.Trim() : NewFavName.Trim(),
            Address = NewFavAddress.Trim(),
            Notes = NewFavNotes.Trim()
        });
        AppServices.Current.Storage.SaveFavorites(Favorites.ToList());
        AppServices.Current.AddRecentTarget(NewFavAddress);
        NewFavName = NewFavAddress = NewFavNotes = string.Empty;
    }

    [RelayCommand]
    private void DeleteFavorite(FavoriteHost? fav)
    {
        if (fav is null) return;
        Favorites.Remove(fav);
        AppServices.Current.Storage.SaveFavorites(Favorites.ToList());
    }

    [RelayCommand]
    private void PingFavorite(FavoriteHost? fav)
    {
        if (fav is not null)
            AppServices.Current.NavigateTo("Ping", fav.Address, autoStart: true);
    }
}
