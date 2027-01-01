namespace SqlPlanAnalyser.Core;

public sealed class PlanOperator
{
    public bool Lookup { get; init; }
    public bool HasResidualPredicate { get; init; }
    public PlanEvidence Evidence { get; init; } = PlanEvidence.Empty;
    public QueryStatistics? Query { get; init; }
    public int? NodeId { get; init; }
    public string? Physical { get; init; }
    public string? Logical { get; init; }
    public PlanOperator? Parent { get; init; }
    public int? ParentId => Parent?.NodeId;
    public List<PlanOperator> Children { get; } = [];
    public string? Database { get; init; }
    public string? Schema { get; init; }
    public string? Table { get; init; }
    public string? Alias { get; init; }
    public IReadOnlyList<ParameterComparison> ParameterComparisons { get; init; } = [];
    public string? PredicateText { get; init; }
    public IReadOnlyList<string> PredicateColumns { get; init; } = [];
    public string? Index { get; init; }
    public double? AverageRowSize { get; init; }
    public double? TableCardinality { get; init; }
    public double? EstimatedRowsWithoutRowGoal { get; init; }
    public IReadOnlyList<PlanDetail> JoinDetails { get; init; } = [];
    public IReadOnlyList<PlanDetail> SortDetails { get; init; } = [];
    public IReadOnlyList<ExpressionReference> ExpressionReferences { get; init; } = [];
    public IReadOnlyList<PlanDetail> DefinedValues { get; init; } = [];
    public double? EstimatedRows { get; init; }
    public double? EstimatedRowsRead { get; init; }
    public double? EstimatedRebinds { get; init; }
    public double? EstimatedRewinds { get; init; }
    public double? EstimatedCpu { get; init; }
    public double? EstimatedIo { get; init; }
    public double? EstimatedSubtreeCost { get; init; }
    public string? EstimatedMode { get; init; }
    public bool? Parallel { get; init; }
    public required IReadOnlyList<ThreadCounters> Counters { get; init; }
    public IReadOnlyList<OutputColumn> OuterReferences { get; init; } = [];
    public IReadOnlyList<OutputColumn> OutputReferences { get; init; } = [];
    public required IReadOnlyList<string> OutputColumns { get; init; }
    public IReadOnlyList<PlanDetail> PredicateDetails { get; init; } = [];
    public IReadOnlyList<PlanDetail> WarningDetails { get; init; } = [];
    public required IReadOnlyList<string> Predicates { get; init; }
    public required IReadOnlyList<string> Warnings { get; init; }
    public Func<CancellationToken, string>? ReadLocalXml { get; init; }
    public Func<CancellationToken, string>? ReadSubtreeXml { get; init; }
    public required Func<string> ReadXml { get; init; }
}
