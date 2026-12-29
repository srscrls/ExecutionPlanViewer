using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Visualisation;

// Pack siblings only as far apart as their shared columns require.
// Store the deepest column first so a unary parent costs a single append.
internal sealed class CompactLanes
{
    private readonly List<(double Top, double Bottom)> columns = [];
    private double offset;

    public static Dictionary<PlanOperator, double> Arrange(IEnumerable<PlanOperator> visible,
        IReadOnlyDictionary<PlanOperator, int> folded, CancellationToken token)
    {
        var positions = new Dictionary<PlanOperator, double>();
        var shifts = new Dictionary<PlanOperator, double>();
        var profiles = new Dictionary<PlanOperator, CompactLanes>();

        CompactLanes Pack(IEnumerable<PlanOperator> siblings)
        {
            CompactLanes? packed = null;
            foreach (var child in siblings)
            {
                token.ThrowIfCancellationRequested();
                var next = profiles[child];
                profiles.Remove(child);
                double shift = 0;
                if (packed != null) packed = packed.Merge(next, out shift);
                else packed = next;
                shifts.Add(child, shift);
            }
            return packed ?? new();
        }

        foreach (var op in visible.Reverse())
        {
            token.ThrowIfCancellationRequested();
            bool leaf = folded.ContainsKey(op) || op.Children.Count == 0;
            var profile = leaf ? new CompactLanes() : Pack(op.Children);
            double centre = leaf ? 0 :
                (positions[op.Children[0]] + positions[op.Children[^1]] + shifts[op.Children[^1]]) / 2;
            positions.Add(op, centre);
            double local = centre - profile.offset;
            profile.columns.Add((local, local));
            profiles.Add(op, profile);
        }
        Pack(visible.Where(op => op.Parent == null));
        foreach (var op in visible)
        {
            if (op.Parent != null) shifts[op] += shifts[op.Parent];
            positions[op] += shifts[op];
        }
        return positions;
    }

    private CompactLanes Merge(CompactLanes next, out double shift)
    {
        int shared = Math.Min(columns.Count, next.columns.Count);
        shift = 0;
        for (int i = 1; i <= shared; i++)
            shift = Math.Max(shift, columns[^i].Bottom + offset + 1 - (next.columns[^i].Top + next.offset));

        next.offset += shift;
        var result = columns.Count >= next.columns.Count ? this : next;
        for (int i = 1; i <= shared; i++)
            result.columns[^i] = (columns[^i].Top + offset - result.offset,
                next.columns[^i].Bottom + next.offset - result.offset);
        return result;
    }
}
