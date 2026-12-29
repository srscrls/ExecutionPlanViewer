using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Visualisation;

public sealed class SubtreeFolding
{
    private readonly HashSet<PlanOperator> manual = [];
    private readonly HashSet<PlanOperator> automatic = [];

    public bool IsCollapsed(PlanOperator op) => manual.Contains(op) || automatic.Contains(op);
    public HashSet<PlanOperator> Snapshot() => [..manual, ..automatic];

    public void Toggle(PlanOperator op)
    {
        if (op.Children.Count == 0) return;
        if (!manual.Remove(op) && !automatic.Remove(op)) manual.Add(op);
    }

    public bool Reveal(PlanOperator op)
    {
        if (manual.Count == 0 && automatic.Count == 0) return false;
        bool changed = false;
        for (var ancestor = op.Parent; ancestor != null; ancestor = ancestor.Parent)
        {
            changed |= manual.Remove(ancestor);
            changed |= automatic.Remove(ancestor);
        }
        return changed;
    }

    public void Clear()
    {
        manual.Clear();
        automatic.Clear();
    }

    public void UpdateAutomatic(IReadOnlyList<PlanOperator> operators,
        IReadOnlyDictionary<PlanOperator, double>? values, PlanOperator? selected)
    {
        automatic.Clear();
        if (values == null || values.Count == 0) return;
        var maximum = values.Values.Max();
        if (!double.IsFinite(maximum) || maximum <= 0) return;

        // A missing metric, warning or important node protects its entire path.
        var protectedNodes = new HashSet<PlanOperator>();
        for (var i = operators.Count - 1; i >= 0; i--)
        {
            var op = operators[i];
            if (op == selected || op.Warnings.Count != 0 || !values.TryGetValue(op, out double value) ||
                !double.IsFinite(value) || value < 0 || value >= maximum * .05)
                protectedNodes.Add(op);
            if (protectedNodes.Contains(op) && op.Parent != null) protectedNodes.Add(op.Parent);
        }

        // Fold only the outer edge of each quiet branch so expanding it reveals the whole branch.
        foreach (var op in operators)
            if (op.Children.Count > 0 && op.Parent != null && protectedNodes.Contains(op.Parent) &&
                !protectedNodes.Contains(op) && !manual.Contains(op))
                automatic.Add(op);
    }
}
