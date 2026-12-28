using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Analysis;

public sealed record DiagnosticContext(int? QueryNumber, OperatorAnalysis? Row, PlanEvidence Evidence)
{
    public string Scope => Row is null ? $"Query {QueryNumber} · query-level warning" :
        $"Query {QueryNumber?.ToString() ?? "?"} · Node {Row.Operator.NodeId?.ToString() ?? "?"} · {Row.Operator.Physical} {Row.Operator.Table}".Trim();

    public FindingPriority Priority => Row?.Timing.Cpu.SelfMs.Value >= 100 ||
        Row?.Resources.LogicalReads.Value >= 10_000 || Row?.Resources.RowsRead.Value >= 100_000
        ? FindingPriority.High : FindingPriority.Review;
}
