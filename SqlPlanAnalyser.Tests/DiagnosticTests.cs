using System.Text;
using SqlPlanAnalyser.Analysis;
using SqlPlanAnalyser.ShowPlan;

namespace SqlPlanAnalyser.Tests;

public class DiagnosticTests
{
    private static async Task<IReadOnlyList<DiagnosticFinding>> Check(string counters = "", string estimate = "100",
        string local = "", string warnings = "", int dop = 1)
    {
        var xml = $"""
            <ShowPlanXML><BatchSequence><Batch><Statements><StmtSimple>
              <QueryPlan DegreeOfParallelism="{dop}">
                <Warnings>{warnings}</Warnings>
                <RelOp NodeId="7" PhysicalOp="Index Scan" EstimateRows="{estimate}" Parallel="{(dop > 1 ? 1 : 0)}">
                  <RunTimeInformation>{counters}</RunTimeInformation>
                  {local}
                </RelOp>
              </QueryPlan>
            </StmtSimple></Statements></Batch></BatchSequence></ShowPlanXML>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var statement = Assert.Single((await ShowPlanParser.ParseAsync(input)).Statements);
        return DiagnosticEngine.Evaluate(statement, ResourceAnalyser.AnalyseStatement(statement));
    }

    private static string Worker(long rows, long? read = null, int executions = 1, int thread = 0, int cpu = 0, int elapsed = 0)
        => $"<RunTimeCountersPerThread Thread='{thread}' ActualExecutionMode='Row' ActualExecutions='{executions}' " +
           $"ActualRows='{rows}' ActualRowsRead='{read}' ActualCPUms='{cpu}' ActualElapsedms='{elapsed}'/>";

    [Fact]
    public async Task FixtureCoversAllFiveRulesWithOperatorScopeAndReliability()
    {
        using var input = typeof(DiagnosticTests).Assembly.GetManifestResourceStream(
            "SqlPlanAnalyser.Tests.Fixtures.Diagnostics.sqlplan")!;
        var statement = Assert.Single((await ShowPlanParser.ParseAsync(input)).Statements);
        var rows = ResourceAnalyser.AnalyseStatement(statement);
        var findings = DiagnosticEngine.Evaluate(statement, rows);
        Assert.Equal(5, findings.Count);
        Assert.Equal(5, findings.Select(f => f.Kind).Distinct().Count());
        var spill = Assert.Single(findings, f => f.Kind == FindingKind.Spill);
        Assert.Same(rows[0], spill.Context.Row);
        Assert.Equal(FindingPriority.High, spill.Priority);
        Assert.Contains("WritesToTempDb", spill.Evidence);
        Assert.All(findings.Where(f => f != spill), f => Assert.Same(rows[1], f.Context.Row));
        var conversion = findings.Single(f => f.Kind == FindingKind.ImplicitConversion);
        Assert.Contains("Predicate", conversion.Evidence);
        Assert.Equal(MetricReliability.DirectlyReported, conversion.Reliability);
        Assert.Equal(MetricReliability.Estimated, findings.Single(f => f.Kind == FindingKind.CardinalityError).Reliability);
        var skew = findings.Single(f => f.Kind == FindingKind.WorkerSkew);
        Assert.Contains("CPU", skew.Evidence);
        Assert.Contains("Output rows", skew.Evidence);
        Assert.Contains("thread 1", skew.Evidence);
        Assert.DoesNotContain("thread 0", skew.Evidence);
        Assert.DoesNotContain("elapsed", skew.Evidence);
        Assert.Equal(1, findings[0].Context.Row!.Operator.NodeId);
        Assert.Empty(DiagnosticEngine.Evaluate(statement, rows, rules: []));
        Assert.Throws<OperationCanceledException>(() => DiagnosticEngine.Evaluate(statement, rows, new CancellationToken(true)));
    }

    [Fact]
    public async Task NormalisesRepeatedExecutionsAndIgnoresSmallDifferences()
    {
        Assert.Empty(await Check(Worker(10_000, executions: 100)));
        Assert.Empty(await Check(Worker(1), "50"));
        Assert.Empty(await Check(Worker(999), "100"));
        Assert.Empty(await Check(Worker(0, executions: 0)));
        Assert.Empty(await Check());
        var result = Assert.Single(await Check(Worker(10_000, executions: 10)));
        Assert.Contains("underestimate", result.Title);
        Assert.Equal(MetricReliability.Derived, result.Reliability);
    }

    [Fact]
    public async Task ZeroOutputAllowsEvidenceWithoutAnInfiniteMultiplier()
    {
        var findings = await Check(Worker(0, 1000));
        Assert.Contains(findings, f => f.Kind == FindingKind.CardinalityError && f.Title.Contains("overestimate"));
        Assert.Contains(findings, f => f.Kind == FindingKind.ExcessiveRowsRead && f.Evidence.Contains("No rows"));
        Assert.All(findings, f => Assert.DoesNotContain("Infinity", f.Evidence));
        Assert.Empty(await Check(Worker(0, 999), "0"));
    }

    [Theory]
    [InlineData(100, 1099, false)]
    [InlineData(100, 1100, true)]
    [InlineData(200, 1999, false)]
    [InlineData(200, 2000, true)]
    [InlineData(200, 1, false)]
    public async Task ReadRatioAndSurplusMustBothQualify(int output, int read, bool expected)
    {
        var findings = await Check(Worker(output, read));
        Assert.Equal(expected, findings.Any(f => f.Kind == FindingKind.ExcessiveRowsRead));
    }

    [Fact]
    public async Task QueryWarningsDoNotBecomeOperatorWarningsOrFlagExplicitConversions()
    {
        var explicitOnly = "<PlanAffectingConvert ConvertIssue='Cardinality Estimate' Expression='CONVERT(int,x,0)'/>";
        var implicitWarning = "<PlanAffectingConvert ConvertIssue='Seek Plan' Expression='CONVERT_IMPLICIT(int,x,0)'/>";
        var result = Assert.Single(await Check(warnings: explicitOnly + implicitWarning + implicitWarning,
            local: "<ScalarOperator><Convert Implicit='false'/></ScalarOperator>"));
        Assert.Null(result.Context.Row);
        Assert.Equal(1, result.Context.QueryNumber);
        Assert.Contains("Seek Plan", result.Evidence);
        Assert.DoesNotContain("Cardinality Estimate", result.Evidence);
        Assert.Empty(await Check(warnings: explicitOnly));
    }

    [Fact]
    public async Task ProjectionConversionsAreInformational()
    {
        var result = Assert.Single(await Check(local: "<ScalarOperator><Convert Implicit='true' DataType='money'/></ScalarOperator>"));
        Assert.Equal(FindingPriority.Information, result.Priority);
        Assert.Contains("money", result.Evidence);
    }

    [Theory]
    [InlineData("HashSpillDetails")]
    [InlineData("SortSpillDetails")]
    [InlineData("ExchangeSpillDetails")]
    [InlineData("SpillOccurred")]
    [InlineData("SpillToTempDb")]
    public async Task SupportsOptionalSpillDetails(string element)
    {
        var result = Assert.Single(await Check(local: $"<Warnings><{element}/></Warnings>"));
        Assert.Equal(FindingKind.Spill, result.Kind);
        Assert.Contains(element, result.Source);
        Assert.Empty(await Check(local: "<Warnings><SpillOccurred Detail='false'/></Warnings>"));
    }

    [Fact]
    public async Task RequiresCompleteAndMaterialWorkerEvidence()
    {
        var one = Worker(1000, thread: 1);
        Assert.Empty(await Check(one, dop: 2));
        Assert.Empty(await Check(one + one, dop: 2));
        Assert.Empty(await Check(one + Worker(1000, thread: 2), dop: 2));
        Assert.Empty(await Check(Worker(999, thread: 1) + Worker(0, thread: 2), dop: 2));
        var result = Assert.Single(await Check(Worker(10, thread: 1, elapsed: 200) + Worker(10, thread: 2), dop: 2));
        Assert.Contains("elapsed", result.Evidence);
        Assert.DoesNotContain("CPU", result.Evidence);
    }
}
