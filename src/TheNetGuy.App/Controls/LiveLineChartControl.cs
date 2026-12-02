using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TheNetGuy.App.Controls;

/// <summary>
/// High-DPI hardware-accelerated real-time 1 or 2 series line/area chart control.
/// </summary>
public sealed class LiveLineChartControl : FrameworkElement
{
    public static readonly DependencyProperty PrimaryValuesProperty =
        DependencyProperty.Register(nameof(PrimaryValues), typeof(IReadOnlyList<double>), typeof(LiveLineChartControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryValuesProperty =
        DependencyProperty.Register(nameof(SecondaryValues), typeof(IReadOnlyList<double>), typeof(LiveLineChartControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PrimaryColorProperty =
        DependencyProperty.Register(nameof(PrimaryColor), typeof(Color), typeof(LiveLineChartControl),
            new FrameworkPropertyMetadata(Color.FromRgb(14, 165, 233), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryColorProperty =
        DependencyProperty.Register(nameof(SecondaryColor), typeof(Color), typeof(LiveLineChartControl),
            new FrameworkPropertyMetadata(Color.FromRgb(168, 85, 247), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnitSuffixProperty =
        DependencyProperty.Register(nameof(UnitSuffix), typeof(string), typeof(LiveLineChartControl),
            new FrameworkPropertyMetadata("ms", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PrimaryLabelProperty =
        DependencyProperty.Register(nameof(PrimaryLabel), typeof(string), typeof(LiveLineChartControl),
            new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryLabelProperty =
        DependencyProperty.Register(nameof(SecondaryLabel), typeof(string), typeof(LiveLineChartControl),
            new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FixedMinYProperty =
        DependencyProperty.Register(nameof(FixedMinY), typeof(double?), typeof(LiveLineChartControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FixedMaxYProperty =
        DependencyProperty.Register(nameof(FixedMaxY), typeof(double?), typeof(LiveLineChartControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? PrimaryValues { get => (IReadOnlyList<double>?)GetValue(PrimaryValuesProperty); set => SetValue(PrimaryValuesProperty, value); }
    public IReadOnlyList<double>? SecondaryValues { get => (IReadOnlyList<double>?)GetValue(SecondaryValuesProperty); set => SetValue(SecondaryValuesProperty, value); }
    public Color PrimaryColor { get => (Color)GetValue(PrimaryColorProperty); set => SetValue(PrimaryColorProperty, value); }
    public Color SecondaryColor { get => (Color)GetValue(SecondaryColorProperty); set => SetValue(SecondaryColorProperty, value); }
    public string UnitSuffix { get => (string)GetValue(UnitSuffixProperty); set => SetValue(UnitSuffixProperty, value); }
    public string PrimaryLabel { get => (string)GetValue(PrimaryLabelProperty); set => SetValue(PrimaryLabelProperty, value); }
    public string SecondaryLabel { get => (string)GetValue(SecondaryLabelProperty); set => SetValue(SecondaryLabelProperty, value); }
    public double? FixedMinY { get => (double?)GetValue(FixedMinYProperty); set => SetValue(FixedMinYProperty, value); }
    public double? FixedMaxY { get => (double?)GetValue(FixedMaxYProperty); set => SetValue(FixedMaxYProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 40 || h < 40) return;

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double padLeft = 56, padRight = 14, padTop = 24, padBottom = 16;
        double plotW = Math.Max(10, w - padLeft - padRight);
        double plotH = Math.Max(10, h - padTop - padBottom);

        // Background card area
        var bgBrush = new SolidColorBrush(Color.FromArgb(24, 128, 128, 128));
        dc.DrawRoundedRectangle(bgBrush, new Pen(new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)), 1),
            new Rect(0, 0, w, h), 8, 8);

        var pVals = PrimaryValues ?? Array.Empty<double>();
        var sVals = SecondaryValues ?? Array.Empty<double>();

        // Determine Y scale
        double minY = FixedMinY ?? 0;
        double maxY = FixedMaxY ?? 10;

        var allValid = pVals.Concat(sVals).Where(v => !double.IsNaN(v) && !double.IsInfinity(v)).ToList();
        if (allValid.Count > 0)
        {
            if (!FixedMinY.HasValue) minY = Math.Min(0, allValid.Min());
            if (!FixedMaxY.HasValue)
            {
                double peak = allValid.Max();
                maxY = peak <= 0 ? 10 : peak * 1.18;
            }
        }
        if (Math.Abs(maxY - minY) < 0.001) maxY = minY + 10;

        // Gridlines & Y labels
        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(40, 148, 163, 184)), 1)
        {
            DashStyle = DashStyles.Dot
        };
        var labelBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));
        var typeface = new Typeface("Segoe UI");

        const int gridRows = 4;
        for (int i = 0; i <= gridRows; i++)
        {
            double frac = i / (double)gridRows;
            double y = padTop + plotH * (1 - frac);
            double val = minY + (maxY - minY) * frac;
            dc.DrawLine(gridPen, new Point(padLeft, y), new Point(padLeft + plotW, y));

            var text = new FormattedText(
                $"{val:F0} {UnitSuffix}",
                CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 10.5, labelBrush, dpi);
            dc.DrawText(text, new Point(Math.Max(4, padLeft - text.Width - 6), y - text.Height / 2));
        }

        // Draw Secondary then Primary series
        if (sVals.Count >= 2)
            DrawSeries(dc, sVals, SecondaryColor, padLeft, padTop, plotW, plotH, minY, maxY, fillAlpha: 38);
        if (pVals.Count >= 1)
            DrawSeries(dc, pVals, PrimaryColor, padLeft, padTop, plotW, plotH, minY, maxY, fillAlpha: 64);

        // Legend in top-right
        double legendX = w - padRight;
        if (!string.IsNullOrEmpty(SecondaryLabel) && sVals.Count > 0)
        {
            var lbl = $"{SecondaryLabel}: {sVals[^1]:F1} {UnitSuffix}";
            var ft = new FormattedText(lbl, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 11,
                new SolidColorBrush(SecondaryColor), dpi);
            legendX -= ft.Width;
            dc.DrawText(ft, new Point(legendX, 4));
            legendX -= 14;
        }
        if (!string.IsNullOrEmpty(PrimaryLabel) && pVals.Count > 0)
        {
            var last = pVals[^1];
            var lbl = double.IsNaN(last) ? $"{PrimaryLabel}: —" : $"{PrimaryLabel}: {last:F1} {UnitSuffix}";
            var ft = new FormattedText(lbl, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 11,
                new SolidColorBrush(PrimaryColor), dpi);
            legendX -= ft.Width;
            dc.DrawText(ft, new Point(legendX, 4));
        }
    }

    private static void DrawSeries(
        DrawingContext dc,
        IReadOnlyList<double> values,
        Color color,
        double padLeft, double padTop, double plotW, double plotH,
        double minY, double maxY, byte fillAlpha)
    {
        int count = values.Count;
        double stepX = count > 1 ? plotW / (count - 1) : 0;
        double baselineY = padTop + plotH;

        var lineGeo = new StreamGeometry();
        var areaGeo = new StreamGeometry();
        var points = new List<Point>(count);

        for (int i = 0; i < count; i++)
        {
            double v = values[i];
            if (double.IsNaN(v) || double.IsInfinity(v)) continue;
            double x = count == 1 ? padLeft + plotW / 2 : padLeft + i * stepX;
            double norm = Math.Clamp((v - minY) / (maxY - minY), 0, 1);
            double y = padTop + plotH * (1 - norm);
            points.Add(new Point(x, y));
        }

        if (points.Count == 0) return;

        if (points.Count == 1)
        {
            dc.DrawEllipse(new SolidColorBrush(color), null, points[0], 4, 4);
            return;
        }

        using (var ctx = lineGeo.Open())
        {
            ctx.BeginFigure(points[0], isFilled: false, isClosed: false);
            ctx.PolyLineTo(points.Skip(1).ToList(), isStroked: true, isSmoothJoin: true);
        }
        lineGeo.Freeze();

        using (var ctx = areaGeo.Open())
        {
            ctx.BeginFigure(new Point(points[0].X, baselineY), isFilled: true, isClosed: true);
            ctx.LineTo(points[0], false, false);
            ctx.PolyLineTo(points.Skip(1).ToList(), false, false);
            ctx.LineTo(new Point(points[^1].X, baselineY), false, false);
        }
        areaGeo.Freeze();

        var fillBrush = new LinearGradientBrush(
            Color.FromArgb(fillAlpha, color.R, color.G, color.B),
            Color.FromArgb(4, color.R, color.G, color.B), 90);
        dc.DrawGeometry(fillBrush, null, areaGeo);

        var pen = new Pen(new SolidColorBrush(color), 2.2) { LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(null, pen, lineGeo);

        // Highlight latest point
        dc.DrawEllipse(new SolidColorBrush(color), new Pen(Brushes.White, 1.5), points[^1], 3.5, 3.5);
    }
}
