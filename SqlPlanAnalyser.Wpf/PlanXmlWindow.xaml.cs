using System.ComponentModel;
using System.Windows;

namespace SqlPlanAnalyser.Wpf;

public partial class PlanXmlWindow : Window
{
    private readonly MainViewModel model;

    public PlanXmlWindow(MainViewModel model)
    {
        InitializeComponent();
        DataContext = this.model = model;
        model.PropertyChanged += ModelChanged;
        Loaded += (_, _) =>
        {
            model.ShowPlanXml = true;
            UpdateDocument();
        };
        Closed += (_, _) =>
        {
            model.PropertyChanged -= ModelChanged;
            model.ShowPlanXml = false;
        };
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(model.FullXml)) UpdateDocument();
        if (e.PropertyName is nameof(model.SelectedRow) or nameof(model.Statement)) Reveal();
    }

    private void UpdateDocument()
    {
        PlanEditor.Text = model.FullXml?.Text ?? "";
        Reveal();
    }

    private void Locate(object sender, RoutedEventArgs e) => Reveal();

    private void Reveal()
    {
        if (model.FullXml is not { } xml) return;
        int line = model.SelectedRow is { } row ? xml.OperatorLines.GetValueOrDefault(row.Operator)
            : model.Statement != null ? xml.StatementLines.GetValueOrDefault(model.Statement) : 0;
        if (line < 1 || line > PlanEditor.Document.LineCount) return;
        var target = PlanEditor.Document.GetLineByNumber(line);
        var indent = PlanEditor.Document.GetText(target).TakeWhile(char.IsWhiteSpace).Count();
        PlanEditor.Select(target.Offset + indent, target.Length - indent);
        PlanEditor.ScrollTo(line, indent + 1);
    }
}
