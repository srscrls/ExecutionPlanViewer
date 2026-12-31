using System.Globalization;
using System.Windows.Data;

namespace SqlPlanAnalyser.Wpf;

public sealed class MetricNumberConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        long count => count.ToString("N0", culture),
        double number when Math.Abs(number) >= 1_000_000 => number.ToString("#,0.######", culture),
        double number => number.ToString("G6", culture),
        _ => value
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
