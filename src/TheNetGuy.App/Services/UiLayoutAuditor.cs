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
        }

        return issues;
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
