using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Tests;

public class PlanLayoutTests
{
    [Fact]
    public void CompactLayoutReusesLanesAcrossDepthsWithoutOverlappingCards()
    {
        var root = Node();
        var left = Node(root);
        var right = Node(root);
        var deep = Node(right);
        PlanOperator[] nodes = [root, left, Node(left), Node(left), right, deep, Node(deep), Node(deep)];
        var normal = new PlanLayout(nodes);
        var packed = new PlanLayout(nodes, compact: true);
        Assert.True(packed.Bounds.Height < normal.Bounds.Height);
        Assert.True(packed.Bounds.Width > normal.Bounds.Width);
        foreach (var column in packed.Nodes.GroupBy(n => n.Bounds.X))
        {
            double bottom = 0;
            foreach (var node in column)
            {
                Assert.True(node.Bounds.Y >= bottom);
                bottom = node.Bounds.Bottom;
                Assert.Same(node, packed.HitTest(node.Bounds.CenterX, node.Bounds.CenterY));
            }
        }
        var folded = new PlanLayout(nodes, collapsed: new HashSet<PlanOperator> { right }, compact: true);
        Assert.Equal(3, folded.Find(right)!.HiddenCount);
        Assert.Null(folded.Find(deep));
    }

    private static PlanOperator Node(PlanOperator? parent = null, bool warning = false)
    {
        var op = new PlanOperator
        {
            Parent = parent, NodeId = 0, Physical = "Test", Counters = [], OutputColumns = [],
            Predicates = [], Warnings = warning ? ["Spill"] : [], ReadXml = () => "<RelOp/>"
        };
        parent?.Children.Add(op);
        return op;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FoldRemovesOnlyDescendantsAndPreservesSourceTree(bool vertical)
    {
        var root = Node();
        var branch = Node(root);
        var nested = Node(branch);
        var leaf = Node(nested);
        var sibling = Node(root);
        var otherRoot = Node();
        PlanOperator[] nodes = [root, branch, nested, leaf, sibling, otherRoot];
        var folds = new SubtreeFolding();
        folds.Toggle(nested);
        folds.Toggle(branch);
        var snapshot = folds.Snapshot();
        var layout = new PlanLayout(nodes, vertical, collapsed: snapshot);
        Assert.Equal(new[] { root, branch, sibling, otherRoot }, layout.Nodes.Select(n => n.Operator));
        Assert.Equal(2, layout.Find(branch)!.HiddenCount);
        Assert.Same(nested, Assert.Single(branch.Children));
        Assert.Null(layout.Find(leaf));
        Assert.DoesNotContain(layout.VisibleLines(layout.Bounds), l => l.Producer == leaf || l.Producer == nested);
        Assert.True(folds.Reveal(leaf));
        Assert.Empty(folds.Snapshot());
        Assert.Equal(2, snapshot.Count);
        Assert.Equal(nodes.Length, new PlanLayout(nodes, vertical, collapsed: folds.Snapshot()).Nodes.Count);
    }

    [Fact]
    public void AutomaticCollapseProtectsWarningsUnknownsThresholdAndSelection()
    {
        var root = Node();
        var nodes = new List<PlanOperator> { root };
        var values = new Dictionary<PlanOperator, double> { [root] = 100 };
        for (int i = 0; i < 5; i++)
        {
            var branch = Node(root);
            var leaf = Node(branch, warning: i == 1);
            nodes.AddRange([branch, leaf]);
            values[branch] = 1;
            if (i != 2) values[leaf] = i == 3 ? 5 : 0;
        }
        var folding = new SubtreeFolding();
        folding.UpdateAutomatic(nodes, values, nodes[^1]);
        Assert.Same(nodes[1], Assert.Single(folding.Snapshot()));
        folding.Toggle(nodes[1]);
        Assert.Empty(folding.Snapshot());
        folding.Toggle(nodes[3]);
        folding.UpdateAutomatic(nodes, null, null);
        Assert.Same(nodes[3], Assert.Single(folding.Snapshot()));
        folding.Clear();
        Assert.Empty(folding.Snapshot());
    }

    [Fact]
    public void AutoCollapseChoosesOutermostEligibleBranchAndIgnoresZeroMaximum()
    {
        var root = Node();
        var child = Node(root);
        var grandchild = Node(child);
        var leaf = Node(grandchild);
        PlanOperator[] nodes = [root, child, grandchild, leaf];
        var folding = new SubtreeFolding();
        var values = nodes.ToDictionary(n => n, n => 0d);
        folding.UpdateAutomatic(nodes, values, null);
        Assert.Empty(folding.Snapshot());
        values[root] = 10;
        folding.UpdateAutomatic(nodes, values, null);
        Assert.Same(child, Assert.Single(folding.Snapshot()));
        folding.Toggle(leaf);
        Assert.False(folding.IsCollapsed(leaf));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WeightedSegmentsBelongToTheirProducerAndSharedTrunksStayNeutral(bool vertical)
    {
        var root = Node();
        var child = Node(root);
        var left = Node(child);
        var right = Node(child);
        var layout = new PlanLayout([root, child, left, right], vertical);
        var lines = layout.VisibleLines(layout.Bounds).ToArray();
        Assert.Equal(2, lines.Count(l => l.Producer == child));
        Assert.Single(lines, l => l.Producer == left);
        Assert.Single(lines, l => l.Producer == right);
        Assert.Contains(lines, l => l.Producer == null && l.Arrow);
        Assert.Null(PlanLine.RowWidth(null));
        Assert.Null(PlanLine.RowWidth(-1));
        Assert.Equal(1d, PlanLine.RowWidth(0));
        Assert.True(PlanLine.RowWidth(100) < PlanLine.RowWidth(10_000));
        Assert.Equal(9d, PlanLine.RowWidth(long.MaxValue));
    }

    [Theory]
    [InlineData(23000, 108)]
    [InlineData(212, 75000)]
    public void MinimapProjectionRoundTripsAndClampsToPlan(double width, double height)
    {
        var bounds = new PlanRect(0, 0, width, height);
        var projection = new MinimapProjection(bounds, 250, 120);
        Assert.Equal(width / 3, projection.WorldX(projection.X(width / 3)), 7);
        Assert.Equal(height / 4, projection.WorldY(projection.Y(height / 4)), 7);
        Assert.Equal(0, projection.WorldX(-1));
        Assert.Equal(height, projection.WorldY(121));
        var mapped = projection.Project(bounds);
        Assert.Equal(125, mapped.CenterX, 7);
        Assert.Equal(60, mapped.CenterY, 7);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LayoutPreservesOrderAndIdentityAcrossBranchesAndRoots(bool vertical)
    {
        var root = Node();
        var first = Node(root);
        var left = Node(first);
        var right = Node(first);
        var last = Node(root);
        var other = Node();
        var layout = new PlanLayout([root, first, left, right, last, other], vertical);
        double Lane(PlanOperator op) => vertical ? layout.Find(op)!.Bounds.CenterX : layout.Find(op)!.Bounds.CenterY;
        Assert.Equal((Lane(first) + Lane(last)) / 2, Lane(root));
        Assert.True(Lane(left) < Lane(right) && Lane(right) < Lane(last) && Lane(last) < Lane(other));
        foreach (var node in layout.Nodes)
        {
            var b = node.Bounds;
            Assert.Same(node, layout.HitTest(b.CenterX, b.CenterY));
            Assert.True(layout.Bounds.Contains(b.Right, b.Bottom));
            Assert.Same(node, Assert.Single(layout.VisibleNodes(b)));
        }
        Assert.Null(layout.HitTest(-1, -1));
        var arrows = layout.VisibleLines(layout.Bounds).Where(l => l.Arrow).ToArray();
        Assert.Equal(2, arrows.Length);
        Assert.All(arrows, l => Assert.True(vertical ? l.Y2 < l.Y1 : l.X2 < l.X1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConnectorIsVisibleWhenBothNodesAreOutsideViewport(bool vertical)
    {
        var root = Node();
        var layout = new PlanLayout([root, Node(root)], vertical);
        var viewport = new PlanRect(layout.Bounds.CenterX - 1, layout.Bounds.CenterY - 1, 2, 2);
        Assert.Empty(layout.VisibleNodes(viewport));
        Assert.NotEmpty(layout.VisibleLines(viewport));
        Assert.Empty(layout.VisibleLines(new(-50, -50, 40, 40)));
    }

    [Fact]
    public void TenThousandDeepChainCullsToOneVisibleOperator()
    {
        var nodes = new List<PlanOperator> { Node() };
        while (nodes.Count < 10_000) nodes.Add(Node(nodes[^1]));
        var layout = new PlanLayout(nodes);
        var target = layout.Find(nodes[9000])!;
        Assert.Same(target, Assert.Single(layout.VisibleNodes(target.Bounds)));
        Assert.True(layout.VisibleLines(target.Bounds).Count() <= 2);
        Assert.Equal(nodes.Count, layout.VisibleNodes(layout.Bounds).Count());
        Assert.Throws<OperationCanceledException>(() => new PlanLayout(nodes, token: new CancellationToken(true)));
    }

    [Fact]
    public void FitPanAndZoomKeepWorldAndHitTestingAligned()
    {
        var root = Node();
        var input = Node(root);
        var layout = new PlanLayout([root, input]);
        var camera = new PlanViewport();
        camera.Fit(layout.Bounds, 350, 200);
        var view = camera.VisibleArea(350, 200);
        Assert.True(view.Contains(0, 0));
        Assert.True(view.Contains(layout.Bounds.Right, layout.Bounds.Bottom));
        camera.Pan(14, -30);
        Assert.Equal(view.X - 14 / camera.Scale, camera.WorldX(0), 8);
        Assert.Equal(view.Y + 30 / camera.Scale, camera.WorldY(0), 8);
        var x = camera.WorldX(85);
        var y = camera.WorldY(67);
        camera.ZoomAt(85, 67, 1.5);
        Assert.Equal(x, camera.WorldX(85), 8);
        Assert.Equal(y, camera.WorldY(67), 8);
        camera.Center(layout.Find(input)!.Bounds, 350, 200);
        Assert.Same(input, layout.HitTest(camera.WorldX(175), camera.WorldY(100))!.Operator);
    }

    [Fact]
    public void EmptyLayoutHasNoDrawables()
    {
        var layout = new PlanLayout([]);
        var camera = new PlanViewport();
        camera.Fit(layout.Bounds, 600, 300);
        Assert.Equal(1, camera.Scale);
        Assert.Empty(layout.VisibleNodes(layout.Bounds));
        Assert.Empty(layout.VisibleLines(layout.Bounds));
    }
}
