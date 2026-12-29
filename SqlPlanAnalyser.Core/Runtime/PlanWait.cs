namespace SqlPlanAnalyser.Core;

public sealed record PlanWait(string? Type, long? TimeMs, long? Count);
