using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Analysis;

public static class DiagnosticEngine
{
    public static IReadOnlyList<Func<DiagnosticContext, DiagnosticFinding?>> Rules { get; } =
        [Cardinality, ExcessiveReads, Spill, Conversion, WorkerSkew,
         AdditionalRules.Lookup, AdditionalRules.Loops, AdditionalRules.Spool, AdditionalRules.Grant,
         AdditionalRules.Residual, AdditionalRules.Indexes];

    // Use the rows already computed for the grid. Each query is evaluated separately
    // so query warnings never acquire an invented operator association.
    public static IReadOnlyList<DiagnosticFinding> Evaluate(PlanStatement statement, IReadOnlyList<OperatorAnalysis> rows,
        CancellationToken token = default, IReadOnlyList<Func<DiagnosticContext, DiagnosticFinding?>>? rules = null,
        DiagnosticThresholds? thresholds = null)
    {
        token.ThrowIfCancellationRequested();
        thresholds ??= DiagnosticThresholds.Default;
        thresholds.Validate();
        var byOperator = new Dictionary<PlanOperator, OperatorAnalysis>();
        var spilling = new HashSet<QueryStatistics>(ReferenceEqualityComparer.Instance);
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            byOperator[row.Operator] = row;
            if (row.Operator is { Query: { } owner, Evidence.Spills.Count: > 0 }) spilling.Add(owner);
        }
        var findings = new List<DiagnosticFinding>();
        var numbers = new Dictionary<QueryStatistics, int>(ReferenceEqualityComparer.Instance);
        void Check(DiagnosticContext context)
        {
            token.ThrowIfCancellationRequested();
            foreach (var rule in rules ?? Rules)
                if (rule(context) is { } finding) findings.Add(finding);
        }

        foreach (var query in statement.Queries)
        {
            numbers.Add(query, numbers.Count + 1);
            Check(new(numbers[query], null, query.Evidence)
            {
                Limits = thresholds, Query = query, HasSpill = spilling.Contains(query) || query.Evidence.Spills.Count > 0
            });
        }
        foreach (var row in rows)
        {
            int? number = row.Operator.Query is { } query && numbers.TryGetValue(query, out int id) ? id : null;
            var inner = row.Operator is { Physical: "Nested Loops", Children: [_, var child] }
                ? byOperator.GetValueOrDefault(child) : null;
            Check(new(number, row, row.Operator.Evidence) { Limits = thresholds, Inner = inner });
        }
        return findings.OrderByDescending(f => f.Priority)
            .ThenByDescending(f => f.Context.Row?.Timing.Cpu.SelfMs.Value)
            .ThenByDescending(f => f.Context.Row?.Resources.LogicalReads.Value)
            .ThenByDescending(f => f.Context.Row?.Resources.RowsRead.Value).ToArray();
    }

    private static DiagnosticFinding? Cardinality(DiagnosticContext context)
    {
        if (context.Row?.Resources is not { } m || m.ComparableRows.Value is not double actual ||
            m.EstimatedRows.Value is not double expected || Math.Abs(actual - expected) < context.Limits.RowGap) return null;
        var factor = m.CardinalityErrorFactor;
        if (!(factor.Value >= context.Limits.CardinalityFactor) && actual != 0 && expected != 0) return null;
        var comparison = factor.Value is double ratio ? $"{ratio:G4}× difference" : "One count is zero";
        var direction = actual > expected ? "underestimate" : "overestimate";
        var basis = m.ComparableRows.Reliability == MetricReliability.Estimated
            ? "Assumed single parallel pass" : "Per execution";
        return new(context, FindingKind.CardinalityError, context.Priority, m.ComparableRows.Reliability,
            $"Cardinality {direction}", $"{basis} · {expected:G6} rows estimated, {actual:G6} observed. {comparison}.",
            $"EstimateRows · {m.ComparableRows.Provenance}",
            "Check predicate selectivity, statistics and parameter values. Look for effects on join choice or memory grants.");
    }

    private static DiagnosticFinding? ExcessiveReads(DiagnosticContext context)
    {
        if (context.Row?.Resources is not { } m || m.RowsRead.Value is not long read || m.Rows.Value is not long returned ||
            !AdditionalRules.Amplified(context, m, read, returned)) return null;
        var ratio = returned == 0 ? "No rows returned" : $"{m.RowsReadPerRow.Value:G4} rows read per returned row";
        return new(context, FindingKind.ExcessiveRowsRead, context.Priority, MetricReliability.Derived,
            "Excessive rows read", $"{read:N0} rows read, {returned:N0} returned. {ratio}.",
            $"{m.RowsRead.Provenance} compared with {m.Rows.Provenance}",
            "Compare seek and residual predicates. Check whether filtering can occur earlier and whether an existing index supports it.");
    }

    private static DiagnosticFinding? Spill(DiagnosticContext context)
    {
        var spills = context.Evidence.Spills;
        if (spills.Count == 0) return null;
        var details = new List<string>();
        foreach (var spill in spills)
        {
            if (spill.Level is >= 0) details.Add($"level {spill.Level}");
            if (spill.SpilledThreads is >= 0) details.Add($"{spill.SpilledThreads} affected threads");
            if (spill.WritesToTempDb is >= 0) details.Add($"WritesToTempDb = {spill.WritesToTempDb:N0}");
            if (spill.ReadsFromTempDb is >= 0) details.Add($"ReadsFromTempDb = {spill.ReadsFromTempDb:N0}");
        }
        var priority = spills.Any(s => s.WritesToTempDb >= context.Limits.HighWrites) ? FindingPriority.High : context.Priority;
        var source = string.Join(", ", spills.Select(s => s.Element).Distinct());
        return new(context, FindingKind.Spill, priority, MetricReliability.DirectlyReported,
            "Spill to tempdb", details.Count == 0 ? "ShowPlan reports a spill without volume details." : string.Join(" · ", details),
            $"Warnings / {source}", "Inspect the memory grant, input estimates and worker distribution. Compare spill volume across executions.");
    }

    private static DiagnosticFinding? Conversion(DiagnosticContext context)
    {
        var conversions = context.Evidence.Conversions;
        if (conversions.Count == 0) return null;
        var significant = conversions.Any(c => c.PlanWarning || c.InPredicate);
        var descriptions = conversions.Select(c =>
            $"{c.ConvertIssue ?? (c.InPredicate ? "Predicate" : "Expression")} · {c.Expression}").Distinct();
        return new(context, FindingKind.ImplicitConversion, significant ? context.Priority : FindingPriority.Information,
            MetricReliability.DirectlyReported, "Implicit conversion", string.Join(Environment.NewLine, descriptions),
            conversions.Any(c => c.PlanWarning) ? "ShowPlan conversion warning" : "Convert/@Implicit",
            significant ? "Compare column and parameter types. Check which operand is converted and whether seeks or estimates are affected."
                : "Check the expression if it is costly. A projection conversion alone does not establish a performance problem.");
    }

    private static DiagnosticFinding? WorkerSkew(DiagnosticContext context)
    {
        if (context.Row is not { } row || row.Operator.Parallel != true) return null;
        var m = row.Resources;
        var dimensions = new List<string>();
        string Describe(string label, double? factor, Func<ThreadCounters, long?> counter)
        {
            var peak = row.Operator.Counters.Where(c => c.Thread > 0).MaxBy(counter)!;
            return $"{label} {factor:G4}× mean (thread {peak.Thread}, {counter(peak):N0})";
        }
        if (m.RowSkew.Value >= context.Limits.SkewFactor && m.Rows.Value >= context.Limits.SkewRows)
            dimensions.Add(Describe("Output rows", m.RowSkew.Value, c => c.Rows));
        if (m.CpuSkew.Value >= context.Limits.SkewFactor && row.Operator.Counters.Any(c => c.Thread > 0 && c.CpuMs >= context.Limits.SkewMs))
            dimensions.Add(Describe("Reported CPU ms", m.CpuSkew.Value, c => c.CpuMs));
        if (m.ElapsedSkew.Value >= context.Limits.SkewFactor && row.Operator.Counters.Any(c => c.Thread > 0 && c.ElapsedMs >= context.Limits.SkewMs))
            dimensions.Add(Describe("Reported elapsed ms", m.ElapsedSkew.Value, c => c.ElapsedMs));
        if (dimensions.Count == 0) return null;
        return new(context, FindingKind.WorkerSkew, context.Priority, MetricReliability.Derived,
            "Parallel worker skew", string.Join(" · ", dimensions),
            $"Maximum / mean across {row.Operator.Query?.DegreeOfParallelism} workers, excluding thread 0",
            "Compare each worker’s rows, CPU and waits. Uneven output can coexist with balanced CPU. Review repartition keys and filter placement.");
    }
}
