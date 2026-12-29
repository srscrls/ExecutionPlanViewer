using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Tests;

public class ProcedureSourceTests
{
    private const string Prefix = "SELECT CustomerId, OrderDate, Amount FROM dbo.Orders WHERE CustomerId = @CustomerId AND";
    private const string Complete = Prefix + " Amount > 0";

    [Fact]
    public void RestoresUniqueTruncatedStatementInsideProcedure()
    {
        var source = new ProcedureSource($"CREATE OR ALTER PROCEDURE dbo.Example @CustomerId int AS BEGIN {Complete}; SELECT 2; END");
        Assert.Equal(Complete, source.Match(Prefix)?.TrimEnd(';'));
        Assert.Equal(Complete, source.Match(Complete.Replace("FROM", "\nfrom /* test */"))?.TrimEnd(';'));
        Assert.Null(source.Match("SELECT 2 FROM dbo.Other"));
        Assert.Null(source.Match("SELECT CustomerId"));
    }

    [Fact]
    public void AmbiguousOrInvalidInputDoesNotReplaceCapturedSql()
    {
        var source = new ProcedureSource($"{Complete}; {Prefix} Amount < 10;");
        Assert.Null(source.Match(Prefix));
        Assert.Null(source.Match(" "));
        Assert.Throws<InvalidDataException>(() => new ProcedureSource("SELECT FROM"));
    }

    [Fact]
    public void PreservesLiteralDifferencesAndIgnoresCommentText()
    {
        var source = new ProcedureSource("SELECT 'Case Sensitive'; -- SELECT 2");
        Assert.Null(source.Match("SELECT 'case sensitive'"));
        Assert.Null(source.Match("SELECT 2"));
    }
}
