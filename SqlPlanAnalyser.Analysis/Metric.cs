namespace SqlPlanAnalyser.Analysis;

public sealed record Metric<T> where T : struct
{
    public bool IsUpperBound { get; init; }
    public bool IsLowerBound { get; init; }
    public T? Value { get; }
    public MetricReliability Reliability { get; }
    public string Provenance { get; }
    public string? UnavailableReason { get; }

    private Metric(T? value, MetricReliability reliability, string provenance, string? reason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provenance);
        Value = value;
        Reliability = reliability;
        Provenance = provenance;
        UnavailableReason = reason;
    }

    public static Metric<T> Reported(T value, string source) =>
        new(value, MetricReliability.DirectlyReported, source);

    public static Metric<T> Derived(T value, string formula) =>
        new(value, MetricReliability.Derived, formula);

    public static Metric<T> Estimated(T value, string assumption) =>
        new(value, MetricReliability.Estimated, assumption);

    public static Metric<T> Unavailable(string source, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new(null, MetricReliability.Unavailable, source, reason);
    }
}
