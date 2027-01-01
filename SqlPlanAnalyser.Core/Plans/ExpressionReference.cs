namespace SqlPlanAnalyser.Core;

public sealed record ExpressionReference(string Column, string Role, int? DefinitionIndex);
