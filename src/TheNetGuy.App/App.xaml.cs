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
        if (!AppServices.Current.IsStorePackaged)
            AutoUpdateService.CleanupOldUpdateBackup();

        var settings = AppServices.Current.Settings;
        LocalizationService.Instance.Language = settings.Language;
        ApplyAppTheme(settings.Theme);

        if (e.Args.Contains("--self-check", StringComparer.OrdinalIgnoreCase))
        {
            RunSelfCheck();
            return;
        }

        var auditIdx = Array.FindIndex(e.Args, a => a.Equals("--ui-audit", StringComparison.OrdinalIgnoreCase));
        if (auditIdx >= 0)
        {
            string? outDir = auditIdx + 1 < e.Args.Length ? e.Args[auditIdx + 1] : null;
            RunUiAudit(outDir);
            return;
        }

        if (settings.StartWatcherOnLaunch)
            AppServices.Current.Watcher.Start();

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
        if (!AppServices.Current.IsStorePackaged)
            mainWindow.StartBackgroundUpdateCheck();
    }

    private async void RunSelfCheck()
    {
        var reportPath = Path.Combine(AppServices.Current.Storage.BaseDirectory, "selfcheck.txt");
        try
        {
            var win = new MainWindow
            {
                Left = -20000,
                Top = -20000,
                ShowInTaskbar = false
            };
            MainWindow = win;
            win.Show();

            var okViews = win.VerifyAllViews();
            var comboSummary = await win.VerifyMtrAndPingAsync();
            LocalizationService.Instance.ToggleLanguage();
            LocalizationService.Instance.Language = LocalizationCatalog.NormalizeLanguage(AppServices.Current.Settings.Language);
            ApplyAppTheme("Light");
            ApplyAppTheme(AppServices.Current.Settings.Theme);

            File.WriteAllText(reportPath, $"OK: Verified {okViews.Count} views + {comboSummary}");
            win.ForceClose();
            Shutdown(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(reportPath, $"FAIL: {ex}");
            Shutdown(1);
        }
    }

    private void RunUiAudit(string? screenshotDir)
    {
        var reportPath = Path.Combine(AppServices.Current.Storage.BaseDirectory, "uiaudit.txt");
        try
        {
            var win = new MainWindow
            {
                Width = 1320,
                Height = 840,
                Left = -20000,
                Top = -20000,
                ShowInTaskbar = false
            };
            MainWindow = win;
            win.Show();

            var issues = new List<string>();
            LocalizationService.Instance.Language = "en";
            issues.AddRange(win.RunLayoutAudit(null).Select(x => $"[1320 en] {x}"));

            LocalizationService.Instance.Language = "pt-BR";
            issues.AddRange(win.RunLayoutAudit(screenshotDir).Select(x => $"[1320 pt-BR] {x}"));

            LocalizationService.Instance.Language = "de";
            issues.AddRange(win.RunLayoutAudit(null).Select(x => $"[1320 de] {x}"));

            LocalizationService.Instance.Language = "ja";
            issues.AddRange(win.RunLayoutAudit(null).Select(x => $"[1320 ja] {x}"));

            win.Width = 960;
            win.Height = 620;
            LocalizationService.Instance.Language = "pt-BR";
            issues.AddRange(win.RunLayoutAudit(null).Select(x => $"[960 pt-BR] {x}"));

            LocalizationService.Instance.Language = "de";
            issues.AddRange(win.RunLayoutAudit(null).Select(x => $"[960 de] {x}"));

            LocalizationService.Instance.Language = LocalizationCatalog.NormalizeLanguage(AppServices.Current.Settings.Language);

            var lines = new List<string> { $"ISSUES: {issues.Count}" };
            lines.AddRange(issues);
            File.WriteAllLines(reportPath, lines);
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
        AppServices.Current.LanSpeedTest.Dispose();
        base.OnExit(e);
    }
}

