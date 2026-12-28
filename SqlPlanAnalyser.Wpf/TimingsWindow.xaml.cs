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
    public PlanStatement? SelectedStatement => (Statements.SelectedItem as PlanTimeSummary)?.Statement;

    public TimingsWindow(IReadOnlyList<PlanStatement> statements)
    {
        InitializeComponent();
        var total = PlanTimeSummary.Summarise(statements);
        Totals.Text = $"{statements.Count:N0} statements    ·    CPU {Format(total.CpuMs)}    ·    Elapsed {Format(total.ElapsedMs)}" +
            $"    ·    Compile CPU {Format(total.CompileCpuMs)}    ·    Compile elapsed {Format(total.CompileElapsedMs)}" +
            $"\nReported UDF CPU {Format(total.ReportedUdfCpuMs)} ({total.UdfCpuCount}/{total.QueryCount} queries)" +
            $"    ·    UDF elapsed {Format(total.ReportedUdfElapsedMs)} ({total.UdfElapsedCount}/{total.QueryCount} queries)";
        Configure(Batches, PlanTimeSummary.ForBatches(statements), true);
        Configure(Statements, statements.Select(PlanTimeSummary.ForStatement), false);
        void Filter()
        {
            var batch = (Batches.SelectedItem as PlanTimeSummary)?.Batch;
            Statements.Items.Filter = OnlyBatch.IsChecked == true && batch != null
                ? row => ((PlanTimeSummary)row).Batch == batch : null;
            Statements.SelectedIndex = 0;
        }
        Batches.SelectionChanged += (_, _) => { if (OnlyBatch.IsChecked == true) Filter(); };
        OnlyBatch.Click += (_, _) => Filter();
    }

    private static void Configure(DataGrid grid, IEnumerable<PlanTimeSummary> rows, bool batches)
    {
        var converter = new DurationConverter();
        void Column(string header, string path, int width = 108)
        {
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = header, SortMemberPath = path, Width = width,
                Binding = new Binding(path) { Converter = path.EndsWith("Ms", StringComparison.Ordinal) ? converter : null }
            });
        }
        Column("Batch", "Batch", 65);
        if (batches) Column("Statements", "StatementCount", 90);
        else Column("Statement", "Statement.Ordinal", 90);
        Column("Elapsed", "ElapsedMs");
        Column("CPU", "CpuMs");
        Column("Compile CPU", "CompileCpuMs");
        Column("Compile elapsed", "CompileElapsedMs", 126);
        Column("UDF CPU", "UdfCpuMs");
        Column("UDF elapsed", "UdfElapsedMs");
        if (!batches) Column("SQL", "Statement.Sql", 460);
        grid.ItemsSource = rows.ToList();
        grid.Items.SortDescriptions.Add(new(nameof(PlanTimeSummary.ElapsedMs), ListSortDirection.Descending));
        grid.Columns[2].SortDirection = ListSortDirection.Descending;
        grid.SelectedIndex = 0;
    }

    private void OpenStatement(object sender, RoutedEventArgs e)
    {
        if (SelectedStatement != null) DialogResult = true;
    }
}
