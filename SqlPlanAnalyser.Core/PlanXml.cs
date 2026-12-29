namespace SqlPlanAnalyser.Core;

public sealed record PlanXml(string Text, IReadOnlyDictionary<PlanStatement, int> StatementLines,
    IReadOnlyDictionary<PlanOperator, int> OperatorLines);
