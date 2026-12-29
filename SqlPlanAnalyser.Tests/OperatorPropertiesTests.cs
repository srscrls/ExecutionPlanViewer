using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.ShowPlan;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Tests;

public class OperatorPropertiesTests
{
    [Fact]
    public async Task LocalXmlAndDetailsExcludeNestedOperatorsEvenWithRepeatedIds()
    {
        var plan = await ShowPlanParser.ParseTextAsync("""
            <p:ShowPlanXML xmlns:p="urn:plan"><p:Batch><p:Statements><p:StmtSimple><p:QueryPlan>
             <p:RelOp NodeId="1" PhysicalOp="Hash Match" EstimateRowsWithoutRowGoal="42" AvgRowSize="8" TableCardinality="0">
              <p:RunTimeInformation>
               <p:RunTimeCountersPerThread Thread="0" UsedMemoryGrant="0"/>
               <p:RunTimeCountersPerThread Thread="2" ActualReadAheads="0" InputMemoryGrant="80" OutputMemoryGrant="90" UsedMemoryGrant="60"/>
              </p:RunTimeInformation>
              <p:Hash>
               <p:HashKeysBuild><p:ColumnReference Alias="[a]" Column="Key"/></p:HashKeysBuild>
               <p:HashKeysProbe><p:ColumnReference Column="Expr1"/></p:HashKeysProbe>
               <p:Future Keep="yes">retained</p:Future>
               <p:RelOp NodeId="1" PhysicalOp="Sort"><p:Sort>
                <p:OrderBy><p:OrderByColumn Ascending="0"><p:ColumnReference Table="Items" Column="Id"/></p:OrderByColumn></p:OrderBy>
                <p:DefinedValues><p:DefinedValue><p:ColumnReference Column="Expr1"/>
                  <p:ScalarOperator ScalarString="Id+1"/>
                </p:DefinedValue></p:DefinedValues>
               </p:Sort></p:RelOp>
              </p:Hash>
             </p:RelOp>
            </p:QueryPlan></p:StmtSimple></p:Statements></p:Batch></p:ShowPlanXML>
            """);
        var nodes = plan.Statements.Single().Operators;
        var root = nodes[0];
        var original = root.ReadXml();
        var local = System.Xml.Linq.XElement.Parse(root.ReadLocalXml!(default));
        Assert.Equal("urn:plan", local.Name.NamespaceName);
        Assert.DoesNotContain(local.Descendants(), e => e.Name.LocalName == "RelOp");
        Assert.Contains("retained", local.Value);
        Assert.Contains("OrderByColumn", original);
        var subtree = root.ReadSubtreeXml!(default).ReplaceLineEndings("\n");
        Assert.Contains("\n    NodeId=\"1\"", subtree);
        Assert.Contains("OrderByColumn", subtree);
        Assert.Throws<OperationCanceledException>(() => root.ReadSubtreeXml(new CancellationToken(true)));
        Assert.Contains("\n        <HashKeysBuild", root.ReadLocalXml(default).ReplaceLineEndings("\n"));
        Assert.Contains("\n        <HashKeysBuild", subtree);
        Assert.Equal(original, root.ReadXml());
        Assert.Throws<OperationCanceledException>(() => root.ReadLocalXml(new CancellationToken(true)));
        var parent = new OperatorProperties(root);
        Assert.Null(root.Counters[0].ReadAheads);
        Assert.Equal(0L, root.Counters[1].ReadAheads);
        Assert.True(parent.HasWorkers && parent.HasJoin && parent.HasMemory);
        Assert.False(parent.HasSort || parent.HasDefinitions);
        Assert.Equal(new[] { "[a].Key", "Expr1" }, root.JoinDetails.Select(d => d.Text));
        Assert.Equal(new[] { "0 KB", "80 KB", "90 KB", "60 KB" }, parent.Memory.Select(d => d.Text));
        Assert.Equal(42, root.EstimatedRowsWithoutRowGoal);
        Assert.Equal(0, root.TableCardinality);
        Assert.Equal(8, root.AverageRowSize);
        var child = new OperatorProperties(nodes[1]);
        Assert.False(child.HasJoin || child.HasMemory || child.HasWorkers);
        Assert.Equal(new PlanDetail("Descending", "Items.Id"), Assert.Single(nodes[1].SortDetails));
        Assert.Equal(new PlanDetail("Expr1", "Id+1"), Assert.Single(nodes[1].DefinedValues));
    }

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
