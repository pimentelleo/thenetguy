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

    public IReadOnlyList<LanguageOption> Languages => LocalizationCatalog.SupportedLanguages;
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
        _selectedLanguage = LocalizationService.Instance.Language;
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

        LocalizationService.Instance.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LocalizationService.Language))
                SelectedLanguage = LocalizationService.Instance.Language;
        };
    }

    partial void OnSelectedLanguageChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var norm = LocalizationCatalog.NormalizeLanguage(value);
        if (!string.Equals(LocalizationService.Instance.Language, norm, StringComparison.Ordinal))
            LocalizationService.Instance.Language = norm;
        if (!string.Equals(AppServices.Current.Settings.Language, norm, StringComparison.Ordinal))
        {
            AppServices.Current.Settings.Language = norm;
            AppServices.Current.SaveSettings();
        }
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
        var loc = LocalizationService.Instance;
        UpdateStatusText = loc["Msg_CheckingUpdates"];

        try
        {
            var res = await AppServices.Current.AutoUpdate.CheckForUpdatesAsync();
            if (!res.IsSuccess)
            {
                UpdateStatusText = res.Error ?? loc["Msg_UpdateCheckFailed"];
                return;
            }

            _latestUpdate = res;
            if (res.IsUpdateAvailable)
            {
                IsUpdateAvailable = true;
                var sizeMb = res.AssetSizeBytes > 0 ? $" ({res.AssetSizeBytes / 1048576.0:F1} MB)" : "";
                UpdateStatusText = loc.Format("Msg_UpdateReady", res.TagName, sizeMb);
                UpdateReleaseNotes = res.ReleaseNotes;
            }
            else
            {
                UpdateStatusText = loc.Format("Msg_UpToDate", CurrentVersionText);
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
        var loc = LocalizationService.Instance;

        try
        {
            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                UpdateProgressPercent = p.Percent;
                double dlMb = p.BytesDownloaded / 1048576.0;
                double totMb = p.TotalBytes / 1048576.0;
                UpdateStatusText = p.TotalBytes > 0
                    ? loc.Format("Msg_UpdateDownloadingPct", $"{dlMb:F1}", $"{totMb:F1}", $"{p.Percent:F0}")
                    : loc.Format("Msg_UpdateDownloading", $"{dlMb:F1}");
            });

            var exePath = await AppServices.Current.AutoUpdate.DownloadAndVerifyUpdateAsync(_latestUpdate, progress);
            UpdateStatusText = loc["Msg_UpdateApplying"];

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
