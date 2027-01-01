using SqlPlanAnalyser.ShowPlan;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Tests;

public class ExpressionIndexTests
{
    [Fact]
    public async Task ResolvesAcrossOperatorsWithoutReplacingQualifiedColumnsOrCrossingStatements()
    {
        using var stream = typeof(ExpressionIndexTests).Assembly.GetManifestResourceStream(
            "SqlPlanAnalyser.Tests.Fixtures.Expressions.sqlplan")!;
        var statements = (await ShowPlanParser.ParseAsync(stream)).Statements;
        var expressions = ExpressionIndex.Build(statements[0]);
        Assert.Equal(3, expressions.Count);
        var sum = expressions[0];
        Assert.Equal("SUM((([a]*[b])+[t].[Expr1]))", sum.Resolve());
        Assert.Same(expressions[1].Operator, Assert.Single(sum.Dependencies).Operator);
        Assert.Contains(sum.Usages, u => u.Role == "Predicate");
        Assert.Contains(sum.Usages, u => u.Role == "OutputList");
        Assert.Equal("N'[Expr1]'", Assert.Single(ExpressionIndex.Build(statements[1])).Resolve());
        var details = new OperatorProperties(expressions[1].Operator);
        Assert.False(details.HasObjectDetails);
        Assert.False(details.HasPredicates);
        Assert.Equal("Defined values (2)", details.DefinitionsTitle);
    }

    [Fact]
    public async Task LeavesAmbiguousInputsAndLiteralsAlone()
    {
        var plan = await ShowPlanParser.ParseTextAsync("""
          <ShowPlanXML><Batch><Statements><StmtSimple><QueryPlan><RelOp><DefinedValues>
           <DefinedValue><ColumnReference Column="Expr2"/><ScalarOperator ScalarString="[Expr1]+N'[Expr1]'"/></DefinedValue>
           <DefinedValue><ColumnReference Column="Expr1"/><ScalarOperator ScalarString="1"/></DefinedValue>
           <DefinedValue><ColumnReference Column="Expr1"/><ScalarOperator ScalarString="2"/></DefinedValue>
          </DefinedValues></RelOp></QueryPlan></StmtSimple></Statements></Batch></ShowPlanXML>
          """);
        var value = ExpressionIndex.Build(plan.Statements[0])[0];
        Assert.Equal(value.Original, value.Resolve());
        Assert.NotNull(value.Notice);
        Assert.Empty(value.Dependencies);
    }

    [Fact]
    public async Task StopsAtCyclesAndLeavesQuotedTextIntact()
    {
        var plan = await ShowPlanParser.ParseTextAsync("""
          <ShowPlanXML><Batch><Statements><StmtSimple><QueryPlan><RelOp><DefinedValues>
           <DefinedValue><ColumnReference Column="Expr1"/><ScalarOperator ScalarString="[Expr2]+N'[Expr2]'"/></DefinedValue>
           <DefinedValue><ColumnReference Column="Expr2"/><ScalarOperator ScalarString="[Expr1]"/></DefinedValue>
          </DefinedValues></RelOp></QueryPlan></StmtSimple></Statements></Batch></ShowPlanXML>
          """);
        var value = ExpressionIndex.Build(plan.Statements[0])[0];
        Assert.Equal("([Expr1])+N'[Expr2]'", value.Resolve());
        Assert.Throws<OperationCanceledException>(() => value.Resolve(new CancellationToken(true)));
    }

    [Theory]
    [InlineData("Expr1", "(42)+1")]
    [InlineData("Expr9", "[Expr1]+1")]
    public async Task InnerBranchOnlySeesDeclaredOuterReferences(string reference, string expected)
    {
        var plan = await ShowPlanParser.ParseTextAsync($"""
          <ShowPlanXML><Batch><Statements><StmtSimple><QueryPlan>
           <RelOp PhysicalOp="Nested Loops"><NestedLoops>
            <OuterReferences><ColumnReference Column="{reference}"/></OuterReferences>
            <RelOp><DefinedValues><DefinedValue><ColumnReference Column="Expr1"/>
             <ScalarOperator ScalarString="42"/></DefinedValue></DefinedValues></RelOp>
            <RelOp><DefinedValues><DefinedValue><ColumnReference Column="Expr2"/>
             <ScalarOperator ScalarString="[Expr1]+1"/></DefinedValue></DefinedValues></RelOp>
           </NestedLoops></RelOp>
          </QueryPlan></StmtSimple></Statements></Batch></ShowPlanXML>
          """);
        Assert.Equal(expected, ExpressionIndex.Build(plan.Statements[0])[1].Resolve());
    }

    [Fact]
    public void FormatsCaseAndPreservesLiteralWhitespace()
    {
        var formatted = ExpressionText.Format("CASE WHEN [a]>0 THEN N'a  b' ELSE 0 END");
        Assert.Contains("    WHEN [a] > 0", formatted);
        Assert.Contains("    THEN N'a  b'", formatted);
        Assert.EndsWith(Environment.NewLine + "END", formatted);
    }
}
