using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace SqlPlanAnalyser.Wpf;

public sealed class RankHeatConverter : IValueConverter
{
    private static readonly Brush[] Scale =
    [
        Paint(109, 207, 190), Paint(175, 219, 157), Paint(250, 217, 113),
        Paint(255, 169, 91), Paint(244, 107, 83)
    ];

    private static Brush Paint(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }

    public static Brush Colour(double? fraction) => fraction is double value
        ? Scale[Math.Clamp((int)(value * Scale.Length), 0, Scale.Length - 1)]
        : Brushes.LightSlateGray;

    public object Convert(object value, Type type, object parameter, CultureInfo culture) => Colour(value as double?);
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
