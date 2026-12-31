namespace SqlPlanAnalyser.Analysis;

public sealed class RankingMetric
{
    public string Name { get; }
    public string DisplayName => Name.Replace(" (ms)", "");
    public static IReadOnlyList<RankingMetric> ReportedTimes { get; } =
    [
        Create("Reported CPU (ms)", r => r.Timing.Cpu.ReportedMs),
        Create("Reported elapsed (ms)", r => r.Timing.Elapsed.ReportedMs)
    ];
    public static RankingMetric ActualRows { get; } = Create("Actual rows", r => r.Resources.Rows);
    public static RankingMetric EstimatedCost { get; } = Create("Estimated subtree cost", r => r.EstimatedCost);

    public static IReadOnlyList<RankingMetric> TimeScopes { get; } =
    [
        TimePair("Operator time · self", t => t.SelfMs),
        TimePair("Aggregated time · subtree", t => t.SubtreeMs, rankByCpu: true),
        TimePair("Raw counters · reported", t => t.ReportedMs)
    ];

    private static RankingMetric TimePair(string name, Func<TimingBreakdown, Metric<long>> select, bool rankByCpu = false) =>
        new(name, row =>
        {
            var cpu = select(row.Timing.Cpu);
            var elapsed = select(row.Timing.Elapsed);
            // Subtree heat compares CPU only. Self and raw compare the larger duration.
            var peak = !rankByCpu && (cpu.Value == null || elapsed.Value > cpu.Value) ? elapsed : cpu;
            return new(row, peak, peak.IsUpperBound ? null : peak.Value) { Cpu = cpu, Elapsed = elapsed };
        });

    private readonly Func<OperatorAnalysis, RankedOperator> project;

    private RankingMetric(string name, Func<OperatorAnalysis, RankedOperator> project)
    {
        Name = name;
        this.project = project;
    }

    private static RankingMetric Create<T>(string name, Func<OperatorAnalysis, Metric<T>> select)
        where T : struct, IComparable
        => new(name, row =>
        {
            var metric = select(row);
            return new(row, metric, metric.IsUpperBound ? null : metric.Value);
        });

    public static IReadOnlyList<RankingMetric> Choices { get; } =
    [
        Create("Self CPU (ms)", r => r.Timing.Cpu.SelfMs),
        Create("Self elapsed (ms)", r => r.Timing.Elapsed.SelfMs),
        Create("Subtree CPU (ms)", r => r.Timing.Cpu.SubtreeMs),
        Create("Subtree elapsed (ms)", r => r.Timing.Elapsed.SubtreeMs),
        .. ReportedTimes,
        Create("Statement CPU share (%)", r => r.Resources.StatementCpuPercent),
        Create("Logical reads", r => r.Resources.LogicalReads),
        Create("Physical reads", r => r.Resources.PhysicalReads),
        Create("Rows read", r => r.Resources.RowsRead),
        ActualRows,
        Create("Read / returned", r => r.Resources.RowsReadPerRow),
        Create("Cardinality error (×)", r => r.Resources.CardinalityErrorFactor),
        Create("Executions", r => r.Resources.Executions),
        Create("Rows per execution", r => r.Resources.RowsPerExecution),
        Create("Rows read per execution", r => r.Resources.RowsReadPerExecution),
        Create("Logical reads per execution", r => r.Resources.LogicalReadsPerExecution),
        Create("Physical reads per execution", r => r.Resources.PhysicalReadsPerExecution),
        Create("Reported CPU per execution (ms)", r => r.Resources.ReportedCpuMsPerExecution),
        Create("Reported elapsed per execution (ms)", r => r.Resources.ReportedElapsedMsPerExecution),
        Create("Row skew (×)", r => r.Resources.RowSkew),
        Create("CPU skew (×)", r => r.Resources.CpuSkew),
        Create("Elapsed skew (×)", r => r.Resources.ElapsedSkew),
        Create("Estimated rows", r => r.Resources.EstimatedRows),
        EstimatedCost
    ];

    public IReadOnlyList<RankedOperator> Rank(IEnumerable<OperatorAnalysis> rows, bool availableOnly = false)
    {
        // Stable sort keeps ties and unmeasured operators in plan order.
        var sorted = rows.Select(project).Where(r => !availableOnly || r.Value != null)
            .OrderByDescending(r => r.Value);
        var result = new List<RankedOperator>();
        int position = 0;
        foreach (var entry in sorted)
        {
            if (entry.Value != null && (result.Count == 0 || !entry.Value.Equals(result[^1].Value)))
                position = result.Count + 1;
            if (entry.Value != null) entry.Position = position;
            var maximum = result.Count == 0 ? entry.NumericValue : result[0].NumericValue;
            if (entry.NumericValue is double value)
                entry.RelativeValue = maximum > 0 ? value / maximum : 0;
            result.Add(entry);
        }
        return result;
    }
}
