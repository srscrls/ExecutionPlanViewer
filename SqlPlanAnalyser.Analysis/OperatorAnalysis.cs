using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Analysis;

public sealed record OperatorAnalysis(OperatorTiming Timing, ResourceMetrics Resources)
{
    public long? VerifiedSelfCpuMs => Timing.Cpu.SelfMs.Reliability == MetricReliability.Estimated
        ? null : Timing.Cpu.SelfMs.Value;
    public PlanOperator Operator => Timing.Operator;
}
