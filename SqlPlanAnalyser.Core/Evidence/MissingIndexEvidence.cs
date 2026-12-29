namespace SqlPlanAnalyser.Core;

public sealed record MissingIndexEvidence(string Table, double ImpactPercent, IReadOnlyList<string> ColumnGroups);
