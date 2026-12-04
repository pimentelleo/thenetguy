using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Services;

public static class UiLayoutAuditor
{
    public static List<string> AuditWindow(MainWindow win, MainViewModel vm, string? screenshotDir = null)
    {
        var issues = new List<string>();
        if (!string.IsNullOrWhiteSpace(screenshotDir))
            Directory.CreateDirectory(screenshotDir);

        // Audit sidebar navigation buttons too
        AuditTree("Sidebar", win, issues, includeOnlyButtonsAndIcons: true);

        var keys = vm.AllNavItems.Select(x => x.Key).ToList();
        foreach (var key in keys)
        {
            vm.SelectTool(key);
            PumpDispatcher();
            win.UpdateLayout();
            PumpDispatcher();

            if (!string.IsNullOrWhiteSpace(screenshotDir) && win.ActualWidth > 0 && win.ActualHeight > 0)
            {
                var rtb = new RenderTargetBitmap((int)win.ActualWidth, (int)win.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(win);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using var fs = File.Create(Path.Combine(screenshotDir, $"{key}.png"));
                enc.Save(fs);
            }

            if (vm.CurrentView is DependencyObject viewRoot)
                AuditTree(key, viewRoot, issues, includeOnlyButtonsAndIcons: false);

            // Also audit LAN Peer-to-Peer Client and Server sub-modes in SpeedTestView
            if (key == "SpeedTest" && vm.CurrentView is DependencyObject spdRoot && vm.CurrentView.DataContext is SpeedTestViewModel spdVm)
            {
                spdVm.SetLanModeCommand.Execute(null);
                spdVm.SetLanClientRoleCommand.Execute(null);
                PumpDispatcher(); win.UpdateLayout(); PumpDispatcher();
                AuditTree("SpeedTest-LanClient", spdRoot, issues, includeOnlyButtonsAndIcons: false);

                spdVm.SetLanServerRoleCommand.Execute(null);
                PumpDispatcher(); win.UpdateLayout(); PumpDispatcher();
                AuditTree("SpeedTest-LanServer", spdRoot, issues, includeOnlyButtonsAndIcons: false);

                spdVm.SetInternetModeCommand.Execute(null);
                PumpDispatcher(); win.UpdateLayout();
            }
        }

        return issues;
    }

    public static async Task<string> VerifyMtrAndPingComboBoxBehaviorAsync(MainWindow win, MainViewModel vm)
    {
        // 1. MTR: type a brand-new IP AND an existing suggestion into the real editable ComboBox
        vm.SelectTool("Mtr");
        PumpDispatcher();
        win.UpdateLayout();
        PumpDispatcher();

        if (vm.CurrentView is not DependencyObject mtrView || vm.CurrentView.DataContext is not MtrViewModel mtrVm)
            throw new InvalidOperationException("Failed to resolve MtrView.");

        var mtrCb = FindEditableComboBox(mtrView) ?? throw new InvalidOperationException("MtrView ComboBox not found.");

        // Case A: brand-new IP not in suggestions
        mtrCb.Text = "127.0.0.1";
        PumpDispatcher();
        var mtrTaskA = mtrVm.StartAsync();
        for (int i = 0; i < 40 && mtrVm.Hops.Count == 0; i++)
        {
            await Task.Delay(100);
            PumpDispatcher();
        }
        if (mtrCb.Text != "127.0.0.1" || mtrVm.Target != "127.0.0.1" || mtrVm.Hops.Count == 0)
            throw new InvalidOperationException($"MTR Case A failed: cb.Text='{mtrCb.Text}', Target='{mtrVm.Target}', Hops={mtrVm.Hops.Count}, Status='{mtrVm.StatusText}'");
        mtrVm.Stop();
        try { await mtrTaskA; } catch { }

        // Case B: existing suggestion at index > 0
        var existingTarget = mtrVm.TargetSuggestions.LastOrDefault(s => s != "127.0.0.1") ?? "1.1.1.1";
        mtrCb.Text = existingTarget;
        PumpDispatcher();
        var mtrTaskB = mtrVm.StartAsync();
        await Task.Delay(400);
        PumpDispatcher();
        if (mtrCb.Text != existingTarget || mtrVm.Target != existingTarget)
            throw new InvalidOperationException($"MTR Case B failed: cb.Text='{mtrCb.Text}', Target='{mtrVm.Target}', Expected='{existingTarget}'");
        mtrVm.Stop();
        try { await mtrTaskB; } catch { }

        // 2. Ping: type 127.0.0.1 into editable ComboBox and verify it stays intact and gets replies
        vm.SelectTool("Ping");
        PumpDispatcher();
        win.UpdateLayout();
        PumpDispatcher();

        if (vm.CurrentView is not DependencyObject pingView || vm.CurrentView.DataContext is not PingViewModel pingVm)
            throw new InvalidOperationException("Failed to resolve PingView.");

        var pingCb = FindEditableComboBox(pingView) ?? throw new InvalidOperationException("PingView ComboBox not found.");
        pingCb.Text = "127.0.0.1";
        PumpDispatcher();
        var pingTask = pingVm.StartAsync();
        for (int i = 0; i < 30 && pingVm.Replies.Count == 0; i++)
        {
            await Task.Delay(100);
            PumpDispatcher();
        }
        if (pingCb.Text != "127.0.0.1" || pingVm.Target != "127.0.0.1" || pingVm.Replies.Count == 0)
            throw new InvalidOperationException($"Ping failed: cb.Text='{pingCb.Text}', Target='{pingVm.Target}', Replies={pingVm.Replies.Count}");
        pingVm.Stop();
        try { await pingTask; } catch { }

        return $"MTR(new=127.0.0.1 hops={mtrVm.Hops.Count}, existing={existingTarget}) & Ping(replies={pingVm.Replies.Count}) ComboBox OK";
    }

    private static ComboBox? FindEditableComboBox(DependencyObject parent)
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ComboBox cb && cb.IsEditable) return cb;
            var deeper = FindEditableComboBox(child);
            if (deeper is not null) return deeper;
        }
        return null;
    }

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void AuditTree(string viewKey, DependencyObject root, List<string> issues, bool includeOnlyButtonsAndIcons)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        var dpi = VisualTreeHelper.GetDpi((Visual)root).PixelsPerDip;

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (cur is FrameworkElement fe && fe.Visibility != Visibility.Visible)
                continue;

            // Verify every SymbolIcon glyph actually exists in its resolved GlyphTypeface!
            if (cur is Wpf.Ui.Controls.SymbolIcon symIcon)
            {
                var glyphChar = symIcon.Glyph;
                if (!string.IsNullOrEmpty(glyphChar))
                {
                    int cp = char.ConvertToUtf32(glyphChar, 0);
                    var innerTb = FindVisualChild<TextBlock>(symIcon);
                    var ff = innerTb?.FontFamily ?? symIcon.FontFamily;
                    var tf = new Typeface(ff, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                    if (tf.TryGetGlyphTypeface(out var gtf) && !gtf.CharacterToGlyphMap.ContainsKey(cp))
                        issues.Add($"{viewKey} SymbolIcon '{symIcon.Symbol}' (U+{cp:X4}) missing glyph in font '{ff}'!");
                }
            }

            if (includeOnlyButtonsAndIcons)
            {
                int sc = VisualTreeHelper.GetChildrenCount(cur);
                for (int i = 0; i < sc; i++) queue.Enqueue(VisualTreeHelper.GetChild(cur, i));
                continue;
            }

            if (cur is ComboBox cb && cb.ActualWidth > 0)
            {
                // For editable ComboBoxes (like adapter/subnet/target history), check currently displayed text;
                // for fixed dropdown selectors, check every item in ItemsSource so nothing clips on selection.
                string longest = cb.Text ?? "";
                if (!cb.IsEditable && cb.ItemsSource is not null && cb.DisplayMemberPath != "Name")
                {
                    foreach (var item in cb.ItemsSource)
                    {
                        string s = string.IsNullOrEmpty(cb.DisplayMemberPath)
                            ? item?.ToString() ?? ""
                            : item?.GetType().GetProperty(cb.DisplayMemberPath)?.GetValue(item)?.ToString() ?? "";
                        if (s.Length > longest.Length) longest = s;
                    }
                }
                var cp = FindVisualChild<ContentPresenter>(cb);
                double availW = cp is not null && cp.ActualWidth > 0 ? cp.ActualWidth : (cb.ActualWidth - 46);
                double neededW = MeasureControlText(longest, cb, dpi);
                if (neededW > availW + 1.0)
                    issues.Add($"{viewKey} ComboBox (W={cb.ActualWidth:F0}, Avail={availW:F0}) clips '{longest}' (needs {neededW:F0}px -> MinWidth>={cb.ActualWidth + (neededW - availW) + 10:F0})");
            }
            else if (cur is TextBox tb && tb.ActualWidth > 0 && !tb.IsReadOnly && !tb.AcceptsReturn)
            {
                var host = FindVisualChild<ScrollViewer>(tb);
                double availW = host is not null && host.ViewportWidth > 0 ? host.ViewportWidth : (tb.ActualWidth - 24);
                string sample = tb.Text ?? "";
                // Skip intentionally scrollable long port lists (e.g. 45 comma-separated ports)
                if (!string.IsNullOrEmpty(sample) && sample.Length <= 50)
                {
                    double neededW = MeasureControlText(sample, tb, dpi);
                    if (neededW > availW + 2.0)
                        issues.Add($"{viewKey} TextBox (W={tb.ActualWidth:F0}, View={availW:F0}) clips text '{sample}' (needs {neededW:F0}px)");
                }
                if (tb.GetType().Namespace?.StartsWith("Wpf.Ui") == true)
                {
                    var ph = tb.GetType().GetProperty("PlaceholderText")?.GetValue(tb) as string ?? "";
                    if (!string.IsNullOrEmpty(ph) && string.IsNullOrEmpty(sample))
                    {
                        double phW = MeasureControlText(ph, tb, dpi);
                        if (phW > availW + 6.0)
                            issues.Add($"{viewKey} TextBox (W={tb.ActualWidth:F0}, View={availW:F0}) clips placeholder '{ph}' (needs {phW:F0}px)");
                    }
                }
            }
            else if (cur is Button btn && btn.ActualWidth > 0 && btn.Content is string btnStr && btnStr.Length > 1)
            {
                var cp = FindVisualChild<ContentPresenter>(btn);
                if (cp is not null && cp.ActualWidth > 0)
                {
                    double neededW = MeasureControlText(btnStr, btn, dpi);
                    if (neededW > cp.ActualWidth + 2.0)
                        issues.Add($"{viewKey} Button (W={btn.ActualWidth:F0}) clips '{btnStr}' (avail={cp.ActualWidth:F0}, needs={neededW:F0})");
                }
            }
            else if (cur is CheckBox chk && chk.ActualWidth > 0 && chk.Content is string chkStr)
            {
                var cp = FindVisualChild<ContentPresenter>(chk);
                if (cp is not null && cp.ActualWidth > 0)
                {
                    double neededW = MeasureControlText(chkStr, chk, dpi);
                    if (neededW > cp.ActualWidth + 2.0)
                        issues.Add($"{viewKey} CheckBox (W={chk.ActualWidth:F0}) clips '{chkStr}' (avail={cp.ActualWidth:F0}, needs={neededW:F0})");
                }
            }
            else if (cur is DataGrid dg)
            {
                foreach (var col in dg.Columns)
                {
                    if (col.Header is string hdr && col.ActualWidth > 0)
                    {
                        double neededW = MeasureControlText(hdr, dg, dpi) + 22;
                        if (neededW > col.ActualWidth + 1)
                            issues.Add($"{viewKey} DataGrid col '{hdr}' (W={col.ActualWidth:F0}px) clips header (needs ~{neededW:F0}px)");
                    }
                }
            }

            int count = VisualTreeHelper.GetChildrenCount(cur);
            for (int i = 0; i < count; i++)
                queue.Enqueue(VisualTreeHelper.GetChild(cur, i));
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            var deeper = FindVisualChild<T>(child);
            if (deeper is not null) return deeper;
        }
        return null;
    }

    private static double MeasureControlText(string text, Control ctrl, double dpi)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(ctrl.FontFamily, ctrl.FontStyle, ctrl.FontWeight, ctrl.FontStretch),
            ctrl.FontSize, Brushes.White, dpi);
        return ft.WidthIncludingTrailingWhitespace;
    }
}
