using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace DailyPlanner;

public sealed class PriorityBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var color = value?.ToString() switch
        {
            "Високий" => Color.FromRgb(231, 214, 224),
            "Низький" => Color.FromRgb(167, 193, 174),
            _ => Color.FromRgb(127, 168, 138)
        };
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class CompletedOpacityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? 0.48 : 1.0;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
