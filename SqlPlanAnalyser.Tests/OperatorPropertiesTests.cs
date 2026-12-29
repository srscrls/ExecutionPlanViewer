using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.ShowPlan;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Tests;

public class OperatorPropertiesTests
{
    [Fact]
    public async Task ShowsLocalEstimatesObjectAndQualifiedOutputsWithoutParentWarnings()
    {
        var plan = await ShowPlanParser.ParseTextAsync("""
            <ShowPlanXML><Batch><Statements><StmtSimple><QueryPlan>
             <RelOp PhysicalOp="Sort">
              <Warnings><SpillToTempDb SpillLevel="2"/><SortSpillDetails WritesToTempDb="234"/></Warnings>
              <Sort><RelOp PhysicalOp="Index Seek" EstimatedExecutionMode="Row" EstimateRows="0" EstimateRebinds="3">
               <OutputList><ColumnReference Schema="[dbo]" Table="[Items]" Alias="[i]" Column="Code"/></OutputList>
               <IndexScan>
                <Object Database="[Shop]" Schema="[dbo]" Table="[Items]" Alias="[i]" Index="[IX_Code]"/>
                <SeekPredicates><SeekPredicateNew><SeekKeys>
                 <StartRange ScanType="GE"><RangeColumns><ColumnReference Column="Code"/></RangeColumns>
                  <RangeExpressions><ScalarOperator ScalarString="@min"/></RangeExpressions></StartRange>
                 <EndRange ScanType="LT"><RangeColumns><ColumnReference Column="Code"/></RangeColumns>
                  <RangeExpressions><ScalarOperator ScalarString="@max"/></RangeExpressions></EndRange>
                </SeekKeys></SeekPredicateNew></SeekPredicates>
                <Predicate><ScalarOperator ScalarString="[i].[Active]=(1)"/></Predicate>
               </IndexScan>
              </RelOp></Sort>
             </RelOp>
            </QueryPlan></StmtSimple></Statements></Batch></ShowPlanXML>
            """);
        var nodes = plan.Statements.Single().Operators;
        var parent = new OperatorProperties(nodes[0]);
        Assert.Empty(parent.ObjectDetails);
        Assert.Empty(parent.Outputs);
        Assert.Empty(parent.Predicates);
        Assert.Equal(new[] { "SpillLevel = 2", "WritesToTempDb = 234" }, parent.Warnings.Select(d => d.Text));

        var child = new OperatorProperties(nodes[1]);
        Assert.Empty(child.Warnings);
        var estimates = child.Estimates.ToDictionary(e => e.Kind, e => e.Text);
        Assert.Equal("0", estimates["Rows per execution"]);
        Assert.Equal("—", estimates["Rows read"]);
        Assert.Equal("Row", estimates["Execution mode"]);
        Assert.Equal("3", estimates["Rebinds"]);
        Assert.Equal(new[] { "[Shop]", "[dbo]", "[Items]", "[i]", "[IX_Code]" }, child.ObjectDetails.Select(d => d.Text));
        Assert.Equal(new PlanDetail("[i].Code", "[dbo].[Items]"), Assert.Single(child.Outputs));
        Assert.Equal(new[] { "Code >= @min", "Code < @max", "[i].[Active]=(1)" }, child.Predicates.Select(d => d.Text));
        Assert.Contains("SeekKeys", nodes[1].Predicates[0]);
    }

    [Fact]
    public async Task PreservesUnknownPredicatesAndDistinguishesConversionsFromNegativeSpillFlags()
    {
        var plan = await ShowPlanParser.ParseTextAsync("""
            <ShowPlanXML><Batch><Statements><StmtSimple><QueryPlan><RelOp>
             <Warnings><SpillOccurred Detail="false"/></Warnings>
             <Predicate><FutureExpression Value="retained"/></Predicate>
             <ScalarOperator ScalarString="CONVERT_IMPLICIT(int,[Id],0)"><Convert Implicit="1"/></ScalarOperator>
            </RelOp></QueryPlan></StmtSimple></Statements></Batch></ShowPlanXML>
            """);
        var op = plan.Statements.Single().Operators.Single();
        var properties = new OperatorProperties(op);
        Assert.Contains("retained", Assert.Single(properties.Predicates).Text);
        Assert.Equal(new PlanDetail("Implicit conversion", "CONVERT_IMPLICIT(int,[Id],0)"), Assert.Single(properties.Warnings));
        Assert.Contains("SpillOccurred", op.Warnings.First());
    }
}
