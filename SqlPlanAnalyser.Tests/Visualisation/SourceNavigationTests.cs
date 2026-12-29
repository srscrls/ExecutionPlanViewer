using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.ShowPlan;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Tests;

public class SourceNavigationTests
{
    [Fact]
    public async Task OuterReferencesRespectCorrelatedAndShadowedAliasesAndStatementBoundaries()
    {
        var plan = await ShowPlanParser.ParseTextAsync("""
            <ShowPlanXML><Batch><Statements><StmtSimple><QueryPlan>
              <RelOp PhysicalOp="Nested Loops" LogicalOp="Inner Join"><NestedLoops>
                <OuterReferences><ColumnReference Table="[Items]" Alias="[i]" Column="Ref"/></OuterReferences>
                <RelOp PhysicalOp="Index Seek"/><RelOp PhysicalOp="Table Scan"/>
              </NestedLoops></RelOp>
            </QueryPlan></StmtSimple><StmtSimple StatementText="sibling"/></Statements></Batch></ShowPlanXML>
            """);
        const string sql = """
            SELECT i.Ref FROM Items i WHERE EXISTS (SELECT 1 FROM Details d WHERE d.Id = [i].[Ref])
              AND EXISTS (SELECT 1 FROM Other i WHERE i.Ref = 2);
            SELECT i.Ref FROM Other i;
            """;
        var statement = plan.Statements[0] with { Sql = sql };
        var xml = statement.ReadXml!(default);
        Assert.Contains("Index Seek", xml);
        Assert.DoesNotContain("sibling", xml);
        var link = new SqlNavigation(statement).Locate(statement.Operators[0]);
        Assert.Equal(new[] { "i.Ref", "[i].[Ref]" }, link.Candidates.Select(r => sql.Substring(r.Start, r.Length)));
    }

    [Fact]
    public async Task JoinOutputsUseQualifiedProjectionsInTheBestMatchingScope()
    {
        const string sql = """
            SELECT SUM(a.Amount), 0 FROM dbo.Items a
            UNION ALL
            SELECT SUM([a].[Amount]), SUM(IIF(b.Active = 1, a.Amount, Amount))
            FROM dbo.Items a JOIN dbo.Flags b ON a.Id = b.Id
            UNION ALL
            SELECT SUM(a.Amount), MAX(b.Active) FROM dbo.Other a JOIN dbo.Unrelated b ON a.Id = b.Id
            """;
        var plan = await ShowPlanParser.ParseTextAsync("""
            <ShowPlanXML><Batch><Statements><StmtSimple><QueryPlan>
              <RelOp PhysicalOp="Hash Match" LogicalOp="Right Outer Join">
                <OutputList>
                  <ColumnReference Table="[Items]" Schema="[dbo]" Alias="[a]" Column="Amount"/>
                  <ColumnReference Table="[Flags]" Alias="[b]" Column="Active"/>
                </OutputList>
                <RelOp PhysicalOp="Table Scan"><OutputList><ColumnReference Column="Id"/></OutputList></RelOp>
                <RelOp PhysicalOp="Table Scan"/>
              </RelOp>
            </QueryPlan></StmtSimple></Statements></Batch></ShowPlanXML>
            """);
        var statement = plan.Statements.Single() with { Sql = sql };
        var join = statement.Operators[0];
        Assert.Equal(new[] { "Amount", "Active" }, join.OutputColumns);
        Assert.Equal("[Flags]", join.OutputReferences[1].Table);
        var link = new SqlNavigation(statement).Locate(join);
        string Text(SqlRange span) => sql.Substring(span.Start, span.Length);
        Assert.Equal(new[] { "[a].[Amount]", "b.Active", "a.Amount" }, link.Outputs.Select(Text));
        Assert.Equal("Amount", Text(Assert.Single(link.Candidates)));
        Assert.All(link.Locations, span => Assert.InRange(span.Start,
            sql.IndexOf("UNION", StringComparison.Ordinal), sql.LastIndexOf("UNION", StringComparison.Ordinal)));
        Assert.Equal(link.Locations.OrderBy(r => r.Start), link.Locations);

        var repeated = statement with { Sql = sql + " UNION ALL " + sql };
        var ties = new SqlNavigation(repeated).Locate(join);
        Assert.Equal(6, ties.Outputs.Count);
        Assert.Equal(2, ties.Candidates.Count);
    }

    private static async Task<ExecutionPlan> Load()
    {
        using var stream = typeof(SourceNavigationTests).Assembly.GetManifestResourceStream(
            "SqlPlanAnalyser.Tests.Fixtures.SourceLinks.sqlplan")!;
        return await ShowPlanParser.ParseAsync(stream);
    }

    [Fact]
    public async Task LinksSelfJoinByAliasEvenWithReversedInputs()
    {
        var statement = (await Load()).Statements[0];
        var navigation = new SqlNavigation(statement);
        string Text(SqlLink span) => statement.Sql!.Substring(span.Start, span.Length);
        Assert.Equal("b.ParentId = a.Id", Text(navigation.Locate(statement.Operators[0])));
        Assert.Equal("dbo.Items", Text(navigation.Locate(statement.Operators[1])));
        var seek = navigation.Locate(statement.Operators[2]);
        Assert.Equal("[dbo].[Items]", Text(seek));
        Assert.True(seek.HasColumn);
        Assert.Equal("a.Code", statement.Sql!.Substring(seek.ColumnStart, seek.ColumnLength));
        Assert.Contains(navigation.Tokens, t => t.IsKeyword());
    }

    [Theory]
    [InlineData("SELECT * FROM sales.Items a JOIN sales.Items b ON a.Id = b.Id")]
    [InlineData("SELECT 'sales.Items' /* FROM sales.Items */")]
    [InlineData("SELECT * FROM other.Items")]
    [InlineData("WITH Items AS (SELECT 1 AS Id) SELECT * FROM Items")]
    [InlineData("SELECT * FROM sales.Items WHERE (")]
    [InlineData("")]
    public async Task DoesNotGuessAtAmbiguousOrMissingReferences(string sql)
    {
        var statement = (await Load()).Statements[1] with { Sql = sql };
        Assert.Equal(0, new SqlNavigation(statement).Locate(statement.Operators[0]).Length);
    }

    [Fact]
    public async Task RepeatedColumnAndMissingJoinEvidenceLeaveNoStaleLink()
    {
        var statement = (await Load()).Statements[0];
        var changed = statement with { Sql = "SELECT * FROM dbo.Items a WHERE a.Code = 1 OR a.Code = 2" };
        var nav = new SqlNavigation(changed);
        Assert.False(nav.Locate(changed.Operators[2]).HasColumn);
        Assert.Equal(2, nav.Locate(changed.Operators[2]).Candidates.Count);
        Assert.Equal(0, nav.Locate(changed.Operators[0]).Length);
        Assert.Equal(0, nav.Locate(null).Length);
    }

    [Theory]
    [InlineData("Index Seek")]
    [InlineData("Clustered Index Scan")]
    [InlineData("Index Scan")]
    public async Task ProjectionIsNotAPredicateTarget(string physical)
    {
        var plan = await ShowPlanParser.ParseTextAsync($"""
            <ShowPlanXML><Batch><Statements><StmtSimple StatementText="SELECT t.Code FROM dbo.Items t">
             <QueryPlan><RelOp PhysicalOp="{physical}"><IndexScan><Object Table="[Items]" Alias="[t]"/>
              <Predicate><ScalarOperator ScalarString="[t].[Code]=(1)"><Identifier><ColumnReference Column="Code"/></Identifier></ScalarOperator></Predicate>
             </IndexScan></RelOp></QueryPlan>
            </StmtSimple></Statements></Batch></ShowPlanXML>
            """);
        var statement = Assert.Single(plan.Statements);
        var link = new SqlNavigation(statement).Locate(Assert.Single(statement.Operators));
        Assert.Equal("dbo.Items", statement.Sql!.Substring(link.Start, link.Length));
        Assert.Equal("[t].[Code]=(1)", statement.Operators.Single().PredicateText);
        Assert.False(link.HasColumn);
    }

    [Theory]
    [InlineData("Nested Loops")]
    [InlineData("Merge Join")]
    public async Task JoinLinksRequireBothInputAliases(string physical)
    {
        var plan = await ShowPlanParser.ParseTextAsync($"""
            <ShowPlanXML><Batch><Statements><StmtSimple StatementText="SELECT a.Id FROM A a JOIN B b ON a.Id = b.Id">
             <QueryPlan><RelOp PhysicalOp="{physical}" LogicalOp="Inner Join">
              <RelOp PhysicalOp="Index Scan"><IndexScan><Object Table="A" Alias="a"/></IndexScan></RelOp>
              <RelOp PhysicalOp="Index Seek"><IndexScan><Object Table="B" Alias="b"/></IndexScan></RelOp>
             </RelOp></QueryPlan>
            </StmtSimple></Statements></Batch></ShowPlanXML>
            """);
        var statement = Assert.Single(plan.Statements);
        var link = new SqlNavigation(statement).Locate(statement.Operators[0]);
        Assert.Equal("a.Id = b.Id", statement.Sql!.Substring(link.Start, link.Length));
        var other = statement with { Sql = statement.Sql.Replace("b.Id", "1") };
        Assert.Equal(0, new SqlNavigation(other).Locate(other.Operators[0]).Length);
    }

    [Fact]
    public async Task FormattedDocumentUsesElementIdentityAcrossBatches()
    {
        var plan = await Load();
        var xml = plan.ReadXml!(default);
        var lines = xml.Text.ReplaceLineEndings("\n").Split('\n');
        var first = plan.Statements[0];
        var second = plan.Statements[1];
        Assert.Contains("Hash Match", lines[xml.OperatorLines[first.Operators[0]] - 1]);
        Assert.Contains("Index Scan", lines[xml.OperatorLines[second.Operators[0]] - 1]);
        Assert.Contains("sales.Items", lines[xml.StatementLines[second] - 1]);
        Assert.Contains("FutureProperty", xml.Text);
        Assert.Equal(4, xml.OperatorLines.Count);
        Assert.Throws<OperationCanceledException>(() => plan.ReadXml(new CancellationToken(true)));
        Assert.Throws<OperationCanceledException>(() => new SqlNavigation(first, new CancellationToken(true)));
    }

    [Fact]
    public async Task NestedStatementsAndMinifiedPrefixedXmlKeepTheirOwnLocations()
    {
        var plan = await ShowPlanParser.ParseTextAsync("""
            <s:ShowPlanXML xmlns:s="urn:showplan"><s:Batch><s:Statements><s:StmtSimple><s:StoredProc><s:Statements><s:StmtSimple><s:QueryPlan><s:RelOp PhysicalOp="Sort"/></s:QueryPlan></s:StmtSimple></s:Statements></s:StoredProc></s:StmtSimple></s:Statements></s:Batch></s:ShowPlanXML>
            """);
        var xml = plan.ReadXml!(default);
        Assert.True(xml.StatementLines[plan.Statements[0]] < xml.StatementLines[plan.Statements[1]]);
        Assert.Contains("s:RelOp", xml.Text.Split('\n')[xml.OperatorLines[plan.Statements[1].Operators[0]] - 1]);
    }
}
