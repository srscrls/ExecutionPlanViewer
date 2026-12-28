using System.Windows;

namespace SqlPlanAnalyser.Wpf;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel model)
    {
        InitializeComponent();

        // AvalonEdit's Text property is not a dependency property.
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.OperatorXml)) XmlEditor.Text = model.OperatorXml;
        };
        DataContext = model;
    }
}
