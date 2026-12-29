using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Analysis;

public sealed record StatementWait(PlanStatement Statement, int QueryNumber, PlanWait Wait)
{
    public static IEnumerable<StatementWait> All(IEnumerable<PlanStatement> statements)
    {
        foreach (var statement in statements)
        {
            int number = 0;
            foreach (var query in statement.Queries)
            {
                number++;
                foreach (var wait in query.Waits)
                    yield return new(statement, number, wait);
            }
        }
    }
}
