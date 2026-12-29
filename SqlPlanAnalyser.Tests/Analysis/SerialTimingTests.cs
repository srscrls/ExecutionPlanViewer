using System.Text;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.ShowPlan;

namespace SqlPlanAnalyser.Tests;

public class SerialTimingTests
{
    [Fact]
    public async Task StatementRowsPreserveOrderAndSeparateQueriesWithIdenticalStatistics()
    {
        var xml = $"""
            <ShowPlanXML><BatchSequence><Batch><Statements><StmtCursor>
              <QueryPlan DegreeOfParallelism="1">{Leaf}</QueryPlan>
              {Leaf}
              <QueryPlan DegreeOfParallelism="1">{Leaf.Replace("ActualCPUms='4'", "ActualCPUms='0'")}</QueryPlan>
            </StmtCursor></Statements></Batch></BatchSequence></ShowPlanXML>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var statement = Assert.Single((await ShowPlanParser.ParseAsync(input)).Statements);
        var rows = SerialTimingAnalyser.AnalyseStatement(statement);
        Assert.Equal(statement.Operators, rows.Select(r => r.Operator));
        Assert.Equal(4L, rows[0].Cpu.SelfMs.Value);
        Assert.Equal(4L, rows[1].Cpu.ReportedMs.Value);
        Assert.Contains("No enclosing QueryPlan", rows[1].Cpu.SelfMs.UnavailableReason);
        Assert.Equal(0L, rows[2].Cpu.SelfMs.Value);
        Assert.Throws<OperationCanceledException>(() =>
            SerialTimingAnalyser.AnalyseStatement(statement, new CancellationToken(true)));
    }

    [Fact]
    public async Task StatementRowsExplainMultipleWorkersWithoutCombiningThem()
    {
        using var input = typeof(SerialTimingTests).Assembly.GetManifestResourceStream(
            "SqlPlanAnalyser.Tests.Fixtures.Actual.sqlplan")!;
        var statement = Assert.Single((await ShowPlanParser.ParseAsync(input)).Statements);
        var rows = SerialTimingAnalyser.AnalyseStatement(statement);
        Assert.Contains("no runtime counters", rows[0].Cpu.ReportedMs.UnavailableReason);
        Assert.Null(rows[1].Elapsed.ReportedMs.Value);
        Assert.Contains("Multiple worker", rows[1].Elapsed.ReportedMs.UnavailableReason);
        Assert.Equal(2, rows[1].Operator.Counters.Count);
    }

    [Fact]
    public async Task ControlledSortPreservesReportedTimesAndRequiresConfirmation()
    {
        using var input = typeof(SerialTimingTests).Assembly.GetManifestResourceStream(
            "SqlPlanAnalyser.Tests.Fixtures.SerialSort.sqlplan")!;
        var statement = Assert.Single((await ShowPlanParser.ParseAsync(input)).Statements);
        var query = Assert.Single(statement.Queries);
        var unknown = SerialTimingAnalyser.Analyse(statement, query);
        Assert.Equal(33L, unknown[0].Elapsed.ReportedMs.Value);
        Assert.Contains("unconfirmed", unknown[0].Elapsed.SelfMs.UnavailableReason);
        var timings = SerialTimingAnalyser.Analyse(statement, query, confirmedInclusiveRowProfile: true);
        foreach (var result in new[] { timings[0].Cpu, timings[0].Elapsed })
        {
            Assert.Equal(33L, result.SubtreeMs.Value);
            Assert.Equal(23L, result.SelfMs.Value);
            Assert.Equal(MetricReliability.Derived, result.SelfMs.Reliability);
            Assert.Contains("node 1 (10 ms)", result.SelfMs.Provenance);
            Assert.Contains("caller-confirmed", result.SelfMs.Provenance);
        }
        Assert.Equal(10L, timings[1].Cpu.SelfMs.Value);
        Assert.Equal(MetricReliability.DirectlyReported, timings[1].Cpu.SelfMs.Reliability);
        Assert.Equal(33L, statement.Operators[0].Counters[0].CpuMs);
    }

    private const string Worker = "<RunTimeCountersPerThread Thread='0' ActualExecutionMode='Row' ActualExecutions='1' ActualCPUms='4' ActualElapsedms='7'/>";
    private const string Leaf = "<RelOp NodeId='1' PhysicalOp='Index Scan' Parallel='0'><RunTimeInformation>" + Worker + "</RunTimeInformation></RelOp>";

    private static async Task<IReadOnlyList<OperatorTiming>> Run(string child = Leaf, string flag = "false",
        int dop = 1, string physical = "Sort", bool confirm = false)
    {
        var xml = $"""
            <ShowPlanXML><BatchSequence><Batch><Statements><StmtSimple>
              <QueryPlan DegreeOfParallelism="{dop}" ExclusiveProfileTimeActive="{flag}">
                <RelOp NodeId="0" PhysicalOp="{physical}" Parallel="false">
                  <RunTimeInformation>
                    <RunTimeCountersPerThread Thread="0" ActualExecutions="1" ActualExecutionMode="Row" ActualCPUms="10" ActualElapsedms="20"/>
                  </RunTimeInformation>
                  <Inputs>{child}</Inputs>
                </RelOp>
              </QueryPlan>
            </StmtSimple></Statements></Batch></BatchSequence></ShowPlanXML>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var statement = Assert.Single((await ShowPlanParser.ParseAsync(input)).Statements);
        return SerialTimingAnalyser.Analyse(statement, statement.Queries.Single(), confirm);
    }

    [Fact]
    public async Task SubtractsDirectChildrenOnceAndKeepsUnitsIndependent()
    {
        var inner = Leaf.Replace("Index Scan", "Filter").Replace("</RelOp>",
            Leaf.Replace("NodeId='1'", "NodeId='3'") + "</RelOp>");
        var results = await Run(inner + Leaf.Replace("NodeId='1'", "NodeId='2'"), physical: "Hash Match");
        Assert.Equal(2L, results[0].Cpu.SelfMs.Value);
        Assert.Equal(6L, results[0].Elapsed.SelfMs.Value);
        Assert.Equal(0L, results[1].Cpu.SelfMs.Value);
        Assert.Equal(4L, results[1].Cpu.SubtreeMs.Value);
        Assert.Contains("ActualCPUms", results[0].Cpu.SelfMs.Provenance);
    }

    [Fact]
    public async Task ExclusiveEvidenceTakesPriorityOverCaller()
    {
        var root = (await Run(flag: "true", confirm: true))[0];
        Assert.Equal(10L, root.Cpu.SelfMs.Value);
        Assert.Equal(20L, root.Elapsed.SelfMs.Value);
        Assert.Equal(MetricReliability.DirectlyReported, root.Cpu.SelfMs.Reliability);
        Assert.Null(root.Elapsed.SubtreeMs.Value);
        Assert.Equal(14L, root.Cpu.SubtreeMs.Value);
        Assert.Equal(MetricReliability.Derived, root.Cpu.SubtreeMs.Reliability);
        var incomplete = (await Run(Leaf.Replace("ActualCPUms='4'", ""), flag: "true"))[0];
        Assert.Null(incomplete.Cpu.SubtreeMs.Value);
        Assert.Equal(10L, incomplete.Cpu.SelfMs.Value);
    }

    [Theory]
    [InlineData("ActualCPUms='4'", "")]
    [InlineData("ActualCPUms='4'", "ActualCPUms='11'")]
    [InlineData("ActualCPUms='4'", "ActualCPUms='-1'")]
    public async Task UnusableCpuNeverSuppressesElapsed(string from, string to)
    {
        var root = (await Run(Leaf.Replace(from, to)))[0];
        Assert.Null(root.Cpu.SelfMs.Value);
        Assert.NotNull(root.Cpu.SelfMs.UnavailableReason);
        Assert.Equal(10L, root.Cpu.SubtreeMs.Value);
        Assert.Equal(13L, root.Elapsed.SelfMs.Value);
    }

    [Fact]
    public async Task SingleBatchLeafHasCompleteScopeUnderConfirmedInclusiveRowParent()
    {
        var rows = await Run(Leaf.Replace("Row", "Batch"));
        Assert.Equal(6L, rows[0].Cpu.SelfMs.Value);
        Assert.Equal(13L, rows[0].Elapsed.SelfMs.Value);
        Assert.Equal(7L, rows[1].Elapsed.SubtreeMs.Value);
    }

    [Theory]
    [InlineData("Thread='0'", "Thread='1'")]
    [InlineData("Parallel='0'", "Parallel='1'")]
    [InlineData("Parallel='0'", "")]
    [InlineData("Index Scan", "Parallelism")]
    [InlineData(Worker, Worker + Worker)]
    public async Task RejectsUnsupportedWorkerEvidence(string from, string to)
    {
        var results = await Run(Leaf.Replace(from, to));
        Assert.All(results, result =>
        {
            Assert.Null(result.Cpu.SelfMs.Value);
            Assert.Equal(MetricReliability.Unavailable, result.Elapsed.SubtreeMs.Reliability);
            Assert.False(string.IsNullOrWhiteSpace(result.Elapsed.SelfMs.UnavailableReason));
        });
        Assert.Equal(10L, results[0].Cpu.ReportedMs.Value);
    }

    [Theory]
    [InlineData("ActualExecutionMode='Row'", "")]
    [InlineData("ActualExecutions='1'", "ActualExecutions='0'")]
    [InlineData(Worker, "")]
    public async Task UnusableChildBlocksSubtractionButPreservesMeasuredParentSubtree(string from, string to)
    {
        var results = await Run(Leaf.Replace(from, to));
        Assert.Null(results[0].Cpu.SelfMs.Value);
        Assert.Equal(20L, results[0].Elapsed.SubtreeMs.Value);
        Assert.Null(results[1].Elapsed.SubtreeMs.Value);
        Assert.NotNull(results[1].Cpu.SelfMs.UnavailableReason);
    }

    [Fact]
    public async Task RepeatedLeafKeepsItsTotalWithoutSubtractionOrMultiplication()
    {
        var results = await Run(Leaf.Replace("ActualExecutions='1'", "ActualExecutions='2'"));
        Assert.Equal(4L, results[1].Cpu.SelfMs.Value);
        Assert.Equal(7L, results[1].Elapsed.SubtreeMs.Value);
        Assert.Contains("2 executions", results[1].Cpu.SelfMs.Provenance);
        Assert.Null(results[0].Cpu.SelfMs.Value);
        Assert.Null(results[0].Elapsed.SelfMs.Value);
    }

    [Fact]
    public async Task RejectsParallelQueryEvenWithSingleWorkerSamples()
    {
        var root = (await Run(dop: 4))[0];
        Assert.Contains("DOP", root.Cpu.SelfMs.UnavailableReason);
    }

    [Fact]
    public async Task MissingInputDoesNotTurnSortIntoLeaf()
    {
        var root = Assert.Single(await Run(child: ""));
        Assert.Null(root.Elapsed.SelfMs.Value);
        Assert.Equal(20L, root.Elapsed.ReportedMs.Value);
    }

    [Fact]
    public async Task EstimatedOnlyPlanHasNoObservedTimes()
    {
        using var input = typeof(SerialTimingTests).Assembly.GetManifestResourceStream(
            "SqlPlanAnalyser.Tests.Fixtures.Estimated.sqlplan")!;
        var statement = (await ShowPlanParser.ParseAsync(input)).Statements[1];
        var result = Assert.Single(SerialTimingAnalyser.Analyse(statement, statement.Queries.Single()));
        Assert.Null(result.Elapsed.ReportedMs.Value);
        Assert.Null(result.Cpu.SelfMs.Value);
        Assert.NotNull(result.Cpu.SelfMs.UnavailableReason);
    }

    [Fact]
    public async Task UnsupportedParentDoesNotTriggerSubtraction()
    {
        var root = (await Run(physical: "Future Operator"))[0];
        Assert.Null(root.Cpu.SelfMs.Value);
        Assert.Equal(10L, root.Cpu.SubtreeMs.Value);
    }

    [Fact]
    public void EstimatedMetricRequiresDocumentedAssumption()
    {
        var metric = Metric<double>.Estimated(0, "Uniform distribution");
        Assert.Equal(MetricReliability.Estimated, metric.Reliability);
        Assert.Equal(0d, metric.Value);
        Assert.Throws<ArgumentException>(() => Metric<double>.Estimated(1, " "));
        Assert.Throws<ArgumentException>(() => Metric<double>.Unavailable("CPU", ""));
    }
}
