using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace PvzFusionLocalizer.Helpers;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool flag = value is true;
        if (parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase))
            flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Visibility.Visible;
}

public sealed class StringNotEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool hasText = value is string str && !string.IsNullOrWhiteSpace(str);
        if (parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase))
            hasText = !hasText;
        return hasText ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isNotNull = value != null;
        if (parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase))
            isNotNull = !isNotNull;
        return isNotNull ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class IntGreaterThanZeroToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool show = value is int n && n > 0;
        if (parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase))
            show = !show;
        return show ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class EqualsToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? (parameter ?? Binding.DoNothing) : Binding.DoNothing;
}

public sealed class EqualsToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class StatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush DoneBrush = CreateFrozen("#10B981");
    private static readonly SolidColorBrush ModifiedBrush = CreateFrozen("#38BDF8");
    private static readonly SolidColorBrush WarningBrush = CreateFrozen("#F59E0B");
    private static readonly SolidColorBrush UntranslatedBrush = CreateFrozen("#64748B");
    private static readonly SolidColorBrush ProtectedBrush = CreateFrozen("#A78BFA");
    private static readonly SolidColorBrush PlantBrush = CreateFrozen("#10B981");
    private static readonly SolidColorBrush ZombieBrush = CreateFrozen("#8B5CF6");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return (value as string) switch
        {
            "Done" => DoneBrush,
            "Modified" => ModifiedBrush,
            "Warning" => WarningBrush,
            "Protected" => ProtectedBrush,
            "Localized" => DoneBrush,
            "Fallback" => UntranslatedBrush,
            "Missing" => UntranslatedBrush,
            "Overridden" => ProtectedBrush,
            "Size mismatch" => WarningBrush,
            "Plant" => PlantBrush,
            "Zombie" => ZombieBrush,
            _ => UntranslatedBrush
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

public sealed class ProgressToBrushConverter : IValueConverter
{
    private static readonly Color Red = Color.FromRgb(0xEF, 0x44, 0x44);
    private static readonly Color Amber = Color.FromRgb(0xF5, 0x9E, 0x0B);
    private static readonly Color Green = Color.FromRgb(0x10, 0xB9, 0x81);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double pct = value switch
        {
            double d => d,
            float f => f,
            int n => n,
            _ => 0.0
        };
        pct = Math.Clamp(pct, 0.0, 100.0);

        Color c;
        if (pct < 50.0)
        {
            double t = pct / 50.0;
            c = Lerp(Red, Amber, t);
        }
        else
        {
            double t = (pct - 50.0) / 50.0;
            c = Lerp(Amber, Green, t);
        }

        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));
}
