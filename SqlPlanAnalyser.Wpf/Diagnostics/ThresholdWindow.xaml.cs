using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SqlPlanAnalyser.Analysis;

namespace SqlPlanAnalyser.Wpf;

public partial class ThresholdWindow : Window
{
    private readonly Dictionary<PropertyInfo, TextBox> inputs = [];
    public DiagnosticThresholds Result { get; private set; }

    public ThresholdWindow(DiagnosticThresholds settings)
    {
        InitializeComponent();
        Result = settings;
        foreach (var property in typeof(DiagnosticThresholds).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var label = property.GetCustomAttribute<DisplayAttribute>()!.Name!;
            var box = new TextBox { Width = 96, Padding = new(5, 3, 5, 3) };
            AutomationProperties.SetName(box, label);
            inputs.Add(property, box);
            var panel = new DockPanel { Margin = new(0, 3, 6, 3) };
            DockPanel.SetDock(box, Dock.Right);
            panel.Children.Add(box);
            panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            Fields.Children.Add(panel);
        }
        Populate(settings);
    }

    private void Populate(DiagnosticThresholds settings)
    {
        Error.Text = "";
        foreach (var (property, box) in inputs)
            box.Text = property.GetValue(settings)!.ToString();
    }

    private void Reset(object sender, RoutedEventArgs e) => Populate(DiagnosticThresholds.Default);

    private void Apply(object sender, RoutedEventArgs e)
    {
        var settings = new DiagnosticThresholds();
        foreach (var (property, box) in inputs)
        {
            object? value = null;
            if (property.PropertyType == typeof(int) && int.TryParse(box.Text, out var count)) value = count;
            if (property.PropertyType == typeof(double) &&
                double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var ratio)) value = ratio;
            var range = property.GetCustomAttribute<RangeAttribute>()!;
            if (value == null || !range.IsValid(value))
            {
                Error.Text = range.FormatErrorMessage(AutomationProperties.GetName(box));
                box.Focus();
                box.SelectAll();
                return;
            }
            property.SetValue(settings, value);
        }
        Result = settings;
        DialogResult = true;
    }
}
