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
    [ObservableProperty] private StatementOverview? overview;
    [ObservableProperty] private bool showingStatements;

    [RelayCommand]
    private void ShowStatements() => ShowingStatements = Overview != null;

    [RelayCommand]
    private void ShowExecutionPlan(PlanTimeSummary? selection)
    {
        if (selection?.Statement is { } target) Statement = target;
        ShowingStatements = false;
    }

    [ObservableProperty] private PlanLayout? layout;
    [ObservableProperty] private bool orderByNodeId;
    partial void OnOrderByNodeIdChanged(bool value) => RefreshOperators();
    public IReadOnlyList<StatementDetails> StatementSections => Statement == null ? [] : StatementDetails.Sections(Statement).ToArray();
    public IReadOnlyList<StatementWait> Waits => Statement == null ? [] :
        StatementWait.All([Statement]).OrderByDescending(w => w.Wait.TimeMs).ToArray();
    private readonly SubtreeFolding folding = new();
    [ObservableProperty] private bool autoCollapse;
    [ObservableProperty] private IReadOnlyList<OperatorAnalysis> allRows = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleFindings), nameof(FindingSummary))]
    private bool showAllFindings;
    public IReadOnlyList<DiagnosticFinding> VisibleFindings => ShowAllFindings || SelectedRow == null
        ? Findings : Findings.Where(f => ReferenceEquals(f.Context.Row?.Operator, SelectedRow.Operator)).ToArray();
    public string FindingSummary => ShowAllFindings || SelectedRow == null || Findings.Count == 0
        ? FindingStatus : $"Node {SelectedRow.Operator.NodeId} · {VisibleFindings.Count} of {Findings.Count} findings";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleFindings), nameof(FindingSummary))]
    private IReadOnlyList<DiagnosticFinding> findings = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FindingSummary))] private string findingStatus = "Open a plan to check for findings.";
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
    public IReadOnlyList<RankingMetric> Metrics { get; } = [.. RankingMetric.TimeScopes, RankingMetric.ActualRows];
    [ObservableProperty] private bool estimatedOnly;
    [ObservableProperty] private string coverageLabel = "";
    public RankingMetric ActiveMetric => EstimatedOnly ? RankingMetric.EstimatedCost : RankBy;
    public IReadOnlyList<OperatorFilter> Filters => OperatorFilter.Choices;
    public RankedOperator? SelectedRank => Ranking.FirstOrDefault(r => ReferenceEquals(r.Row, SelectedRow));
    [ObservableProperty] private OperatorAnalysis? selectedRow;
    [ObservableProperty] private OperatorProperties? properties;
    [ObservableProperty] private IReadOnlyList<TimingRow> calculations = [];
    [ObservableProperty] private string timingNotes = "";
    [ObservableProperty] private IReadOnlyList<PlanDetail> resources = [];
    private ExecutionPlan? plan;
    [ObservableProperty] private SqlNavigation? navigation;
    [ObservableProperty] private SqlLink sqlTarget = new("Open a plan to view SQL.");
    public event Action? FormulaRequested;

    [RelayCommand]
    private void ShowFormula(SqlLink? link)
    {
        if (link == null || Navigation == null) return;
        SqlTarget = link;
        FormulaRequested?.Invoke();
    }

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
            var (coverage, overview) = await Task.Run(() =>
                (new PlanCoverage(plan.Statements), new StatementOverview(plan.Statements)), token);
            token.ThrowIfCancellationRequested();
            AttachSqlCommand.Cancel();
            procedure = null;
            HasSource = false;
            this.plan = plan;
            Statements = plan.Statements;
            Overview = overview;
            ShowingStatements = Statements.Count > 1;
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
        Expressions = [];
        ExpressionSearch = "";
        SelectedRow = null;
        IndexSqlCommand.Execute(value);
        folding.Clear();
        AllRows = [];
        OnPropertyChanged(nameof(Waits));
        OnPropertyChanged(nameof(StatementSections));
        var coverage = value == null ? null : new PlanCoverage([value]);
        EstimatedOnly = coverage?.EstimatedOnly == true;
        CoverageLabel = coverage?.Label ?? "";
        Findings = [];
        FindingStatus = value == null ? "Select a statement." : "Checking this statement…";
        Ranking = [];
        Rows = new(new List<OperatorAnalysis>());
        ResultCount = value == null ? "No operators" : "Analysing…";
        Layout = null;
        AnalyseCommand.Execute(value);
    }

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
        var collapsed = folding.Snapshot();
        try
        {
            var layout = await Task.Run(() => new PlanLayout(current.Operators, token: token, collapsed: collapsed, compact: true), token);
            if (!token.IsCancellationRequested && ReferenceEquals(current, Statement))
                Layout = layout;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A different statement or fold state was requested.
        }
    }

    [ObservableProperty] private IReadOnlyList<ComputedExpression> expressions = [];
    [ObservableProperty] private string expressionSearch = "";
    [ObservableProperty] private bool selectedExpressionsOnly;
    private ILookup<PlanOperator, ComputedExpression> expressionsByOperator =
        Enumerable.Empty<ComputedExpression>().ToLookup(e => e.Operator);

    public IEnumerable<ComputedExpression> SelectedExpressions =>
        SelectedRow == null ? [] : expressionsByOperator[SelectedRow.Operator];

    public IReadOnlyList<ComputedExpression> MatchingExpressions
    {
        get
        {
            var source = SelectedExpressionsOnly ? SelectedExpressions : Expressions;
            var search = ExpressionSearch.Trim();
            return source.Where(e => e.Label.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                e.Original.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
        }
    }

    partial void OnExpressionsChanged(IReadOnlyList<ComputedExpression> value)
    {
        expressionsByOperator = value.ToLookup(e => e.Operator);
        OnPropertyChanged(nameof(SelectedExpressions));
        OnPropertyChanged(nameof(MatchingExpressions));
    }

    partial void OnSelectedExpressionsOnlyChanged(bool value) => OnPropertyChanged(nameof(MatchingExpressions));
    partial void OnExpressionSearchChanged(string value) => OnPropertyChanged(nameof(MatchingExpressions));

    [RelayCommand]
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
        var ranking = ActiveMetric.Rank(Filter.Apply(AllRows, Search), AvailableOnly);
        Ranking = OrderByNodeId
            ? ranking.OrderBy(r => r.Row.Operator.NodeId == null).ThenBy(r => r.Row.Operator.NodeId).ToArray()
            : ranking;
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
            var (analysis, expressions) = await Task.Run(() =>
                (ResourceAnalyser.AnalyseStatement(current, token, estimate), ExpressionIndex.Build(current, token)), token);
            if (token.IsCancellationRequested || !ReferenceEquals(Statement, current)) return;
            var selected = SelectedRow?.Operator;
            Expressions = expressions;
            AllRows = analysis;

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
        catch (Exception ex)
        {
            if (current == Statement) Status = $"Cannot analyse statement - {ex.Message}";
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
        OnPropertyChanged(nameof(VisibleFindings));
        OnPropertyChanged(nameof(FindingSummary));
        OnPropertyChanged(nameof(SqlObjectHint));
        if (value != null && folding.Reveal(value.Operator)) Relayout();
        OnPropertyChanged(nameof(FoldLabel));
        ToggleSubtreeCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(SelectedRank));
        if (Navigation != null) SqlTarget = Navigation.Locate(value?.Operator);
        OnPropertyChanged(nameof(SelectedExpressions));
        if (SelectedExpressionsOnly) OnPropertyChanged(nameof(MatchingExpressions));
        Properties = value == null ? null : new OperatorProperties(value.Operator);
        Calculations = value == null ? [] : TimingRow.For(value.Timing);
        TimingNotes = string.Join(Environment.NewLine, Calculations
            .SelectMany(r => new[] { r.Cpu, r.Elapsed })
            .Where(m => m.UnavailableReason != null || m.IsLowerBound || m.IsUpperBound)
            .Select(m => m.UnavailableReason ?? m.Provenance).Distinct());
        Resources = value?.HasRuntime == true ? ResourceDetails(value) : [];
    }

    private static IReadOnlyList<PlanDetail> ResourceDetails(OperatorAnalysis row)
    {
        var details = new List<PlanDetail>();
        void Add<T>(string label, Metric<T> metric, string unit = "") where T : struct
        {
            var text = metric.Value switch
            {
                null => "—",
                var time when unit == "ms" => DurationConverter.Format(Convert.ToDouble(time)),
                long count => $"{count:N0}",
                var number => $"{number:G6}{unit}"
            };
            details.Add(new(label, text));
        }
        var metrics = row.Resources;
        Add("Statement CPU share", metrics.StatementCpuPercent, "%");
        Add("Rows per execution", metrics.RowsPerExecution);
        Add("Cardinality error", metrics.CardinalityErrorFactor, "×");
        Add("Read / returned", metrics.RowsReadPerRow, "×");
        Add("Rows read / execution", metrics.RowsReadPerExecution);
        Add("Logical reads / exec.", metrics.LogicalReadsPerExecution);
        Add("Physical reads / exec.", metrics.PhysicalReadsPerExecution);
        Add("Reported CPU / exec.", metrics.ReportedCpuMsPerExecution, "ms");
        Add("Reported elapsed / exec.", metrics.ReportedElapsedMsPerExecution, "ms");
        if (row.Operator.Counters.Count > 1)
        {
            Add("Row skew", metrics.RowSkew, "×");
            Add("CPU skew", metrics.CpuSkew, "×");
            Add("Elapsed skew", metrics.ElapsedSkew, "×");
            if (row.Timing.LongestWorkerMs is { } longest) Add("Longest worker", longest, "ms");
        }
        return details;
    }
}
