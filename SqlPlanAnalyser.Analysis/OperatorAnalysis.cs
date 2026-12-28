using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Analysis;

public sealed record OperatorAnalysis(OperatorTiming Timing, ResourceMetrics Resources)
{
    public PlanOperator Operator => Timing.Operator;
}
