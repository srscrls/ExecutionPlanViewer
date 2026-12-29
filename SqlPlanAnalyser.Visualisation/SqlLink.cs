namespace SqlPlanAnalyser.Visualisation;

public sealed record SqlLink(string Message, int Start = 0, int Length = 0, int ColumnStart = 0, int ColumnLength = 0)
{
    public IReadOnlyList<SqlRange> Predicates { get; init; } = [];
    public IReadOnlyList<SqlRange> Candidates { get; init; } = [];
    public IReadOnlyList<SqlRange> Outputs { get; init; } = [];
    public IReadOnlyList<SqlRange> Locations => Outputs.Count == 0 ? Candidates :
        Outputs.Concat(Candidates).OrderBy(r => r.Start).ToArray();
    public bool HasCandidates => Candidates.Count > 0 || Outputs.Count > 0;
    public bool HasColumn => ColumnLength > 0;
}
