using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using DeviceFinder.Core.Models;

namespace DeviceFinder.App;

/// <summary>Pastille d'état du device : DeviceStatusKind (Core, cross-platform) → Brush WPF.</summary>
public sealed class StatusKindToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DeviceStatusKind kind ? kind switch
        {
            DeviceStatusKind.Online => Brushes.Green,
            DeviceStatusKind.Offline => Brushes.Red,
            _ => Brushes.Gray,
        } : Brushes.Gray;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
