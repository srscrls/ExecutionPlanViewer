using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Visualisation;

public sealed record PlanNode(PlanOperator Operator, PlanRect Bounds);
