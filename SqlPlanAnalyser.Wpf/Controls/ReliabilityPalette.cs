using System.Windows.Media;

namespace SqlPlanAnalyser.Wpf;

public static class ReliabilityPalette
{
    public static Brush Reported { get; } = Frozen(0xD1, 0xF4, 0xE6);
    public static Brush Derived { get; } = Frozen(0xD4, 0xE8, 0xFF);
    public static Brush Estimated { get; } = Frozen(0xFF, 0xE6, 0xB2);

    private static Brush Frozen(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
