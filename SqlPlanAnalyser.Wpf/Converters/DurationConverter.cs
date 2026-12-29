using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace SqlPlanAnalyser.Wpf;

public sealed class DurationConverter : IValueConverter
{
    public static string Format(double? ms) => ms switch
    {
        null or < 0 => "—",
        < 1 and > 0 => $"{ms * 1000:G4} µs",
        < 1000 => $"{ms:0.###} ms",
        < 60000 => $"{ms / 1000:0.###} s",
        < 3600000 => $"{Math.Floor(ms.Value / 60000):0}m {ms % 60000 / 1000:0.###}s",
        _ => $"{Math.Floor(ms.Value / 3600000):0}h {Math.Floor(ms.Value / 60000) % 60:0}m {ms % 60000 / 1000:0.###}s"
    };

    public static double FontSize(double? ms) => ms switch
    {
        >= 3600000 => 17,
        >= 60000 => 16,
        >= 1000 => 14,
        _ => 12
    };

    public static FontWeight Weight(double? ms) => ms >= 1000 ? FontWeights.Bold : FontWeights.Normal;

    public object Convert(object value, Type type, object parameter, CultureInfo culture)
    {
        double? ms = value is long or double ? System.Convert.ToDouble(value) : null;
        return parameter switch
        {
            "Size" => FontSize(ms),
            "Weight" => Weight(ms),
            _ => Format(ms)
        };
    }

    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
