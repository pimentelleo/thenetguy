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

    public double ValueMbps { get => (double)GetValue(ValueMbpsProperty); set => SetValue(ValueMbpsProperty, value); }
    public string PhaseLabel { get => (string)GetValue(PhaseLabelProperty); set => SetValue(PhaseLabelProperty, value); }
    public Color AccentColor { get => (Color)GetValue(AccentColorProperty); set => SetValue(AccentColorProperty, value); }

    private static readonly double[] ScaleTicks = [0, 5, 10, 25, 50, 100, 250, 500, 1000];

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

        const double startAngle = 140; // degrees
        const double sweepTotal = 260;

        // Track background arc
        DrawArc(dc, cx, cy, radius, startAngle, sweepTotal,
            new Pen(new SolidColorBrush(Color.FromArgb(45, 148, 163, 184)), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

        // Active value arc (piecewise non-linear mapping so low & gigabit speeds both look great!)
        double fraction = MapMbpsToFraction(ValueMbps);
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
        for (int i = 0; i < ScaleTicks.Length; i++)
        {
            double frac = i / (double)(ScaleTicks.Length - 1);
            double rad = (startAngle + sweepTotal * frac) * Math.PI / 180.0;
            double lx = cx + Math.Cos(rad) * (radius - thickness * 1.45);
            double ly = cy + Math.Sin(rad) * (radius - thickness * 1.45);
            var ft = new FormattedText(ScaleTicks[i] >= 1000 ? "1G" : ScaleTicks[i].ToString("0"),
                CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 10, tickBrush, dpi);
            dc.DrawText(ft, new Point(lx - ft.Width / 2, ly - ft.Height / 2));
        }

        // Digital speed readout in center
        var valText = new FormattedText(
            ValueMbps >= 100 ? $"{ValueMbps:F0}" : $"{ValueMbps:F1}",
            CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            Math.Max(22, size * 0.16), new SolidColorBrush(AccentColor), dpi);
        dc.DrawText(valText, new Point(cx - valText.Width / 2, cy - valText.Height * 0.65));

        var unitText = new FormattedText("Mbps", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, Math.Max(11, size * 0.055), tickBrush, dpi);
        dc.DrawText(unitText, new Point(cx - unitText.Width / 2, cy + valText.Height * 0.25));

        var phaseText = new FormattedText(PhaseLabel ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            Math.Max(11, size * 0.055), tickBrush, dpi);
        dc.DrawText(phaseText, new Point(cx - phaseText.Width / 2, cy + radius * 0.62));
    }

    private static double MapMbpsToFraction(double mbps)
    {
        if (mbps <= 0) return 0;
        if (mbps >= ScaleTicks[^1]) return 1;
        for (int i = 0; i < ScaleTicks.Length - 1; i++)
        {
            if (mbps <= ScaleTicks[i + 1])
            {
                double local = (mbps - ScaleTicks[i]) / (ScaleTicks[i + 1] - ScaleTicks[i]);
                return (i + local) / (ScaleTicks.Length - 1);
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
