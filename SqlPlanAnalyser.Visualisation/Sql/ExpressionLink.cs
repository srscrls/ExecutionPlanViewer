using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Visualisation;

public sealed record ExpressionLink(PlanOperator Operator, string Role)
{
    public string Label => $"{Role}  ·  #{Operator.NodeId} {Operator.Physical}";
}
