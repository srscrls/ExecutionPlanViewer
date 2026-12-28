namespace SqlPlanAnalyser.Visualisation;

public sealed class MinimapProjection
{
    private readonly PlanRect bounds;
    private readonly double scale;
    private readonly double left;
    private readonly double top;

    public MinimapProjection(PlanRect bounds, double width, double height)
    {
        this.bounds = bounds;
        scale = Math.Min(Math.Max(1, width - 12) / Math.Max(1, bounds.Width),
            Math.Max(1, height - 12) / Math.Max(1, bounds.Height));
        left = width / 2 - bounds.CenterX * scale;
        top = height / 2 - bounds.CenterY * scale;
    }

    public double X(double world) => left + world * scale;
    public double Y(double world) => top + world * scale;
    public double WorldX(double x) => Math.Clamp((x - left) / scale, bounds.X, bounds.Right);
    public double WorldY(double y) => Math.Clamp((y - top) / scale, bounds.Y, bounds.Bottom);

    public PlanRect Project(PlanRect rect) => new(X(rect.X), Y(rect.Y), rect.Width * scale, rect.Height * scale);
}
