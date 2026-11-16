using System.Globalization;
using Avalonia.Data.Converters;
using RipVerify.App.Styles;
using RipVerify.Core.Models;

namespace RipVerify.App.Converters;

public sealed class DatabaseStatusToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            AccurateRipStatus.AccuratelyRipped => AppBrushes.Verified,
            AccurateRipStatus.NotFound => AppBrushes.Undetermined,
            AccurateRipStatus.Inaccurate => AppBrushes.Fake,
            AccurateRipStatus.Unprocessable => AppBrushes.Unprocessable,
            CtdbStatus.AccuratelyRipped => AppBrushes.Verified,
            CtdbStatus.NotFound => AppBrushes.Undetermined,
            CtdbStatus.Inaccurate => AppBrushes.Fake,
            CtdbStatus.Unprocessable => AppBrushes.Unprocessable,
            _ => AppBrushes.Unprocessable
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
