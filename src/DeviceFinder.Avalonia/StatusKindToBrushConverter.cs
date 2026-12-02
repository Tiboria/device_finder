using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using DeviceFinder.Core.Models;

namespace DeviceFinder.Avalonia;

/// <summary>Pastille d'état du device : DeviceStatusKind (Core, cross-platform) → IBrush Avalonia.</summary>
public sealed class StatusKindToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DeviceStatusKind kind ? kind switch
        {
            DeviceStatusKind.Online => Brushes.Green,
            DeviceStatusKind.Offline => Brushes.Red,
            _ => Brushes.Gray,
        } : Brushes.Gray;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
