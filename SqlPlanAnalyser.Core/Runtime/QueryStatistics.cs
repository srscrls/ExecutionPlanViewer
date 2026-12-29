namespace SqlPlanAnalyser.Core;

public sealed record QueryStatistics(int? DegreeOfParallelism, long? CpuMs, long? ElapsedMs,
    IReadOnlyDictionary<string, string>? MemoryGrant, bool? ExclusiveProfileTimeActive)
{
    public bool InvalidProfileFlag { get; init; }
    public long? CompileCpuMs { get; init; }
    public long? CompileElapsedMs { get; init; }
    public long? UdfCpuMs { get; init; }
    public long? UdfElapsedMs { get; init; }
    public IReadOnlyList<PlanWait> Waits { get; init; } = [];
    public GrantEvidence? Grant { get; init; }
    public IReadOnlyList<MissingIndexEvidence> MissingIndexes { get; init; } = [];
    public PlanEvidence Evidence { get; init; } = PlanEvidence.Empty;
}
