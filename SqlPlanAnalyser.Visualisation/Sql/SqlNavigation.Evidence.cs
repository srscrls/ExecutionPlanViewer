using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SqlPlanAnalyser.Visualisation;

public sealed partial class SqlNavigation
{
    private readonly Dictionary<string, List<ColumnReferenceExpression>> byColumn = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ColumnReferenceExpression, ScalarExpression> projectedInputs = [];
    private readonly List<(ColumnReferenceExpression Left, ColumnReferenceExpression Right, QuerySpecification Scope)> equalities = [];
    private readonly List<SchemaObjectFunctionTableReference> tableFunctions = [];

    public override void Visit(SchemaObjectFunctionTableReference node) => tableFunctions.Add(node);

    private readonly Dictionary<ScalarExpression, HashSet<ColumnReferenceExpression>> sourceInputs = [];

    private void IndexColumnEvidence(CancellationToken token)
    {
        foreach (var comparison in comparisons)
        {
            if (comparison.ComparisonType != BooleanComparisonType.Equals ||
                comparison.FirstExpression is not ColumnReferenceExpression left ||
                comparison.SecondExpression is not ColumnReferenceExpression right ||
                !joins.Any(j => j.QualifiedJoinType == QualifiedJoinType.Inner && Inside(comparison, j.SearchCondition))) continue;
            if (queries.Where(q => Inside(comparison, q)).MinBy(q => q.FragmentLength) is { } scope)
                equalities.Add((left, right, scope));
        }
        foreach (var column in columns)
        {
            token.ThrowIfCancellationRequested();
            if (column.MultiPartIdentifier?.Identifiers is not { Count: > 0 } ids) continue;
            string name = ids[^1].Value;
            if (!byColumn.TryGetValue(name, out var list)) byColumn.Add(name, list = []);
            list.Add(column);
            if (ids.Count < 2) continue;
            foreach (var derived in derivedTables)
            {
                if (!Names.Equals(derived.Alias?.Value, ids[^2].Value) ||
                    derived.QueryExpression is not QuerySpecification query ||
                    !queries.Any(q => Inside(derived, q) && Inside(column, q))) continue;
                var output = query.SelectElements.OfType<SelectScalarExpression>().FirstOrDefault(s =>
                    Names.Equals(s.ColumnName?.Value, name) || (s.ColumnName == null &&
                    s.Expression is ColumnReferenceExpression c && Names.Equals(c.MultiPartIdentifier?.Identifiers.LastOrDefault()?.Value, name)));
                if (output != null) projectedInputs[column] = output.Expression;
            }
        }
    }

    private void IndexSourceInputs(ScalarExpression node, FormulaSignature signature)
    {
        var inputs = signature.Columns.ToHashSet();
        var pending = new Stack<ColumnReferenceExpression>(inputs);
        while (pending.TryPop(out var input))
        {
            if (!projectedInputs.TryGetValue(input, out var projection)) continue;
            foreach (var nested in columns)
                if (Inside(nested, projection) && inputs.Add(nested)) pending.Push(nested);
        }
        sourceInputs[node] = inputs;
    }

    private SqlLink FindPossibleFormula(ComputedExpression expression,
        List<(ScalarExpression Parsed, FormulaSignature Signature)> evidence, CancellationToken token)
    {
        var original = expression.Original;
        if (original.StartsWith("GetRangeWithMismatchedTypes(", StringComparison.OrdinalIgnoreCase))
            return new("Likely optimiser-generated range boundary.");
        if (original.Contains('&') && original.Contains("[Expr", StringComparison.OrdinalIgnoreCase) &&
            expression.Inputs.Count == 0 && evidence.All(e => e.Signature.Columns.All(c => Qualifier(c) == null)))
            return new("Possible optimiser-generated bit mask.");

        if (expression.Operator.Children.Any(c => c.Table?.Contains("XML Reader", StringComparison.OrdinalIgnoreCase) == true))
            return new("Likely optimiser-generated XML reader value.");
        if (expression.Operator.Children.Any(c => c.Physical == "UDX") && original.StartsWith("[Expr") &&
            Tokens.Any(t => Names.Equals(t.Text, "XML")))
            return new("Possible internal XML aggregation output.");

        // A computed column can be expanded into its definition, leaving only the output name in SQL.
        var output = expression.Name.Split('.');
        if (output.Length == 2 && byColumn.TryGetValue(Unquote(output[1])!, out var uses))
        {
            var exposed = uses.Where(c => Names.Equals(Qualifier(c), Unquote(output[0]))).ToArray();
            if (exposed.Length > 0) return Possible(exposed, "expanded column output");
        }

        SqlLink? expandedFunction = null;
        foreach (var (parsed, signature) in evidence)
        {
            token.ThrowIfCancellationRequested();
            // Don't turn a known conflict in a named function, date unit or CASE branch into a match.
            if (signature.Function != null && functions.Any(pair => Names.Equals(pair.Signature.Function, signature.Function))) continue;
            if (parsed is FunctionCall f && Names.Equals(f.FunctionName.Value, "DATEDIFF")) continue;
            if (parsed is SearchedCaseExpression { WhenClauses: [var branch], ElseExpression: ColumnReferenceExpression otherwise }
                && branch.ThenExpression is ColumnReferenceExpression then &&
                new FormulaSignature(then).Compare(new FormulaSignature(otherwise)) == 3) continue;
            var required = signature.Columns.Where(c => Qualifier(c) != null)
                .DistinctBy(c => string.Join(".", c.MultiPartIdentifier.Identifiers.Select(i => i.Value)), Names).ToArray();
            if (required.Length == 0)
            {
                var simple = SimpleRewrite(parsed);
                if (simple != null) return simple;
                continue;
            }
            var groups = required.Select(c => MatchingColumns(c).ToArray()).ToArray();
            if (expandedFunction == null && groups.Length >= 4)
            {
                var expanded = tableFunctions.Where(f =>
                {
                    int shared = groups.Count(g => g.Any(c => Inside(c, f)));
                    int arguments = columns.Where(c => Inside(c, f)).Select(c => c.StartOffset).Distinct().Count();
                    return shared >= 4 && (shared * 2 >= groups.Length || shared * 4 >= arguments * 3);
                }).ToArray();
                if (expanded.Length > 0)
                {
                    var consumers = formulas.OfType<FunctionCall>().Where(call =>
                        signature.Aggregates.Contains(call.FunctionName.Value) &&
                        expanded.Any(tv => tv.Alias != null && sourceInputs[call].Any(c =>
                            Inside(c, call) && Names.Equals(Qualifier(c), tv.Alias.Value)))).ToArray();
                    expandedFunction = consumers.Length > 0 && original.Contains("globalagg", StringComparison.OrdinalIgnoreCase)
                        ? Possible(consumers, "aggregate over expanded function")
                        : Possible(expanded, "expanded function arguments");
                }
            }
            if (groups.Any(g => g.Length == 0))
            {
                var exposed = ExpandedOutputs(required);
                if (exposed.Length > 0) return Possible(exposed, "possible view or function output");
                continue;
            }

            var candidates = formulas.Where(node => groups.All(group => group.Any(c => Inside(c, node)))).ToArray();
            if (expression.Inputs.Count > 0)
            {
                var viaOutput = formulas.Where(n => SameOperation(parsed, n) &&
                    groups.All(g => g.Any(sourceInputs[n].Contains)) &&
                    projectedInputs.Keys.Any(c => Inside(c, n))).ToArray();
                if (viaOutput.Length > 0)
                    return Possible(Innermost(viaOutput), "derived column inputs");
            }
            if (signature.Aggregates.Count > 0)
            {
                var aggregate = candidates.OfType<FunctionCall>().Where(call =>
                    signature.Aggregates.Contains(call.FunctionName.Value) ||
                    (Names.Equals(call.FunctionName.Value, "AVG") && signature.Aggregates.Contains("SUM") &&
                     signature.Aggregates.Contains("COUNT_BIG"))).ToArray();
                if (aggregate.Length > 0)
                {
                    // Prefer SUM(x) to an unrelated SUM(x * y) containing the same column.
                    int fewest = aggregate.Min(a => sourceInputs[a].Count);
                    return Possible(aggregate.Where(a => sourceInputs[a].Count == fewest), "aggregate inputs");
                }
            }

            if (signature.Unresolved && expression.Inputs.Count > 0)
            {
                var derived = candidates.Where(n => projectedInputs.Keys.Any(c => Inside(c, n))).ToArray();
                if (derived.Length > 0) return Possible(Innermost(derived), "columns and derived inputs");
            }
            var sameOperation = candidates.Where(n => SameOperation(parsed, n)).ToArray();
            if (sameOperation.Length > 0) return Possible(Innermost(sameOperation), "operation and columns");
            var enclosing = candidates.Where(n => n is not ColumnReferenceExpression).ToArray();
            if (enclosing.Length > 0)
                return Possible(Innermost(enclosing), "matching columns; formula differs");
            if (candidates.Length > 0) return Possible(candidates, "column references");

            if (groups.Length > 1 && equalities.Count > 0)
            {
                var equivalent = formulas.Where(n => SameOperation(parsed, n) &&
                    groups.All(g => g.Any(c => Inside(c, n)) || equalities.Any(eq =>
                        Inside(n, eq.Scope) && (g.Contains(eq.Left) && ContainsColumn(n, eq.Right) ||
                                                g.Contains(eq.Right) && ContainsColumn(n, eq.Left))))).ToArray();
                if (equivalent.Length > 0) return Possible(Innermost(equivalent), "inner join equality");
            }

            // Separate expressions on one line may collectively contain every required column.
            var lines = groups.SelectMany(g => g).Distinct().GroupBy(c => c.StartLine)
                .Where(line => groups.All(group => group.Any(c => c.StartLine == line.Key)))
                .OrderBy(line => line.Key).ToArray();
            if (lines.Length > 0)
            {
                var ranges = lines.Select(line => new SqlRange(line.Min(c => c.StartOffset),
                    line.Max(c => c.StartOffset + c.FragmentLength) - line.Min(c => c.StartOffset))).ToArray();
                return PossibleRanges(ranges, lines.Select(line => line.Key), "qualified columns on same line");
            }
        }
        if (expandedFunction != null) return expandedFunction;
        // XML subplans sometimes expose unparseable internal syntax inside a recognisable call.
        if (evidence.Count == 0 || expression.Inputs.Count > 0)
        {
            var tokens = expression.Tokens.Where(t => t.TokenType != TSqlTokenType.WhiteSpace).Take(2).ToArray();
            if (tokens is [var name, { Text: "(" }] && builtIns.TryGetValue(name.Text, out var functions)
                && functions.Count == 1 && !Names.Equals(name.Text, "ISNULL"))
                return Possible(functions, "function name only");
        }
        return new("No SQL match.");
    }

    private bool ContainsColumn(ScalarExpression node, ColumnReferenceExpression expected) =>
        sourceInputs[node].Any(c => Inside(c, node) && Qualifier(c) != null && Names.Equals(Qualifier(c), Qualifier(expected))
            && Names.Equals(c.MultiPartIdentifier.Identifiers[^1].Value, expected.MultiPartIdentifier.Identifiers[^1].Value));

    private SqlLink? SimpleRewrite(ScalarExpression parsed)
    {
        while (parsed is ParenthesisExpression p) parsed = p.Expression;
        if (parsed is IntegerLiteral number)
        {
            var constants = formulas.OfType<CastCall>().Where(c => c.Parameter is IntegerLiteral value &&
                value.Value == number.Value && aliases.ContainsKey(c)).ToArray();
            if (constants.Length > 0) return Possible(constants, "constant projection");
        }
        if (parsed is FunctionCall { Parameters: [ColumnReferenceExpression { ColumnType: ColumnType.Wildcard }] } count &&
            Names.Equals(count.FunctionName.Value, "COUNT") && builtIns.TryGetValue("COUNT", out var counts))
        {
            var ones = counts.Where(c => c.Parameters is [IntegerLiteral { Value: "1" }] &&
                c.UniqueRowFilter != UniqueRowFilter.Distinct).ToArray();
            if (ones.Length > 0) return Possible(ones, "row count");
        }
        if (parsed is ConvertCall { Parameter: SearchedCaseExpression { WhenClauses:
            [{ WhenExpression: BooleanIsNullExpression { Expression: ColumnReferenceExpression tested } }] } } &&
            tested.MultiPartIdentifier?.Identifiers is [var id] && id.Value.StartsWith("Union", StringComparison.OrdinalIgnoreCase))
        {
            var checks = formulas.OfType<CastCall>().Where(c => c.Parameter is SearchedCaseExpression
                { WhenClauses: [{ WhenExpression: BooleanIsNullExpression { Expression: ColumnReferenceExpression column } }] }
                && derivedTables.Any(d => d.QueryExpression is BinaryQueryExpression && Names.Equals(d.Alias?.Value, Qualifier(column)))).ToArray();
            if (checks.Length > 0) return Possible(checks, "UNION output null check");
        }
        return null;
    }

    private static bool SameOperation(ScalarExpression plan, ScalarExpression sql)
    {
        while (plan is ParenthesisExpression p) plan = p.Expression;
        return (plan, sql) switch
        {
            (FunctionCall left, FunctionCall right) => Names.Equals(left.FunctionName.Value, right.FunctionName.Value),
            (ConvertCall or CastCall, CastCall or ConvertCall) => true,
            (BinaryExpression a, BinaryExpression b) => a.BinaryExpressionType == b.BinaryExpressionType,
            (SearchedCaseExpression, SearchedCaseExpression or IIfCall or CoalesceExpression) => true,
            _ => false
        };
    }

    private IEnumerable<ColumnReferenceExpression> MatchingColumns(ColumnReferenceExpression plan)
    {
        var parts = plan.MultiPartIdentifier.Identifiers;
        if (!byColumn.TryGetValue(parts[^1].Value, out var references)) yield break;
        foreach (var source in references)
        {
            if (Qualifier(source) is string alias && !Names.Equals(alias, Qualifier(plan))) continue;
            if (bindings.TryGetValue(source.StartOffset, out var table))
            {
                if (parts.Count == 2 && !Names.Equals(Qualifier(plan), Qualifier(table)) &&
                    !Names.Equals(Qualifier(plan), table.SchemaObject.BaseIdentifier.Value)) continue;
                var physical = parts.Take(parts.Count - 1).Select(i => i.Value).ToList();
                if (Names.Equals(physical[^1], table.Alias?.Value)) physical.RemoveAt(physical.Count - 1);
                if (physical.AsEnumerable().Reverse().Zip(table.SchemaObject.Identifiers.Reverse())
                    .Any(p => !Names.Equals(p.First, p.Second.Value))) continue;
            }
            else if (Qualifier(source) == null && parts.Count > 2 &&
                !tables.Any(t => Names.Equals(Qualifier(t), Qualifier(plan)) &&
                    Names.Equals(t.SchemaObject.BaseIdentifier.Value, parts[^3].Value) &&
                    queries.Any(q => Inside(t, q) && Inside(source, q)))) continue;
            yield return source;
        }
    }

    private ColumnReferenceExpression[] ExpandedOutputs(ColumnReferenceExpression[] required)
    {
        var names = required.Select(c => c.MultiPartIdentifier.Identifiers[^1].Value).Distinct(Names).ToArray();
        if (names.Length != 1 || !byColumn.TryGetValue(names[0], out var sources)) return [];
        // Internal table aliases in an expanded TVF/view may not exist in the calling statement.
        return sources.Where(c => Qualifier(c) is string alias &&
            (tableFunctions.Any(f => Names.Equals(f.Alias?.Value, alias)) ||
             (required.Length > 1 && bindings.TryGetValue(c.StartOffset, out var table) &&
              required.All(r => !Names.Equals(Qualifier(r), alias)) &&
              required.Any(r => r.MultiPartIdentifier.Identifiers.Count > 2 &&
                 table.SchemaObject.BaseIdentifier.Value.Contains(r.MultiPartIdentifier.Identifiers[^3].Value,
                     StringComparison.OrdinalIgnoreCase))))).ToArray();
    }

    private static IEnumerable<ScalarExpression> Innermost(ScalarExpression[] nodes) =>
        nodes.Where(n => !nodes.Any(other => other != n && other.FragmentLength < n.FragmentLength && Inside(other, n)));

    private static SqlLink Possible(IEnumerable<TSqlFragment> nodes, string reason)
    {
        var ordered = nodes.OrderBy(n => n.StartOffset).ToArray();
        return PossibleRanges(ordered.Select(n => new SqlRange(n.StartOffset, n.FragmentLength)).ToArray(),
            ordered.Select(n => n.StartLine), reason);
    }

    private static SqlLink PossibleRanges(SqlRange[] ranges, IEnumerable<int> lines, string reason) =>
        ranges.Length == 1 ? new($"Possible ({reason}) - line {lines.First()}", ranges[0].Start, ranges[0].Length)
            : new($"Possible ({reason}) - {ranges.Length} candidates (lines {string.Join(", ", lines.Distinct())})")
                { Candidates = ranges };
}
