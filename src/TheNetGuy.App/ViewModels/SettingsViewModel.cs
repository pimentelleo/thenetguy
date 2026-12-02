using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Models;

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
    [ObservableProperty] private bool _startWatcherOnLaunch;
    [ObservableProperty] private bool _enableWatcherNotifications;
    [ObservableProperty] private bool _enableWatcherSound;
    [ObservableProperty] private string _customIperf3Path;
    [ObservableProperty] private string _newFavName = string.Empty;
    [ObservableProperty] private string _newFavAddress = string.Empty;
    [ObservableProperty] private string _newFavNotes = string.Empty;
    [ObservableProperty] private string _aboutInfo;

    public SettingsViewModel()
    {
        var s = AppServices.Current.Settings;
        _selectedLanguage = s.Language;
        _selectedTheme = s.Theme;
        _minimizeToTray = s.MinimizeToTray;
        _startWatcherOnLaunch = s.StartWatcherOnLaunch;
        _enableWatcherNotifications = s.EnableWatcherNotifications;
        _enableWatcherSound = s.EnableWatcherSound;
        _customIperf3Path = s.CustomIperf3Path;

        var hidden = new HashSet<string>(s.HiddenTools, StringComparer.OrdinalIgnoreCase);
        (string Key, string Loc)[] tools =
        [
            ("Info", "Nav_Info"), ("Watcher", "Nav_Watcher"), ("Lan", "Nav_Lan"),
            ("Ping", "Nav_Ping"), ("GeoPing", "Nav_GeoPing"), ("Traceroute", "Nav_Traceroute"),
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

        _aboutInfo = $"TheNetGuy v1.0.0 (.NET 10 WPF Fluent UI)  •  Embedded IEEE OUI Vendor DB: {AppServices.Current.Oui.EntryCount:N0} entries  •  Data folder: {AppServices.Current.Storage.BaseDirectory}";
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
    partial void OnStartWatcherOnLaunchChanged(bool value) { AppServices.Current.Settings.StartWatcherOnLaunch = value; AppServices.Current.SaveSettings(); }
    partial void OnEnableWatcherNotificationsChanged(bool value) { AppServices.Current.Settings.EnableWatcherNotifications = value; AppServices.Current.SaveSettings(); }
    partial void OnEnableWatcherSoundChanged(bool value) { AppServices.Current.Settings.EnableWatcherSound = value; AppServices.Current.SaveSettings(); }
    partial void OnCustomIperf3PathChanged(string value) { AppServices.Current.Settings.CustomIperf3Path = value; AppServices.Current.SaveSettings(); }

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
