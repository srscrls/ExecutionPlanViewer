using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Wpf;

public partial class TimingsWindow : Window
{
    public PlanStatement? SelectedStatement => (Statements.SelectedItem as PlanTimeSummary)?.Statement;

    public TimingsWindow(IReadOnlyList<PlanStatement> statements, PlanStatement? initial = null)
    {
        InitializeComponent();
        DataContext = PlanTimeSummary.Summarise(statements);
        var rows = statements.Select(PlanTimeSummary.ForStatement).ToList();
        Highlight(nameof(PlanTimeSummary.CpuMs), rows.Max(r => r.CpuMs));
        Highlight(nameof(PlanTimeSummary.ElapsedMs), rows.Max(r => r.ElapsedMs));
        Highlight(nameof(PlanTimeSummary.CompileCpuMs), rows.Max(r => r.CompileCpuMs));
        Highlight(nameof(PlanTimeSummary.CompileElapsedMs), rows.Max(r => r.CompileElapsedMs));
        Highlight(nameof(PlanTimeSummary.UdfCpuMs), rows.Max(r => r.UdfCpuMs));
        Highlight(nameof(PlanTimeSummary.UdfElapsedMs), rows.Max(r => r.UdfElapsedMs));
        Statements.ItemsSource = rows;
        Sort(Statements, "Statement.Number", ListSortDirection.Ascending);

        if (initial != null && rows.FirstOrDefault(r => ReferenceEquals(r.Statement, initial)) is { } selected)
        {
            Statements.SelectedItem = selected;
            Statements.ScrollIntoView(selected);
        }
    }

    private static void Sort(DataGrid grid, string path, ListSortDirection direction)
    {
        grid.Items.SortDescriptions.Add(new(path, direction));
        grid.Columns.Single(c => c.SortMemberPath == path).SortDirection = direction;
        grid.SelectedIndex = 0;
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

    private void OpenStatement(object sender, RoutedEventArgs e)
    {
        if (SelectedStatement != null) DialogResult = true;
    }
}
