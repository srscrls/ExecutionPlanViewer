using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Wpf;

public sealed class PlanGraph : FrameworkElement
{
    private readonly DrawingVisual layer = new();
    private readonly PlanViewport camera = new();
    private readonly Dictionary<PlanOperator, RankedOperator> matches = [];
    private readonly Dictionary<PlanOperator, Pen> weights = [];
    private readonly Dictionary<(int X, int Y), PlanNode> overview = [];
    private const double OverviewScale = .03;
    private const int CellSize = 3;
    private PlanLayout? graph;
    private PlanOperator? selected;
    private string metricName = "";
    private string scopeLabel = "";
    private bool fitted = true;
    private Point pressed, last;
    private bool dragging;
    private bool doubleClick;
    private bool lastClickFolded;

    public event Action<PlanOperator>? NodeClicked;
    public event Action<PlanOperator>? SqlRequested;
    public event Action<PlanOperator>? FoldRequested;
    public event Action<PlanRect>? ViewportChanged;
    public event Action<double>? ZoomChanged;
    public bool WeightRows { get; set; }

    private static readonly Brush Ink = Paint(25, 49, 71);
    private static readonly Brush Muted = Paint(78, 101, 120);
    private static readonly Brush BackgroundBrush = Paint(246, 249, 252);
    private static readonly Brush Unknown = Paint(203, 213, 224);
    private static readonly Typeface Regular = new("Segoe UI");
    private static readonly Typeface Bold = new("Segoe UI Semibold");

    private static Brush Paint(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public PlanGraph()
    {
        ClipToBounds = true;
        Focusable = true;
        Cursor = Cursors.Hand;
        ToolTip = "Execution plan";
        AddVisualChild(layer);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => index == 0 ? layer : throw new ArgumentOutOfRangeException(nameof(index));

    public void SetLayout(PlanLayout? layout)
    {
        var reveal = graph != null && selected != null && graph.Find(selected) == null;
        var preserve = !fitted && graph?.Vertical == layout?.Vertical && selected != null;
        graph = layout;
        if (reveal && layout?.Find(selected!) != null)
        {
            FocusSelection();
            return;
        }
        if (preserve && layout?.Find(selected!) is { } target)
        {
            camera.Center(target.Bounds, ActualWidth, ActualHeight);
            UpdateView();
            return;
        }
        Fit();
    }

    private Dictionary<PlanOperator, DiagnosticFinding[]> findings = [];

    public void SetFindings(IEnumerable<DiagnosticFinding> results)
    {
        findings = results.Where(f => f.Context.Row != null).GroupBy(f => f.Context.Row!.Operator)
            .ToDictionary(group => group.Key, group => group.ToArray());
        InvalidateVisual();
    }

    public void SetWeights(IEnumerable<OperatorAnalysis> rows)
    {
        weights.Clear();
        var pens = new Dictionary<double, Pen>();
        foreach (var row in rows)
        {
            // Reuse quarter-pixel widths, even across thousands of distinct row counts.
            var width = Math.Round((PlanLine.RowWidth(row.Resources.Rows.Value) ?? 0) * 4) / 4;
            if (!pens.TryGetValue(width, out var pen))
            {
                pen = new Pen(Muted, Math.Max(1, width));
                if (width == 0) pen.DashStyle = DashStyles.Dash;
                pen.Freeze();
                pens.Add(width, pen);
            }
            weights.Add(row.Operator, pen);
        }
        InvalidateVisual();
    }

    public void SetMetrics(IEnumerable<RankedOperator> ranking, string name)
    {
        matches.Clear();
        metricName = name;
        scopeLabel = name[(name.LastIndexOf('·') + 1)..].Trim();
        foreach (var entry in ranking) matches.Add(entry.Row.Operator, entry);
        InvalidateVisual();
    }

    private static string Time(Metric<long>? metric)
    {
        return $"{(metric?.IsLowerBound == true ? "≥ " : metric?.IsUpperBound == true ? "≤ " : "")}{DurationConverter.Format(metric?.Value)}";
    }

    public void Select(PlanOperator? op)
    {
        var firstSelection = selected == null;
        selected = op;
        if (op != null && graph?.Find(op) is { } node && ActualWidth > 0)
        {
            var view = camera.VisibleArea(ActualWidth, ActualHeight);
            var b = node.Bounds;
            if (!view.Contains(b.X, b.Y) || !view.Contains(b.Right, b.Bottom) || (!firstSelection && camera.Scale < .45))
                FocusSelection();
        }
        InvalidateVisual();
    }

    public void FocusSelection()
    {
        if (selected == null || graph?.Find(selected) is not { } node) return;
        fitted = false;
        camera.ZoomAt(0, 0, 1 / camera.Scale);
        camera.Center(node.Bounds, ActualWidth, ActualHeight);
        UpdateView();
    }

    public void Fit()
    {
        fitted = true;
        if (graph != null) camera.Fit(graph.Bounds, ActualWidth, ActualHeight);
        UpdateView();
    }

    private void UpdateView()
    {
        ZoomChanged?.Invoke(camera.Scale);
        ViewportChanged?.Invoke(camera.VisibleArea(ActualWidth, ActualHeight));
        InvalidateVisual();
    }

    public void NavigateTo(double x, double y)
    {
        if (graph == null) return;
        if (fitted && camera.Scale < 1) camera.ZoomAt(0, 0, 1 / camera.Scale);
        fitted = false;
        camera.Center(new PlanRect(x, y, 0, 0), ActualWidth, ActualHeight);
        UpdateView();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (fitted) Fit();
        else UpdateView();
    }

    public void Zoom(double factor) => Zoom(new Point(ActualWidth / 2, ActualHeight / 2), factor);

    private void Zoom(Point anchor, double factor)
    {
        fitted = false;
        camera.ZoomAt(anchor.X, anchor.Y, factor);
        UpdateView();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Zoom(e.GetPosition(this), Math.Pow(1.2, e.Delta / 120d));
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        pressed = last = e.GetPosition(this);
        doubleClick = e.ClickCount == 2;
        dragging = false;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured) return;
        var point = e.GetPosition(this);
        if (!dragging && (point - pressed).Length < SystemParameters.MinimumHorizontalDragDistance) return;
        dragging = true;
        fitted = false;
        Cursor = Cursors.SizeAll;
        camera.Pan(point.X - last.X, point.Y - last.Y);
        last = point;
        UpdateView();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        Cursor = Cursors.Hand;
        base.OnLostMouseCapture(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        if (!dragging) SelectAt(e.GetPosition(this), doubleClick);
        e.Handled = true;
    }

    private PlanNode? NodeAt(Point point)
    {
        if (camera.Scale < OverviewScale && overview.TryGetValue(Cell(point.X, point.Y), out var node))
            return node;
        return graph?.HitTest(camera.WorldX(point.X), camera.WorldY(point.Y));
    }

    private const double CardScale = .4;

    private static Rect FoldButton(PlanNode node) =>
        new(node.Bounds.Right - 29, node.Bounds.Y + 4, 24, 24);

    private bool OverFoldButton(PlanNode node, Point point) =>
        camera.Scale >= CardScale && node.Operator.Children.Count > 0 &&
        FoldButton(node).Contains(camera.WorldX(point.X), camera.WorldY(point.Y));

    public void SelectAt(Point point, bool doubleClick = false)
    {
        // Folding can move a different card under the second click.
        if (doubleClick && lastClickFolded) return;
        lastClickFolded = false;
        if (NodeAt(point) is not { } node) return;
        if (OverFoldButton(node, point))
        {
            lastClickFolded = true;
            if (!doubleClick) FoldRequested?.Invoke(node.Operator);
        }
        else if (doubleClick) SqlRequested?.Invoke(node.Operator);
        else NodeClicked?.Invoke(node.Operator);
    }

    protected override void OnToolTipOpening(ToolTipEventArgs e)
    {
        if (IsMouseCaptured || NodeAt(Mouse.GetPosition(this)) is not { } node)
        {
            e.Handled = true;
            return;
        }
        if (OverFoldButton(node, Mouse.GetPosition(this)))
        {
            ToolTip = node.HiddenCount > 0 ? $"Expand {node.HiddenCount} hidden operators" : "Collapse inputs";
            base.OnToolTipOpening(e);
            return;
        }
        var op = node.Operator;
        var rank = matches.GetValueOrDefault(op);
        var identity = $"#{op.NodeId}  {op.Physical}  {op.Table}";
        if (!string.IsNullOrEmpty(op.Index)) identity += $"\nIndex: {op.Index}";
        ToolTip = $"{identity}\n{metricName}";
        if (rank is { RanksByRows: true })
        {
            var rows = rank.Row.Resources.Rows;
            ToolTip += $"   {rows.Value?.ToString("N0") ?? "—"} ({rows.Reliability})\n{rows.UnavailableReason ?? rows.Provenance}";
        }
        else if (rank is { Row.HasRuntime: false })
        {
            var cost = rank.Row.EstimatedCost;
            ToolTip = $"{identity}\nEstimated subtree cost   {cost.Value?.ToString("G6") ?? "—"}\n{cost.UnavailableReason ?? cost.Provenance}";
        }
        else if (rank is { Cpu: { } cpu, Elapsed: { } elapsed })
        {
            if (rank.ShowCpuPlaceholder || rank.ShowElapsedPlaceholder)
                ToolTip += "\n0 ms* means no recorded time. Excluded from ranking.";
            if (rank.RawCpu || rank.RawElapsed)
                ToolTip += "\nRaw values may include inputs. They do not affect this ranking.";
            ToolTip += $"\nCPU   {Time(cpu)} ({cpu.Reliability}) · {cpu.UnavailableReason ?? cpu.Provenance}";
            ToolTip += $"\nElapsed   {Time(elapsed)} ({elapsed.Reliability}) · {elapsed.UnavailableReason ?? elapsed.Provenance}";
        }
        else ToolTip += "\nClick to clear filters and select this operator.";
        if (findings.TryGetValue(op, out var alerts))
            ToolTip += "\n" + string.Join("\n", alerts.Select(f => $"{f.Priority} · {f.Title}"));
        ToolTip += "\nDouble-click to open the SQL statement.";
        base.OnToolTipOpening(e);
    }

    protected override void OnRender(DrawingContext background)
    {
        background.DrawRectangle(BackgroundBrush, null, new Rect(RenderSize));
        using var dc = layer.RenderOpen();
        overview.Clear();
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (graph == null || graph.Nodes.Count == 0)
        {
            Label(dc, graph == null ? "Select a statement to view its plan" : "No operators in this statement",
                18, 16, 14, Muted, false, dpi, Math.Max(1, ActualWidth - 36));
            return;
        }

        var scale = camera.Scale;
        var view = camera.VisibleArea(ActualWidth, ActualHeight, 12);
        if (scale < OverviewScale)
        {
            DrawOverview(dc, graph, view);
            return;
        }
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, camera.OffsetX, camera.OffsetY));
        var link = new Pen(Muted, Math.Max(1.6, .7 / scale));
        foreach (var line in graph.VisibleLines(view))
        {
            var end = new Point(line.X2, line.Y2);
            var stroke = WeightRows && line.Producer != null && weights.TryGetValue(line.Producer, out var weight)
                ? weight : link;
            dc.DrawLine(stroke, new Point(line.X1, line.Y1), end);
            if (!line.Arrow || scale < .22) continue;
            dc.DrawLine(link, end, end + (graph.Vertical ? new Vector(5, 8) : new Vector(8, 5)));
            dc.DrawLine(link, end, end + (graph.Vertical ? new Vector(-5, 8) : new Vector(8, -5)));
        }

        var outline = new Pen(Unknown, 1.3);
        var highlight = new Pen(Brushes.RoyalBlue, Math.Max(3, 2.5 / scale));
        foreach (var node in graph.VisibleNodes(view))
        {
            var b = node.Bounds;
            var rect = new Rect(b.X, b.Y, b.Width, b.Height);
            var rank = matches.GetValueOrDefault(node.Operator);
            var heat = RankHeatConverter.Colour(rank?.RelativeValue);
            if (rank == null) dc.PushOpacity(.32);
            var alerts = findings.GetValueOrDefault(node.Operator);
            bool showFold = scale >= CardScale && node.Operator.Children.Count > 0;
            var pen = node.Operator == selected ? highlight : outline;
            if (node.HiddenCount > 0)
                dc.DrawRoundedRectangle(Muted, null, new Rect(b.X + 6, b.Y + 6, b.Width, b.Height), 8, 8);
            if (scale < CardScale)
            {
                dc.DrawRectangle(heat, node.Operator == selected ? highlight : null, rect);
            }
            else
            {
                dc.DrawRoundedRectangle(Brushes.White, pen, rect, 8, 8);
                dc.DrawRoundedRectangle(heat, null, new Rect(b.X + 5, b.Y + 6, 6, b.Height - 12), 3, 3);
                var x = b.X + 18;
                bool compact = scale < .78;
                var header = $"#{node.Operator.NodeId}";
                if (node.HiddenCount > 0) header += $"  +{node.HiddenCount}";
                else if (rank is { ShowTimes: true } && !compact)
                    header += rank is { RawCpu: true, RawElapsed: true } ? "  ·  raw" : $"  ·  {scopeLabel}";
                Label(dc, header, x, b.Y + 6, compact ? 16 : 13, Muted, true, dpi,
                    b.Width - (alerts == null ? 26 : 70) - (showFold ? 28 : 0));
                DrawOperatorName(dc, node, x, b.Y + 28, compact, dpi);
                if (rank is { RanksByRows: true })
                {
                    Label(dc, "Actual rows", x, b.Y + 63, 14, Muted, false, dpi);
                    Label(dc, rank.Row.Resources.Rows.Value?.ToString("N0") ?? "—", x, b.Y + 80, 18, Ink, true, dpi);
                }
                else if (rank is { Row.HasRuntime: false })
                {
                    Label(dc, "Estimated subtree cost", x, b.Y + 63, 14, Muted, false, dpi);
                    Label(dc, rank.Row.EstimatedCost.Value?.ToString("G6") ?? "—", x, b.Y + 80, 18, Ink, true, dpi);
                }
                else
                {
                    if (rank == null) Label(dc, "Filtered", x, b.Y + 68, 12, Muted, false, dpi);
                    else
                    {
                        TimingLabel(dc, rank.CpuLabel, rank.DisplayCpu, rank.ShowCpuPlaceholder, x, b.Y + 63, dpi);
                        TimingLabel(dc, rank.ElapsedLabel, rank.DisplayElapsed, rank.ShowElapsedPlaceholder, x, b.Y + 84, dpi);
                    }
                }
            }
            if (rank == null) dc.Pop();
            if (showFold)
            {
                var button = FoldButton(node);
                dc.DrawRoundedRectangle(Muted, null, button, 5, 5);
                dc.DrawRectangle(Brushes.White, null, new Rect(button.X + 5, button.Y + 11, 14, 2));
                if (node.HiddenCount > 0)
                    dc.DrawRectangle(Brushes.White, null, new Rect(button.X + 11, button.Y + 5, 2, 14));
            }
            if (alerts != null)
            {
                var brush = alerts[0].Priority switch
                {
                    FindingPriority.High => Brushes.Firebrick,
                    FindingPriority.Review => Brushes.DarkGoldenrod,
                    _ => Brushes.SteelBlue
                };
                var right = rect.Right - 6 - (showFold ? 28 : 0);
                dc.DrawRoundedRectangle(brush, null, new Rect(right - 40, b.Y + 5, 40, 20), 6, 6);
                if (scale >= CardScale)
                    Label(dc, $"! {alerts.Length}", right - 34, b.Y + 6, 14, Brushes.White, true, dpi, 33);
            }
        }
        dc.Pop();
    }

    private static (int X, int Y) Cell(double x, double y) =>
        ((int)Math.Floor(x / CellSize), (int)Math.Floor(y / CellSize));

    // At extreme zoom-out, keep one selectable representative per screen cell.
    private void DrawOverview(DrawingContext dc, PlanLayout layout, PlanRect view)
    {
        double X(double x) => x * camera.Scale + camera.OffsetX;
        double Y(double y) => y * camera.Scale + camera.OffsetY;
        int Priority(PlanNode node) => node.Operator == selected ? 0 :
            matches.TryGetValue(node.Operator, out var rank) ? rank.Position ?? int.MaxValue - 1 : int.MaxValue;

        var pen = new Pen(Unknown, 1);
        foreach (var line in layout.VisibleLines(view))
        {
            if (Math.Max(line.Bounds.Width, line.Bounds.Height) * camera.Scale < CellSize) continue;
            dc.DrawLine(pen, new Point(X(line.X1), Y(line.Y1)), new Point(X(line.X2), Y(line.Y2)));
        }
        foreach (var node in layout.VisibleNodes(view))
        {
            var cell = Cell(X(node.Bounds.CenterX), Y(node.Bounds.CenterY));
            if (!overview.TryGetValue(cell, out var current) || Priority(node) < Priority(current))
                overview[cell] = node;
        }
        foreach (var (cell, node) in overview)
        {
            var entry = matches.GetValueOrDefault(node.Operator);
            var fill = entry == null ? Brushes.Gainsboro : RankHeatConverter.Colour(entry.RelativeValue);
            dc.DrawRectangle(fill, null, new Rect(cell.X * CellSize, cell.Y * CellSize, CellSize, CellSize));
        }
        if (selected != null && layout.Find(selected) is { } target)
            dc.DrawEllipse(null, new Pen(Brushes.RoyalBlue, 2),
                new Point(X(target.Bounds.CenterX), Y(target.Bounds.CenterY)), 5, 5);
    }

    private static void DrawOperatorName(DrawingContext dc, PlanNode node, double x, double y, bool compact, double dpi)
    {
        // The full width below the controls is available regardless of badges or fold state.
        double width = node.Bounds.Right - x - 8;
        double size = compact ? 18 : 14;
        var title = new FormattedText(node.Operator.Physical ?? "Unknown", CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, Bold, size, Ink, dpi);
        if (title.Width > width)
            title.SetFontSize(Math.Max(12, size * (width - 1) / title.Width));
        bool wrap = title.Width > width;
        if (wrap)
        {
            title.MaxTextWidth = width;
            title.MaxLineCount = 2;
            title.Trimming = TextTrimming.CharacterEllipsis;
        }
        dc.DrawText(title, new Point(x, y));
        if (!compact && !wrap)
            Label(dc, node.Operator.Table ?? node.Operator.Logical ?? "", x, y + 18, 12, Muted, false, dpi);
    }

    private static void TimingLabel(DrawingContext dc, string name, Metric<long>? metric, bool placeholder,
        double x, double y, double dpi)
    {
        var value = metric?.Value;
        var (code, background) = metric?.Reliability switch
        {
            MetricReliability.DirectlyReported => ("R", ReliabilityPalette.Reported),
            MetricReliability.Derived => ("D", ReliabilityPalette.Derived),
            MetricReliability.Estimated => ("E", ReliabilityPalette.Estimated),
            _ => ("", null)
        };
        const double width = PlanLayout.NodeWidth - 26;
        var right = x + width;
        if (background != null)
        {
            dc.DrawRoundedRectangle(background, null, new Rect(right - 21, y + 1, 21, 17), 4, 4);
            Label(dc, code, right - 14, y + 2, 11, Ink, true, dpi, 14);
            right -= 26;
        }

        var caption = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Regular, 12, Muted, dpi);
        var duration = new FormattedText(placeholder ? "0 ms*" : Time(metric),
            CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Regular, DurationConverter.FontSize(value), Ink, dpi);
        duration.SetFontWeight(DurationConverter.Weight(value));
        var available = right - x - 5;
        if (caption.Width + duration.Width > available)
        {
            var scale = available / (caption.Width + duration.Width);
            caption.SetFontSize(12 * scale);
            duration.SetFontSize(DurationConverter.FontSize(value) * scale);
        }
        dc.DrawText(caption, new Point(x, y + (19 - caption.Height) / 2));
        dc.DrawText(duration, new Point(right - duration.Width, y + (19 - duration.Height) / 2));
    }

    private static void Label(DrawingContext dc, string text, double x, double y, double size, Brush brush,
        bool bold, double dpi, double width = PlanLayout.NodeWidth - 26)
    {
        var label = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            bold ? Bold : Regular, size, brush, dpi)
        {
            MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis
        };
        dc.DrawText(label, new Point(x, y));
    }
}
