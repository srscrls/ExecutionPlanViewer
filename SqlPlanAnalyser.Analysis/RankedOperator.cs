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
    public object Metric { get; }
    internal IComparable? Value { get; }
    public int? Position { get; internal set; }
}
