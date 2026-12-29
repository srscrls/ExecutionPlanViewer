using SqlPlanAnalyser.ShowPlan;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Tests;

public class PredicateNavigationTests
{
    private const string Range = "i.Stamp >= @start AND i.Stamp < @end";
    private const string Branch = "SELECT i.Id FROM dbo.Items i WHERE ";

    private static async Task<SqlLink> Locate(string sql)
    {
        static string Compare(string op, string parameter) => $"""
            <Compare CompareOp="{op}">
              <ScalarOperator><Identifier><ColumnReference Table="[Items]" Alias="[i]" Column="Stamp"/></Identifier></ScalarOperator>
              <ScalarOperator><Identifier><ColumnReference Column="ConstExpr1">
                <ScalarOperator><Convert Implicit="true"><ScalarOperator><Identifier>
                  <ColumnReference Column="{parameter}"/>
                </Identifier></ScalarOperator></Convert></ScalarOperator>
              </ColumnReference></Identifier></ScalarOperator>
            </Compare>
            """;
        var plan = await ShowPlanParser.ParseTextAsync($"""
            <ShowPlanXML><Batch><Statements><StmtSimple><QueryPlan>
              <RelOp PhysicalOp="Clustered Index Scan"><IndexScan>
                <Object Schema="[dbo]" Table="[Items]" Alias="[i]"/>
                <Predicate><ScalarOperator><Logical Operation="AND">
                  <ScalarOperator>{Compare("GE", "@start")}</ScalarOperator>
                  <ScalarOperator>{Compare("LT", "@end")}</ScalarOperator>
                </Logical></ScalarOperator></Predicate>
              </IndexScan></RelOp>
            </QueryPlan></StmtSimple></Statements></Batch></ShowPlanXML>
            """);
        var statement = plan.Statements.Single() with { Sql = sql };
        var scan = statement.Operators.Single();
        Assert.Equal(2, scan.ParameterComparisons.Count);
        return new SqlNavigation(statement).Locate(scan);
    }

    [Fact]
    public async Task TruncatedCaptureLinksBothRangePredicatesInOneUnionBranch()
    {
        var sql = Branch + "i.Stamp > @start AND i.Stamp < @end UNION ALL " +
            Branch + Range + " UNION ALL " + Branch + "i.Stamp >= @other AND i.Stamp < @end";
        var procedure = new ProcedureSource("CREATE PROC dbo.Review AS " + sql);
        var matched = procedure.Match(sql[..sql.IndexOf(">= @start", StringComparison.Ordinal)] + ">=");
        Assert.Equal(sql, matched);
        var link = await Locate(matched!);
        Assert.Equal(sql.IndexOf(Range, StringComparison.Ordinal) - Branch.Length + Branch.IndexOf("dbo", StringComparison.Ordinal), link.Start);
        Assert.Equal("dbo.Items", sql.Substring(link.Start, link.Length));
        Assert.Equal(new[] { "i.Stamp >= @start", "i.Stamp < @end" },
            link.Predicates.Select(p => sql.Substring(p.Start, p.Length)));
    }

    [Theory]
    [InlineData(Branch + Range + " UNION ALL " + Branch + Range)]
    [InlineData(Branch + "i.Stamp >= @start UNION ALL " + Branch + "i.Stamp < @end")]
    [InlineData(Branch + "i.Stamp >= @start AND EXISTS (" + Branch + "i.Stamp < @end)")]
    [InlineData(Branch + "i.Stamp >= @start AND i.Stamp <= @end UNION ALL " + Branch + "i.Id = 1")]
    public async Task AmbiguousOrPartialEvidenceLeavesRepeatedAliasesUnselected(string sql)
    {
        var link = await Locate(sql);
        Assert.Equal(0, link.Length);
        Assert.Empty(link.Predicates);
    }
}
