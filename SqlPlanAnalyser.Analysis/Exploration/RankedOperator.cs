namespace SqlPlanAnalyser.Analysis;

public sealed class RankedOperator
{
    internal RankedOperator(OperatorAnalysis row, object metric, IComparable? value)
    {
        Row = row;
        Metric = metric;
        Value = value;
    }

    public OperatorAnalysis Row { get; }
    public Metric<long>? Cpu { get; init; }
    public Metric<long>? Elapsed { get; init; }
    // Keep display fallbacks separate from the selected scope used for ranking and colour.
    public bool ShowCpuPlaceholder => Row.MissingCpuTime && DisplayCpu?.Value == null;
    public bool ShowElapsedPlaceholder => Row.MissingElapsedTime && DisplayElapsed?.Value == null;
    public bool RawCpu => Cpu?.Value == null && Row.Timing.Cpu.ReportedMs.Value >= 0;
    public bool RawElapsed => Elapsed?.Value == null && Row.Timing.Elapsed.ReportedMs.Value >= 0;
    public Metric<long>? DisplayCpu => RawCpu ? Row.Timing.Cpu.ReportedMs : Cpu;
    public Metric<long>? DisplayElapsed => RawElapsed ? Row.Timing.Elapsed.ReportedMs : Elapsed;
    public string CpuLabel => RawCpu ? "Raw CPU" : "CPU";
    public string ElapsedLabel => RawElapsed ? "Raw elapsed" : "Elapsed";
    public bool RanksByRows => ReferenceEquals(Metric, Row.Resources.Rows);
    public bool ShowTimes => Row.HasRuntime && !RanksByRows;
    public object Metric { get; }
    internal IComparable? Value { get; }
    public double? NumericValue => Value == null ? null : Convert.ToDouble(Value);
    public double? RelativeValue { get; internal set; }
    public int? Position { get; internal set; }
}
