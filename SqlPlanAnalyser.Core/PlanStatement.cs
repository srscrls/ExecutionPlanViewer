namespace SqlPlanAnalyser.Core;

public sealed record PlanStatement(int BatchNumber, int Ordinal, int? StatementId, string Kind,
    string? Sql, IReadOnlyList<PlanOperator> Operators, IReadOnlyList<QueryStatistics> Queries)
{
    public string? Optimisation { get; init; }
    public string? EarlyAbort { get; init; }
    public bool? RetrievedFromCache { get; init; }
    public Func<CancellationToken, string>? ReadXml { get; init; }
    public int Number { get; init; } = Ordinal;
    public string Label => $"Statement {Number} · {Kind} · {Sql?[..Math.Min(Sql.Length, 120)].ReplaceLineEndings(" ")}";
}
