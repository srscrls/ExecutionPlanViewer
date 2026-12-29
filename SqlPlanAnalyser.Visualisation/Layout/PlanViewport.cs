namespace SqlPlanAnalyser.Visualisation;

public sealed class PlanViewport
{
    public double Scale { get; private set; } = 1;
    public double OffsetX { get; private set; }
    public double OffsetY { get; private set; }

    public double WorldX(double screenX) => (screenX - OffsetX) / Scale;
    public double WorldY(double screenY) => (screenY - OffsetY) / Scale;

    public PlanRect VisibleArea(double width, double height, double margin = 0) =>
        new(WorldX(-margin), WorldY(-margin), (width + 2 * margin) / Scale, (height + 2 * margin) / Scale);

    public void Pan(double dx, double dy)
    {
        OffsetX += dx;
        OffsetY += dy;
    }

    public void ZoomAt(double x, double y, double factor)
    {
        var target = Math.Clamp(Scale * factor, 1e-10, 4);
        OffsetX = x - WorldX(x) * target;
        OffsetY = y - WorldY(y) * target;
        Scale = target;
    }

    public void Fit(PlanRect graph, double width, double height)
    {
        if (graph.Width <= 0 || graph.Height <= 0 || width <= 0 || height <= 0) return;
        Scale = Math.Min(1, Math.Min(Math.Max(1, width - 32) / graph.Width, Math.Max(1, height - 32) / graph.Height));
        Center(graph, width, height);
    }

    public void Center(PlanRect rect, double width, double height)
    {
        OffsetX = width / 2 - rect.CenterX * Scale;
        OffsetY = height / 2 - rect.CenterY * Scale;
    }
}
