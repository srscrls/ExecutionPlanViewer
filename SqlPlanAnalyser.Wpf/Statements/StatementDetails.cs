using SqlPlanAnalyser.Core;
using static SqlPlanAnalyser.Wpf.DurationConverter;

namespace SqlPlanAnalyser.Wpf;

public sealed record StatementDetails(string Heading, IReadOnlyList<PlanDetail> Fields)
{
    public static IEnumerable<StatementDetails> Sections(PlanStatement statement)
    {
        yield return new("Statement details",
        [
            new("Type", statement.Kind),
            new("Optimisation", statement.Optimisation ?? "—"),
            new("Early abort", statement.EarlyAbort ?? "—"),
            new("Retrieved from cache", statement.RetrievedFromCache?.ToString() ?? "—")
        ]);
        int number = 0;
        foreach (var q in statement.Queries)
        {
            var heading = $"Query {++number}";
            yield return new(heading,
            [
                new("CPU", Format(q.CpuMs)),
                new("Elapsed", Format(q.ElapsedMs)),
                new("Compile CPU", Format(q.CompileCpuMs)),
                new("Compile elapsed", Format(q.CompileElapsedMs)),
                new("UDF CPU", Format(q.UdfCpuMs)),
                new("UDF elapsed", Format(q.UdfElapsedMs)),
                new("Degree of parallelism", q.DegreeOfParallelism?.ToString() ?? "—"),
                new("Exclusive profiling", q.ExclusiveProfileTimeActive?.ToString() ?? "—")
            ]);
            var grant = new List<PlanDetail>();
            if (q.Grant is { } g)
            {
                static string Kb(long? n) => n == null ? "—" : $"{n:N0} KB";
                grant.Add(new("Requested", Kb(g.RequestedKb)));
                grant.Add(new("Granted", Kb(g.GrantedKb)));
                grant.Add(new("Peak used", Kb(g.UsedKb)));
                if (q.MemoryGrant?.TryGetValue("GrantWaitTime", out var wait) == true && long.TryParse(wait, out var ms))
                    grant.Add(new("Grant wait", Format(ms)));
            }
            yield return new(statement.Queries.Count > 1 ? $"{heading} · Memory grant" : "Memory grant", grant);
        }
    }
}
