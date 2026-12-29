using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Visualisation;

public sealed class PlanLayout
{
    public const double NodeWidth = 212;
    public const double NodeHeight = 108;
    private readonly Dictionary<PlanOperator, PlanNode> byOperator = new();
    private readonly List<PlanNode> nodes = [];
    private readonly List<PlanLine> lines = [];

    public IReadOnlyList<PlanNode> Nodes => nodes;
    public PlanRect Bounds { get; }
    public bool Vertical { get; }

    // The parser supplies preorder, including every root. Reverse order gives each leaf
    // its own lane and lets a parent use the midpoint of its outermost children.
    public PlanLayout(IReadOnlyList<PlanOperator> operators, bool vertical = false, CancellationToken token = default,
        IReadOnlySet<PlanOperator>? collapsed = null, bool compact = false)
    {
        Vertical = vertical;
        var depth = new Dictionary<PlanOperator, int>();
        var hidden = new Dictionary<PlanOperator, int>();
        PlanOperator? folded = null;
        int leaves = 0;
        foreach (var op in operators)
        {
            token.ThrowIfCancellationRequested();
            if (folded != null && op.Parent != null && (op.Parent == folded || !depth.ContainsKey(op.Parent)))
            {
                hidden[folded]++;
                continue;
            }
            folded = op.Children.Count > 0 && collapsed?.Contains(op) == true ? op : null;
            if (folded != null) hidden[op] = 0;
            depth.Add(op, op.Parent == null ? 0 : depth[op.Parent] + 1);
            if (op.Children.Count == 0 || folded != null) leaves++;
        }

        var lanes = compact && !vertical
            ? CompactLanes.Arrange(operators.Where(depth.ContainsKey).ToArray(), hidden, token)
            : null;
        double width = 0, height = 0;
        for (int i = operators.Count - 1; i >= 0; i--)
        {
            token.ThrowIfCancellationRequested();
            var op = operators[i];
            if (!depth.TryGetValue(op, out int level)) continue;
            double x = level * (NodeWidth + (lanes == null ? 68 : 108));
            double y = level * (NodeHeight + 58);
            var leaf = op.Children.Count == 0 || hidden.ContainsKey(op);
            if (lanes != null) y = lanes[op] * (NodeHeight + 16);
            else if (leaf)
            {
                leaves--;
                if (vertical) x = leaves * (NodeWidth + 26);
                else y = leaves * (NodeHeight + 28);
            }
            else
            {
                var first = byOperator[op.Children[0]].Bounds;
                var last = byOperator[op.Children[^1]].Bounds;
                if (vertical) x = (first.X + last.X) / 2;
                else y = (first.Y + last.Y) / 2;
            }

            var rect = new PlanRect(x, y, NodeWidth, NodeHeight);
            var node = new PlanNode(op, rect, hidden.GetValueOrDefault(op));
            byOperator.Add(op, node);
            nodes.Add(node);
            width = Math.Max(width, rect.Right);
            height = Math.Max(height, rect.Bottom);
            if (!leaf) Connect(op, rect);
        }
        nodes.Reverse();
        Bounds = new(0, 0, width, height);
    }

    private void Connect(PlanOperator op, PlanRect parent)
    {
        var first = byOperator[op.Children[0]].Bounds;
        var last = byOperator[op.Children[^1]].Bounds;
        var single = op.Children.Count == 1 ? op.Children[0] : null;
        if (Vertical)
        {
            var joint = (parent.Bottom + first.Y) / 2;
            lines.Add(new(parent.CenterX, joint, parent.CenterX, parent.Bottom, true, single));
            if (first != last) lines.Add(new(first.CenterX, joint, last.CenterX, joint));
            foreach (var child in op.Children)
            {
                var input = byOperator[child].Bounds;
                lines.Add(new(input.CenterX, input.Y, input.CenterX, joint, Producer: child));
            }
        }
        else
        {
            var joint = (parent.Right + first.X) / 2;
            lines.Add(new(joint, parent.CenterY, parent.Right, parent.CenterY, true, single));
            if (first != last) lines.Add(new(joint, first.CenterY, joint, last.CenterY));
            foreach (var child in op.Children)
            {
                var input = byOperator[child].Bounds;
                lines.Add(new(input.X, input.CenterY, joint, input.CenterY, Producer: child));
            }
        }
    }

    public PlanNode? Find(PlanOperator op) => byOperator.GetValueOrDefault(op);
    public PlanNode? HitTest(double x, double y) => nodes.FirstOrDefault(n => n.Bounds.Contains(x, y));
    public IEnumerable<PlanNode> VisibleNodes(PlanRect viewport) => nodes.Where(n => n.Bounds.Intersects(viewport));
    public IEnumerable<PlanLine> VisibleLines(PlanRect viewport) => lines.Where(l => l.Bounds.Intersects(viewport));
}
