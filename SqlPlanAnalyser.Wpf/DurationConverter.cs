using System.Globalization;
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
        _ => $"{Math.Floor(ms.Value / 60000):0}m {ms % 60000 / 1000:0.###}s"
    };

    public object Convert(object value, Type type, object parameter, CultureInfo culture) =>
        value is long or double ? Format(System.Convert.ToDouble(value)) : "—";

    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
