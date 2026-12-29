using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Wpf;

public sealed class PlanMinimap : FrameworkElement
{
    private readonly DrawingGroup map = new();
    private PlanLayout? layout;
    private MinimapProjection? projection;
    private PlanRect viewport;
    private PlanOperator? selected;
    private Vector grabOffset;

    public event Action<double, double>? Navigate;

    public PlanMinimap()
    {
        ClipToBounds = true;
        Cursor = Cursors.Hand;
        ToolTip = "Click to navigate or drag the blue viewport. Click a fitted overview to zoom in.";
    }

    public void SetLayout(PlanLayout? value)
    {
        layout = value;
        Rebuild();
    }

    public void ShowViewport(PlanRect value)
    {
        viewport = value;
        InvalidateVisual();
    }

    public void Select(PlanOperator? value)
    {
        selected = value;
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Rebuild();
    }

    // Cache the plan once per layout or resize. Dragging only changes the overlay.
    private void Rebuild()
    {
        InvalidateVisual();
        projection = null;
        using var dc = map.Open();
        if (layout == null || layout.Nodes.Count == 0) return;
        var p = projection = new MinimapProjection(layout.Bounds, ActualWidth, ActualHeight);
        var pen = new Pen(Brushes.LightSlateGray, .8);
        foreach (var line in layout.VisibleLines(layout.Bounds))
        {
            var a = new Point(p.X(line.X1), p.Y(line.Y1));
            var b = new Point(p.X(line.X2), p.Y(line.Y2));
            if ((b - a).Length > 1) dc.DrawLine(pen, a, b);
        }

        var occupied = new HashSet<(int, int)>();
        foreach (var node in layout.Nodes)
        {
            var b = p.Project(node.Bounds);
            if (!occupied.Add(((int)b.CenterX, (int)b.CenterY))) continue;
            var w = Math.Max(2, b.Width);
            var h = Math.Max(2, b.Height);
            dc.DrawRectangle(node.HiddenCount > 0 ? Brushes.DarkOrange : Brushes.SlateGray, null,
                new Rect(b.CenterX - w / 2, b.CenterY - h / 2, w, h));
        }
    }

    private Rect WindowRect()
    {
        var b = projection!.Project(viewport);
        var w = Math.Clamp(b.Width, 4, Math.Max(4, ActualWidth - 4));
        var h = Math.Clamp(b.Height, 4, Math.Max(4, ActualHeight - 4));
        return new Rect(Math.Clamp(b.CenterX - w / 2, 2, Math.Max(2, ActualWidth - w - 2)),
            Math.Clamp(b.CenterY - h / 2, 2, Math.Max(2, ActualHeight - h - 2)), w, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        if (projection == null) return;
        dc.DrawDrawing(map);
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 40, 90, 220)), new Pen(Brushes.RoyalBlue, 1.6), WindowRect());
        if (selected != null && layout?.Find(selected) is { } node)
        {
            var center = new Point(projection.X(node.Bounds.CenterX), projection.Y(node.Bounds.CenterY));
            dc.DrawEllipse(Brushes.DarkBlue, new Pen(Brushes.White, 1), center, 3.5, 3.5);
        }
    }

    public void NavigateAt(Point point)
    {
        if (projection == null) return;
        Navigate?.Invoke(projection.WorldX(point.X), projection.WorldY(point.Y));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (projection == null || layout == null) return;
        var point = e.GetPosition(this);
        var canDrag = viewport.Width < layout.Bounds.Width || viewport.Height < layout.Bounds.Height;
        grabOffset = canDrag && WindowRect().Contains(point)
            ? point - new Point(projection.X(viewport.CenterX), projection.Y(viewport.CenterY)) : default;
        CaptureMouse();
        NavigateAt(point - grabOffset);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured) NavigateAt(e.GetPosition(this) - grabOffset);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
    }
}
