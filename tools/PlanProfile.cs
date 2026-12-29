#:property TargetFramework=net10.0-windows
#:property PublishAot=false
#:property PublishTrimmed=false
#:property UseWPF=true
#:project ../SqlPlanAnalyser.Wpf/SqlPlanAnalyser.Wpf.csproj

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.Infrastructure;
using SqlPlanAnalyser.Visualisation;
using SqlPlanAnalyser.Wpf;

internal static class PlanProfile
{
    [STAThread]
    private static void Main(string[] paths)
    {
        _ = new Application();
        IPlanSource source = new FilePlanSource();
        foreach (var path in paths)
        {
            Console.WriteLine(path);
            ExecutionPlan Load() => source.LoadAsync(path, default).GetAwaiter().GetResult();
            Measure("Load and parse", _ => Load());
            var statement = Load().Statements.MaxBy(s => s.Operators.Count);
            if (statement?.Operators.Count > 0) Profile(statement);
        }
        Console.WriteLine("Synthetic binary tree");
        Profile(Generate(10_000));
    }

    private static void Measure(string stage, Action<int> work, int count = 20)
    {
        for (int i = 0; i < 3; i++) work(i);
        var samples = new double[count];
        for (int i = 0; i < count; i++)
        {
            var start = Stopwatch.GetTimestamp();
            work(i);
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        Array.Sort(samples);
        var median = (samples[count / 2] + samples[(count - 1) / 2]) / 2;
        Console.WriteLine($"{stage,-22} median {median,8:F3} ms    p95 {samples[(int)Math.Ceiling(count * .95) - 1],8:F3} ms");
    }

    private static void Profile(PlanStatement statement)
    {
        var operators = statement.Operators;
        Console.WriteLine($"{operators.Count} operators");
        Measure("Analysis", _ => ResourceAnalyser.AnalyseStatement(statement));
        var rows = ResourceAnalyser.AnalyseStatement(statement);
        Measure("Layout", _ => new PlanLayout(operators));
        var layout = new PlanLayout(operators);
        var metric = RankingMetric.Choices.Single(m => m.Name == "Rows returned");
        Measure("Rank", _ => metric.Rank(rows));
        var ranking = metric.Rank(rows);
        var values = ranking.Where(r => r.NumericValue.HasValue)
            .ToDictionary(r => r.Row.Operator, r => r.NumericValue!.Value);
        var folds = new SubtreeFolding();
        Measure("Auto-collapse", _ => folds.UpdateAutomatic(operators, values, operators[0]));
        Console.WriteLine($"{new PlanLayout(operators, collapsed: folds.Snapshot()).Nodes.Count} visible after auto-collapse");

        var graph = new PlanGraph { WeightRows = true, Width = 800, Height = 360 };
        var map = new PlanMinimap { Width = 250, Height = 120 };
        graph.ViewportChanged += map.ShowViewport;
        graph.SetMetrics(ranking, metric.Name);
        graph.SetWeights(rows);
        graph.SetLayout(layout);
        map.SetLayout(layout);
        var canvas = new Canvas { Width = 1060, Height = 360 };
        Canvas.SetLeft(map, 810);
        canvas.Children.Add(graph);
        canvas.Children.Add(map);
        var bitmap = new RenderTargetBitmap(1060, 360, 96, 96, PixelFormats.Pbgra32);
        void Draw()
        {
            canvas.Measure(new Size(1060, 360));
            canvas.Arrange(new Rect(0, 0, 1060, 360));
            canvas.UpdateLayout();
            bitmap.Render(canvas);
        }
        Draw();
        Measure("Fit and render", _ => { graph.Fit(); Draw(); });
        Measure("Navigate and render", i =>
        {
            var bounds = layout.Nodes[i * 113 % layout.Nodes.Count].Bounds;
            graph.NavigateTo(bounds.CenterX, bounds.CenterY);
            Draw();
        }, 40);
    }

    private static PlanStatement Generate(int count)
    {
        var query = new QueryStatistics(1, count, count, null, true);
        var nodes = new List<PlanOperator>();
        for (int i = 0; i < count; i++)
        {
            var parent = i == 0 ? null : nodes[(i - 1) / 2];
            var node = new PlanOperator
            {
                NodeId = i, Parent = parent, Query = query, Physical = i < count / 2 ? "Hash Match" : "Index Scan",
                Parallel = false, Counters = [new ThreadCounters(0, i, i, 1, 1, 1, 1, 0, "Row", new Dictionary<string, string>())],
                OutputColumns = [], Warnings = [], Predicates = [], ReadXml = () => "<RelOp/>"
            };
            parent?.Children.Add(node);
            nodes.Add(node);
        }
        var preorder = new List<PlanOperator>();
        var pending = new Stack<PlanOperator>();
        pending.Push(nodes[0]);
        while (pending.TryPop(out var op))
        {
            preorder.Add(op);
            foreach (var child in op.Children.AsEnumerable().Reverse()) pending.Push(child);
        }
        return new(1, 1, 1, "SELECT", "", preorder, [query]);
    }
}
