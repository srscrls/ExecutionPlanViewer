using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Analysis;

public sealed record OperatorAnalysis(OperatorTiming Timing, ResourceMetrics Resources)
{
    public bool HasRuntime { get; init; }
    public bool MissingCpuTime => HasRuntime && Operator.Counters.All(c => c.CpuMs == null);
    public bool MissingElapsedTime => HasRuntime && Operator.Counters.All(c => c.ElapsedMs == null);
    public Metric<double> EstimatedCost { get; } = Timing.Operator.EstimatedSubtreeCost is double cost && cost >= 0 && double.IsFinite(cost)
        ? Metric<double>.Estimated(cost, "RelOp/@EstimatedTotalSubtreeCost")
        : Metric<double>.Unavailable("EstimatedTotalSubtreeCost", "No valid estimated subtree cost.");

    public long? VerifiedSelfCpuMs => Timing.Cpu.SelfMs.Reliability == MetricReliability.Estimated
        ? null : Timing.Cpu.SelfMs.Value;
    public PlanOperator Operator => Timing.Operator;
}
