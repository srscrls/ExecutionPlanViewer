using System.IO;
using System.Windows.Data;
using System.Xml;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Wpf;

public partial class MainViewModel(IPlanPicker picker, IPlanSource source, ISqlSource sqlSource) : ObservableObject
{
    [ObservableProperty] private string status = "Open a .sqlplan or .xml file, or paste a copied XML plan.";
    [ObservableProperty] private IReadOnlyList<PlanStatement> statements = [];
    [ObservableProperty] private PlanStatement? statement;
    public string Summary => StatementDetails.Describe(Statement, AllRows);
    [ObservableProperty] private PlanLayout? layout;
    [ObservableProperty] private bool vertical;
    [ObservableProperty] private bool compact = true;
    partial void OnCompactChanged(bool value) => Relayout();
    private readonly SubtreeFolding folding = new();
    [ObservableProperty] private bool autoCollapse;
    [ObservableProperty] private IReadOnlyList<OperatorAnalysis> allRows = [];
    [ObservableProperty] private IReadOnlyList<DiagnosticFinding> findings = [];
    [ObservableProperty] private string findingStatus = "Open a plan to check for findings.";
    public string FoldLabel => SelectedRow != null && folding.IsCollapsed(SelectedRow.Operator) ? "Expand" : "Collapse";
    public string GraphCount => Layout == null ? "" : $"{Layout.Nodes.Count:N0} visible";
    [ObservableProperty] private ListCollectionView rows = new(new List<OperatorAnalysis>());
    [ObservableProperty] private IReadOnlyList<RankedOperator> ranking = [];
    [ObservableProperty] private RankingMetric rankBy = RankingMetric.TimeScopes[0];
    [ObservableProperty] private OperatorFilter filter = OperatorFilter.Choices[0];
    [ObservableProperty] private string search = "";
    [ObservableProperty] private bool availableOnly;
    [ObservableProperty] private bool estimateInclusiveRows;

    partial void OnEstimateInclusiveRowsChanged(bool value)
    {
        CheckFindingsCommand.Cancel();
        AnalyseCommand.Execute(Statement);
    }
    [ObservableProperty] private string resultCount = "No operators";
    public IReadOnlyList<RankingMetric> Metrics => RankingMetric.TimeScopes;
    [ObservableProperty] private bool estimatedOnly;
    [ObservableProperty] private string coverageLabel = "";
    public RankingMetric ActiveMetric => EstimatedOnly ? RankingMetric.EstimatedCost : RankBy;
    public IReadOnlyList<OperatorFilter> Filters => OperatorFilter.Choices;
    public RankedOperator? SelectedRank => Ranking.FirstOrDefault(r => ReferenceEquals(r.Row, SelectedRow));
    [ObservableProperty] private OperatorAnalysis? selectedRow;
    [ObservableProperty] private string details = "";
    private ExecutionPlan? plan;
    [ObservableProperty] private bool showPlanXml;
    [ObservableProperty] private PlanXml? fullXml;
    [ObservableProperty] private string xmlStatus = "Open a plan to view its XML.";
    [ObservableProperty] private SqlNavigation? navigation;
    [ObservableProperty] private SqlLink sqlTarget = new("Open a plan to view SQL.");
    [ObservableProperty] private string sqlText = "";
    [ObservableProperty] private string sqlOrigin = "Plan text";
    [ObservableProperty] private bool hasSource;
    private ProcedureSource? procedure;

    [RelayCommand]
    private async Task AttachSqlAsync(string mode, CancellationToken token)
    {
        var current = plan;
        if (current == null) return;
        try
        {
            var sql = mode == "Paste" ? sqlSource.ReadClipboard() : await sqlSource.ChooseSqlAsync(token);
            if (sql == null) return;
            if (string.IsNullOrWhiteSpace(sql)) throw new InvalidDataException("Supply a SQL script first.");
            var parsed = await Task.Run(() => new ProcedureSource(sql), token);
            if (token.IsCancellationRequested || current != plan) return;
            procedure = parsed;
            HasSource = true;
            await IndexSqlCommand.ExecuteAsync(Statement);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The plan or attached source changed.
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or System.Runtime.InteropServices.ExternalException)
        {
            if (current == plan) Status = $"Cannot attach SQL — {ex.Message}";
        }
    }

    [RelayCommand]
    private void DetachSql()
    {
        AttachSqlCommand.Cancel();
        procedure = null;
        HasSource = false;
        IndexSqlCommand.Execute(Statement);
    }

    partial void OnShowPlanXmlChanged(bool value)
    {
        if (value && FullXml == null) LoadPlanXmlCommand.Execute(null);
        if (!value) LoadPlanXmlCommand.Cancel();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadPlanXmlAsync(CancellationToken token)
    {
        var current = plan;
        if (current?.ReadXml == null) return;
        XmlStatus = "Formatting execution plan…";
        try
        {
            var xml = await Task.Run(() => current.ReadXml(token), token);
            if (token.IsCancellationRequested || !ReferenceEquals(current, plan)) return;
            FullXml = xml;
            XmlStatus = "Full plan · formatted XML";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A different plan was opened.
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            if (ReferenceEquals(current, plan)) XmlStatus = ex.Message;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task IndexSqlAsync(PlanStatement? current, CancellationToken token)
    {
        Navigation = null;
        var attached = procedure;
        SqlText = current?.Sql ?? "";
        SqlOrigin = attached != null ? "Plan text · no unique source match"
            : SqlText.TrimEnd().Length == 3999 ? "Possibly truncated · load or paste full SQL" : "Plan text";
        if (current == null || string.IsNullOrWhiteSpace(current.Sql))
        {
            SqlTarget = new("No SQL text was supplied for this statement.");
            return;
        }
        SqlTarget = new("Reading statement…");
        try
        {
            var (matched, navigation) = await Task.Run(() =>
            {
                var replacement = attached?.Match(current.Sql);
                var statement = replacement == null ? current : current with { Sql = replacement };
                return (replacement, new SqlNavigation(statement, token));
            }, token);
            if (token.IsCancellationRequested || !ReferenceEquals(Statement, current) || attached != procedure) return;
            if (matched != null)
            {
                SqlText = matched;
                SqlOrigin = "Attached SQL · candidate match";
            }
            Navigation = navigation;
            SqlTarget = navigation.Locate(SelectedRow?.Operator);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Only the currently selected statement needs source links.
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task OpenAsync(string? mode, CancellationToken token)
    {
        var paste = mode == "Paste";
        var path = paste ? "Clipboard XML" : picker.ChooseFile();
        if (path == null) return;
        Status = "Reading " + path;
        try
        {
            var plan = paste ? await source.LoadClipboardAsync(token) : await source.LoadAsync(path, token);
            token.ThrowIfCancellationRequested();
            var coverage = await Task.Run(() => new PlanCoverage(plan.Statements), token);
            token.ThrowIfCancellationRequested();
            LoadPlanXmlCommand.Cancel();
            AttachSqlCommand.Cancel();
            procedure = null;
            HasSource = false;
            this.plan = plan;
            FullXml = null;
            if (ShowPlanXml) LoadPlanXmlCommand.Execute(null);
            Statements = plan.Statements;
            Statement = Statements[0];
            Status = $"{Path.GetFileName(path)}   ·   {Statements.Count} statements   ·   {coverage.Label}   ·   Build {plan.Build ?? "unknown"}";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = "Open cancelled. Previous plan retained.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or XmlException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            Status = $"Cannot open {path} — {ex.Message}";
        }
    }

    partial void OnStatementChanged(PlanStatement? value)
    {
        CheckFindingsCommand.Cancel();
        SelectedRow = null;
        IndexSqlCommand.Execute(value);
        folding.Clear();
        AllRows = [];
        var coverage = value == null ? null : new PlanCoverage([value]);
        EstimatedOnly = coverage?.EstimatedOnly == true;
        CoverageLabel = coverage?.Label ?? "";
        OnPropertyChanged(nameof(Summary));
        Findings = [];
        FindingStatus = value == null ? "Select a statement." : "Checking this statement…";
        Ranking = [];
        Rows = new(new List<OperatorAnalysis>());
        ResultCount = value == null ? "No operators" : "Analysing…";
        Layout = null;
        AnalyseCommand.Execute(value);
    }

    partial void OnVerticalChanged(bool value) => LayoutCommand.Execute(Statement);
    partial void OnLayoutChanged(PlanLayout? value) => OnPropertyChanged(nameof(GraphCount));
    partial void OnAutoCollapseChanged(bool value) => UpdateFolding();

    private void UpdateFolding()
    {
        if (Statement == null) return;
        Dictionary<PlanOperator, double>? values = null;
        if (AutoCollapse)
        {
            // A search must not make a filtered-out hotspot eligible for folding.
            var fullRanking = Ranking.Count == AllRows.Count ? Ranking : ActiveMetric.Rank(AllRows);
            values = new(AllRows.Count);
            foreach (var entry in fullRanking)
                if (entry.NumericValue is double number && entry.Cpu?.IsLowerBound != true && entry.Elapsed?.IsLowerBound != true)
                    values.Add(entry.Row.Operator, number);
        }
        folding.UpdateAutomatic(Statement.Operators, values, SelectedRow?.Operator);
        Relayout();
    }

    private void Relayout()
    {
        OnPropertyChanged(nameof(FoldLabel));
        LayoutCommand.Execute(Statement);
    }

    private bool CanToggleSubtree() => SelectedRow?.Operator.Children.Count > 0;

    [RelayCommand(CanExecute = nameof(CanToggleSubtree))]
    private void ToggleSubtree()
    {
        if (SelectedRow == null) return;
        folding.Toggle(SelectedRow.Operator);
        Relayout();
    }

    [RelayCommand]
    private void ExpandAll()
    {
        folding.Clear();
        if (AutoCollapse) AutoCollapse = false;
        else Relayout();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LayoutAsync(PlanStatement? current, CancellationToken token)
    {
        if (current == null) return;
        var orientation = Vertical;
        var compactLayout = Compact;
        var collapsed = folding.Snapshot();
        try
        {
            var layout = await Task.Run(() => new PlanLayout(current.Operators, orientation, token, collapsed, compactLayout), token);
            if (!token.IsCancellationRequested && ReferenceEquals(current, Statement) && orientation == Vertical && compactLayout == Compact)
                Layout = layout;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A different statement or orientation was requested.
        }
    }

    public void SelectNode(PlanOperator op)
    {
        var row = AllRows.FirstOrDefault(r => ReferenceEquals(r.Operator, op));
        if (row == null) return;
        if (!Rows.Contains(row)) ClearFilters();
        SelectedRow = row;
    }

    partial void OnSearchChanged(string value) => RefreshOperators();
    partial void OnFilterChanged(OperatorFilter value) => RefreshOperators();
    partial void OnAvailableOnlyChanged(bool value) => RefreshOperators();
    partial void OnRankByChanged(RankingMetric value)
    {
        RefreshOperators();
        if (AutoCollapse) UpdateFolding();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        Search = "";
        Filter = Filters[0];
        AvailableOnly = false;
    }

    private void RefreshOperators()
    {
        var previous = SelectedRow;
        Ranking = ActiveMetric.Rank(Filter.Apply(AllRows, Search), AvailableOnly);
        var visible = Ranking.Select(r => r.Row).ToHashSet(ReferenceEqualityComparer.Instance);
        Rows.Filter = item => visible.Contains(item);
        SelectedRow = visible.Contains(previous) ? previous : Rows.Cast<OperatorAnalysis>().FirstOrDefault();
        OnPropertyChanged(nameof(SelectedRank));
        var ranked = Ranking.Count(r => r.Position.HasValue);
        ResultCount = $"{Ranking.Count:N0} of {AllRows.Count:N0} operators   ·   {ranked:N0} ranked";
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task AnalyseAsync(PlanStatement? current, CancellationToken token)
    {
        if (current == null) return;
        try
        {
            var estimate = EstimateInclusiveRows;
            var analysis = await Task.Run(() => ResourceAnalyser.AnalyseStatement(current, token, estimate), token);
            if (token.IsCancellationRequested || !ReferenceEquals(Statement, current)) return;
            var selected = SelectedRow?.Operator;
            AllRows = analysis;
            OnPropertyChanged(nameof(Summary));

            Rows = new(analysis.ToList());
            RefreshOperators();
            if (selected != null && analysis.FirstOrDefault(r => r.Operator == selected) is { } restored && Rows.Contains(restored))
                SelectedRow = restored;
            UpdateFolding();
            await CheckFindingsCommand.ExecuteAsync(null);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer statement selection superseded this result.
        }
    }

    public DiagnosticThresholds Thresholds { get; private set; } = DiagnosticThresholds.Default;

    public void ApplyThresholds(DiagnosticThresholds settings)
    {
        settings.Validate();
        Thresholds = settings;
        if (Statement != null) CheckFindingsCommand.Execute(null);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task CheckFindingsAsync(CancellationToken token)
    {
        if (Statement is not { } current) return;
        var rows = AllRows;
        var settings = Thresholds;
        FindingStatus = "Checking this statement…";
        try
        {
            var results = await Task.Run(() => DiagnosticEngine.Evaluate(current, rows, token, thresholds: settings), token);
            if (token.IsCancellationRequested || rows != AllRows || current != Statement || settings != Thresholds) return;
            Findings = results;
            FindingStatus = results.Count > 0 ? "All operators · highest priority first"
                : "No findings met the review thresholds.";
            if (EstimatedOnly)
                FindingStatus += " No runtime counters. Checks are limited to available plan evidence.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer statement or threshold change superseded this check.
        }
    }

    public string SqlObjectHint
    {
        get
        {
            if (SelectedRow?.Operator is not { Table: not null } op) return "";
            var alias = op.Alias == null ? "" : $" AS {op.Alias}";
            var columns = op.PredicateText != null ? $"  ·  Predicate  {op.PredicateText}" : op.PredicateColumns.Count == 0 ? "" :
                $"  ·  Predicate columns  {string.Join(", ", op.PredicateColumns.Distinct())}";
            return $"ShowPlan #{op.NodeId}  ·  {op.Table}{alias}{columns}";
        }
    }

    partial void OnSelectedRowChanged(OperatorAnalysis? value)
    {
        OnPropertyChanged(nameof(SqlObjectHint));
        if (value != null && folding.Reveal(value.Operator)) Relayout();
        OnPropertyChanged(nameof(FoldLabel));
        ToggleSubtreeCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(SelectedRank));
        if (Navigation != null) SqlTarget = Navigation.Locate(value?.Operator);
        Details = value == null ? "" : Describe(value);
    }

    private static string Describe(OperatorAnalysis row)
    {
        var op = row.Operator;
        var lines = new List<string>();
        void Add(string name, object? value) => lines.Add($"{name}    {value ?? "—"}");
        void AddMetric<T>(string name, Metric<T> metric, string unit = " ms", bool missing = false) where T : struct
        {
            var label = metric.Reliability == MetricReliability.DirectlyReported ? "Reported" : metric.Reliability.ToString();
            var value = metric.Value switch
            {
                null when missing => "0 ms* (unrecorded)",
                null => "—",
                var time when unit == " ms" => DurationConverter.Format(Convert.ToDouble(time)),
                long count => $"{count:N0}{unit}",
                var number => $"{number:G6}{unit}"
            };
            Add(name, $"{(metric.IsLowerBound ? "≥ " : "")}{value} · {label}");
            lines.Add(metric.UnavailableReason ?? metric.Provenance);
        }
        if (row.HasRuntime)
        {
            AddMetric("Self elapsed", row.Timing.Elapsed.SelfMs, missing: row.MissingElapsedTime);
            AddMetric("Subtree elapsed", row.Timing.Elapsed.SubtreeMs, missing: row.MissingElapsedTime);
            AddMetric("Reported elapsed", row.Timing.Elapsed.ReportedMs, missing: row.MissingElapsedTime);
            if (row.Timing.LongestWorkerMs != null)
                AddMetric("Longest worker interval", row.Timing.LongestWorkerMs);
            AddMetric("Self CPU", row.Timing.Cpu.SelfMs, missing: row.MissingCpuTime);
            AddMetric("Subtree CPU", row.Timing.Cpu.SubtreeMs, missing: row.MissingCpuTime);
            AddMetric("Reported CPU", row.Timing.Cpu.ReportedMs, missing: row.MissingCpuTime);
            lines.Add("");
            var metrics = row.Resources;
            AddMetric("Statement CPU share", metrics.StatementCpuPercent, "%");
            AddMetric("Actual rows", metrics.Rows, "");
            AddMetric("Executions", metrics.Executions, "");
            AddMetric("Rows per execution", metrics.RowsPerExecution, "");
            AddMetric("Cardinality error", metrics.CardinalityErrorFactor, "×");
            AddMetric("Rows read", metrics.RowsRead, "");
            AddMetric("Rows read per returned row", metrics.RowsReadPerRow, "×");
            AddMetric("Logical reads", metrics.LogicalReads, "");
            AddMetric("Physical reads", metrics.PhysicalReads, "");
            AddMetric("Rows read per execution", metrics.RowsReadPerExecution, "");
            AddMetric("Logical reads per execution", metrics.LogicalReadsPerExecution, "");
            AddMetric("Physical reads per execution", metrics.PhysicalReadsPerExecution, "");
            AddMetric("Reported CPU per execution", metrics.ReportedCpuMsPerExecution);
            AddMetric("Reported elapsed per execution", metrics.ReportedElapsedMsPerExecution);
            AddMetric("Worker row skew", metrics.RowSkew, "×");
            AddMetric("Worker reported CPU skew", metrics.CpuSkew, "×");
            AddMetric("Worker elapsed skew", metrics.ElapsedSkew, "×");
            lines.Add("");
        }
        AddMetric("Estimated rows per execution", row.Resources.EstimatedRows, "");
        Add("Database", op.Database);
        Add("Schema", op.Schema);
        Add("Table", op.Table);
        Add("Index", op.Index);
        Add("Parallel", op.Parallel);
        Add("Query DOP", op.Query?.DegreeOfParallelism);
        if (row.HasRuntime)
        {
            Add("Query CPU", DurationConverter.Format(op.Query?.CpuMs));
            Add("Query elapsed", DurationConverter.Format(op.Query?.ElapsedMs));
            Add("ExclusiveProfileTimeActive", op.Query?.ExclusiveProfileTimeActive);
        }
        Add("Estimated mode", op.EstimatedMode);
        Add("Estimated rows read", op.EstimatedRowsRead);
        Add("Estimated rebinds", op.EstimatedRebinds);
        Add("Estimated rewinds", op.EstimatedRewinds);
        Add("Estimated CPU cost", op.EstimatedCpu);
        Add("Estimated I/O cost", op.EstimatedIo);
        Add("Estimated subtree cost", op.EstimatedSubtreeCost);
        Add("Output", op.OutputReferences.Count == 0 ? string.Join(", ", op.OutputColumns) :
            string.Join(", ", op.OutputReferences.Select(c => (c.Alias ?? c.Table) is string qualifier
                ? $"{qualifier}.{c.Name}" : c.Name)));
        Add("Runtime records", op.Counters.Count);
        foreach (var counter in op.Counters)
        {
            lines.Add("");
            foreach (var pair in counter.Attributes) Add(pair.Key, pair.Value);
        }
        lines.AddRange(op.Warnings);
        lines.AddRange(op.Predicates);
        return string.Join(Environment.NewLine, lines);
    }
}
