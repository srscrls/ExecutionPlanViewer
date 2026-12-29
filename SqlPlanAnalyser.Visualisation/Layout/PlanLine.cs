using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Visualisation;

// Lines ending at the consuming operator carry the data-flow arrow.
public readonly record struct PlanLine(double X1, double Y1, double X2, double Y2, bool Arrow = false,
    PlanOperator? Producer = null)
{
    public static double? RowWidth(long? rows) => rows is >= 0 ? 1 + Math.Min(8, Math.Log10(1d + rows.Value)) : null;
    public PlanRect Bounds => new(Math.Min(X1, X2), Math.Min(Y1, Y2), Math.Abs(X1 - X2), Math.Abs(Y1 - Y2));
}
