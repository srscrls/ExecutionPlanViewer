using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Analysis;

// Keep the original public entry points for callers of the first analysis milestone.
public static class SerialTimingAnalyser
{
    public static IReadOnlyList<OperatorTiming> AnalyseStatement(PlanStatement statement, CancellationToken token = default)
        => TimingAnalyser.AnalyseStatement(statement, token);

    public static IReadOnlyList<OperatorTiming> Analyse(PlanStatement statement, QueryStatistics query,
        bool confirmedInclusiveRowProfile = false)
        => TimingAnalyser.Analyse(statement, query, confirmedInclusiveRowProfile);
}
