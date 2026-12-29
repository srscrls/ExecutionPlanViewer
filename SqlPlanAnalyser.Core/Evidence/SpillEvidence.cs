namespace SqlPlanAnalyser.Core;

public sealed record SpillEvidence(string Element, long? Level, long? SpilledThreads,
    long? WritesToTempDb, long? ReadsFromTempDb);
