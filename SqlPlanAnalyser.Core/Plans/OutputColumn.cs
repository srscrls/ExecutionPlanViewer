namespace SqlPlanAnalyser.Core;

public sealed record OutputColumn(string Name, string? Table, string? Alias, string? Schema, string? Database);
