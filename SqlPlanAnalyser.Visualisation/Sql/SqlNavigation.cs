using Microsoft.SqlServer.TransactSql.ScriptDom;
using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Visualisation;

// Match syntax in the statement actually shown. Optimiser order and SQL source order may differ.
public sealed partial class SqlNavigation : TSqlFragmentVisitor
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private readonly List<(NamedTableReference Table, string Name, SqlRange Range)> qualifiedColumns = [];
    private readonly List<QueryDerivedTable> derivedTables = [];
    public override void Visit(QueryDerivedTable node) => derivedTables.Add(node);

    private readonly List<NamedTableReference> tables = [];
    private readonly List<(QuerySpecification Scope, NamedTableReference? Table, string Name, SqlRange Range)> projections = [];
    private readonly List<QuerySpecification> queries = [];
    private readonly List<BooleanComparisonExpression> comparisons = [];
    private readonly Dictionary<NamedTableReference, List<BooleanComparisonExpression>> tableComparisons = [];
    private readonly Dictionary<PlanOperator, SqlRange[]> highlights = [];
    private readonly List<QualifiedJoin> joins = [];
    private readonly List<TSqlFragment> predicates = [];
    private readonly Dictionary<QualifiedJoin, string?[]> joinReferences = [];
    private readonly List<ColumnReferenceExpression> columns = [];
    private readonly HashSet<string> ctes = new(Names);
    private readonly Dictionary<PlanOperator, NamedTableReference?> matches = [];
    private readonly Dictionary<PlanOperator, SqlRange[]> alternatives = [];
    private readonly bool valid;
    public IList<TSqlParserToken> Tokens { get; }

    public SqlNavigation(PlanStatement statement, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var parser = new TSql170Parser(initialQuotedIdentifiers: true);
        using var input = new StringReader(statement.Sql ?? "");
        var script = parser.Parse(input, out var errors);
        Tokens = script.ScriptTokenStream ?? [];
        valid = errors.Count == 0;
        if (!valid)
        {
            // ShowPlan can capture the IF predicate without the controlled statement.
            if (statement.Sql?.TrimStart().StartsWith("IF", StringComparison.OrdinalIgnoreCase) == true)
            {
                using var completed = new StringReader(statement.Sql + "\nSELECT 1;");
                var fragment = parser.Parse(completed, out var fragmentErrors);
                if (fragmentErrors.Count == 0 && fragment is TSqlScript { Batches: [{ Statements:
                    [IfStatement { Predicate: ExistsPredicate exists, ThenStatement: SelectStatement body }] }] }
                    && body.StartOffset > statement.Sql.Length)
                    existsFragment = exists;
            }
            return;
        }
        script.Accept(this);
        IndexExpressions(token);
        if (statement.Operators.Any(op => op.DefinedValues.Count > 0)) IndexFormulas(token);
        foreach (var join in joins)
        {
            token.ThrowIfCancellationRequested();
            joinReferences.Add(join, columns.Where(c => Inside(c, join.SearchCondition)).Select(Qualifier).ToArray());
        }
        foreach (var op in statement.Operators)
        {
            token.ThrowIfCancellationRequested();
            if (IsAccess(op)) matches.Add(op, FindTable(op));
        }
    }

    public override void Visit(QuerySpecification node) => queries.Add(node);
    public override void Visit(BooleanComparisonExpression node) => comparisons.Add(node);

    private void IndexExpressions(CancellationToken token)
    {
        // The smallest enclosing SELECT owns the alias, including individual UNION branches.
        QuerySpecification? Scope(TSqlFragment node) =>
            queries.Where(q => Inside(node, q)).MinBy(q => q.FragmentLength);
        var owners = tables.ToDictionary(t => t, t => Scope(t));
        foreach (var column in columns)
        {
            token.ThrowIfCancellationRequested();
            if (column.MultiPartIdentifier?.Identifiers is not { Count: > 0 } parts ||
                Scope(column) is not { } scope) continue;
            // A correlated reference can bind to an enclosing query unless a nearer alias hides it.
            if (Qualifier(column) is string qualifier)
            {
                var binding = tables.Where(t => Names.Equals(qualifier, Qualifier(t)) &&
                        owners[t] is { } owner && Inside(column, owner))
                    .MinBy(t => owners[t]!.FragmentLength);
                if (binding != null && !derivedTables.Any(t => Names.Equals(t.Alias?.Value, qualifier) &&
                    Scope(t) is { } owner && Inside(column, owner) && owner.FragmentLength <= owners[binding]!.FragmentLength))
                    qualifiedColumns.Add((binding, parts[^1].Value, new(column.StartOffset, column.FragmentLength)));
            }
            if (!scope.SelectElements.Any(e => Inside(column, e))) continue;
            NamedTableReference? table = null;
            if (Qualifier(column) is string alias)
            {
                var local = tables.Where(t => owners[t] == scope && Names.Equals(alias, Qualifier(t))).Take(2).ToArray();
                if (local.Length != 1) continue;
                table = local[0];
            }
            projections.Add((scope, table, parts[^1].Value, new(column.StartOffset, column.FragmentLength)));
        }
        foreach (var expression in comparisons)
        {
            token.ThrowIfCancellationRequested();
            if (expression.FirstExpression is not ColumnReferenceExpression column ||
                expression.SecondExpression is not VariableReference ||
                Qualifier(column) is not string alias || Scope(expression) is not { } scope ||
                !predicates.Any(p => Inside(p, scope) && Inside(expression, p))) continue;
            var candidates = tables.Where(t => owners[t] == scope && Names.Equals(alias, Qualifier(t))).Take(2).ToArray();
            if (candidates.Length != 1) continue;
            var table = candidates[0];
            if (!tableComparisons.TryGetValue(table, out var list)) tableComparisons.Add(table, list = []);
            list.Add(expression);
        }
    }

    private static bool Matches(BooleanComparisonExpression expression, ParameterComparison expected)
    {
        var op = expression.ComparisonType switch
        {
            BooleanComparisonType.Equals => "EQ",
            BooleanComparisonType.GreaterThan => "GT",
            BooleanComparisonType.GreaterThanOrEqualTo => "GE",
            BooleanComparisonType.LessThan => "LT",
            BooleanComparisonType.LessThanOrEqualTo => "LE",
            _ => null
        };
        return op == expected.Comparison &&
            expression.FirstExpression is ColumnReferenceExpression column &&
            Names.Equals(column.MultiPartIdentifier.Identifiers[^1].Value, Unquote(expected.Column)) &&
            expression.SecondExpression is VariableReference variable && Names.Equals(variable.Name, expected.Parameter);
    }

    public override void Visit(NamedTableReference node) => tables.Add(node);
    public override void Visit(QualifiedJoin node)
    {
        joins.Add(node);
        predicates.Add(node.SearchCondition);
    }

    public override void Visit(WhereClause node) => predicates.Add(node);
    private static bool Inside(TSqlFragment column, TSqlFragment parent) =>
        column.StartOffset >= parent.StartOffset &&
        column.StartOffset + column.FragmentLength <= parent.StartOffset + parent.FragmentLength;

    public override void Visit(CommonTableExpression node) => ctes.Add(node.ExpressionName.Value);
    public override void Visit(ColumnReferenceExpression node) => columns.Add(node);

    private static bool IsAccess(PlanOperator op) => op.Physical is "Table Scan" or "Index Scan" or
        "Index Seek" or "Clustered Index Scan" or "Clustered Index Seek" or "Columnstore Index Scan" or
        "Clustered Columnstore Index Scan" or "Nonclustered Index Scan" or "Nonclustered Index Seek";

    private static bool IsJoin(PlanOperator op) => op.Children.Count == 2 &&
        op.Physical is "Nested Loops" or "Merge Join" or "Hash Match" or "Adaptive Join" &&
        (op.Logical == null || op.Logical.EndsWith("Join", StringComparison.OrdinalIgnoreCase));

    public static bool Supports(PlanOperator op) => IsAccess(op) || IsJoin(op);

    private static string? Unquote(string? name) => name is ['[', .., ']']
        ? name[1..^1].Replace("]]", "]") : name;

    private static bool Compatible(string? reported, Identifier? written) =>
        reported == null || written == null || Names.Equals(Unquote(reported), written.Value);

    private NamedTableReference? FindTable(PlanOperator op)
    {
        var candidates = tables.Where(t =>
            Names.Equals(Unquote(op.Table), t.SchemaObject.BaseIdentifier.Value) &&
            Compatible(op.Schema, t.SchemaObject.SchemaIdentifier) &&
            Compatible(op.Database, t.SchemaObject.DatabaseIdentifier) &&
            (t.SchemaObject.SchemaIdentifier != null || !ctes.Contains(t.SchemaObject.BaseIdentifier.Value)) &&
            (op.Alias == null || Names.Equals(Unquote(op.Alias), Qualifier(t)))).ToArray();
        if (op.ParameterComparisons.Count > 0)
        {
            // Require the entire set in one scope. Never combine evidence across repeated aliases.
            var matching = candidates.Where(t => tableComparisons.TryGetValue(t, out var list) &&
                op.ParameterComparisons.All(expected => list.Any(c => Matches(c, expected)))).ToArray();
            if (matching.Length > 0)
            {
                candidates = matching;
                highlights[op] = matching.SelectMany(t => tableComparisons[t])
                    .Where(c => op.ParameterComparisons.Any(expected => Matches(c, expected)))
                    .Select(c => new SqlRange(c.StartOffset, c.FragmentLength)).ToArray();
            }
        }
        if (candidates.Length > 1)
            alternatives[op] = candidates.Select(t => new SqlRange(t.SchemaObject.StartOffset,
                t.SchemaObject.FragmentLength)).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static string Qualifier(NamedTableReference table) =>
        table.Alias?.Value ?? table.SchemaObject.BaseIdentifier.Value;

    private static string? Qualifier(ColumnReferenceExpression column) =>
        column.MultiPartIdentifier?.Identifiers is { Count: >= 2 } parts ? parts[^2].Value : null;

    private bool Unique(string name) => tables.Count(t => Names.Equals(Qualifier(t), name)) == 1;

    public SqlLink Locate(PlanOperator? op)
    {
        if (op == null) return new("Select a scan, seek or join to locate it in the SQL.");
        if (!valid) return new("SQL is incomplete or unsupported. Use View operator XML in Properties.");
        if (IsJoin(op)) return LocateOuterReferences(op, LocateOutputs(op, LocateJoin(op)));
        if (!IsAccess(op)) return new("SQL links are available for scans, seeks and joins.");
        if (alternatives.TryGetValue(op, out var options))
            return new($"{options.Length} possible table references · blue highlights") {
                Candidates = options, Predicates = highlights.GetValueOrDefault(op) ?? []
            };
        if (matches.GetValueOrDefault(op) is not { } table)
            return new("No unique table reference matches this operator.");
        var name = table.SchemaObject;
        var target = new SqlLink($"Table reference · {op.Table}", name.StartOffset, name.FragmentLength);
        if (highlights.TryGetValue(op, out var ranges))
            return target with { Message = $"Matched {op.Table} · {ranges.Length} {(ranges.Length == 1 ? "predicate" : "predicates")} highlighted", Predicates = ranges };
        if (op.PredicateColumns.Count != 1 || !Unique(Qualifier(table))) return target;
        var candidates = columns.Where(c => c.MultiPartIdentifier?.Identifiers is { Count: > 0 } ids &&
            Names.Equals(ids[^1].Value, Unquote(op.PredicateColumns[0])) &&
            predicates.Any(predicate => Inside(c, predicate)) &&
            (Names.Equals(Qualifier(c), Qualifier(table)) || (ids.Count == 1 && tables.Count == 1))).ToArray();
        if (candidates.Length > 1)
            return target with
            {
                Message = $"{op.Table} · {candidates.Length} possible column references in blue",
                Candidates = candidates.Select(c => new SqlRange(c.StartOffset, c.FragmentLength)).ToArray()
            };
        return candidates.Length == 1
            ? target with { ColumnStart = candidates[0].StartOffset, ColumnLength = candidates[0].FragmentLength }
            : target;
    }

    private SqlLink LocateOuterReferences(PlanOperator op, SqlLink link)
    {
        if (op.OuterReferences.Count == 0) return link;
        var ranges = qualifiedColumns.Where(c => op.OuterReferences.Any(reference =>
            reference.Table != null && Names.Equals(Unquote(reference.Name), c.Name) &&
            Names.Equals(Unquote(reference.Table), c.Table.SchemaObject.BaseIdentifier.Value) &&
            Names.Equals(Unquote(reference.Alias ?? reference.Table), Qualifier(c.Table)) &&
            Compatible(reference.Schema, c.Table.SchemaObject.SchemaIdentifier) &&
            Compatible(reference.Database, c.Table.SchemaObject.DatabaseIdentifier)))
            .Select(c => c.Range).Except(link.Locations).ToArray();
        if (ranges.Length == 0) return link;
        return link with
        {
            Candidates = link.Candidates.Concat(ranges).OrderBy(r => r.Start).ToArray(),
            Message = $"{ranges.Length} possible outer references in blue" +
                (link.HasCandidates || link.Length > 0 ? $" · {link.Message}" : "")
        };
    }

    private SqlLink LocateOutputs(PlanOperator op, SqlLink join)
    {
        if (op.OutputReferences.Count == 0) return join;
        var qualified = projections.Where(p => p.Table is { } table &&
            op.OutputReferences.Any(output =>
                Names.Equals(Unquote(output.Name), p.Name) &&
                Names.Equals(Unquote(output.Table), table.SchemaObject.BaseIdentifier.Value) &&
                Names.Equals(Unquote(output.Alias ?? output.Table), Qualifier(table)) &&
                Compatible(output.Schema, table.SchemaObject.SchemaIdentifier) &&
                Compatible(output.Database, table.SchemaObject.DatabaseIdentifier))).ToArray();
        if (qualified.Length == 0) return join;

        // Prefer the SELECT that accounts for the most distinct output columns, retaining ties.
        var scopes = qualified.GroupBy(p => p.Scope).Select(group => new
        {
            Scope = group.Key,
            Count = group.Select(p => (p.Table, p.Name)).Distinct().Count()
        }).ToArray();
        var best = scopes.Max(s => s.Count);
        var selected = scopes.Where(s => s.Count == best).Select(s => s.Scope).ToHashSet();
        var matches = qualified.Where(p => selected.Contains(p.Scope)).ToArray();
        var possible = projections.Where(p => p.Table == null &&
            matches.Any(m => m.Scope == p.Scope && Names.Equals(m.Name, p.Name))).Select(p => p.Range);
        var candidates = join.Candidates.Concat(possible).OrderBy(r => r.Start).ToArray();
        var message = $"{matches.Length} qualified output references in green";
        if (candidates.Length > 0) message += $" · {candidates.Length} possible matches in blue";
        return join with { Message = message, Outputs = matches.Select(p => p.Range).ToArray(), Candidates = candidates };
    }

    private HashSet<string> InputNames(PlanOperator root)
    {
        var names = new HashSet<string>(Names);
        var pending = new Stack<PlanOperator>();
        pending.Push(root);
        while (pending.TryPop(out var op))
        {
            if (matches.GetValueOrDefault(op) is { } table && Unique(Qualifier(table)))
                names.Add(Qualifier(table));
            foreach (var child in op.Children) pending.Push(child);
        }
        return names;
    }

    private SqlLink LocateJoin(PlanOperator op)
    {
        var left = InputNames(op.Children[0]);
        var right = InputNames(op.Children[1]);
        SqlLink missing = new("No unique explicit ON condition matches both inputs.");
        if (left.Count == 0 || right.Count == 0 || left.Overlaps(right)) return missing;
        var conditions = new List<SqlRange>();
        foreach (var join in joins)
        {
            var condition = join.SearchCondition;
            var references = joinReferences[join];
            if (references.Any(q => q == null || !(left.Contains(q) || right.Contains(q))) ||
                !references.Any(q => left.Contains(q!)) || !references.Any(q => right.Contains(q!))) continue;
            conditions.Add(new(condition.StartOffset, condition.FragmentLength));
        }
        if (conditions.Count == 0) return missing;
        if (conditions.Count == 1)
            return new("Likely ON condition · matched both input aliases", conditions[0].Start, conditions[0].Length);
        return new($"{conditions.Count} possible ON conditions · blue highlights") { Candidates = conditions };
    }
}
