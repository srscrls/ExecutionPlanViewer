using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.ShowPlan;

namespace SqlPlanAnalyser.Tests;

public class PlanCoverageTests
{
    [Fact]
    public async Task MixedDocumentSeparatesMissingTimesFromMeasuredZeroAndEstimatedCost()
    {
        using var stream = typeof(PlanCoverageTests).Assembly.GetManifestResourceStream(
            "SqlPlanAnalyser.Tests.Fixtures.Coverage.sqlplan")!;
        var plan = await ShowPlanParser.ParseAsync(stream);
        var coverage = new PlanCoverage(plan.Statements);
        Assert.True(coverage.HasRuntime);
        Assert.True(coverage.HasEstimateOnlyQueries);
        var actual = ResourceAnalyser.AnalyseStatement(plan.Statements[0]);
        Assert.True(actual[0].MissingCpuTime);
        Assert.True(actual[0].MissingElapsedTime);
        Assert.Null(actual[0].Timing.Cpu.SelfMs.Value);
        Assert.Null(actual[0].Resources.StatementCpuPercent.Value);
        Assert.False(actual[1].MissingCpuTime);
        Assert.Equal(0, actual[1].Timing.Cpu.SelfMs.Value);
        var ranked = RankingMetric.TimeScopes[0].Rank(actual);
        Assert.Null(ranked[1].Position);
        Assert.Null(ranked[1].RelativeValue);
        Assert.True(new PlanCoverage([plan.Statements[1]]).EstimatedOnly);
        var estimates = ResourceAnalyser.AnalyseStatement(plan.Statements[1]);
        Assert.All(estimates, row => Assert.False(row.MissingElapsedTime));
        var costs = RankingMetric.EstimatedCost.Rank(estimates);
        Assert.Equal(.45, costs[0].NumericValue);
        Assert.Equal(.125, costs[1].NumericValue);
        Assert.Equal(MetricReliability.Estimated, costs[1].Row.EstimatedCost.Reliability);
    }

    [Fact]
    public async Task EqualQueriesDoNotShareEvidenceAndNoCostIsInvented()
    {
        var plan = await ShowPlanParser.ParseTextAsync("""
            <ShowPlanXML><Batch><Statements><StmtCursor>
             <QueryPlan><RelOp NodeId="0"><RunTimeInformation>
              <RunTimeCountersPerThread Thread="0" ActualRows="0" ActualElapsedms="0"/>
             </RunTimeInformation></RelOp></QueryPlan>
             <QueryPlan><RelOp NodeId="0"/></QueryPlan>
             <QueryPlan><QueryTimeStats CpuTime="0"/><RelOp NodeId="0"/></QueryPlan>
            </StmtCursor></Statements></Batch></ShowPlanXML>
            """);
        var rows = ResourceAnalyser.AnalyseStatement(plan.Statements.Single());
        Assert.True(rows[0].MissingCpuTime);
        Assert.False(rows[0].MissingElapsedTime);
        Assert.False(rows[1].HasRuntime);
        Assert.Null(rows[1].EstimatedCost.Value);
        Assert.True(rows[2].MissingElapsedTime);
    }
}
