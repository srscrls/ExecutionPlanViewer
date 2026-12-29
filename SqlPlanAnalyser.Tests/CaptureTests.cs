#if VALIDATE_CAPTURES
using System.Xml.Linq;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.ShowPlan;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Tests;

public class CaptureTests
{
    [Theory]
    [InlineData("SQL_2019_Actual", 3)]
    [InlineData("SQL_2022_Actual", 2)]
    [InlineData("SQL_2025_Actual", 2)]
    public async Task DistinguishesImplicitWarningsAndCoalescesSpillDetails(string name, int spillCount)
    {
        using var input = typeof(CaptureTests).Assembly.GetManifestResourceStream(name + ".sqlplan");
        Assert.NotNull(input);
        var plan = await ShowPlanParser.ParseAsync(input);
        var findings = plan.Statements.SelectMany(s =>
            DiagnosticEngine.Evaluate(s, ResourceAnalyser.AnalyseStatement(s))).ToArray();
        Assert.Equal(spillCount, findings.Count(f => f.Kind == FindingKind.Spill));
        var queryWarning = Assert.Single(findings,
            f => f.Kind == FindingKind.ImplicitConversion && f.Context.Row == null);
        Assert.Equal(21, queryWarning.Context.Evidence.Conversions.Count);
    }

    [Fact]
    public async Task AdaptiveScanConcentratesRowsButDistributesCpu()
    {
        using var input = typeof(CaptureTests).Assembly.GetManifestResourceStream("adaptive_join_nested_loops_plan.sqlplan");
        Assert.NotNull(input);
        var statement = Assert.Single((await ShowPlanParser.ParseAsync(input)).Statements);
        var metrics = Assert.Single(ResourceAnalyser.AnalyseStatement(statement), r => r.Operator.NodeId == 5).Resources;
        Assert.Equal(3264L, metrics.Rows.Value);
        Assert.Equal(8042005L, metrics.RowsRead.Value);
        Assert.Equal(50377L, metrics.LogicalReads.Value);
        Assert.Equal(0L, metrics.PhysicalReads.Value);
        Assert.Equal(8d, metrics.RowSkew.Value);
        Assert.Equal(111d / 105, metrics.CpuSkew.Value);
        Assert.Equal(111d / 105, metrics.ElapsedSkew.Value);
        Assert.Equal(84000d / 859, metrics.StatementCpuPercent.Value);
        Assert.Equal(13666d / 3264, metrics.CardinalityErrorFactor.Value);
        Assert.Equal(MetricReliability.Estimated, metrics.CardinalityErrorFactor.Reliability);
    }

    [Theory]
    [InlineData("adaptive_join_nested_loops_plan", 5, 840, 111)]
    [InlineData("parallel_row_over_batch_plan", 2, 23, 900)]
    public async Task ParallelBatchCpuAndWorkerDurationMatchCapture(string name, int node, long cpu, long longest)
    {
        using var input = typeof(CaptureTests).Assembly.GetManifestResourceStream(name + ".sqlplan");
        Assert.NotNull(input);
        var statement = Assert.Single((await ShowPlanParser.ParseAsync(input)).Statements);
        var rows = TimingAnalyser.AnalyseStatement(statement);
        var target = Assert.Single(rows, r => r.Operator.NodeId == node);
        Assert.Equal(cpu, target.Cpu.SelfMs.Value);
        Assert.Equal(longest, target.LongestWorkerMs!.Value);
        Assert.All(rows, row => Assert.Null(row.Elapsed.SubtreeMs.Value));
        if (name == "parallel_row_over_batch_plan")
        {
            Assert.Null(rows[0].Cpu.SelfMs.Value);
            var confirmed = TimingAnalyser.Analyse(statement, statement.Queries.Single(), true);
            Assert.Equal(24L, confirmed[0].Cpu.SelfMs.Value);
        }
    }

    [Theory]
    [InlineData("SQL_2019_Actual", "15.0.4520.7", 12, 309, 499)]
    [InlineData("SQL_2019_Estimated", "15.0.4520.7", 22, 290, 0)]
    [InlineData("SQL_2022_Actual", "16.0.4335.5", 12, 308, 498)]
    [InlineData("SQL_2022_Estimated", "16.0.4335.5", 22, 289, 0)]
    [InlineData("SQL_2025_Actual", "17.0.5065.9", 12, 308, 330)]
    [InlineData("SQL_2025_Estimated", "17.0.5065.9", 22, 289, 0)]
    [InlineData("parallel_row_over_batch_plan", "16.0.4003.1", 1, 5, 15)]
    [InlineData("adaptive_join_nested_loops_plan", "17.0.5035.5", 1, 7, 47)]
    public async Task MatchesSource(string name, string build, int statements, int nodes, int counters)
    {
        using var input = typeof(CaptureTests).Assembly.GetManifestResourceStream(name + ".sqlplan");
        Assert.NotNull(input);
        var plan = await ShowPlanParser.ParseAsync(input);
        var coverage = new PlanCoverage(plan.Statements);
        Assert.Equal(name.EndsWith("_Estimated", StringComparison.Ordinal), coverage.EstimatedOnly);
        Assert.Equal(build, plan.Build);
        Assert.Equal(statements, plan.Statements.Count);
        var ops = plan.Statements.SelectMany(s => s.Operators).ToArray();
        Assert.Equal(nodes, ops.Length);
        var formatted = plan.ReadXml!(default);
        Assert.Equal(nodes, formatted.OperatorLines.Count);
        Assert.Equal(statements, formatted.StatementLines.Count);
        foreach (var statement in plan.Statements)
        {
            var navigation = new SqlNavigation(statement);
            foreach (var op in statement.Operators)
            {
                var link = navigation.Locate(op);
                Assert.InRange(link.Start + link.Length, 0, statement.Sql?.Length ?? 0);
                Assert.InRange(link.ColumnStart + link.ColumnLength, 0, statement.Sql?.Length ?? 0);
                Assert.True(formatted.OperatorLines[op] >= formatted.StatementLines[statement]);
            }
        }
        Assert.Equal(counters, ops.Sum(op => op.Counters.Count));
        input.Position = 0;
        var xml = XElement.Load(input);
        XNamespace ns = xml.Name.Namespace;
        Assert.Equal(xml.Descendants(ns + "Batch").Count(), plan.Statements.Last().BatchNumber);
        Assert.Equal(xml.Descendants(ns + "QueryPlan").Count(), plan.Statements.Sum(s => s.Queries.Count));
        foreach (var (element, op) in xml.Descendants(ns + "RelOp").Zip(ops))
        {
            Assert.Equal((int?)element.Attribute("NodeId"), op.NodeId);
            Assert.Equal((string?)element.Attribute("PhysicalOp"), op.Physical);
            Assert.Equal((int?)element.Ancestors(ns + "RelOp").FirstOrDefault()?.Attribute("NodeId"), op.ParentId);
            var stats = element.Ancestors(ns + "QueryPlan").First().Element(ns + "QueryTimeStats");
            Assert.NotNull(op.Query);
            Assert.Equal((long?)stats?.Attribute("CpuTime"), op.Query.CpuMs);
            Assert.Equal((long?)stats?.Attribute("ElapsedTime"), op.Query.ElapsedMs);
            var records = element.Element(ns + "RunTimeInformation")?.Elements(ns + "RunTimeCountersPerThread").ToArray() ?? [];
            Assert.Equal(records.Length, op.Counters.Count);
            foreach (var (record, thread) in records.Zip(op.Counters))
            {
                Assert.Equal((int?)record.Attribute("Thread"), thread.Thread);
                Assert.Equal((long?)record.Attribute("ActualRows"), thread.Rows);
                Assert.Equal((long?)record.Attribute("ActualCPUms"), thread.CpuMs);
                Assert.Equal((long?)record.Attribute("ActualElapsedms"), thread.ElapsedMs);
                Assert.Equal((string?)record.Attribute("ActualExecutionMode"), thread.ExecutionMode);
            }
        }
    }
}
#endif
