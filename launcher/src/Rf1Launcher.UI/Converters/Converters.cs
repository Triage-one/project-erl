using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Rf1Launcher.Core.Integrity;
using Rf1Launcher.UI.Services;

namespace Rf1Launcher.UI.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        if (parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility v && v == Visibility.Visible;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool b ? !b : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool b ? !b : value;
}

public sealed class IntEqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int current && parameter is not null && int.TryParse(parameter.ToString(), out var expected))
        {
            return current == expected;
        }

        return false;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is true && parameter is not null && int.TryParse(parameter.ToString(), out var target))
        {
            return target;
        }

        return Binding.DoNothing;
    }
}

public sealed class BadgeStateToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush VerifiedBrush = CreateFrozenBrush(0x2E, 0x9E, 0x5B);
    private static readonly SolidColorBrush LockedBrush = CreateFrozenBrush(0x1F, 0x7A, 0xE0);
    private static readonly SolidColorBrush MismatchBrush = CreateFrozenBrush(0xD9, 0x38, 0x3A);
    private static readonly SolidColorBrush UnknownBrush = CreateFrozenBrush(0x7D, 0x85, 0x90);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is VerificationBadgeState state
            ? state switch
            {
                VerificationBadgeState.Verified => VerifiedBrush,
                VerificationBadgeState.Locked => LockedBrush,
                VerificationBadgeState.Mismatch => MismatchBrush,
                _ => UnknownBrush
            }
            : UnknownBrush;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class BadgeStateToTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var loc = LocalizationService.Instance;
        return value is VerificationBadgeState state
            ? state switch
            {
                VerificationBadgeState.Verified => loc["Badge_Verified"],
                VerificationBadgeState.Locked => loc["Badge_Locked"],
                VerificationBadgeState.Mismatch => loc["Badge_Mismatch"],
                _ => loc["Badge_Unknown"]
            }
            : loc["Badge_Unknown"];
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class BoolToStatusBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush OkBrush = CreateFrozenBrush(0x2E, 0x9E, 0x5B);
    private static readonly SolidColorBrush BadBrush = CreateFrozenBrush(0xD9, 0x38, 0x3A);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool b && b ? OkBrush : BadBrush;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
