using System.Text;
using SqlPlanAnalyser.ShowPlan;

namespace SqlPlanAnalyser.Tests;

public class ProfilingTests
{
    [Theory]
    [InlineData("true", true)]
    [InlineData("1", true)]
    [InlineData("false", false)]
    [InlineData("0", false)]
    [InlineData("unknown", null)]
    [InlineData(null, null)]
    public async Task PreservesQueryScopeAndOptionalCounters(string? flag, bool? expected)
    {
        var attribute = flag == null ? "" : $"ExclusiveProfileTimeActive='{flag}'";
        var xml = $"""
            <ShowPlanXML Build="17.0"><BatchSequence><Batch><Statements><StmtCursor>
              <CursorPlan>
                <Operation><QueryPlan {attribute}>
                  <QueryTimeStats ElapsedTime="0"/>
                  <RelOp NodeId="0" EstimatedExecutionMode="Batch">
                    <RunTimeInformation>
                      <RunTimeCountersPerThread Thread="0" ActualRows="0" ActualElapsedms="0"/>
                      <RunTimeCountersPerThread Thread="5" ActualRows="5000000000" ActualCPUms="0" ActualExecutionMode="Row"/>
                    </RunTimeInformation>
                  </RelOp>
                </QueryPlan></Operation>
                <Operation><QueryPlan><RelOp NodeId="0"/></QueryPlan></Operation>
              </CursorPlan>
            </StmtCursor></Statements></Batch></BatchSequence></ShowPlanXML>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var statement = Assert.Single((await ShowPlanParser.ParseAsync(input)).Statements);
        Assert.Equal(2, statement.Queries.Count);
        var first = statement.Operators[0];
        Assert.Same(statement.Queries[0], first.Query);
        Assert.Equal(expected, first.Query!.ExclusiveProfileTimeActive);
        Assert.Null(first.Query.CpuMs);
        Assert.Equal(0L, first.Query.ElapsedMs);
        Assert.Null(first.Counters[0].CpuMs);
        Assert.Null(first.Counters[0].ExecutionMode);
        Assert.Equal(5000000000L, first.Counters[1].Rows);
        Assert.Equal("Row", first.Counters[1].ExecutionMode);
        Assert.Null(first.Counters[1].ElapsedMs);
        Assert.Same(statement.Queries[1], statement.Operators[1].Query);
        Assert.Null(statement.Queries[1].ExclusiveProfileTimeActive);
    }
}
