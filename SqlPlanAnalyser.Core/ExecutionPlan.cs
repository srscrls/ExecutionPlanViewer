namespace SqlPlanAnalyser.Core;

public sealed record ExecutionPlan(string? Version, string? Build, IReadOnlyList<PlanStatement> Statements)
{
    public Func<CancellationToken, PlanXml>? ReadXml { get; init; }
}
