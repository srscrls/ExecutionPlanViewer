namespace SqlPlanAnalyser.Core;

public sealed record ConversionEvidence(string Expression, string? ConvertIssue, bool InPredicate, bool PlanWarning);
