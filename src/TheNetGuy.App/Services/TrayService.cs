using System.Media;
using System.Windows;
using TheNetGuy.Core.Models;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace TheNetGuy.App.Services;

public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Action _showWindow;
    private readonly Action _exitApp;

    public TrayService(Action showWindow, Action exitApp)
    {
        _showWindow = showWindow;
        _exitApp = exitApp;

        Drawing.Icon icon;
        try
        {
            var streamInfo = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            icon = streamInfo is not null ? new Drawing.Icon(streamInfo.Stream) : Drawing.SystemIcons.Application;
        }
        catch
        {
            icon = Drawing.SystemIcons.Application;
        }

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = icon,
            Text = "TheNetGuy — Network Utilities",
            Visible = true,
            ContextMenuStrip = BuildMenu()
        };

        _notifyIcon.DoubleClick += (_, _) => _showWindow();

        AppServices.Current.Watcher.StateChanged += OnWatcherStateChanged;
        AppServices.Current.NotificationRequested += ShowBalloon;
        LocalizationService.Instance.PropertyChanged += (_, _) =>
        {
            _notifyIcon.ContextMenuStrip = BuildMenu();
        };
    }

    private Forms.ContextMenuStrip BuildMenu()
    {
        var loc = LocalizationService.Instance;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(loc["Tray_Open"], null, (_, _) => _showWindow());
        menu.Items.Add(loc["Tray_ToggleWatcher"], null, (_, _) =>
        {
            var w = AppServices.Current.Watcher;
            if (w.IsRunning) w.Stop(); else w.Start();
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(loc["Tray_Exit"], null, (_, _) => _exitApp());
        return menu;
    }

    private void OnWatcherStateChanged(WatcherEventLog ev)
    {
        var settings = AppServices.Current.Settings;
        if (settings.EnableWatcherSound)
        {
            try
            {
                if (ev.NewState == WatcherState.Offline) SystemSounds.Exclamation.Play();
                else SystemSounds.Asterisk.Play();
            }
            catch { }
        }

        if (settings.EnableWatcherNotifications)
        {
            var status = ev.NewState == WatcherState.Online ? "ONLINE" : "OFFLINE";
            ShowBalloon($"TheNetGuy Watcher: {ev.TargetName} is {status}", $"{ev.Host} — {ev.Details}");
        }
    }

    public void ShowBalloon(string title, string message)
    {
        try
        {
            _notifyIcon.ShowBalloonTip(4000, title, message, Forms.ToolTipIcon.Info);
        }
        catch { }
    }

    public void Dispose()
    {
        AppServices.Current.Watcher.StateChanged -= OnWatcherStateChanged;
        AppServices.Current.NotificationRequested -= ShowBalloon;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
