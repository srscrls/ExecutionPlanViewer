using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SqlPlanAnalyser.Analysis;
using System.Windows.Input;

namespace SqlPlanAnalyser.Wpf;

public partial class StatementsView : UserControl
{
    public StatementsView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) =>
        {
            if (args.NewValue is StatementOverview overview) LoadRows(overview.Rows);
        };
    }

    private void LoadRows(IReadOnlyList<PlanTimeSummary> rows)
    {
        Highlight(nameof(PlanTimeSummary.CpuMs), rows.Max(r => r.CpuMs));
        Highlight(nameof(PlanTimeSummary.ElapsedMs), rows.Max(r => r.ElapsedMs));
        Highlight(nameof(PlanTimeSummary.CompileCpuMs), rows.Max(r => r.CompileCpuMs));
        Highlight(nameof(PlanTimeSummary.CompileElapsedMs), rows.Max(r => r.CompileElapsedMs));
        Highlight(nameof(PlanTimeSummary.UdfCpuMs), rows.Max(r => r.UdfCpuMs));
        Highlight(nameof(PlanTimeSummary.UdfElapsedMs), rows.Max(r => r.UdfElapsedMs));
        Statements.ItemsSource = rows;
        Statements.Items.SortDescriptions.Clear();
        foreach (var column in Statements.Columns) column.SortDirection = null;
        Statements.Items.SortDescriptions.Add(new("Statement.Number", ListSortDirection.Ascending));
        Statements.Columns[0].SortDirection = ListSortDirection.Ascending;
        Statements.SelectedIndex = 0;
        if (Statements.SelectedItem != null) Statements.ScrollIntoView(Statements.SelectedItem);
    }

    private void Highlight(string path, long? maximum)
    {
        var column = (DataGridTextColumn)Statements.Columns.Single(c => c.SortMemberPath == path);
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.BackgroundProperty,
            new Binding(path) { Converter = new TimingHeatConverter(maximum ?? 0) }));
        style.Setters.Add(new Setter(TextBlock.PaddingProperty, new Thickness(5)));
        style.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
        style.Setters.Add(new Setter(TextBlock.ForegroundProperty, System.Windows.Media.Brushes.MidnightBlue));
        column.ElementStyle = style;
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || sender is not DataGridRow { Item: PlanTimeSummary row }) return;
        OpenButton.Command?.Execute(row);
        e.Handled = true;
    }

    private void OnGridKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Statements.SelectedItem is not PlanTimeSummary row) return;
        OpenButton.Command?.Execute(row);
        e.Handled = true;
    }
}
