namespace SqlPlanAnalyser.Core;

public sealed record QueryStatistics(int? DegreeOfParallelism, long? CpuMs, long? ElapsedMs,
    IReadOnlyDictionary<string, string>? MemoryGrant, bool? ExclusiveProfileTimeActive);
