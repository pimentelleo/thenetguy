using System.IO;
using System.Windows;
using System.Windows.Threading;
using TheNetGuy.App.Services;
using TheNetGuy.Core.Services;
using Wpf.Ui.Appearance;

namespace TheNetGuy.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AutoUpdateService.CleanupOldUpdateBackup();

        var settings = AppServices.Current.Settings;
        LocalizationService.Instance.Language = settings.Language;
        ApplyAppTheme(settings.Theme);

        if (e.Args.Contains("--self-check", StringComparer.OrdinalIgnoreCase))
        {
            RunSelfCheck();
            return;
        }

        if (settings.StartWatcherOnLaunch)
            AppServices.Current.Watcher.Start();

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
        mainWindow.StartBackgroundUpdateCheck();
    }

    private void RunSelfCheck()
    {
        var reportPath = Path.Combine(AppServices.Current.Storage.BaseDirectory, "selfcheck.txt");
        try
        {
            var win = new MainWindow();
            MainWindow = win;
            win.ShowInTaskbar = false;
            win.WindowState = WindowState.Minimized;
            win.Show();

            var okViews = win.VerifyAllViews();
            LocalizationService.Instance.ToggleLanguage();
            LocalizationService.Instance.ToggleLanguage();
            ApplyAppTheme("Light");
            ApplyAppTheme(AppServices.Current.Settings.Theme);

            File.WriteAllText(reportPath, $"OK: Verified {okViews.Count} views: {string.Join(", ", okViews)}");
            win.ForceClose();
            Shutdown(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(reportPath, $"FAIL: {ex}");
            Shutdown(1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var logPath = Path.Combine(AppServices.Current.Storage.BaseDirectory, "crash.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Exception}\n\n");
        }
        catch { }
    }

    public static void ApplyAppTheme(string themeName)
    {
        var theme = themeName switch
        {
            "Light" => ApplicationTheme.Light,
            "System" => ApplicationThemeManager.GetSystemTheme() == SystemTheme.Light
                ? ApplicationTheme.Light
                : ApplicationTheme.Dark,
            _ => ApplicationTheme.Dark
        };

        ApplicationThemeManager.Apply(theme);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppServices.Current.Watcher.Dispose();
        base.OnExit(e);
    }
}

