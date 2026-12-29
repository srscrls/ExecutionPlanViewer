namespace SqlPlanAnalyser.Visualisation;

public readonly record struct PlanRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + Width / 2;
    public double CenterY => Y + Height / 2;

    public bool Contains(double x, double y) => x >= X && x <= Right && y >= Y && y <= Bottom;
    public bool Intersects(PlanRect other) =>
        X <= other.Right && Right >= other.X && Y <= other.Bottom && Bottom >= other.Y;
}
