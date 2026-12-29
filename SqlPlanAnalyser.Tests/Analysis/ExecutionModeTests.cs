using System.Text;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.ShowPlan;

namespace SqlPlanAnalyser.Tests;

public class ExecutionModeTests
{
    private static string Counter(int thread, string mode, long? cpu, long? elapsed, int executions = 1)
    {
        var cpuField = cpu.HasValue ? $"ActualCPUms='{cpu}'" : "";
        var elapsedField = elapsed.HasValue ? $"ActualElapsedms='{elapsed}'" : "";
        return $"<RunTimeCountersPerThread Thread='{thread}' ActualExecutionMode='{mode}' ActualExecutions='{executions}' {cpuField} {elapsedField}/>";
    }

    private static string Node(int id, string counters, string child = "", bool parallel = false, string? physical = null)
    {
        physical ??= child == "" ? "Columnstore Index Scan" : "Sort";
        return $"""
            <RelOp NodeId="{id}" PhysicalOp="{physical}" Parallel="{(parallel ? 1 : 0)}">
              <RunTimeInformation>{counters}</RunTimeInformation>
              <Input>{child}</Input>
            </RelOp>
            """;
    }

    private static async Task<IReadOnlyList<OperatorTiming>> Analyse(string tree, int dop = 1, bool? exclusive = false)
    {
        var profile = exclusive == null ? "" : $"ExclusiveProfileTimeActive='{(exclusive.Value ? 1 : 0)}'";
        var xml = $"""
            <ShowPlanXML><BatchSequence><Batch><Statements><StmtSimple>
              <QueryPlan DegreeOfParallelism="{dop}" {profile}>{tree}</QueryPlan>
            </StmtSimple></Statements></Batch></BatchSequence></ShowPlanXML>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var plan = await ShowPlanParser.ParseAsync(input);
        return TimingAnalyser.AnalyseStatement(Assert.Single(plan.Statements));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task BatchReportsLocalTimeAndCombinesOnlyCpu(bool? exclusive)
    {
        var scan = Node(1, Counter(0, "Batch", 70, 75));
        var root = (await Analyse(Node(0, Counter(0, "Batch", 10, 12), scan), exclusive: exclusive))[0];
        Assert.Equal(10L, root.Cpu.SelfMs.Value);
        Assert.Equal(MetricReliability.DirectlyReported, root.Cpu.SelfMs.Reliability);
        Assert.Equal(80L, root.Cpu.SubtreeMs.Value);
        Assert.Equal(MetricReliability.Derived, root.Cpu.SubtreeMs.Reliability);
        Assert.Equal(12L, root.Elapsed.SelfMs.Value);
        Assert.Null(root.Elapsed.SubtreeMs.Value);
    }

    [Fact]
    public async Task RowParentRemovesCompleteBatchCpuOnlyWhenConfirmed()
    {
        var scan = Node(2, Counter(0, "Batch", 70, 75));
        var sort = Node(1, Counter(0, "Batch", 10, 12), scan);
        var tree = Node(0, Counter(0, "Row", 100, 120), sort);
        var root = (await Analyse(tree))[0];
        Assert.Equal(20L, root.Cpu.SelfMs.Value);
        Assert.Equal(100L, root.Cpu.SubtreeMs.Value);
        Assert.Null(root.Elapsed.SelfMs.Value);
        Assert.Equal(120L, root.Elapsed.SubtreeMs.Value);
        Assert.Null((await Analyse(tree, exclusive: null))[0].Cpu.SelfMs.Value);
        Assert.Equal(100L, (await Analyse(tree, exclusive: true))[0].Cpu.SelfMs.Value);
    }

    [Fact]
    public async Task BatchOverRowCountsInclusiveInputOnlyOnce()
    {
        var scan = Node(2, Counter(0, "Row", 7, 9));
        var filter = Node(1, Counter(0, "Row", 12, 14), scan, physical: "Filter");
        var tree = Node(0, Counter(0, "Batch", 3, 5), filter);
        Assert.Equal(15L, (await Analyse(tree))[0].Cpu.SubtreeMs.Value);
        Assert.Null((await Analyse(tree, exclusive: null))[0].Cpu.SubtreeMs.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1L)]
    [InlineData(long.MaxValue)]
    public async Task IncompleteOrOverflowingInputPreservesLocalBatchMeasurement(long? cpu)
    {
        var root = (await Analyse(Node(0, Counter(0, "Batch", 1, 2), Node(1, Counter(0, "Row", cpu, 1)))))[0];
        Assert.Null(root.Cpu.SubtreeMs.Value);
        Assert.Equal(1L, root.Cpu.SelfMs.Value);
        Assert.NotNull(root.Cpu.SubtreeMs.UnavailableReason);
    }

    [Fact]
    public async Task ParallelMixedModeMatchesWorkerIdsAndSeparatesCoordinator()
    {
        var scan = Node(2, Counter(9, "Batch", 2, 4) + Counter(3, "Batch", 5, 8), parallel: true);
        var sort = Node(1, Counter(3, "Batch", 1, 2) + Counter(9, "Batch", 3, 4), scan, true);
        var workers = Counter(0, "Row", 0, 999, 0) + Counter(9, "Row", 7, 15) + Counter(3, "Row", 10, 22);
        var tree = Node(0, workers, sort, true);
        var rows = await Analyse(tree, 2);
        Assert.Equal(6L, rows[0].Cpu.SelfMs.Value);
        Assert.Equal(17L, rows[0].Cpu.SubtreeMs.Value);
        Assert.Equal(4L, rows[1].Cpu.SelfMs.Value);
        Assert.Equal(11L, rows[1].Cpu.SubtreeMs.Value);
        Assert.Equal(22L, rows[0].LongestWorkerMs!.Value);
        Assert.Equal(999L, rows[0].Operator.Counters[0].ElapsedMs);
        Assert.All(rows, row =>
        {
            Assert.Null(row.Cpu.ReportedMs.Value);
            Assert.Equal(MetricReliability.Derived, row.Cpu.SelfMs.Reliability);
            Assert.Null(row.Elapsed.SelfMs.Value);
            Assert.Null(row.Elapsed.SubtreeMs.Value);
        });
        Assert.Null((await Analyse(tree, 2, null))[0].Cpu.SelfMs.Value);
        Assert.Equal(17L, (await Analyse(tree, 2, true))[0].Cpu.SelfMs.Value);
    }

    [Theory]
    [InlineData(2, 11, "Index Scan")]
    [InlineData(3, 2, "Index Scan")]
    [InlineData(2, 2, "Parallelism")]
    public async Task CannotSubtractAcrossWorkersOrExchanges(int id, long cpu, string physical)
    {
        var child = Node(1, Counter(1, "Row", 1, 1) + Counter(id, "Row", cpu, 1), parallel: true, physical: physical);
        var root = Node(0, Counter(1, "Row", 15, 10) + Counter(2, "Row", 10, 10), child, true);
        Assert.Null((await Analyse(root, 2))[0].Cpu.SelfMs.Value);
    }

    [Fact]
    public async Task RejectsPartialContradictoryAndOverflowingWorkers()
    {
        var first = Counter(1, "Row", 1, 1);
        var second = Counter(2, "Row", 2, 2);
        foreach (var records in new[] { first, first + first, first + Counter(2, "Batch", 2, 2),
            first + Counter(2, "Row", 2, 2, 0), first + Counter(2, "Row", 2, 2, 2),
            first + Counter(2, "Row", long.MaxValue, 2), first + second + Counter(0, "Row", 1, 5, 0) })
        {
            var row = Assert.Single(await Analyse(Node(0, records, parallel: true), 2));
            Assert.Null(row.Cpu.SelfMs.Value);
            Assert.NotNull(row.Cpu.SelfMs.UnavailableReason);
        }
    }

    [Fact]
    public async Task IndependentWorkerFieldsPreserveZero()
    {
        var first = Counter(1, "Batch", 0, 0);
        var missingCpu = Node(0, first + Counter(2, "Batch", null, 0), parallel: true);
        var missingElapsed = Node(0, first + Counter(2, "Batch", 0, null), parallel: true);
        var a = Assert.Single(await Analyse(missingCpu, 2));
        var b = Assert.Single(await Analyse(missingElapsed, 2));
        Assert.Null(a.Cpu.SelfMs.Value);
        Assert.Equal(0L, a.LongestWorkerMs!.Value);
        Assert.Equal(0L, b.Cpu.SelfMs.Value);
        Assert.Null(b.LongestWorkerMs!.Value);
    }
}
