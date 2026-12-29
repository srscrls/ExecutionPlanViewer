using System.Text;
using System.Xml;
using System.Xml.Linq;
using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.ShowPlan;

namespace SqlPlanAnalyser.Tests;

public class ParserTests
{
    private static async Task<ExecutionPlan> Load(string name)
    {
        using var stream = typeof(ParserTests).Assembly.GetManifestResourceStream($"SqlPlanAnalyser.Tests.Fixtures.{name}.sqlplan")!;
        return await ShowPlanParser.ParseAsync(stream);
    }

    [Fact]
    public async Task KeepsProcedureStatementsAndBatchesSeparate()
    {
        var plan = await Load("Estimated");
        Assert.Equal(new[] { 1, 1, 1, 2 }, plan.Statements.Select(s => s.BatchNumber));
        Assert.Empty(plan.Statements[0].Operators);
        var seek = Assert.Single(plan.Statements[1].Operators);
        Assert.Equal("Index Seek", seek.Physical);
        Assert.False(seek.Parallel);
        Assert.Empty(seek.Counters);
        Assert.Contains("SeekPredicateNew", Assert.Single(seek.Predicates));
        Assert.Null(Assert.Single(plan.Statements[2].Operators).Parent);
    }

    [Fact]
    public async Task RetainsUnknownXmlAndLinksChildrenWithoutRequiringIds()
    {
        var root = (await Load("Estimated")).Statements.Last().Operators.First();
        Assert.Null(root.NodeId);
        Assert.Equal(0d, root.EstimatedRows);
        Assert.Equal(new int?[] { 8, 9 }, root.Children.Select(c => c.NodeId));
        Assert.All(root.Children, child => Assert.Same(root, child.Parent));
        Assert.Contains("retained", XElement.Parse(root.ReadXml()).ToString());
    }

    [Fact]
    public async Task SeparatesQueryAndOperatorMetadata()
    {
        var statement = Assert.Single((await Load("Actual")).Statements);
        var query = Assert.Single(statement.Queries);
        Assert.Equal(2, query.DegreeOfParallelism);
        Assert.Equal(14L, query.CpuMs);
        Assert.Equal(10L, query.ElapsedMs);
        Assert.Equal("1024", query.MemoryGrant!["GrantedMemory"]);
        var root = statement.Operators[0];
        Assert.Equal(125d, root.EstimatedRows);
        Assert.Null(root.Table);
        Assert.Empty(root.Counters);
        Assert.Empty(root.Predicates);
        Assert.Contains("SpillToTempDb", Assert.Single(root.Warnings));
        var scan = Assert.Single(root.Children);
        Assert.Equal("[Items]", scan.Table);
        Assert.Equal("Id", Assert.Single(scan.OutputColumns));
        Assert.Contains("Implicit", Assert.Single(scan.Warnings));
        Assert.Single(scan.Predicates);
    }

    [Fact]
    public async Task KeepsThreadCountersAndDistinguishesZeroFromMissing()
    {
        var counters = (await Load("Actual")).Statements[0].Operators[1].Counters;
        Assert.Equal(2, counters.Count);
        Assert.Equal(5L, counters[0].CpuMs);
        Assert.Equal(6L, counters[0].ElapsedMs);
        Assert.Equal("Batch", counters[0].ExecutionMode);
        Assert.Equal(0L, counters[0].PhysicalReads);
        Assert.Equal(0L, counters[1].Rows);
        Assert.Null(counters[1].PhysicalReads);
        Assert.Null(counters[1].ElapsedMs);
    }

    [Theory]
    [InlineData("<Other/>")]
    [InlineData("<ShowPlanXML/>")]
    public async Task RejectsDocumentsWithoutPlans(string xml)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        await Assert.ThrowsAsync<InvalidDataException>(() => ShowPlanParser.ParseAsync(input));
    }

    [Theory]
    [InlineData("<ShowPlanXML>")]
    [InlineData("<!DOCTYPE ShowPlanXML><ShowPlanXML/>")]
    public async Task RejectsMalformedXmlAndDtd(string xml)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        await Assert.ThrowsAsync<XmlException>(() => ShowPlanParser.ParseAsync(input));
    }

    [Fact]
    public async Task HonorsCancellation()
    {
        using var input = new MemoryStream("<ShowPlanXML/>"u8.ToArray());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ShowPlanParser.ParseAsync(input, new CancellationToken(true)));
    }
}
