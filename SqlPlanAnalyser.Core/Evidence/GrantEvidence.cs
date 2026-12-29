namespace SqlPlanAnalyser.Core;

public sealed record GrantEvidence(long? RequestedKb, long? GrantedKb, long? UsedKb, bool ExcessiveWarning);
