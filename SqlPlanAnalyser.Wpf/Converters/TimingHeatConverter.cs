using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace SqlPlanAnalyser.Wpf;

public sealed class TimingHeatConverter(long maximum) : IValueConverter
{
    private static readonly Brush Warm = new SolidColorBrush(Color.FromRgb(255, 231, 175));
    private static readonly Brush Hot = new SolidColorBrush(Color.FromRgb(255, 174, 153));

    public object Convert(object value, Type type, object parameter, CultureInfo culture)
    {
        if (value is not long ms || ms <= 0 || maximum <= 0) return Brushes.White;
        return ((double)ms / maximum) switch
        {
            >= .8 => Hot,
            >= .5 => Warm,
            _ => Brushes.White
        };
    }

    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
