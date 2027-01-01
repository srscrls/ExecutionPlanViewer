using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.ShowPlan;
using SqlPlanAnalyser.Visualisation;

namespace SqlPlanAnalyser.Tests;

public class FormulaLinkTests
{
    private static async Task<PlanStatement> Fixture()
    {
        using var stream = typeof(FormulaLinkTests).Assembly.GetManifestResourceStream(
            "SqlPlanAnalyser.Tests.Fixtures.FormulaLinks.sqlplan")!;
        return Assert.Single((await ShowPlanParser.ParseAsync(stream)).Statements);
    }

    [Theory]
    [InlineData(0, "SUM(o.Qty * o.Price)", "Total", "resolved")]
    [InlineData(1, "dbo.Fee(o.Id, @currency)", "Charge", "original")]
    [InlineData(2, "o.Qty * o.Price", "implicit conversion", "original")]
    public async Task LinksToDisplayedSql(int index, string text, string label, string method)
    {
        var statement = await Fixture();
        var match = new SqlNavigation(statement).LocateFormula(ExpressionIndex.Build(statement)[index]);
        Assert.Contains(label, match.Message);
        Assert.Contains(method, match.Message);
        Assert.Equal(text, statement.Sql!.Substring(match.Start, match.Length));
    }

    [Fact]
    public async Task PreservesAmbiguityAndSourceOffsets()
    {
        var statement = await Fixture();
        var sql = "SELECT dbo.Fee(o.Id,@currency) AS A,\n dbo.Fee(o.Id,@currency) AS B FROM dealing.Orders o";
        var match = new SqlNavigation(statement with { Sql = sql }).LocateFormula(ExpressionIndex.Build(statement)[1]);
        Assert.Equal(0, match.Length);
        Assert.Equal(2, match.Candidates.Count);
        Assert.All(match.Candidates, c => Assert.Equal("dbo.Fee(o.Id,@currency)", sql.Substring(c.Start, c.Length)));
    }

    [Theory]
    [InlineData("SELECT dbo.Fee(@currency,o.Id) FROM dealing.Orders o")]
    [InlineData("SELECT dbo.Fee(o.Id,@currency) FROM archive.Orders o")]
    [InlineData("SELECT other.Fee(o.Id,@currency) FROM dealing.Orders o")]
    [InlineData("SELECT dbo.Fee(o.Id,@currency) FROM")]
    public async Task RejectsConflictingEvidence(string sql)
    {
        var statement = await Fixture();
        var match = new SqlNavigation(statement with { Sql = sql }).LocateFormula(ExpressionIndex.Build(statement)[1]);
        Assert.Equal(0, match.Length);
        Assert.False(match.HasCandidates);
    }

    [Fact]
    public async Task MatchesQualifiedAliasAndDistinguishesIncompleteArguments()
    {
        var statement = await Fixture();
        var nav = new SqlNavigation(statement);
        var op = statement.Operators[0];
        var qualified = nav.LocateFormula(new(op, new("Expr4",
            "[dbo].[Fee]([Trading].[dealing].[Orders].[o].[Id],[@currency])")));
        Assert.Contains("Charge", qualified.Message);
        var sameName = new SqlNavigation(statement with
        {
            Sql = "SELECT dbo.Fee(Orders.Id, @currency) AS Charge FROM dealing.Orders AS Orders"
        });
        Assert.Contains("Charge", sameName.LocateFormula(ExpressionIndex.Build(statement)[1]).Message);
        var incomplete = nav.LocateFormula(new(op, new("Expr4", "[dbo].[Fee]([Expr999],[@currency])")));
        Assert.Equal(2, incomplete.Candidates.Count);
        var single = new SqlNavigation(statement with { Sql = "SELECT dbo.Fee(x, y) AS Cost" })
            .LocateFormula(new(op, new("Expr4", "dbo.Fee([Expr999], @currency)")));
        Assert.Contains("Possible", single.Message);
    }

    [Theory]
    [InlineData("dbo", "LeftId", true)]
    [InlineData("archive", "LeftId", false)]
    [InlineData("dbo", "RightId", false)]
    public async Task MatchesPlanCaseToIifInApplyWithAliasedColumns(string schema, string first, bool expected)
    {
        const string formula = "IIF(@flag = 1, t.LeftId, t.RightId)";
        var statement = await Fixture() with
        {
            Sql = $"SELECT x.Result FROM dbo.Items t CROSS APPLY (SELECT {formula} AS Result) x"
        };
        string Column(string name) => $"[Demo].[{schema}].[Items].[{name}] as [t].[{name}]";
        var scalar = $"CASE WHEN [@flag]=(1) THEN {Column(first)} ELSE {Column("RightId")} END";
        var link = new SqlNavigation(statement).LocateFormula(new(statement.Operators[0], new("Expr10", scalar)));
        Assert.Equal(expected ? formula : "", statement.Sql!.Substring(link.Start, link.Length));
        if (expected) Assert.Contains("Result", link.Message);
    }

    [Fact]
    public async Task MatchesNestedIifWithCommentsAndCommas()
    {
        const string formula = "IIF(@a=1, IIF(@b=2 /* test */, 'x,y', 'z'), 'other')";
        var statement = await Fixture() with { Sql = $"SELECT {formula} AS Result" };
        const string scalar = "CASE WHEN @a=1 THEN CASE WHEN @b=2 THEN 'x,y' ELSE 'z' END ELSE 'other' END";
        var link = new SqlNavigation(statement).LocateFormula(new(statement.Operators[0], new("Expr10", scalar)));
        Assert.Equal(formula, statement.Sql!.Substring(link.Start, link.Length));
    }

    [Theory]
    [InlineData("a", 2)]
    [InlineData("b", 0)]
    public async Task RequiresRepeatedNullCheckedValueForCoalesce(string first, int expected)
    {
        var statement = await Fixture() with { Sql = "SELECT COALESCE(a,b,GETDATE()),\n YEAR(COALESCE(a,b,GETDATE())) FROM t" };
        var scalar = $"CASE WHEN a IS NOT NULL THEN {first} ELSE CASE WHEN b IS NOT NULL THEN b ELSE GETDATE() END END";
        var link = new SqlNavigation(statement).LocateFormula(new(statement.Operators[0], new("Expr1", scalar)));
        Assert.Equal(expected, link.Candidates.Count);
        Assert.Equal(0, link.Length);
        if (expected > 0) Assert.Contains("lines 1, 2", link.Message);
    }

    [Theory]
    [InlineData("[Expr2]", "dbo.F(x.Amount,x.Price,t.Id)")]
    [InlineData("[t].[Qty]", "dbo.F(t.Qty,x.Price,t.Id)")]
    public async Task UsesOriginalArgumentsWhenResolvedInputsAreApplyAliases(string first, string expected)
    {
        var statement = await Fixture() with
        {
            Sql = "SELECT dbo.F(x.Amount,x.Price,t.Id), dbo.F(t.Qty,x.Price,t.Id) FROM Items t " +
                  "CROSS APPLY (SELECT t.Qty+1 AS Amount, t.Cost+1 AS Price) x"
        };
        var op = new PlanOperator
        {
            Counters = [], OutputColumns = [], Predicates = [], Warnings = [], ReadXml = () => "",
            DefinedValues = [new("Expr1", "[t].[Cost]+1"), new("Expr2", "[t].[Qty]+1"),
                new("Expr3", $"dbo.F({first},CONVERT_IMPLICIT(int,[Expr1],0),[t].[Id])")]
        };
        statement = statement with { Operators = [op] };
        var expression = ExpressionIndex.Build(statement)[2];
        Assert.DoesNotContain("Expr1", expression.Resolve());
        var link = new SqlNavigation(statement).LocateFormula(expression);
        Assert.Contains("Possible", link.Message);
        Assert.Equal(expected, statement.Sql!.Substring(link.Start, link.Length));
    }

    [Fact]
    public async Task RanksPartialFunctionCallsByMatchingArgumentPositions()
    {
        var statement = await Fixture() with { Sql = "SELECT dbo.F(t.a,t.b,t.c), dbo.F(t.d,t.b,t.c) FROM t" };
        const string scalar = "[dbo].[F](CONVERT_IMPLICIT(int,[t].[d],0),[t].[b],[t].[c],[extra])";
        var link = new SqlNavigation(statement).LocateFormula(new(statement.Operators[0], new("Expr1", scalar)));
        Assert.Contains("Possible", link.Message);
        Assert.Contains("plan 4 vs SQL 3", link.Message);
        Assert.Equal("dbo.F(t.d,t.b,t.c)", statement.Sql!.Substring(link.Start, link.Length));
    }

    [Theory]
    [InlineData("DAY", "0", true)]
    [InlineData("MONTH", "0", false)]
    [InlineData("DAY", "1", false)]
    public async Task MatchesDateDiffWithFoldedEpochAndNestedCoalesce(string unit, string start, bool expected)
    {
        var formula = $"DATEDIFF({unit}, {start}, COALESCE(t.Created, [t].Updated, SYSDATETIME()))";
        var statement = await Fixture() with { Sql = $"SELECT {formula} AS DayNumber FROM dbo.Items t" };
        const string scalar = """
            datediff(day,'1900-01-01 00:00:00.000',CONVERT_IMPLICIT(datetime,
              CASE WHEN [t].[Created] IS NOT NULL THEN [t].[Created] ELSE
              CASE WHEN [t].[Updated] IS NOT NULL THEN [t].[Updated] ELSE sysdatetime() END END,0))
            """;
        var link = new SqlNavigation(statement).LocateFormula(new(statement.Operators[0], new("Expr1", scalar)));
        Assert.Equal(expected ? formula : "", statement.Sql!.Substring(link.Start, link.Length));
        Assert.Empty(link.Candidates);
    }

    [Fact]
    public async Task PassThroughColumnFindsNestedUsesOnlyForTheReportedAlias()
    {
        var statement = await Fixture() with
        {
            Sql = "SELECT ISNULL(a.Price, b.Price), COALESCE(b.Price, a.Price, 0) FROM dbo.Items a JOIN dbo.Items b ON a.Id=b.Id"
        };
        const string scalar = "[Demo].[dbo].[Items].[Price] as [a].[Price]";
        var link = new SqlNavigation(statement).LocateFormula(new(statement.Operators[0], new("[a].Price", scalar)));
        Assert.Equal(2, link.Candidates.Count);
        Assert.All(link.Candidates, c => Assert.Equal("a.Price", statement.Sql!.Substring(c.Start, c.Length)));
    }

    [Theory]
    [InlineData("MAX(CAST(o.Flag AS TINYINT))", "CONVERT(tinyint,[o].[Flag],0)", "CAST(o.Flag AS TINYINT)")]
    [InlineData("ISNULL(o.Price, 1)", "isnull([o].[Price],(1.00000000))", "ISNULL(o.Price, 1)")]
    [InlineData("COUNT(1)", "COUNT(*)", "COUNT(1)")]
    [InlineData("ABS(o.Price) + o.Tax", "ROUND([o].[Price]+[o].[Tax],2)", "ABS(o.Price) + o.Tax")]
    [InlineData("o.Price, o.Tax", "ABS([o].[Price]+[o].[Tax])", "o.Price, o.Tax")]
    [InlineData("SUM(o.Price), SUM(o.Price * o.Qty)", "CASE WHEN COUNT_BIG(o.Price)=0 THEN NULL ELSE SUM(SUM(o.Price)) END", "SUM(o.Price)")]
    public async Task LinksRewrittenFormulas(string projection, string scalar, string expected)
    {
        var statement = await Fixture() with { Sql = $"SELECT {projection} FROM dbo.Orders o" };
        var link = new SqlNavigation(statement).LocateFormula(new(statement.Operators[0], new("Expr1", scalar)));
        Assert.Equal(expected, statement.Sql!.Substring(link.Start, link.Length));
        Assert.Contains(expected.StartsWith("CAST") || expected.StartsWith("ISNULL") ? "High" : "Possible", link.Message);
    }

    [Fact]
    public async Task RecognisesComputedOutputAndInternalRange()
    {
        var statement = await Fixture() with { Sql = "SELECT a.Total FROM dbo.Items a" };
        var navigation = new SqlNavigation(statement);
        var op = statement.Operators[0];
        var computed = navigation.LocateFormula(new(op, new("[a].Total", "[a].[Qty]*[a].[Price]")));
        Assert.Equal("a.Total", statement.Sql!.Substring(computed.Start, computed.Length));
        var range = navigation.LocateFormula(new(op, new("Expression", "GetRangeWithMismatchedTypes(@x,@x,(62))")));
        Assert.Contains("optimiser-generated", range.Message);
        Assert.False(range.HasCandidates);
        Assert.Equal(0, range.Length);
    }

    [Fact]
    public async Task FindsExpandedFunctionOutputsWithoutInventingAnExactMatch()
    {
        var statement = await Fixture() with { Sql = "SELECT f.Price FROM dbo.Prices() f" };
        var result = new SqlNavigation(statement).LocateFormula(new(statement.Operators[0],
            new("Expr1", "ISNULL([i].[Price],[j].[Price])")));
        Assert.Contains("Possible", result.Message);
        Assert.Equal("f.Price", statement.Sql!.Substring(result.Start, result.Length));
    }

    [Fact]
    public async Task FollowsApplyOutputsAcrossScopeWithoutSelectingAnUnrelatedFunction()
    {
        var statement = await Fixture() with
        {
            Sql = "SELECT ABS(x.Price) FROM dbo.Items i CROSS APPLY (SELECT i.Gross - i.Discount AS Price) x"
        };
        var op = new PlanOperator
        {
            Counters = [], OutputColumns = [], Predicates = [], Warnings = [], ReadXml = () => "",
            DefinedValues = [new("Expr1", "[i].[Gross]-[i].[Discount]"), new("Expr2", "ABS([Expr1])")]
        };
        statement = statement with { Operators = [op] };
        var link = new SqlNavigation(statement).LocateFormula(ExpressionIndex.Build(statement)[1]);
        Assert.Contains("derived", link.Message);
        Assert.Equal("ABS(x.Price)", statement.Sql!.Substring(link.Start, link.Length));
    }

    [Fact]
    public async Task ColumnFallbackRequiresAllAliasesAndIgnoresCommentsAndStrings()
    {
        var statement = await Fixture() with
        {
            Sql = "SELECT a.Price, b.Tax, 'a.Tax' FROM dbo.Items a JOIN dbo.Items b ON a.Id=b.Id -- a.Tax"
        };
        var link = new SqlNavigation(statement).LocateFormula(new(statement.Operators[0],
            new("Expr1", "ABS([a].[Price]+[a].[Tax])")));
        Assert.False(link.HasCandidates);
        Assert.Equal(0, link.Length);
    }

    [Fact]
    public async Task LinksCapturedExistsWithoutIncludingSyntheticStatement()
    {
        var op = new PlanOperator
        {
            Counters = [], OutputColumns = [], Predicates = [], Warnings = [], ReadXml = () => "",
            DefinedValues = [new("Expr1", "CASE WHEN [Expr2] THEN (1) ELSE (0) END")]
        };
        op.Children.Add(new PlanOperator
        {
            Logical = "Left Semi Join", Counters = [], OutputColumns = [], Predicates = [], Warnings = [], ReadXml = () => ""
        });
        var statement = await Fixture() with { Sql = "IF EXISTS(SELECT * FROM T)", Operators = [op] };
        var link = new SqlNavigation(statement).LocateFormula(ExpressionIndex.Build(statement)[0]);
        Assert.Equal("EXISTS(SELECT * FROM T)", statement.Sql!.Substring(link.Start, link.Length));
    }

    [Fact]
    public async Task KeepsArithmeticGroupingAndLiteralCase()
    {
        var statement = await Fixture() with { Sql = "SELECT a*(b+c), dbo.Fee('Ab',1) FROM t" };
        var nav = new SqlNavigation(statement);
        foreach (string formula in new[] { "a*b+c", "dbo.Fee('ab',1)" })
            Assert.Equal(0, nav.LocateFormula(new(statement.Operators[0], new("Expr1", formula))).Length);
    }
}
