using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Analysis;

// Runtime evidence belongs to a QueryPlan. One uninstrumented operator says nothing about its siblings.
public sealed class PlanCoverage
{
    private readonly HashSet<QueryStatistics> runtime = new(ReferenceEqualityComparer.Instance);
    public bool HasRuntime { get; }
    public bool HasEstimateOnlyQueries { get; }
    public bool EstimatedOnly => !HasRuntime && HasEstimateOnlyQueries;
    public string Label => (HasRuntime, HasEstimateOnlyQueries) switch
    {
        (true, true) => "Mixed · some queries have runtime statistics",
        (true, false) => "Actual · runtime statistics",
        (false, true) => "Estimated · no runtime statistics",
        _ => "No query plan"
    };

    public PlanCoverage(IEnumerable<PlanStatement> statements)
    {
        foreach (var statement in statements)
        {
            foreach (var query in statement.Queries)
                if (query.CpuMs != null || query.ElapsedMs != null || query.UdfCpuMs != null ||
                    query.UdfElapsedMs != null || query.Waits.Count > 0 || query.Evidence.Spills.Count > 0 ||
                    query.Grant is { UsedKb: > 0 } or { GrantedKb: > 0 } or { ExcessiveWarning: true })
                    runtime.Add(query);

            foreach (var op in statement.Operators)
            {
                if (op.Counters.Count == 0 && op.Evidence.Spills.Count == 0) continue;
                if (op.Query != null) runtime.Add(op.Query);
                HasRuntime = true;
            }
            HasEstimateOnlyQueries |= statement.Queries.Any(q => !runtime.Contains(q)) ||
                statement.Operators.Any(op => op.Query == null && !HasRuntimeFor(op));
        }
        HasRuntime |= runtime.Count > 0;
    }

    public bool HasRuntimeFor(PlanOperator op) => op.Query != null ? runtime.Contains(op.Query)
        : op.Counters.Count > 0 || op.Evidence.Spills.Count > 0;
}
