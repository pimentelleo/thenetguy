using System.Text.Json;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class StorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _lock = new();
    public string BaseDirectory { get; }

    public StorageService(string? baseDirectory = null)
    {
        BaseDirectory = baseDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TheNetGuy");
        Directory.CreateDirectory(BaseDirectory);
    }

    public AppSettings LoadSettings() => LoadOrDefault("settings.json", () => new AppSettings());
    public void SaveSettings(AppSettings settings) => Save("settings.json", settings);

    public List<FavoriteHost> LoadFavorites() => LoadOrDefault("favorites.json", () => new List<FavoriteHost>
    {
        new() { Name = "Google DNS", Address = "8.8.8.8", Notes = "Primary Public DNS" },
        new() { Name = "Cloudflare DNS", Address = "1.1.1.1", Notes = "Fast Public DNS" },
        new() { Name = "Quad9 DNS", Address = "9.9.9.9", Notes = "Security-filtered DNS" },
        new() { Name = "GitHub", Address = "github.com", Notes = "Code hosting" }
    });
    public void SaveFavorites(List<FavoriteHost> favorites) => Save("favorites.json", favorites);

    public Dictionary<string, SavedDeviceProfile> LoadDeviceProfiles()
        => LoadOrDefault("device_profiles.json", () => new Dictionary<string, SavedDeviceProfile>(StringComparer.OrdinalIgnoreCase));
    public void SaveDeviceProfiles(Dictionary<string, SavedDeviceProfile> profiles)
        => Save("device_profiles.json", profiles);

    public List<WatcherTarget> LoadWatchers() => LoadOrDefault("watchers.json", () => new List<WatcherTarget>
    {
        new() { Name = "Cloudflare DNS", Host = "1.1.1.1", CheckType = WatcherCheckType.Icmp, IntervalSeconds = 15 },
        new() { Name = "Google HTTPS", Host = "https://www.google.com", CheckType = WatcherCheckType.Http, ExpectedHttpStatus = 200, IntervalSeconds = 30 }
    });
    public void SaveWatchers(List<WatcherTarget> targets) => Save("watchers.json", targets);

    public List<WolDevice> LoadWolDevices() => LoadOrDefault("wol_devices.json", () => new List<WolDevice>());
    public void SaveWolDevices(List<WolDevice> devices) => Save("wol_devices.json", devices);

    public List<SpeedTestResult> LoadSpeedTestHistory() => LoadOrDefault("speedtest_history.json", () => new List<SpeedTestResult>());
    public void SaveSpeedTestHistory(List<SpeedTestResult> history) => Save("speedtest_history.json", history);

    public List<DailyUsageRecord> LoadUsageHistory() => LoadOrDefault("usage_history.json", () => new List<DailyUsageRecord>());
    public void SaveUsageHistory(List<DailyUsageRecord> records) => Save("usage_history.json", records);

    private T LoadOrDefault<T>(string fileName, Func<T> defaultFactory)
    {
        lock (_lock)
        {
            var path = Path.Combine(BaseDirectory, fileName);
            if (!File.Exists(path))
                return defaultFactory();

            try
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? defaultFactory();
            }
            catch
            {
                return defaultFactory();
            }
        }
    }

    private void Save<T>(string fileName, T data)
    {
        lock (_lock)
        {
            Directory.CreateDirectory(BaseDirectory);
            var path = Path.Combine(BaseDirectory, fileName);
            var tmp = path + ".tmp";
            var json = JsonSerializer.Serialize(data, JsonOptions);
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, overwrite: true);
        }
    }
}
