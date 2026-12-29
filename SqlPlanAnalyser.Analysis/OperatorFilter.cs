using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Analysis;

public sealed record OperatorFilter(string Name, Func<PlanOperator, bool> Matches, int? CpuThresholdPercent = null)
{
    public static IReadOnlyList<OperatorFilter> Choices { get; } =
    [
        new("All operators", _ => true),
        new("High CPU > 80% of peak", _ => true, 80),
        new("High/medium CPU > 60% of peak", _ => true, 60),
        new("With warnings", op => op.Warnings.Count > 0),
        new("With predicates", op => op.Predicates.Count > 0),
        new("Parallel", op => op.Parallel == true),
        new("Serial", op => op.Parallel == false),
        new("Batch mode", op => op.Counters.Any(c => c.ExecutionMode == "Batch")),
        new("Row mode", op => op.Counters.Any(c => c.ExecutionMode == "Row")),
        new("Without runtime data", op => op.Counters.Count == 0)
    ];

    public IEnumerable<OperatorAnalysis> Apply(IEnumerable<OperatorAnalysis> rows, string search)
    {
        if (CpuThresholdPercent is int percent)
        {
            var peak = rows.Max(row => row.VerifiedSelfCpuMs);
            rows = rows.Where(row => row.VerifiedSelfCpuMs * 100m > peak * (decimal)percent);
        }
        var terms = search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return rows.Where(row => Matches(row.Operator) && terms.All(term => Contains(row.Operator, term)));
    }

    private static bool Contains(PlanOperator op, string term)
    {
        if (term.StartsWith('#'))
            return int.TryParse(term.AsSpan(1), out var id) && op.NodeId == id;

        bool Has(string? text) => text?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
        return Has(op.NodeId?.ToString()) || Has(op.Physical) || Has(op.Logical) || Has(op.Database)
            || Has(op.Schema) || Has(op.Table) || Has(op.Index) || op.OutputColumns.Any(Has);
    }
}
