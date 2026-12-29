using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SqlPlanAnalyser.Wpf;

// Share one cell template while sorting by the underlying numeric value.
public sealed class MetricColumn : DataGridTemplateColumn
{
    public string MetricPath
    {
        get => SortMemberPath[..^".Value".Length];
        set => SortMemberPath = $"{value}.Value";
    }

    protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
    {
        var presenter = new ContentPresenter { ContentTemplate = CellTemplate, Tag = MetricPath.Contains("Ms") ? "Time" : null };
        if (MetricPath.StartsWith("Timing.", StringComparison.Ordinal))
        {
            var field = MetricPath.StartsWith("Timing.Cpu.", StringComparison.Ordinal)
                ? "MissingCpuTime" : "MissingElapsedTime";
            presenter.SetBinding(FrameworkElement.TagProperty, new Binding($"DataContext.{field}")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(DataGridRow), 1)
            });
        }
        presenter.SetBinding(ContentPresenter.ContentProperty, new Binding(MetricPath));
        return presenter;
    }
}
