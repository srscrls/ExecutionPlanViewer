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
    public object Metric { get; }
    internal IComparable? Value { get; }
    public double? NumericValue => Value == null ? null : Convert.ToDouble(Value);
    public double? RelativeValue { get; internal set; }
    public int? Position { get; internal set; }
}
