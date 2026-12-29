namespace SqlPlanAnalyser.Core;

public sealed record ThreadCounters(int? Thread, long? Rows, long? RowsRead, long? Executions,
    long? CpuMs, long? ElapsedMs, long? LogicalReads, long? PhysicalReads, string? ExecutionMode,
    IReadOnlyDictionary<string, string> Attributes)
{
    public long? EndOfScans { get; init; }
    public long? ReadAheads { get; init; }
}
