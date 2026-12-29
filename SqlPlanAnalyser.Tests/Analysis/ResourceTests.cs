using System.Text;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.ShowPlan;

namespace SqlPlanAnalyser.Tests;

public class ResourceTests
{
    private const string Serial = "Thread='0' ActualExecutions='1' ActualRows='12' ActualRowsRead='48' ActualLogicalReads='7' ActualPhysicalReads='0' ActualCPUms='5' ActualElapsedms='9'";
    private const string First = "Thread='3' ActualExecutions='1' ActualRows='0' ActualCPUms='4' ActualElapsedms='7'";
    private const string Second = "Thread='7' ActualExecutions='1' ActualRows='8' ActualCPUms='4' ActualElapsedms='21'";

    private static async Task<ResourceMetrics> Measure(string counters = Serial, string estimate = "3",
        string queryCpu = "20", int dop = 1, string extra = "", string repeats = "EstimateRebinds='0' EstimateRewinds='0'")
    {
        var records = string.Join("", counters.Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(fields => $"<RunTimeCountersPerThread {fields} {(fields.Contains("ActualExecutionMode") ? "" : "ActualExecutionMode='Row'")}/>"));
        var xml = $"""
            <ShowPlanXML><BatchSequence><Batch><Statements><StmtSimple>
             <QueryPlan DegreeOfParallelism="{dop}">
              <QueryTimeStats CpuTime="{queryCpu}"/>
              <RelOp NodeId="0" PhysicalOp="Index Seek" Parallel="{(dop > 1 ? 1 : 0)}" EstimateRows="{estimate}" {repeats}>
               <RunTimeInformation>{records}</RunTimeInformation>
              </RelOp>
             </QueryPlan>{extra}
            </StmtSimple></Statements></Batch></BatchSequence></ShowPlanXML>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var statement = Assert.Single((await ShowPlanParser.ParseAsync(stream)).Statements);
        return Assert.Single(ResourceAnalyser.AnalyseStatement(statement)).Resources;
    }

    [Fact]
    public async Task SingleExecutionSeparatesReportedEstimatedAndDerived()
    {
        var m = await Measure();
        Assert.Equal(25d, m.StatementCpuPercent.Value);
        Assert.Equal(MetricReliability.DirectlyReported, m.Rows.Reliability);
        Assert.Equal(MetricReliability.Estimated, m.EstimatedRows.Reliability);
        Assert.Equal(MetricReliability.Derived, m.CardinalityErrorFactor.Reliability);
        Assert.Equal(4d, m.CardinalityErrorFactor.Value);
        Assert.Contains("Underestimate", m.CardinalityErrorFactor.Provenance);
        Assert.Equal(4d, m.RowsReadPerRow.Value);
        Assert.Equal(0L, m.PhysicalReads.Value);
        Assert.Null(m.RowSkew.Value);
    }

    [Fact]
    public async Task RepeatedCallsCompareAverageRowsAndPreserveReportedTimeScope()
    {
        var m = await Measure(Serial.Replace("Executions='1'", "Executions='4'"), estimate: "6");
        Assert.Equal(4L, m.Executions.Value);
        Assert.Equal(12L, m.Rows.Value);
        Assert.Equal(3d, m.RowsPerExecution.Value);
        Assert.Equal(2d, m.CardinalityErrorFactor.Value);
        Assert.Contains("Overestimate", m.CardinalityErrorFactor.Provenance);
        Assert.Equal(12d, m.RowsReadPerExecution.Value);
        Assert.Equal(1.75, m.LogicalReadsPerExecution.Value);
        Assert.Equal(0d, m.PhysicalReadsPerExecution.Value);
        Assert.Equal(1.25, m.ReportedCpuMsPerExecution.Value);
        Assert.Equal(2.25, m.ReportedElapsedMsPerExecution.Value);
        Assert.Null(m.StatementCpuPercent.Value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("4")]
    [InlineData("-1")]
    [InlineData("")]
    public async Task RejectsNonpositiveMissingOrInconsistentCpuDenominator(string queryCpu)
    {
        var m = await Measure(queryCpu: queryCpu);
        Assert.Null(m.StatementCpuPercent.Value);
        Assert.NotNull(m.StatementCpuPercent.UnavailableReason);
    }

    [Fact]
    public async Task MultipleQueryPlansDoNotSupplyOneStatementDenominator()
    {
        var m = await Measure(extra: "<QueryPlan><QueryTimeStats CpuTime='5'/></QueryPlan>");
        Assert.Null(m.StatementCpuPercent.Value);
        Assert.Equal(12L, m.Rows.Value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1e-320")]
    [InlineData("")]
    public async Task InvalidOrUnrepresentableRatiosAreUnavailable(string estimate)
    {
        var m = await Measure(estimate: estimate);
        Assert.Null(m.CardinalityErrorFactor.Value);
        Assert.NotNull(m.CardinalityErrorFactor.UnavailableReason);
    }

    [Fact]
    public async Task ZeroRowsRemainVisibleWithoutInventingRatios()
    {
        var m = await Measure(Serial.Replace("Rows='12'", "Rows='0'").Replace("CPUms='5'", "CPUms='0'"));
        Assert.Equal(0d, m.StatementCpuPercent.Value);
        Assert.Equal(0d, m.RowsPerExecution.Value);
        Assert.Equal(48L, m.RowsRead.Value);
        Assert.Null(m.RowsReadPerRow.Value);
        Assert.Null(m.CardinalityErrorFactor.Value);
    }

    [Fact]
    public async Task MissingAndNegativeCountersStayIndependent()
    {
        var m = await Measure("Thread='0' ActualRows='2' ActualRowsRead='1' ActualLogicalReads='-1'");
        Assert.Equal(2L, m.Rows.Value);
        Assert.Null(m.RowsReadPerRow.Value);
        Assert.Null(m.LogicalReads.Value);
        Assert.Null(m.PhysicalReads.Value);
        Assert.Null(m.RowsPerExecution.Value);
        Assert.Null(m.ReportedElapsedMsPerExecution.Value);
        var skipped = await Measure("Thread='0' ActualRows='0' ActualExecutions='0'");
        Assert.Null(skipped.RowsPerExecution.Value);
        Assert.Equal(0L, skipped.Rows.Value);
    }

    [Fact]
    public async Task ParallelMetricsIncludeZeroRowsAndExcludeCoordinatorOffset()
    {
        var m = await Measure(First + "|" + Second + "|Thread='0' ActualExecutions='0' ActualElapsedms='999' ActualCPUms='0'", "8", dop: 2);
        Assert.Equal(8L, m.Rows.Value);
        Assert.Equal(40d, m.StatementCpuPercent.Value);
        Assert.Equal(2d, m.RowSkew.Value);
        Assert.Equal(1d, m.CpuSkew.Value);
        Assert.Equal(1.5, m.ElapsedSkew.Value);
        Assert.Null(m.Executions.Value);
        Assert.Null(m.RowsPerExecution.Value);
        Assert.Equal(1d, m.CardinalityErrorFactor.Value);
        Assert.Equal(MetricReliability.Estimated, m.CardinalityErrorFactor.Reliability);
    }

    [Fact]
    public async Task MissingWorkerFieldAndUnknownPassCountDoNotAffectOtherCounters()
    {
        var m = await Measure(First + "|" + Second.Replace("ActualCPUms='4'", ""), dop: 2, repeats: "");
        Assert.Null(m.CpuSkew.Value);
        Assert.Null(m.StatementCpuPercent.Value);
        Assert.Null(m.CardinalityErrorFactor.Value);
        Assert.Equal(2d, m.RowSkew.Value);
        Assert.Equal(1.5, m.ElapsedSkew.Value);
    }

    [Theory]
    [InlineData(First)]
    [InlineData(First + "|" + First)]
    [InlineData(First + "|ActualRows='5'")]
    [InlineData(First + "|" + Second + "|Thread='0' ActualExecutions='1'")]
    public async Task RejectsInconsistentWorkerSets(string records)
    {
        var m = await Measure(records, dop: 2);
        Assert.Null(m.Rows.Value);
        Assert.Null(m.RowSkew.Value);
        Assert.Null(m.CpuSkew.Value);
        Assert.NotNull(m.RowSkew.UnavailableReason);
    }

    [Fact]
    public async Task OverflowZeroMeanAndNonparticipationAreNotBalancedSkew()
    {
        var overflow = await Measure(First.Replace("Rows='0'", $"Rows='{long.MaxValue}'") + "|" + Second, dop: 2);
        Assert.Null(overflow.Rows.Value);
        Assert.Null(overflow.RowSkew.Value);
        var zero = await Measure(First + "|" + Second.Replace("Rows='8'", "Rows='0'"), dop: 2);
        Assert.Equal(0L, zero.Rows.Value);
        Assert.Null(zero.RowSkew.Value);
        var idle = await Measure(First.Replace("Executions='1'", "Executions='0'") + "|" + Second, dop: 2);
        Assert.Null(idle.RowSkew.Value);
        Assert.Null(idle.CardinalityErrorFactor.Value);
    }

    [Fact]
    public async Task ConflictingWorkerModesOnlyBlockTimingSkew()
    {
        var metrics = await Measure(First + "|" + Second + " ActualExecutionMode='Batch'", dop: 2);
        Assert.Equal(2d, metrics.RowSkew.Value);
        Assert.Null(metrics.CpuSkew.Value);
        Assert.Null(metrics.ElapsedSkew.Value);
    }

    [Fact]
    public async Task EstimatedPlanRetainsEstimateWithNoRuntimeValues()
    {
        var m = await Measure("");
        Assert.Equal(3d, m.EstimatedRows.Value);
        Assert.Null(m.Rows.Value);
        Assert.Null(m.CardinalityErrorFactor.Value);
        Assert.NotNull(m.StatementCpuPercent.UnavailableReason);
    }
}
