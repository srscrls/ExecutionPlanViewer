using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.Core;
using static SqlPlanAnalyser.Wpf.DurationConverter;

namespace SqlPlanAnalyser.Wpf;

public partial class TimingsWindow : Window
{
    public PlanStatement? SelectedStatement => WaitTab.IsSelected
        ? (WaitGrid.SelectedItem as StatementWait)?.Statement
        : (Statements.SelectedItem as PlanTimeSummary)?.Statement;

    public TimingsWindow(IReadOnlyList<PlanStatement> statements, PlanStatement? initial = null,
        bool estimateInclusiveRows = false)
    {
        InitializeComponent();
        var total = PlanTimeSummary.Summarise(statements);
        Totals.Text = $"{statements.Count:N0} statements    ·    CPU {Format(total.CpuMs)}    ·    Elapsed {Format(total.ElapsedMs)}" +
            $"    ·    Compile CPU {Format(total.CompileCpuMs)}    ·    Compile elapsed {Format(total.CompileElapsedMs)}" +
            $"\nReported UDF CPU {Format(total.ReportedUdfCpuMs)} ({total.UdfCpuCount}/{total.QueryCount} queries)" +
            $"    ·    UDF elapsed {Format(total.ReportedUdfElapsedMs)} ({total.UdfElapsedCount}/{total.QueryCount} queries)";
        var rows = statements.Select(PlanTimeSummary.ForStatement).ToList();
        Highlight(nameof(PlanTimeSummary.CpuMs), rows.Max(r => r.CpuMs));
        Highlight(nameof(PlanTimeSummary.ElapsedMs), rows.Max(r => r.ElapsedMs));
        Highlight(nameof(PlanTimeSummary.CompileCpuMs), rows.Max(r => r.CompileCpuMs));
        Highlight(nameof(PlanTimeSummary.CompileElapsedMs), rows.Max(r => r.CompileElapsedMs));
        Highlight(nameof(PlanTimeSummary.UdfCpuMs), rows.Max(r => r.UdfCpuMs));
        Highlight(nameof(PlanTimeSummary.UdfElapsedMs), rows.Max(r => r.UdfElapsedMs));
        Statements.ItemsSource = rows;
        Sort(Statements, "Statement.Number", ListSortDirection.Ascending);

        var waits = StatementWait.All(statements).ToList();
        WaitStatus.Text = waits.Count == 0 ? "No wait statistics reported in this plan." :
            $"{waits.Count:N0} reported waits across {waits.Select(w => w.Statement.Number).Distinct().Count():N0} statements. " +
            "Wait durations can overlap. Select a wait and choose Open statement to inspect its plan.";
        WaitGrid.ItemsSource = waits;
        Sort(WaitGrid, "Wait.TimeMs", ListSortDirection.Descending);
        if (initial != null && rows.FirstOrDefault(r => ReferenceEquals(r.Statement, initial)) is { } selected)
        {
            Statements.SelectedItem = selected;
            Statements.ScrollIntoView(selected);
        }
        var details = new StatementDetailsViewModel(estimateInclusiveRows);
        DataContext = details;
        details.Statement = SelectedStatement;
        ReviewTabs.SelectionChanged += (_, args) =>
        {
            if (args.OriginalSource != ReviewTabs && args.OriginalSource != Statements && args.OriginalSource != WaitGrid) return;
            details.Statement = SelectedStatement;
            SummaryText.ScrollToHome();
            StatementSql.ScrollToHome();
        };
        Closed += (_, _) => details.RefreshCommand.Cancel();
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
