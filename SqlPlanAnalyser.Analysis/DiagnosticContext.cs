using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Analysis;

public sealed record DiagnosticContext(int? QueryNumber, OperatorAnalysis? Row, PlanEvidence Evidence)
{
    public DiagnosticThresholds Limits { get; init; } = DiagnosticThresholds.Default;
    public QueryStatistics? Query { get; init; }
    public OperatorAnalysis? Inner { get; init; }
    public bool HasSpill { get; init; }

    public string Scope => Row is null ? $"Query {QueryNumber} · query-level finding" :
        $"Query {QueryNumber?.ToString() ?? "?"} · Node {Row.Operator.NodeId?.ToString() ?? "?"} · {Row.Operator.Physical} {Row.Operator.Table}".Trim();

    public FindingPriority Priority => Row?.Timing.Cpu.SelfMs.Value >= Limits.HighCpu ||
        Row?.Resources.LogicalReads.Value >= Limits.HighReads || Row?.Resources.RowsRead.Value >= Limits.HighRows
        ? FindingPriority.High : FindingPriority.Review;
}
