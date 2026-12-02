using System.Globalization;
using System.Windows;
using System.Windows.Media;
using TheNetGuy.Core.Models;

namespace TheNetGuy.App.Controls;

/// <summary>
/// PingTools-style Wi-Fi Channel Overlap Chart rendering parabolic RF spectrum envelopes per Access Point.
/// </summary>
public sealed class WifiChannelChartControl : FrameworkElement
{
    private static readonly Color[] Palette =
    [
        Color.FromRgb(14, 165, 233),
        Color.FromRgb(34, 197, 94),
        Color.FromRgb(249, 115, 22),
        Color.FromRgb(168, 85, 247),
        Color.FromRgb(236, 72, 153),
        Color.FromRgb(234, 179, 8),
        Color.FromRgb(20, 184, 166),
        Color.FromRgb(99, 102, 241),
        Color.FromRgb(244, 63, 94)
    ];

    public static readonly DependencyProperty AccessPointsProperty =
        DependencyProperty.Register(nameof(AccessPoints), typeof(IReadOnlyList<WifiAccessPoint>), typeof(WifiChannelChartControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BandProperty =
        DependencyProperty.Register(nameof(Band), typeof(string), typeof(WifiChannelChartControl),
            new FrameworkPropertyMetadata("2.4 GHz", FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<WifiAccessPoint>? AccessPoints
    {
        get => (IReadOnlyList<WifiAccessPoint>?)GetValue(AccessPointsProperty);
        set => SetValue(AccessPointsProperty, value);
    }

    public string Band
    {
        get => (string)GetValue(BandProperty);
        set => SetValue(BandProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 80 || h < 80) return;

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double padLeft = 52, padRight = 18, padTop = 22, padBottom = 30;
        double plotW = w - padLeft - padRight;
        double plotH = h - padTop - padBottom;

        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(24, 128, 128, 128)),
            new Pen(new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)), 1),
            new Rect(0, 0, w, h), 8, 8);

        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(42, 148, 163, 184)), 1) { DashStyle = DashStyles.Dot };
        var textBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));
        var typeface = new Typeface("Segoe UI");

        // Y-axis: -100 dBm to -20 dBm
        const double minDbm = -100;
        const double maxDbm = -20;
        for (int dbm = -100; dbm <= -20; dbm += 20)
        {
            double norm = (dbm - minDbm) / (maxDbm - minDbm);
            double y = padTop + plotH * (1 - norm);
            dc.DrawLine(gridPen, new Point(padLeft, y), new Point(padLeft + plotW, y));
            var ft = new FormattedText($"{dbm} dBm", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 10, textBrush, dpi);
            dc.DrawText(ft, new Point(4, y - ft.Height / 2));
        }

        // X-axis channels for 2.4 GHz, 5 GHz, and 6 GHz
        bool is24 = Band == "2.4 GHz";
        bool is6 = Band == "6 GHz";
        int[] axisChannels = is24
            ? [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13]
            : is6
                ? [1, 17, 33, 49, 65, 81, 97, 113, 129, 145, 161, 177, 193, 209, 225]
                : [36, 40, 44, 48, 52, 56, 60, 64, 100, 108, 116, 124, 132, 140, 149, 153, 157, 161, 165];

        double minCh = is24 ? -1 : is6 ? -5 : 30;
        double maxCh = is24 ? 15 : is6 ? 238 : 172;
        double MapX(double ch) => padLeft + Math.Clamp((ch - minCh) / (maxCh - minCh), 0, 1) * plotW;
        double MapY(double dbm) => padTop + plotH * (1 - Math.Clamp((dbm - minDbm) / (maxDbm - minDbm), 0, 1));

        foreach (var ch in axisChannels)
        {
            double x = MapX(ch);
            dc.DrawLine(gridPen, new Point(x, padTop), new Point(x, padTop + plotH));
            var ft = new FormattedText(ch.ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 10, textBrush, dpi);
            dc.DrawText(ft, new Point(x - ft.Width / 2, padTop + plotH + 6));
        }

        var aps = (AccessPoints ?? Array.Empty<WifiAccessPoint>())
            .Where(a => a.Band == Band && a.Channel > 0)
            .Take(24)
            .ToList();

        if (aps.Count == 0)
        {
            var empty = new FormattedText($"No {Band} access points detected", CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, typeface, 12, textBrush, dpi);
            dc.DrawText(empty, new Point(padLeft + (plotW - empty.Width) / 2, padTop + (plotH - empty.Height) / 2));
            return;
        }

        double baseY = padTop + plotH;
        for (int idx = 0; idx < aps.Count; idx++)
        {
            var ap = aps[idx];
            var color = ap.IsConnected ? Color.FromRgb(34, 197, 94) : Palette[idx % Palette.Length];

            // Half-width in channel units: 2.4GHz 20MHz spans ±2 channels; 5GHz 20MHz spans ±2, 40MHz ±4, 80MHz ±8
            double halfSpan = (ap.ChannelWidthMhz / 10.0);
            if (is24) halfSpan = Math.Clamp(halfSpan, 2.0, 4.0);
            else halfSpan = Math.Clamp(halfSpan, 2.0, 12.0);

            double centerX = MapX(ap.Channel);
            double leftX = MapX(ap.Channel - halfSpan);
            double rightX = MapX(ap.Channel + halfSpan);
            double peakY = MapY(ap.RssiDbm);

            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(leftX, baseY), isFilled: true, isClosed: true);
                ctx.QuadraticBezierTo(new Point(leftX + (centerX - leftX) * 0.25, peakY), new Point(centerX, peakY), true, true);
                ctx.QuadraticBezierTo(new Point(rightX - (rightX - centerX) * 0.25, peakY), new Point(rightX, baseY), true, true);
            }
            geo.Freeze();

            dc.DrawGeometry(
                new SolidColorBrush(Color.FromArgb(ap.IsConnected ? (byte)65 : (byte)36, color.R, color.G, color.B)),
                new Pen(new SolidColorBrush(color), ap.IsConnected ? 2.6 : 1.7),
                geo);

            var labelText = ap.IsConnected ? $"★ {ap.DisplaySsid}" : ap.DisplaySsid;
            if (labelText.Length > 18) labelText = labelText[..17] + "…";
            var ft = new FormattedText(labelText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, ap.IsConnected ? FontWeights.Bold : FontWeights.SemiBold, FontStretches.Normal),
                10.5, new SolidColorBrush(color), dpi);
            dc.DrawText(ft, new Point(Math.Clamp(centerX - ft.Width / 2, padLeft, padLeft + plotW - ft.Width), Math.Max(2, peakY - ft.Height - 2)));
        }
    }
}
