using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Analysis;

// Sums of reported fields only. Nested statements may overlap and compile data can be cached.
public sealed record PlanTimeSummary(int? Batch, PlanStatement? Statement, int StatementCount,
    long? CpuMs, long? ElapsedMs, long? CompileCpuMs, long? CompileElapsedMs, long? UdfCpuMs, long? UdfElapsedMs)
{
    public int QueryCount { get; init; }
    public int UdfCpuCount { get; init; }
    public int UdfElapsedCount { get; init; }
    public long? ReportedUdfCpuMs { get; init; }
    public long? ReportedUdfElapsedMs { get; init; }

    public static PlanTimeSummary ForStatement(PlanStatement statement) =>
        Summarise([statement], statement.BatchNumber, statement);

    public static IEnumerable<PlanTimeSummary> ForBatches(IEnumerable<PlanStatement> statements) =>
        statements.GroupBy(s => s.BatchNumber).Select(group => Summarise(group.ToArray(), group.Key));

    public static PlanTimeSummary Summarise(IReadOnlyList<PlanStatement> statements) => Summarise(statements, null);

    private static PlanTimeSummary Summarise(IReadOnlyList<PlanStatement> statements, int? batch, PlanStatement? statement = null)
    {
        var queries = statements.SelectMany(s => s.Queries).ToArray();
        long? Sum(Func<QueryStatistics, long?> read, bool allowPartial = false)
        {
            if (statements.Count == 0) return null;
            long total = 0;
            foreach (var item in statements)
            {
                if (!allowPartial && item.Queries.Count == 0) return null;
                foreach (var query in item.Queries)
                {
                    if (read(query) is not long value || value < 0)
                    {
                        if (allowPartial) continue;
                        return null;
                    }
                    if (value > long.MaxValue - total) return null;
                    total += value;
                }
            }
            return total;
        }

        int udfCpuCount = queries.Count(q => q.UdfCpuMs >= 0);
        int udfElapsedCount = queries.Count(q => q.UdfElapsedMs >= 0);
        return new(batch, statement, statements.Count, Sum(q => q.CpuMs), Sum(q => q.ElapsedMs),
            Sum(q => q.CompileCpuMs), Sum(q => q.CompileElapsedMs), Sum(q => q.UdfCpuMs), Sum(q => q.UdfElapsedMs))
        {
            QueryCount = queries.Length,
            UdfCpuCount = udfCpuCount,
            UdfElapsedCount = udfElapsedCount,
            ReportedUdfCpuMs = udfCpuCount == 0 ? null : Sum(q => q.UdfCpuMs, true),
            ReportedUdfElapsedMs = udfElapsedCount == 0 ? null : Sum(q => q.UdfElapsedMs, true)
        };
    }
}
