using System.Text;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.ShowPlan;

namespace SqlPlanAnalyser.Tests;

public class ExplorationTests
{
    private static async Task<IReadOnlyList<OperatorAnalysis>> Load(string name)
    {
        using var stream = typeof(ExplorationTests).Assembly.GetManifestResourceStream(
            $"SqlPlanAnalyser.Tests.Fixtures.{name}.sqlplan")!;
        var statement = (await ShowPlanParser.ParseAsync(stream)).Statements[0];
        return ResourceAnalyser.AnalyseStatement(statement);
    }

    private static RankingMetric Metric(string name) => RankingMetric.Choices.Single(m => m.Name == name);
    private static OperatorFilter Filter(string name) => OperatorFilter.Choices.Single(f => f.Name == name);

    [Fact]
    public async Task PairedRankingKeepsReportedAndSubtreeTimesSeparate()
    {
        var rows = await Load("SerialSort");
        var self = RankingMetric.TimeScopes[0].Rank(rows);
        Assert.Same(rows[1], self[0].Row);
        Assert.Null(self[1].Position);
        Assert.Null(self[1].RelativeValue);
        Assert.Equal(1d, self[0].RelativeValue);
        var reported = RankingMetric.TimeScopes[2].Rank(rows);
        Assert.Equal(33, reported[0].Cpu!.Value);
        Assert.Equal(33, reported[0].Elapsed!.Value);
        Assert.Equal(33d, reported[0].NumericValue);
        var tree = RankingMetric.TimeScopes[1].Rank(rows);
        Assert.Same(rows[1], tree[0].Row);
        Assert.Null(tree[1].Position);
        Assert.NotNull(tree[1].Elapsed!.UnavailableReason);
    }

    [Fact]
    public async Task MissingCpuRemainsUnrankedAndPreservesItsReason()
    {
        var rows = await Load("SerialSort");
        var metric = Metric("Self CPU (ms)");
        var ranking = metric.Rank(rows);
        Assert.Same(rows[1], ranking[0].Row);
        Assert.Equal(1, ranking[0].Position);
        Assert.Null(ranking[1].Position);
        Assert.Same(rows[0].Timing.Cpu.SelfMs, ranking[1].Metric);
        Assert.Same(rows[1], Assert.Single(metric.Rank(rows, true)).Row);
        Assert.Same(rows[0], Metric("Reported CPU (ms)").Rank(rows)[0].Row);
    }

    [Fact]
    public async Task StableNumericRankKeepsTiesZerosAndDuplicateNodeIds()
    {
        static string Query(string amount) => $"""
            <QueryPlan DegreeOfParallelism="1">
              <RelOp NodeId="0" PhysicalOp="Index Scan" Parallel="0">
                <RunTimeInformation><RunTimeCountersPerThread Thread="0" ActualRows="{amount}" ActualExecutions="1"/></RunTimeInformation>
              </RelOp>
            </QueryPlan>
            """;
        var xml = $"""
            <ShowPlanXML><BatchSequence><Batch><Statements><StmtCursor>
              {Query("2")}{Query("31023788")}{Query("31023788")}{Query("0")}{Query("")}
            </StmtCursor></Statements></Batch></BatchSequence></ShowPlanXML>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var statement = Assert.Single((await ShowPlanParser.ParseAsync(stream)).Statements);
        var rows = ResourceAnalyser.AnalyseStatement(statement);
        var matches = Filter("All operators").Apply(rows, "#0");
        var ranking = Metric("Actual rows").Rank(matches);
        Assert.Equal(new int?[] { 1, 1, 3, 4, null }, ranking.Select(r => r.Position));
        Assert.All(ranking, entry => Assert.True(entry.RanksByRows));
        Assert.Equal(31023788d, ranking[0].NumericValue);
        Assert.Equal(1d, ranking[0].RelativeValue);
        Assert.Equal(0d, ranking[3].RelativeValue);
        Assert.Null(ranking[4].RelativeValue);
        Assert.Same(rows[1], ranking[0].Row);
        Assert.Same(rows[2], ranking[1].Row);
        Assert.Same(rows[3], ranking[3].Row);
    }

    [Theory]
    [InlineData("  SHOP dbo items  ", 1)]
    [InlineData("scan PK_Items #1", 1)]
    [InlineData("ID", 1)]
    [InlineData("#0 sort", 0)]
    public async Task SearchCombinesFieldsAndIgnoresCase(string term, int expected)
    {
        var rows = await Load("Actual");
        var match = Assert.Single(Filter("All operators").Apply(rows, term));
        Assert.Equal(expected, match.Operator.NodeId);
    }

    [Fact]
    public async Task FiltersUseActualCountersAndLocalMetadata()
    {
        var rows = await Load("Actual");
        Assert.Same(rows[1], Assert.Single(Filter("Batch mode").Apply(rows, "items")));
        Assert.Same(rows[1], Assert.Single(Filter("With predicates").Apply(rows, "")));
        Assert.Same(rows[0], Assert.Single(Filter("Without runtime data").Apply(rows, "")));
        Assert.Empty(Filter("With warnings").Apply(rows, "#10"));
        Assert.Empty(Filter("Batch mode").Apply(rows, "sort"));
        Assert.Empty(Filter("All operators").Apply(rows, "#invalid"));
    }

    [Fact]
    public async Task EveryRankingRetainsAllRowsUnlessExplicitlyFiltered()
    {
        var rows = await Load("Actual");
        foreach (var metric in RankingMetric.Choices)
        {
            var ranked = metric.Rank(rows);
            Assert.Equal(rows.Count, ranked.Count);
            Assert.Equal(ranked.Count(r => r.Position.HasValue), metric.Rank(rows, true).Count);
            Assert.Empty(metric.Rank([]));
        }
        Assert.Equal(MetricReliability.Estimated,
            Assert.IsType<Metric<double>>(Metric("Estimated rows").Rank(rows)[0].Metric).Reliability);
    }
}
