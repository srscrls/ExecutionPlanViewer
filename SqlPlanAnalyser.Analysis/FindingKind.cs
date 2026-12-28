namespace SqlPlanAnalyser.Analysis;

public enum FindingKind
{
    CardinalityError,
    ExcessiveRowsRead,
    Spill,
    ImplicitConversion,
    WorkerSkew
}
