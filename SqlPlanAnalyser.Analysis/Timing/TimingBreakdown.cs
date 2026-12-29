namespace SqlPlanAnalyser.Analysis;

public sealed record TimingBreakdown(Metric<long> ReportedMs, Metric<long> SelfMs, Metric<long> SubtreeMs);
