using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Tests;

public class PlanLayoutTests
{
    private static PlanOperator Node(PlanOperator? parent = null)
    {
        var op = new PlanOperator
        {
            Parent = parent, NodeId = 0, Physical = "Test", Counters = [], OutputColumns = [],
            Predicates = [], Warnings = [], ReadXml = () => "<RelOp/>"
        };
        parent?.Children.Add(op);
        return op;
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
