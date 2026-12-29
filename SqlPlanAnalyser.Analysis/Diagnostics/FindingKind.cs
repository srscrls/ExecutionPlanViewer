namespace SqlPlanAnalyser.Analysis;

public enum FindingKind
{
    CardinalityError,
    ExcessiveRowsRead,
    Spill,
    ImplicitConversion,
    WorkerSkew,
    KeyLookup,
    RepeatedLoops,
    Spool,
    ExcessiveGrant,
    PossibleGrantShortfall,
    ResidualPredicate,
    MissingIndex
}
