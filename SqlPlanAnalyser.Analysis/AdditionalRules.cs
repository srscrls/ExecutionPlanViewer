namespace SqlPlanAnalyser.Analysis;

internal static class AdditionalRules
{
    private static bool Material(OperatorAnalysis row, DiagnosticThresholds limits) =>
        row.Resources.LogicalReads.Value >= limits.WorkReads || row.Timing.Cpu.SelfMs.Value >= limits.WorkCpu;

    private static string Work(OperatorAnalysis row) =>
        $"{row.Resources.LogicalReads.Value?.ToString("N0") ?? "unknown"} logical reads, " +
        $"{row.Timing.Cpu.SelfMs.Value?.ToString("N0") ?? "unknown"} ms self CPU";

    public static DiagnosticFinding? Lookup(DiagnosticContext c)
    {
        if (c.Row is not { } row || !Material(row, c.Limits)) return null;
        var op = row.Operator;
        if (op.Logical != "Key Lookup" && op.Physical != "Key Lookup" &&
            !(op.Lookup && op.Physical == "Clustered Index Seek")) return null;
        return new(c, FindingKind.KeyLookup, c.Priority, MetricReliability.Derived,
            "Costly key lookup", Work(row), "Lookup identity · logical reads or self CPU",
            "Check which columns require the lookup. Compare earlier filtering or covering an existing index against write overhead.");
    }

    public static DiagnosticFinding? Loops(DiagnosticContext c)
    {
        if (c.Inner is not { } inner || inner.Resources.Executions.Value is not long executions ||
            executions < c.Limits.InnerExecutions || !Material(inner, c.Limits)) return null;
        var priority = (c with { Row = inner }).Priority;
        return new(c, FindingKind.RepeatedLoops, priority > c.Priority ? priority : c.Priority, MetricReliability.Derived,
            "Repeated nested loops input", $"Inner node {inner.Operator.NodeId} ran {executions:N0} times · {Work(inner)}",
            "Nested Loops second input · ActualExecutions and measured inner work",
            "Compare the outer row count with its estimate and inspect the inner access path and repeated work.");
    }

    public static DiagnosticFinding? Spool(DiagnosticContext c)
    {
        if (c.Row is not { Operator.Physical: "Index Spool" or "Table Spool" } row || !Material(row, c.Limits)) return null;
        return new(c, FindingKind.Spool, c.Priority, MetricReliability.Derived,
            $"Costly {row.Operator.Physical}", Work(row), "Spool logical reads or self CPU",
            "Compare the cost of building and reusing the spool with repeating its input. Check existing indexes and rebinds.");
    }

    public static bool Amplified(DiagnosticContext c, ResourceMetrics m, long read, long returned) =>
        read - returned >= c.Limits.ExtraRows && (returned == 0 || m.RowsReadPerRow.Value >= c.Limits.ReadFactor);

    public static DiagnosticFinding? Residual(DiagnosticContext c)
    {
        if (c.Row is not { Operator.HasResidualPredicate: true, Resources: var m } ||
            m.RowsRead.Value is not long read || m.Rows.Value is not long returned || !Amplified(c, m, read, returned)) return null;
        return new(c, FindingKind.ResidualPredicate, c.Priority, MetricReliability.Estimated,
            "Potentially costly residual predicate", $"{read:N0} rows read, {returned:N0} returned with a residual filter.",
            "Local predicate and read amplification",
            "Inspect the predicate in operator XML. Verify whether the filter explains the gap and could become a seek condition.");
    }

    public static DiagnosticFinding? Grant(DiagnosticContext c)
    {
        if (c.Query?.Grant is not { } grant) return null;
        string Kb(long? amount) => amount is >= 0 ? $"{amount:N0} KB" : "unknown";
        var evidence = $"Requested {Kb(grant.RequestedKb)}, granted {Kb(grant.GrantedKb)}, peak use {Kb(grant.UsedKb)}.";
        if (grant.ExcessiveWarning || (grant.GrantedKb >= c.Limits.GrantKb && grant.UsedKb >= 0 &&
            grant.UsedKb * 100m <= grant.GrantedKb * (decimal)c.Limits.UsedPercent))
            return new(c, FindingKind.ExcessiveGrant, FindingPriority.Review,
                grant.ExcessiveWarning ? MetricReliability.DirectlyReported : MetricReliability.Derived,
                "Excessive memory grant", evidence, grant.ExcessiveWarning ? "MemoryGrantWarning · Excessive Grant" : "MemoryGrantInfo",
                "Review estimated input sizes, concurrent demand and grant feedback across representative executions.");
        if (!c.HasSpill || !(grant.GrantedKb > 0 && grant.RequestedKb > grant.GrantedKb)) return null;
        return new(c, FindingKind.PossibleGrantShortfall, FindingPriority.Review, MetricReliability.Estimated,
            "Possible memory grant shortfall", evidence + " A spill occurred in this query.",
            "MemoryGrantInfo and spill evidence", "Check grant limits, estimates and worker skew. A spill can have other causes.");
    }

    public static DiagnosticFinding? Indexes(DiagnosticContext c)
    {
        if (c.Query is not { MissingIndexes.Count: > 0 } query) return null;
        var suggestions = query.MissingIndexes.Where(i => i.ImpactPercent >= c.Limits.IndexImpact)
            .OrderByDescending(i => i.ImpactPercent)
            .Select(i => $"{i.Table} · estimated group impact {i.ImpactPercent:G4}% · {string.Join(" · ", i.ColumnGroups)}");
        var evidence = string.Join(Environment.NewLine, suggestions);
        return evidence.Length == 0 ? null : new(c, FindingKind.MissingIndex, FindingPriority.Information,
            MetricReliability.Estimated, "Potential missing index", evidence, "MissingIndexGroup/@Impact",
            "Compare with existing indexes and test the workload including writes. Estimated impact does not predict elapsed time savings.");
    }
}
