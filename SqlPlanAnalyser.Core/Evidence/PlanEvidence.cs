namespace SqlPlanAnalyser.Core;

public sealed record PlanEvidence(IReadOnlyList<SpillEvidence> Spills, IReadOnlyList<ConversionEvidence> Conversions)
{
    public static PlanEvidence Empty { get; } = new([], []);
}
