using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using TheNetGuy.Core.Models;

namespace TheNetGuy.App.Converters;

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b && !b;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b && !b;
}

public sealed class BoolToVisConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        if (Invert) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility v && (Invert ? v != Visibility.Visible : v == Visibility.Visible);
}

public sealed class WatcherStateToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush OnlineBrush = new(Color.FromRgb(34, 197, 94));
    private static readonly SolidColorBrush OfflineBrush = new(Color.FromRgb(239, 68, 68));
    private static readonly SolidColorBrush UnknownBrush = new(Color.FromRgb(148, 163, 184));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        WatcherState.Online => OnlineBrush,
        WatcherState.Offline => OfflineBrush,
        _ => UnknownBrush
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class BoolStatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush OkBrush = new(Color.FromRgb(34, 197, 94));
    private static readonly SolidColorBrush FailBrush = new(Color.FromRgb(239, 68, 68));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? OkBrush : FailBrush;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class RssiToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Strong = new(Color.FromRgb(34, 197, 94));
    private static readonly SolidColorBrush Good = new(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush Fair = new(Color.FromRgb(245, 158, 11));
    private static readonly SolidColorBrush Weak = new(Color.FromRgb(239, 68, 68));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int rssi)
        {
            if (rssi >= -55) return Strong;
            if (rssi >= -68) return Good;
            if (rssi >= -78) return Fair;
            return Weak;
        }
        return Good;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
