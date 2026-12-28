using System.ComponentModel.DataAnnotations;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.ShowPlan;

namespace SqlPlanAnalyser.Tests;

public class StatementReviewTests
{
    private static async Task<string> Fixture()
    {
        using var reader = new StreamReader(typeof(StatementReviewTests).Assembly.GetManifestResourceStream(
            "SqlPlanAnalyser.Tests.Fixtures.StatementReview.sqlplan")!);
        return await reader.ReadToEndAsync();
    }

    private static IReadOnlyList<DiagnosticFinding> Check(PlanStatement s, DiagnosticThresholds? limits = null) =>
        DiagnosticEngine.Evaluate(s, ResourceAnalyser.AnalyseStatement(s), thresholds: limits);

    [Fact]
    public async Task DecodedClipboardTextPreservesStatementBoundariesAndZeroes()
    {
        var plan = await ShowPlanParser.ParseTextAsync(" \n<?xml version='1.0' encoding='utf-16'?>" + await Fixture());
        Assert.Equal(new[] { 1, 2, 3 }, plan.Statements.Select(s => s.Number));
        Assert.Equal(new[] { 1, 2, 1 }, plan.Statements.Select(s => s.Ordinal));
        var first = plan.Statements[0];
        Assert.Equal("FULL", first.Optimisation);
        Assert.Equal("TimeOut", first.EarlyAbort);
        Assert.True(first.RetrievedFromCache);
        Assert.Equal(new PlanWait("LCK_M_S", 75, 3), Assert.Single(Assert.Single(first.Queries).Waits));
        Assert.Empty(plan.Statements[1].Queries[0].Waits);
        var time = PlanTimeSummary.ForStatement(first);
        Assert.Equal(100, time.UdfCpuMs);
        Assert.Equal(120, time.UdfElapsedMs);
        Assert.Equal(0, PlanTimeSummary.ForStatement(plan.Statements[1]).CpuMs);
        var batches = PlanTimeSummary.ForBatches(plan.Statements).ToArray();
        Assert.Equal(2, batches.Length);
        Assert.Equal(1200, batches[0].CpuMs);
        Assert.Equal(1404, batches[0].ElapsedMs);
        Assert.Equal(6, batches[0].CompileCpuMs);
        Assert.Equal(10, batches[0].CompileElapsedMs);
        Assert.Null(batches[0].UdfCpuMs);
        Assert.Equal(100, batches[0].ReportedUdfCpuMs);
        Assert.Equal(1, batches[0].UdfCpuCount);
        Assert.Equal(2, batches[0].QueryCount);
        Assert.Null(batches[1].ReportedUdfElapsedMs);
        Assert.Null(batches[1].CpuMs);
        Assert.Null(PlanTimeSummary.Summarise(plan.Statements).ElapsedMs);
        Assert.Equal(2, RankingMetric.ReportedTimes.Count);
    }

    [Fact]
    public async Task WaitListKeepsEveryReportedTypeAndQuery()
    {
        var plan = await ShowPlanParser.ParseTextAsync("""
            <ShowPlanXML><Batch><Statements><StmtSimple>
              <QueryPlan><WaitStats><Wait WaitType="ASYNC_NETWORK_IO" WaitTimeMs="21" WaitCount="4"/>
                <Wait WaitType="PAGEIOLATCH_SH" WaitTimeMs="0" WaitCount="2"/></WaitStats></QueryPlan>
              <QueryPlan><WaitStats><Wait WaitType="NewType"/></WaitStats></QueryPlan>
            </StmtSimple><StmtSimple><QueryPlan><WaitStats>
              <Wait WaitType="PAGEIOLATCH_SH" WaitTimeMs="55"/></WaitStats></QueryPlan></StmtSimple>
            </Statements></Batch></ShowPlanXML>
            """);
        var waits = StatementWait.All(plan.Statements).ToArray();
        Assert.Equal(4, waits.Length);
        Assert.Equal(new PlanWait("ASYNC_NETWORK_IO", 21, 4), waits[0].Wait);
        Assert.Equal(0, waits[1].Wait.TimeMs);
        Assert.Null(waits[2].Wait.TimeMs);
        Assert.Equal(2, waits[2].QueryNumber);
        Assert.Same(plan.Statements[1], waits[3].Statement);
    }

    [Fact]
    public async Task RejectsUnrelatedXmlAndDtds()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => ShowPlanParser.ParseTextAsync("<Other/>"));
        await Assert.ThrowsAsync<System.Xml.XmlException>(() => ShowPlanParser.ParseTextAsync("<!DOCTYPE x><ShowPlanXML/>"));
    }

    [Fact]
    public async Task MeasuredWorkAndWarningsStayInScope()
    {
        var plan = await ShowPlanParser.ParseTextAsync(await Fixture());
        var findings = Check(plan.Statements[0]).ToDictionary(f => f.Kind);
        Assert.Equal(2, findings[FindingKind.KeyLookup].Context.Row!.Operator.NodeId);
        Assert.Equal(1, findings[FindingKind.Spool].Context.Row!.Operator.NodeId);
        Assert.Equal(0, findings[FindingKind.RepeatedLoops].Context.Row!.Operator.NodeId);
        Assert.Equal(FindingPriority.High, findings[FindingKind.RepeatedLoops].Priority);
        Assert.Equal(MetricReliability.Estimated, findings[FindingKind.ResidualPredicate].Reliability);
        Assert.Null(findings[FindingKind.ExcessiveGrant].Context.Row);
        Assert.Contains("[CustomerId]", findings[FindingKind.MissingIndex].Evidence);
        Assert.Empty(Check(plan.Statements[1]));
        Assert.Contains(Check(plan.Statements[2]), f => f.Kind == FindingKind.PossibleGrantShortfall && f.Context.Row == null);
    }

    [Fact]
    public async Task ConfigurableCutoffsAndValidation()
    {
        var s = (await ShowPlanParser.ParseTextAsync(await Fixture())).Statements[0];
        Assert.Empty(Check(s, new() { WorkReads = 10001, ExtraRows = 1200, UsedPercent = 12, IndexImpact = 66 }));
        Assert.DoesNotContain(Check(s, new() { InnerExecutions = 1001 }), f => f.Kind == FindingKind.RepeatedLoops);
        Assert.Throws<ValidationException>(() => Check(s, new() { SkewFactor = double.NaN }));
        Assert.Throws<ValidationException>(() => Check(s, new() { UsedPercent = 100 }));
        Assert.Throws<ValidationException>(() => Check(s, new() { HighReads = 0 }));
    }

    [Fact]
    public async Task SeekAloneAndReducedGrantAloneDoNotTriggerSpecificWarnings()
    {
        var xml = (await Fixture()).Replace("Lookup=\"1\"", "Lookup=\"false\"").Replace("Predicate>", "Other>")
            .Replace("<SpillToTempDb/>", "").Replace("Table Spool", "Index Spool");
        var plan = await ShowPlanParser.ParseTextAsync(xml);
        var findings = Check(plan.Statements[0]);
        Assert.Contains(findings, f => f.Kind == FindingKind.Spool);
        Assert.DoesNotContain(findings, f => f.Kind is FindingKind.KeyLookup or FindingKind.ResidualPredicate);
        Assert.Empty(Check(plan.Statements[2]));
    }

    [Fact]
    public async Task ReportedGrantWarningSurvivesStrictCutoffs()
    {
        var plan = await ShowPlanParser.ParseTextAsync((await Fixture()).Replace("<WaitStats>",
            "<Warnings><MemoryGrantWarning GrantWarningKind='Excessive Grant'/></Warnings><WaitStats>"));
        var finding = Assert.Single(Check(plan.Statements[0], new() { GrantKb = int.MaxValue }),
            f => f.Kind == FindingKind.ExcessiveGrant);
        Assert.Equal(MetricReliability.DirectlyReported, finding.Reliability);
    }
}
