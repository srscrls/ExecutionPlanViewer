using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.ShowPlan;

namespace SqlPlanAnalyser.Tests;

public class PartialTimingTests
{
    [Fact]
    public async Task ScalarBoundsPreserveRepeatedTotalsWithoutEnablingSubtraction()
    {
        var sort = Node(3, "Sort", 259, 260, Node(4, "Index Scan", 239, 240, calls: 74), 74);
        var tree = Node(0, "Filter", 341, 343,
            Node(1, "Compute Scalar", null, 0, Node(2, "Compute Scalar", null, 0, sort)));
        var rows = await Analyse(tree);
        Assert.Null(rows[0].Timing.Cpu.SelfMs.Value);
        Assert.Null(rows[3].Timing.Elapsed.SelfMs.Value);
        Assert.False(rows[3].Timing.Cpu.SubtreeMs.IsLowerBound);
        var card = RankingMetric.TimeScopes[1].Rank(rows).Single(r => r.Row == rows[1]);
        Assert.False(card.ShowCpuPlaceholder);
        Assert.True(card.DisplayCpu!.IsLowerBound);
        Assert.Equal(259, card.DisplayCpu.Value);
        Assert.Equal(260, card.DisplayElapsed!.Value);
        Assert.Null(card.Row.Timing.Cpu.ReportedMs.Value);
        Assert.Null(card.Row.Timing.Cpu.SelfMs.Value);
        Assert.Null((await Analyse(tree, estimate: false))[1].Timing.Cpu.SubtreeMs.Value);
        Assert.Null((await Analyse(tree, "ExclusiveProfileTimeActive='bad'"))[1].Timing.Cpu.SubtreeMs.Value);
        Assert.Null((await Analyse(tree.Replace("Row", "Batch")))[1].Timing.Cpu.SubtreeMs.Value);
    }

    [Fact]
    public async Task CpuFilterUsesStrictThresholdAgainstVerifiedPeakBeforeSearch()
    {
        var inputs = Node(1, "Table Scan", 100, 100) + Node(2, "Index Scan", 80, 90)
            + Node(3, "Index Scan", 60, 1000) + Node(4, "Index Scan", 0, 0);
        var rows = await Analyse(Node(0, "Concatenation", 999, 999, inputs));
        var high = OperatorFilter.Choices.Single(f => f.CpuThresholdPercent == 80);
        var medium = OperatorFilter.Choices.Single(f => f.CpuThresholdPercent == 60);
        Assert.Same(rows[1], Assert.Single(high.Apply(rows, "")));
        Assert.Empty(high.Apply(rows, "Index"));
        Assert.Same(rows[2], Assert.Single(medium.Apply(rows, "Index")));
        Assert.Empty(medium.Apply([rows[4]], ""));
        Assert.Empty(high.Apply([], ""));
    }

    [Fact]
    public async Task MixedPlanRanksRepeatedRowSubtreesWithoutAddingNestedMeasurements()
    {
        var sort = Node(6, "Sort", 12, 13, Node(7, "Index Scan", 5, 6, calls: 25), 25);
        var merge = Node(4, "Merge Join", 19, 20, Node(5, "Table Scan", 4, 9, calls: 25) + sort, 25);
        var hash = Node(3, "Hash Match", 36, 37, merge + Node(8, "Index Seek", 2, 3, calls: 25), 25);
        var scalar = Node(2, "Compute Scalar", null, 0, hash);
        var aggregate = Node(1, "Stream Aggregate", 38, 39, scalar, 25);
        var batch = Node(9, "Index Scan", 3, 90).Replace("Row", "Batch");
        var tree = Node(0, "Nested Loops", 42, 130, aggregate + batch);
        var rows = await Analyse(tree);
        var ranked = RankingMetric.TimeScopes[1].Rank(rows);
        Assert.Equal(new int?[] { 0, 1, 2, 3, 4, 6, 7, 5, 9, 8 }, ranked.Select(r => r.Row.Operator.NodeId));
        Assert.Equal(36, ranked[3].Cpu!.Value);
        Assert.Equal(36d / 42, ranked[3].RelativeValue);
        Assert.True(ranked[2].Cpu!.IsLowerBound);
        Assert.Equal(37, ranked[2].Elapsed!.Value);
        Assert.False(ranked[2].ShowCpuPlaceholder);
        Assert.Null(rows[3].Timing.Cpu.SelfMs.Value);
        Assert.Null((await Analyse(tree, estimate: false))[3].Timing.Cpu.SubtreeMs.Value);
    }

    [Fact]
    public async Task BatchAddsEstimatedRowSubtreeOnceAndPreservesItsReliability()
    {
        var row = Node(1, "Filter", 50, 52, Node(2, "Table Scan", 45, 49));
        string BatchParent(string input) => Node(0, "Sort", 7, 8, "INPUT")
            .Replace("Row", "Batch").Replace("INPUT", input);
        var parent = (await Analyse(BatchParent(row)))[0].Timing;
        Assert.Equal(57, parent.Cpu.SubtreeMs.Value);
        Assert.Equal(MetricReliability.Estimated, parent.Cpu.SubtreeMs.Reliability);
        Assert.Equal(7, parent.Cpu.SelfMs.Value);
        Assert.Null(parent.Elapsed.SubtreeMs.Value);
        var gap = Node(3, "Compute Scalar", null, 0, row);
        Assert.Null((await Analyse(BatchParent(gap)))[0].Timing.Cpu.SubtreeMs.Value);
    }

    [Fact]
    public async Task RepeatedTopEstimatesOnlyMatchedCompletedRowScanCalls()
    {
        var child = Node(2, "Clustered Index Scan", 80, 90, calls: 5);
        var tree = Node(1, "Top", 80, 91, child, 5)
            .Replace("ActualExecutions=\"5\"", "ActualExecutions=\"5\" ActualEndOfScans=\"5\"");
        var rows = await Analyse(tree);
        var top = rows[0];
        Assert.Equal(0, top.Timing.Cpu.SelfMs.Value);
        Assert.Equal(1, top.Timing.Elapsed.SelfMs.Value);
        Assert.Equal(MetricReliability.Estimated, top.Timing.Cpu.SelfMs.Reliability);
        Assert.Equal(80, top.Timing.Cpu.SubtreeMs.Value);
        Assert.Equal(91, top.Timing.Elapsed.ReportedMs.Value);
        Assert.Null(top.VerifiedSelfCpuMs);
        Assert.Null(top.Resources.StatementCpuPercent.Value);
        Assert.False(RankingMetric.TimeScopes[0].Rank(rows).Last().RawCpu);
        Assert.Null((await Analyse(tree, estimate: false))[0].Timing.Cpu.SelfMs.Value);
        Assert.Null((await Analyse(tree, "ExclusiveProfileTimeActive='true'"))[0].Timing.Cpu.SelfMs.Value);
        foreach (var invalid in new[]
        {
            tree.Replace("ActualEndOfScans=\"5\"", "ActualEndOfScans=\"4\""),
            tree.Replace("ActualEndOfScans=\"5\"", ""),
            tree.Replace("Top", "Index Spool"),
            tree.Replace("Clustered Index Scan", "Filter"),
            tree.Replace("Row", "Batch"),
            Node(1, "Top", 80, 91, child, 4).Replace("ActualExecutions=", "ActualEndOfScans=\"4\" ActualExecutions=")
        })
            Assert.Null((await Analyse(invalid))[0].Timing.Cpu.SelfMs.Value);
        var inconsistent = await Analyse(tree.Replace("ActualElapsedms=\"90\"", "ActualElapsedms=\"95\""));
        Assert.Null(inconsistent[0].Timing.Elapsed.SelfMs.Value);
        Assert.Equal(0, inconsistent[0].Timing.Cpu.SelfMs.Value);
    }

    [Fact]
    public async Task RepeatedJoinsDeductWholeInputsOnceAndKeepUnknownScalarWorkSeparate()
    {
        var sort = Node(3, "Sort", 30, 35, Node(4, "Index Scan", 20, 21, calls: 5), 5);
        var merge = Node(1, "Merge Join", 50, 60, Node(2, "Index Scan", 10, 12, calls: 5) + sort, 5);
        var seek = Node(6, "Index Seek", 8, 9, calls: 5);
        string Tree(string right) => Node(0, "Hash Match", 80, 90, merge + right, 5)
            .Replace("ActualExecutions=", "ActualEndOfScans='5' ActualExecutions=");
        var rows = await Analyse(Tree(Node(5, "Compute Scalar", null, 0, seek)));
        Assert.Equal(10, rows[1].Timing.Cpu.SelfMs.Value);
        Assert.Equal(13, rows[1].Timing.Elapsed.SelfMs.Value);
        Assert.Equal(10, rows[3].Timing.Cpu.SelfMs.Value);
        Assert.Null(rows[5].Timing.Cpu.SelfMs.Value);
        Assert.True(rows[0].Timing.Cpu.SelfMs.IsUpperBound);
        Assert.Equal(22, rows[0].Timing.Cpu.SelfMs.Value);
        Assert.Equal(21, rows[0].Timing.Elapsed.SelfMs.Value);
        Assert.Null(rows[0].VerifiedSelfCpuMs);
        Assert.Null(RankingMetric.TimeScopes[0].Rank(rows).Single(r => r.Row == rows[0]).Position);
        var complete = (await Analyse(Tree(seek)))[0].Timing;
        Assert.False(complete.Cpu.SelfMs.IsUpperBound);
        Assert.Equal(22, complete.Cpu.SelfMs.Value);
        Assert.Null((await Analyse(Tree(Node(6, "Index Seek", 8, 9, calls: 4))))[0].Timing.Cpu.SelfMs.Value);
        Assert.Null((await Analyse(Tree(seek), estimate: false))[0].Timing.Cpu.SelfMs.Value);
    }

    [Fact]
    public async Task EqualDisplayValuesRetainIndependentRawFallbacks()
    {
        var rows = await Analyse(Node(0, "Filter", 10, 10, Node(1, "Index Scan", 0, 11)));
        var self = RankingMetric.TimeScopes[0].Rank(rows);
        var parent = self.Single(r => r.Row == rows[0]);
        Assert.Equal(parent.DisplayCpu!.Value, parent.DisplayElapsed!.Value);
        Assert.False(parent.RawCpu);
        Assert.True(parent.RawElapsed);
    }

    private static string Node(int id, string name, long? cpu, long elapsed, string children = "", int calls = 1)
    {
        var record = cpu == null ? "" : $"""
            <RunTimeInformation><RunTimeCountersPerThread Thread="0" ActualExecutions="{calls}"
                ActualExecutionMode="Row" ActualCPUms="{cpu}" ActualElapsedms="{elapsed}"/></RunTimeInformation>
            """;
        return $"<RelOp NodeId='{id}' PhysicalOp='{name}' Parallel='0'>{record}<Inputs>{children}</Inputs></RelOp>";
    }

    private static async Task<IReadOnlyList<OperatorAnalysis>> Analyse(string nodes, string flags = "", bool estimate = true)
    {
        var xml = $"""
            <ShowPlanXML><Batch><Statements><StmtSimple>
            <QueryPlan DegreeOfParallelism="1" {flags}><QueryTimeStats CpuTime="1002" ElapsedTime="1010"/>
              {nodes}
            </QueryPlan></StmtSimple></Statements></Batch></ShowPlanXML>
            """;
        var plan = await ShowPlanParser.ParseTextAsync(xml);
        return ResourceAnalyser.AnalyseStatement(plan.Statements.Single(), estimateInclusiveRows: estimate);
    }

    [Fact]
    public async Task NestedLoopsWithUnexecutedSeekDisplaysRawWithoutRankingAsSelf()
    {
        var inputs = Node(9, "Nested Loops", 372, 378) + Node(12, "Clustered Index Seek", 0, 0, calls: 0);
        var rows = await Analyse(Node(7, "Nested Loops", 372, 378, inputs), estimate: false);
        foreach (var scope in RankingMetric.TimeScopes.Take(2))
        {
            var card = scope.Rank(rows).First();
            Assert.Equal(7, card.Row.Operator.NodeId);
            Assert.Null(card.Position);
            Assert.Null(card.RelativeValue);
            Assert.Null(card.Cpu!.Value);
            Assert.Equal("Raw CPU", card.CpuLabel);
            Assert.Equal("Raw elapsed", card.ElapsedLabel);
            Assert.Equal(372, card.DisplayCpu!.Value);
            Assert.Equal(378, card.DisplayElapsed!.Value);
            Assert.Equal(MetricReliability.DirectlyReported, card.DisplayCpu.Reliability);
            Assert.Empty(scope.Rank(rows, true));
        }
        var estimated = await Analyse(Node(7, "Nested Loops", 372, 378, inputs));
        var branch = RankingMetric.TimeScopes[1].Rank(estimated)[0];
        Assert.False(branch.RawCpu);
        Assert.Equal(MetricReliability.Estimated, branch.DisplayCpu!.Reliability);
        Assert.True(RankingMetric.TimeScopes[0].Rank(estimated)[0].RawElapsed);
    }

    [Fact]
    public async Task InsertAndConcatenationCountEachDirectInputOnce()
    {
        var inputs = Node(2, "Filter", 372, 378, Node(3, "Table-valued function", 372, 378, calls: 2))
            + Node(4, "Table Scan", 335, 335) + Node(5, "Table Scan", 294, 296);
        var tree = Node(0, "Table Insert", 1002, 1010, Node(1, "Concatenation", 1001, 1009, inputs));
        var strict = await Analyse(tree, estimate: false);
        Assert.Null(strict[0].Timing.Cpu.SelfMs.Value);
        Assert.Null(strict[1].Timing.Elapsed.SubtreeMs.Value);
        Assert.Equal(372, strict[3].Timing.Cpu.SelfMs.Value);

        var rows = await Analyse(tree);
        Assert.Equal(1002, rows[0].Timing.Cpu.ReportedMs.Value);
        Assert.Equal(1002, rows[0].Timing.Cpu.SubtreeMs.Value);
        Assert.Equal(1, rows[0].Timing.Cpu.SelfMs.Value);
        Assert.Equal(1, rows[0].Timing.Elapsed.SelfMs.Value);
        Assert.Equal(0, rows[1].Timing.Cpu.SelfMs.Value);
        Assert.Equal(0, rows[1].Timing.Elapsed.SelfMs.Value);
        Assert.Equal(1009, rows[1].Timing.Elapsed.SubtreeMs.Value);
        Assert.Null(rows[2].Timing.Cpu.SelfMs.Value);
        Assert.Null(rows[0].Resources.StatementCpuPercent.Value);
        Assert.Null(rows[0].VerifiedSelfCpuMs);
        Assert.Equal(MetricReliability.Estimated, rows[0].Timing.Cpu.SelfMs.Reliability);
        Assert.Equal(MetricReliability.Estimated, rows[1].Timing.Elapsed.SubtreeMs.Reliability);
        Assert.Same(rows[3], RankingMetric.TimeScopes[0].Rank(rows)[0].Row);
        Assert.Same(rows[0], RankingMetric.TimeScopes[1].Rank(rows)[0].Row);
    }

    [Fact]
    public async Task CoverageGapsAffectOnlyDependentMetrics()
    {
        var missing = Node(1, "Compute Scalar", null, 0, Node(2, "Table Scan", 2, 4));
        var measured = Node(3, "Filter", 8, 12, Node(4, "Index Seek", 5, 6));
        var rows = await Analyse(Node(0, "Concatenation", 15, 18, missing + measured), "ExclusiveProfileTimeActive='false'");
        Assert.Null(rows[0].Timing.Cpu.SelfMs.Value);
        Assert.Equal(15, rows[0].Timing.Cpu.SubtreeMs.Value);
        Assert.Null(rows[1].Timing.Cpu.SelfMs.Value);
        Assert.Equal(2, rows[2].Timing.Cpu.SelfMs.Value);
        Assert.Equal(3, rows[3].Timing.Cpu.SelfMs.Value);
        Assert.Equal(MetricReliability.Derived, rows[3].Timing.Elapsed.SelfMs.Reliability);
    }

    [Fact]
    public async Task EstimatedSelfCpuCannotElevateDiagnosticPriority()
    {
        var tree = Node(0, "Filter", 999, 999, Node(1, "Table Scan", 1, 1));
        var row = (await Analyse(tree))[0];
        Assert.Equal(998, row.Timing.Cpu.SelfMs.Value);
        var context = new DiagnosticContext(1, row, row.Operator.Evidence);
        Assert.Equal(FindingPriority.Review, context.Priority);
        var confirmed = (await Analyse(tree, "ExclusiveProfileTimeActive='false'"))[0];
        Assert.Equal(FindingPriority.High, (context with { Row = confirmed }).Priority);
    }

    [Fact]
    public async Task EstimateNeverOverridesExclusiveMixedOrContradictoryEvidence()
    {
        var tree = Node(0, "Table Insert", 10, 14, Node(1, "Table Scan", 11, 12));
        var rows = await Analyse(tree);
        Assert.Null(rows[0].Timing.Cpu.SelfMs.Value);
        Assert.Equal(2, rows[0].Timing.Elapsed.SelfMs.Value);
        var malformed = await Analyse(tree, "ExclusiveProfileTimeActive='unknown'");
        Assert.Null(malformed[0].Timing.Elapsed.SelfMs.Value);
        var exclusive = await Analyse(tree, "ExclusiveProfileTimeActive='true'");
        Assert.Equal(10, exclusive[0].Timing.Cpu.SelfMs.Value);
        Assert.Null(exclusive[0].Timing.Elapsed.SubtreeMs.Value);
        var mixed = await Analyse(Node(0, "Filter", 15, 16,
            Node(1, "Table Scan", 11, 12).Replace("Row", "Batch")));
        Assert.Null(mixed[0].Timing.Cpu.SelfMs.Value);
    }
}
