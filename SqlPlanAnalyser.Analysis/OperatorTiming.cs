using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Analysis;

public sealed record OperatorTiming(PlanOperator Operator, TimingBreakdown Cpu, TimingBreakdown Elapsed)
{
    public Metric<long>? LongestWorkerMs { get; init; }
}
