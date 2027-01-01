using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SqlPlanAnalyser.Visualisation;

public sealed partial class SqlNavigation
{
    private readonly ExistsPredicate? existsFragment;
    private readonly Dictionary<string, List<FunctionCall>> builtIns = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<CoalesceExpression> coalesces = [];
    private readonly Dictionary<int, NamedTableReference> bindings = [];
    private FormulaSignature SourceSignature(ScalarExpression node) =>
        new(node, c => bindings.GetValueOrDefault(c.StartOffset));

    private readonly HashSet<ScalarExpression> formulas = [];
    private readonly Dictionary<ScalarExpression, string?> aliases = [];
    private readonly Dictionary<string, List<(FormulaSignature Signature, ScalarExpression Node)>> shapes = [];
    private readonly List<(FormulaSignature Signature, ScalarExpression Node)> functions = [];

    public override void Visit(SelectScalarExpression node)
    {
        var expression = node.Expression;
        while (expression is ParenthesisExpression p) expression = p.Expression;
        aliases[expression] = node.ColumnName?.Value;
        formulas.Add(expression);
    }

    public override void Visit(FunctionCall node) => formulas.Add(node);
    public override void Visit(BinaryExpression node) => formulas.Add(node);
    public override void Visit(UnaryExpression node) => formulas.Add(node);
    public override void Visit(SearchedCaseExpression node) => formulas.Add(node);
    public override void Visit(SimpleCaseExpression node) => formulas.Add(node);
    public override void Visit(CoalesceExpression node) => formulas.Add(node);
    public override void Visit(CastCall node) => formulas.Add(node);
    public override void Visit(ConvertCall node) => formulas.Add(node);
    public override void Visit(IIfCall node) => formulas.Add(node);
    public override void Visit(NullIfExpression node) => formulas.Add(node);

    private void IndexFormulas(CancellationToken token)
    {
        // Pass-through scalar definitions can appear inside projections, predicates or calls.
        formulas.UnionWith(columns.Where(c => c.MultiPartIdentifier?.Identifiers.Count > 0));
        foreach (var c in qualifiedColumns) bindings[c.Range.Start] = c.Table;
        foreach (var column in columns)
        {
            if (Qualifier(column) != null) continue;
            var scope = queries.Where(q => Inside(column, q)).MinBy(q => q.FragmentLength);
            if (scope?.FromClause?.TableReferences is [NamedTableReference table])
                bindings[column.StartOffset] = table;
        }
        IndexColumnEvidence(token);
        foreach (var node in formulas)
        {
            token.ThrowIfCancellationRequested();
            if (node is FunctionCall { CallTarget: null, OverClause: null, WithinGroupClause: null } function)
            {
                string name = function.FunctionName.Value;
                if (!builtIns.TryGetValue(name, out var calls)) builtIns.Add(name, calls = []);
                calls.Add(function);
            }
            if (node is CoalesceExpression coalesce) coalesces.Add(coalesce);
            var signature = SourceSignature(node);
            IndexSourceInputs(node, signature);
            if (!shapes.TryGetValue(signature.Shape, out var list)) shapes.Add(signature.Shape, list = []);
            list.Add((signature, node));
            if (signature.Function != null) functions.Add((signature, node));
        }
    }

    public SqlLink LocateFormula(ComputedExpression expression, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (existsFragment != null && expression.Original.StartsWith("CASE WHEN [Expr", StringComparison.OrdinalIgnoreCase)
            && expression.Operator.Children.Any(c => c.Logical?.Contains("Semi Join", StringComparison.OrdinalIgnoreCase) == true))
        {
            // ScriptDom can start the predicate range at the opening parenthesis.
            var keyword = existsFragment.ScriptTokenStream.First(t => Names.Equals(t.Text, "EXISTS"));
            return new($"Possible (IF EXISTS predicate) - line {keyword.Line}", keyword.Offset,
                existsFragment.StartOffset + existsFragment.FragmentLength - keyword.Offset);
        }
        if (!valid) return new("SQL could not be parsed.");
        if (formulas.Count == 0 || expression.Original.StartsWith('<')) return new("No SQL match.");
        var evidence = new List<(ScalarExpression Parsed, FormulaSignature Signature)>();
        var hits = new Dictionary<ScalarExpression, (int Score, string Method)>();
        var partialCalls = new Dictionary<ScalarExpression, (int Evidence, string Method)>();
        Search(expression.Original, "original");
        if (expression.Inputs.Count > 0 && !hits.Values.Any(h => h.Score >= 2))
            Search(expression.Resolve(token), "resolved");
        if (hits.Count == 0 && partialCalls.Count > 0)
        {
            int strongest = partialCalls.Values.Max(p => p.Evidence);
            foreach (var (call, candidate) in partialCalls)
                if (candidate.Evidence == strongest) hits[call] = (1, candidate.Method);
        }
        if (hits.Count == 0) return FindPossibleFormula(expression, evidence, token);
        int best = hits.Values.Max(h => h.Score);
        var matches = hits.Where(h => h.Value.Score == best).OrderBy(h => h.Key.StartOffset).ToArray();
        var ranges = matches.Select(h => new SqlRange(h.Key.StartOffset, h.Key.FragmentLength)).ToArray();
        if (ranges.Length > 1)
        {
            var lines = string.Join(", ", matches.Select(m => m.Key.StartLine).Distinct());
            return new($"Ambiguous - {ranges.Length} SQL candidates (lines {lines})") { Candidates = ranges };
        }
        var (node, result) = matches[0];
        string alias = aliases.GetValueOrDefault(node) is { Length: > 0 } name ? name + " - " : "";
        string confidence = best switch { 3 => "Exact structure", 2 => "High", _ => "Possible" };
        return new($"{alias}{confidence} ({result.Method}) - line {node.StartLine}", node.StartOffset, node.FragmentLength);

        void Search(string sql, string method)
        {
            token.ThrowIfCancellationRequested();
            var normalized = NormalizePlan(sql, out bool converted);
            if (normalized == null) return;
            using var input = new StringReader(normalized);
            var parsed = new TSql170Parser(true).ParseExpression(input, out var errors);
            if (errors.Count != 0 || parsed == null) return;
            var signature = new FormulaSignature(parsed);
            evidence.Add((parsed, signature));
            if (shapes.TryGetValue(signature.Shape, out var candidates))
                foreach (var (source, node) in candidates)
                {
                    int score = signature.Compare(source);
                    if (converted || method == "resolved") score = Math.Min(score, 2);
                    if (score > hits.GetValueOrDefault(node).Score)
                        hits[node] = (score, converted ? method + (sql.Contains("CONVERT_IMPLICIT", StringComparison.OrdinalIgnoreCase) ? ", implicit conversion" : ", internal aggregate") : method);
                }
            if (parsed is SearchedCaseExpression conditional && CoalesceInputs(conditional) is { } inputs)
            {
                foreach (var source in coalesces)
                {
                    token.ThrowIfCancellationRequested();
                    int score = CompareCoalesce(inputs, source);
                    if (score > 0) hits.TryAdd(source, (score, method + ", CASE to COALESCE"));
                }
            }
            if (parsed is FunctionCall { CallTarget: null, OverClause: null, WithinGroupClause: null } builtin &&
                builtIns.TryGetValue(builtin.FunctionName.Value, out var calls))
            {
                foreach (var source in calls)
                {
                    token.ThrowIfCancellationRequested();
                    int score = CompareCall(builtin, source);
                    if (score > 0) hits.TryAdd(source, (score, method + ", normalised arguments"));
                }
            }
            if (parsed is not FunctionCall call || signature.Function == null) return;
            foreach (var (source, node) in functions)
            {
                if (!signature.SameFunction(source) || node is not FunctionCall candidate) continue;
                bool sameCount = signature.Arguments == source.Arguments;
                // A resolved input can be written as an APPLY output rather than an inline formula.
                // Keep the original call as evidence, but never excuse conflicting concrete arguments.
                if (sameCount && !signature.Unresolved) continue;
                int evidence = 0, derived = 0;
                foreach (var (reported, written) in call.Parameters.Zip(candidate.Parameters))
                {
                    var argument = new FormulaSignature(reported);
                    if (!argument.Unresolved && argument.Compare(SourceSignature(written)) >= 2) evidence++;
                    if (sameCount && reported is ColumnReferenceExpression { MultiPartIdentifier.Identifiers: [var id] }
                        && expression.Inputs.ContainsKey(id.Value)
                        && written is ColumnReferenceExpression { MultiPartIdentifier.Identifiers: [var qualifier, var column] }
                        && derivedTables.Any(d => Names.Equals(d.Alias?.Value, qualifier.Value)
                            && d.QueryExpression is QuerySpecification q && q.SelectElements.OfType<SelectScalarExpression>()
                                .Any(e => Names.Equals(e.ColumnName?.Value, column.Value)))) derived++;
                }
                if (!sameCount && evidence < 2) continue;
                int rank = sameCount ? 1 + call.Parameters.Count + evidence * (call.Parameters.Count + 1) + derived : evidence;
                string reason = sameCount
                    ? $"{evidence} of {signature.Arguments} arguments match" + (derived > 0 ? $", derived inputs: {derived}" : "")
                    : $"{evidence} arguments match, plan {signature.Arguments} vs SQL {source.Arguments}";
                if (rank > partialCalls.GetValueOrDefault(node).Evidence) partialCalls[node] = (rank, reason);
            }
        }
    }

    private int CompareCoalesce(List<FormulaSignature> inputs, CoalesceExpression source)
    {
        if (source.Expressions.Count != inputs.Count) return 0;
        return Math.Min(2, inputs.Zip(source.Expressions).Min(pair => pair.First.Compare(SourceSignature(pair.Second))));
    }

    private int CompareCall(FunctionCall plan, FunctionCall sql)
    {
        if (plan.Parameters.Count != sql.Parameters.Count || plan.Parameters.Count == 0 ||
            plan.UniqueRowFilter != sql.UniqueRowFilter) return 0;
        bool dateDiff = Names.Equals(plan.FunctionName.Value, "DATEDIFF") && plan.Parameters.Count == 3;
        int score = 2;
        bool rewritten = false;
        for (int i = 0; i < plan.Parameters.Count; i++)
        {
            ScalarExpression reported = plan.Parameters[i], written = sql.Parameters[i];
            while (reported is ParenthesisExpression p) reported = p.Expression;
            while (written is ParenthesisExpression w) written = w.Expression;
            // ShowPlan folds a datetime argument of zero into the SQL Server datetime epoch.
            if (dateDiff && i > 0 && reported is StringLiteral { Value: "1900-01-01 00:00:00.000" }
                && written is IntegerLiteral { Value: "0" })
            {
                rewritten = true;
                continue;
            }
            if (reported is SearchedCaseExpression conditional && written is CoalesceExpression coalesce &&
                CoalesceInputs(conditional) is { } inputs)
            {
                score = Math.Min(score, CompareCoalesce(inputs, coalesce));
                rewritten = true;
            }
            else
            {
                var source = dateDiff && i == 0 ? new FormulaSignature(written) : SourceSignature(written);
                score = Math.Min(score, new FormulaSignature(reported).Compare(source));
            }
            if (score == 0) return 0;
        }
        return rewritten ? score : 0;
    }

    private static List<FormulaSignature>? CoalesceInputs(SearchedCaseExpression expression)
    {
        var inputs = new List<FormulaSignature>();
        ScalarExpression? current = expression;
        while (current is SearchedCaseExpression conditional)
        {
            foreach (var branch in conditional.WhenClauses)
            {
                if (branch.WhenExpression is not BooleanIsNullExpression { IsNot: true } check) return null;
                var value = new FormulaSignature(check.Expression);
                if (value.Compare(new FormulaSignature(branch.ThenExpression)) != 3) return null;
                inputs.Add(value);
            }
            current = conditional.ElseExpression;
        }
        if (current == null) return null;
        inputs.Add(new FormulaSignature(current));
        return inputs;
    }

    // Only remove a complete ShowPlan wrapper. Preserve the operand's grouping and nested commas.
    private static string? NormalizePlan(string sql, out bool converted)
    {
        converted = false;
        var tokens = ExpressionText.Tokenize(sql).Where(t => t.TokenType is not
            (TSqlTokenType.WhiteSpace or TSqlTokenType.EndOfFile)).Select(t => t.Text).ToArray();
        var stack = new Stack<(int Start, List<int>? Commas)>();
        for (int i = 0; i < tokens.Length; i++)
        {
            // ShowPlan spells an aliased column as [db].[schema].[table].[col] as [a].[col].
            // Keep both physical object and alias for comparison with the bound SQL column.
            if (i >= 3 && i + 3 < tokens.Length && Names.Equals(tokens[i], "AS") &&
                tokens[i - 2] == "." && tokens[i + 2] == "." && tokens[i + 1].StartsWith('[') &&
                tokens[i - 1].StartsWith('[') && Names.Equals(tokens[i - 1], tokens[i + 3]))
            {
                if (tokens[i - 3].StartsWith('@')) tokens[i - 3] = tokens[i - 2] = "";
                tokens[i - 1] = tokens[i] = "";
            }
            // Scalar subqueries can be represented by SQL Server's internal ANY aggregate.
            if (Names.Equals(tokens[i], "ANY") && i + 1 < tokens.Length && tokens[i + 1] == "(")
            {
                tokens[i] = "";
                converted = true;
            }
            if (tokens[i].StartsWith("[@") && tokens[i].EndsWith(']')) tokens[i] = tokens[i][1..^1];
            if (tokens[i] == "(")
            {
                bool implicitCall = i > 0 && Names.Equals(tokens[i - 1], "CONVERT_IMPLICIT");
                // Recursive expansion can exceed safe parser nesting even with a small preview.
                if (stack.Count >= 256) return null;
                stack.Push((i, implicitCall ? [] : null));
            }
            else if (tokens[i] == "," && stack.TryPeek(out var current)) current.Commas?.Add(i);
            else if (tokens[i] == ")" && stack.TryPop(out var frame) && frame.Commas != null)
            {
                if (frame.Commas is not [var first, var second]) return null;
                converted = true;
                Array.Fill(tokens, "", frame.Start - 1, first - frame.Start + 2);
                tokens[first] = "(";
                Array.Fill(tokens, "", second, i - second);
            }
        }
        return string.Join(" ", tokens);
    }
}
