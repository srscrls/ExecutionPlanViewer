using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Wpf;

public sealed class StatementOverview(IReadOnlyList<PlanStatement> statements)
{
    public PlanTimeSummary Totals { get; } = PlanTimeSummary.Summarise(statements);
    public IReadOnlyList<PlanTimeSummary> Rows { get; } = statements.Select(PlanTimeSummary.ForStatement).ToArray();
}
