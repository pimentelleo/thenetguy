using System.Windows;
using System.Windows.Media;

namespace TheNetGuy.App.Controls;

/// <summary>
/// Compact 30-check green/red uptime capsule strip for Watcher targets.
/// </summary>
public sealed class UptimeStripControl : FrameworkElement
{
    public static readonly DependencyProperty HistoryProperty =
        DependencyProperty.Register(nameof(History), typeof(IReadOnlyList<bool>), typeof(UptimeStripControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<bool>? History
    {
        get => (IReadOnlyList<bool>?)GetValue(HistoryProperty);
        set => SetValue(HistoryProperty, value);
    }

    private static readonly SolidColorBrush UpBrush = new(Color.FromRgb(34, 197, 94));
    private static readonly SolidColorBrush DownBrush = new(Color.FromRgb(239, 68, 68));
    private static readonly SolidColorBrush EmptyBrush = new(Color.FromArgb(45, 148, 163, 184));

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        const int slots = 30;
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 30 || h < 6) return;

        double gap = 2;
        double barW = Math.Max(2, (w - gap * (slots - 1)) / slots);
        var hist = History ?? Array.Empty<bool>();
        int offset = Math.Max(0, slots - hist.Count);

        for (int i = 0; i < slots; i++)
        {
            double x = i * (barW + gap);
            Brush brush = i < offset
                ? EmptyBrush
                : (hist[i - offset] ? UpBrush : DownBrush);
            dc.DrawRoundedRectangle(brush, null, new Rect(x, 0, barW, h), 1.5, 1.5);
        }
    }
}
