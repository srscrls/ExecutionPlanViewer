using SqlPlanAnalyser.Analysis;

namespace SqlPlanAnalyser.Wpf;

public sealed record TimingRow(string Scope, Metric<long> Cpu, Metric<long> Elapsed)
{
    public string CpuText => Format(Cpu);
    public string ElapsedText => Format(Elapsed);
    public string CpuSource => Cpu.UnavailableReason ?? Cpu.Provenance;
    public string ElapsedSource => Elapsed.UnavailableReason ?? Elapsed.Provenance;

    private static string Format(Metric<long> metric)
    {
        var code = metric.Reliability switch
        {
            MetricReliability.DirectlyReported => "R",
            MetricReliability.Derived => "D",
            MetricReliability.Estimated => "E",
            _ => ""
        };
        return metric.Value == null ? "—" :
            $"{(metric.IsLowerBound ? "≥ " : metric.IsUpperBound ? "≤ " : "")}{DurationConverter.Format(metric.Value)} {code}";
    }

    public static TimingRow[] For(OperatorTiming timing) =>
    [
        new("Reported", timing.Cpu.ReportedMs, timing.Elapsed.ReportedMs),
        new("Self", timing.Cpu.SelfMs, timing.Elapsed.SelfMs),
        new("Subtree", timing.Cpu.SubtreeMs, timing.Elapsed.SubtreeMs)
    ];
}
