using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TheNetGuy.App.Controls;

/// <summary>
/// Animated circular Speedometer Gauge for Speed Test (non-linear 0 -> 1000+ Mbps scale).
/// </summary>
public sealed class SpeedGaugeControl : FrameworkElement
{
    public static readonly DependencyProperty ValueMbpsProperty =
        DependencyProperty.Register(nameof(ValueMbps), typeof(double), typeof(SpeedGaugeControl),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PhaseLabelProperty =
        DependencyProperty.Register(nameof(PhaseLabel), typeof(string), typeof(SpeedGaugeControl),
            new FrameworkPropertyMetadata("READY", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentColorProperty =
        DependencyProperty.Register(nameof(AccentColor), typeof(Color), typeof(SpeedGaugeControl),
            new FrameworkPropertyMetadata(Color.FromRgb(14, 165, 233), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ScaleMaxMbpsProperty =
        DependencyProperty.Register(nameof(ScaleMaxMbps), typeof(double), typeof(SpeedGaugeControl),
            new FrameworkPropertyMetadata(1000.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double ValueMbps { get => (double)GetValue(ValueMbpsProperty); set => SetValue(ValueMbpsProperty, value); }
    public string PhaseLabel { get => (string)GetValue(PhaseLabelProperty); set => SetValue(PhaseLabelProperty, value); }
    public Color AccentColor { get => (Color)GetValue(AccentColorProperty); set => SetValue(AccentColorProperty, value); }
    public double ScaleMaxMbps { get => (double)GetValue(ScaleMaxMbpsProperty); set => SetValue(ScaleMaxMbpsProperty, value); }

    private static readonly double[] Ticks1G = [0, 5, 10, 25, 50, 100, 250, 500, 1000];
    private static readonly double[] Ticks25G = [0, 50, 100, 250, 500, 1000, 1500, 2000, 2500];
    private static readonly double[] Ticks10G = [0, 100, 250, 500, 1000, 2500, 5000, 7500, 10000];

    private double[] ActiveTicks
    {
        get
        {
            double ceiling = Math.Max(ScaleMaxMbps, ValueMbps);
            if (ceiling > 2500) return Ticks10G;
            if (ceiling > 1000) return Ticks25G;
            return Ticks1G;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size < 80) return;

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double cx = ActualWidth / 2;
        double cy = ActualHeight * 0.56;
        double radius = size * 0.42;
        double thickness = Math.Max(10, size * 0.065);
        var ticks = ActiveTicks;

        const double startAngle = 140; // degrees
        const double sweepTotal = 260;

        // Track background arc
        DrawArc(dc, cx, cy, radius, startAngle, sweepTotal,
            new Pen(new SolidColorBrush(Color.FromArgb(45, 148, 163, 184)), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

        // Active value arc (piecewise non-linear mapping across 1G / 2.5G / 10G scales)
        double fraction = MapMbpsToFraction(ValueMbps, ticks);
        if (fraction > 0.005)
        {
            var pen = new Pen(new SolidColorBrush(AccentColor), thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            DrawArc(dc, cx, cy, radius, startAngle, sweepTotal * fraction, pen);
        }

        // Tick labels around outer edge
        var tickBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));
        var typeface = new Typeface("Segoe UI");
        for (int i = 0; i < ticks.Length; i++)
        {
            double frac = i / (double)(ticks.Length - 1);
            double rad = (startAngle + sweepTotal * frac) * Math.PI / 180.0;
            double lx = cx + Math.Cos(rad) * (radius - thickness * 1.48);
            double ly = cy + Math.Sin(rad) * (radius - thickness * 1.48);
            string label = FormatTickLabel(ticks[i]);
            var ft = new FormattedText(label,
                CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 9.5, tickBrush, dpi);
            dc.DrawText(ft, new Point(lx - ft.Width / 2, ly - ft.Height / 2));
        }

        // Digital speed readout in center (switches cleanly to Gbps at >= 1000 Mbps)
        bool useGbps = ValueMbps >= 1000.0;
        string readout = useGbps
            ? (ValueMbps >= 10000 ? $"{ValueMbps / 1000.0:F1}" : $"{ValueMbps / 1000.0:F2}")
            : (ValueMbps >= 100 ? $"{ValueMbps:F0}" : $"{ValueMbps:F1}");
        string unit = useGbps ? "Gbps" : "Mbps";

        var valText = new FormattedText(
            readout,
            CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            Math.Max(22, size * 0.155), new SolidColorBrush(AccentColor), dpi);
        dc.DrawText(valText, new Point(cx - valText.Width / 2, cy - valText.Height * 0.65));

        var unitText = new FormattedText(unit, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, Math.Max(11, size * 0.055), tickBrush, dpi);
        dc.DrawText(unitText, new Point(cx - unitText.Width / 2, cy + valText.Height * 0.25));

        var phaseText = new FormattedText(PhaseLabel ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            Math.Max(10.5, size * 0.05), tickBrush, dpi);
        dc.DrawText(phaseText, new Point(cx - phaseText.Width / 2, cy + radius * 0.62));
    }

    private static string FormatTickLabel(double mbps)
    {
        if (mbps >= 1000)
        {
            double g = mbps / 1000.0;
            return Math.Abs(g - Math.Round(g)) < 0.01 ? $"{g:F0}G" : $"{g:F1}G";
        }
        return mbps.ToString("0");
    }

    private static double MapMbpsToFraction(double mbps, double[] ticks)
    {
        if (mbps <= 0) return 0;
        if (mbps >= ticks[^1]) return 1;
        for (int i = 0; i < ticks.Length - 1; i++)
        {
            if (mbps <= ticks[i + 1])
            {
                double local = (mbps - ticks[i]) / (ticks[i + 1] - ticks[i]);
                return (i + local) / (ticks.Length - 1);
            }
        }
        return 1;
    }

    private static void DrawArc(DrawingContext dc, double cx, double cy, double r, double startDeg, double sweepDeg, Pen pen)
    {
        double startRad = startDeg * Math.PI / 180.0;
        double endRad = (startDeg + sweepDeg) * Math.PI / 180.0;
        var p1 = new Point(cx + r * Math.Cos(startRad), cy + r * Math.Sin(startRad));
        var p2 = new Point(cx + r * Math.Cos(endRad), cy + r * Math.Sin(endRad));

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(p1, false, false);
            ctx.ArcTo(p2, new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }
}
