namespace SqlPlanAnalyser.Core;

public sealed record ExecutionPlan(string? Version, string? Build, IReadOnlyList<PlanStatement> Statements);
