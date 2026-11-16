using System.Globalization;
using Avalonia.Data.Converters;
using RipVerify.App.Styles;
using RipVerify.Core.Models;

namespace RipVerify.App.Converters;

public sealed class StatusToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is VerificationStatus status
            ? AppBrushes.ForStatus(status)
            : AppBrushes.Undetermined;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
