using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SqlPlanAnalyser.Visualisation;

// Compare tokens in order, retaining binary grouping even when ShowPlan adds parentheses.
internal sealed class FormulaSignature : TSqlFragmentVisitor
{
    private readonly Dictionary<int, (int End, string Name)> identifiers = [];
    private readonly Dictionary<int, string> syntaxTokens = [];
    private readonly List<string> representations = [];
    public List<ColumnReferenceExpression> Columns { get; } = [];
    public HashSet<string> Aggregates { get; } = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> ignoredTokens = [];
    private readonly Dictionary<int, int> starts = [], ends = [];
    private readonly List<(string[] Parts, string? Alias)> objects = [];
    private readonly Func<ColumnReferenceExpression, NamedTableReference?>? binding;
    public string Shape { get; }
    public string? Function { get; }
    public int Arguments { get; }
    public bool Unresolved { get; private set; }

    public FormulaSignature(ScalarExpression expression, Func<ColumnReferenceExpression, NamedTableReference?>? resolve = null)
    {
        binding = resolve;
        expression.Accept(this);
        var parts = new List<string>();
        for (int i = expression.FirstTokenIndex; i <= expression.LastTokenIndex; i++)
        {
            var token = expression.ScriptTokenStream[i];
            if (ignoredTokens.Contains(i) || token.TokenType is TSqlTokenType.WhiteSpace
                or TSqlTokenType.SingleLineComment or TSqlTokenType.MultilineComment) continue;
            for (int j = 0; j < starts.GetValueOrDefault(i); j++) parts.Add("(");
            if (syntaxTokens.TryGetValue(i, out var keyword)) parts.Add(keyword);
            else if (identifiers.TryGetValue(i, out var id))
            {
                parts.Add(id.Name);
                i = id.End;
            }
            else parts.Add(token.TokenType switch
            {
                TSqlTokenType.Integer or TSqlTokenType.Numeric => NumericKey(token.Text),
                TSqlTokenType.AsciiStringLiteral or TSqlTokenType.UnicodeStringLiteral => token.Text,
                TSqlTokenType.QuotedIdentifier => Identifier.DecodeIdentifier(token.Text, out _).ToUpperInvariant(),
                _ => token.Text.ToUpperInvariant()
            });
            for (int j = 0; j < ends.GetValueOrDefault(i); j++) parts.Add(")");
        }
        Shape = string.Join('\u001f', parts);
        while (expression is ParenthesisExpression paren) expression = paren.Expression;
        if (expression is FunctionCall { CallTarget: MultiPartIdentifierCallTarget } call)
        {
            Function = call.FunctionName.Value;
            Arguments = call.Parameters.Count;
        }
    }

    // Compare decimal digits directly so rounding cannot make different constants equal.
    private string NumericKey(string text)
    {
        representations.Add(text);
        var digits = text.Split('.');
        string whole = digits[0].TrimStart('0');
        string fraction = digits.Length > 1 ? digits[1].TrimEnd('0') : "";
        return "number:" + (whole.Length == 0 ? "0" : whole) + (fraction.Length == 0 ? "" : "." + fraction);
    }

    public override void Visit(CastCall node) => Conversion(node, node.DataType, node.Parameter, "CAST");

    public override void Visit(ConvertCall node)
    {
        if (node.Style == null || node.Style is IntegerLiteral { Value: "0" })
            Conversion(node, node.DataType, node.Parameter, node.Style == null ? "CONVERT" : "CONVERT0");
    }

    private void Conversion(ScalarExpression node, DataTypeReference type, ScalarExpression operand, string spelling)
    {
        representations.Add(spelling);
        var typeTokens = node.ScriptTokenStream.Skip(type.FirstTokenIndex).Take(type.LastTokenIndex - type.FirstTokenIndex + 1)
            .Where(t => t.TokenType is not (TSqlTokenType.WhiteSpace or TSqlTokenType.SingleLineComment or TSqlTokenType.MultilineComment));
        syntaxTokens[node.FirstTokenIndex] = "cast:" + string.Concat(typeTokens.Select(t => t.Text.ToUpperInvariant()));
        for (int i = node.FirstTokenIndex + 1; i < operand.FirstTokenIndex; i++) ignoredTokens.Add(i);
        for (int i = operand.LastTokenIndex + 1; i < node.LastTokenIndex; i++) ignoredTokens.Add(i);
    }

    // Use the parsed argument boundaries so nested commas and string literals stay intact.
    public override void Visit(IIfCall node)
    {
        syntaxTokens[node.FirstTokenIndex] = "CASE";
        syntaxTokens[Next(node.FirstTokenIndex)] = "WHEN";
        syntaxTokens[Next(node.Predicate.LastTokenIndex)] = "THEN";
        syntaxTokens[Next(node.ThenExpression.LastTokenIndex)] = "ELSE";
        syntaxTokens[node.LastTokenIndex] = "END";

        int Next(int index)
        {
            while (++index < node.LastTokenIndex && node.ScriptTokenStream[index].TokenType is
                TSqlTokenType.WhiteSpace or TSqlTokenType.SingleLineComment or TSqlTokenType.MultilineComment) { }
            return index;
        }
    }

    public override void Visit(ParenthesisExpression node)
    {
        ignoredTokens.Add(node.FirstTokenIndex);
        ignoredTokens.Add(node.LastTokenIndex);
    }

    public override void Visit(BinaryExpression node)
    {
        starts[node.FirstTokenIndex] = starts.GetValueOrDefault(node.FirstTokenIndex) + 1;
        ends[node.LastTokenIndex] = ends.GetValueOrDefault(node.LastTokenIndex) + 1;
    }

    public override void Visit(ColumnReferenceExpression node)
    {
        if (node.MultiPartIdentifier?.Identifiers is not { Count: > 0 } ids) return;
        Columns.Add(node);
        var table = binding?.Invoke(node);
        var parts = table == null ? ids.SkipLast(1).Select(i => i.Value).ToArray()
            : table.SchemaObject.Identifiers.Select(i => i.Value).ToArray();
        var name = ids[^1].Value;
        if (ids.Count == 1 && name.StartsWith("Expr", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(name.AsSpan(4), out _)) Unresolved = true;
        identifiers[node.FirstTokenIndex] = (node.LastTokenIndex, "column:" + name.ToUpperInvariant());
        objects.Add((parts, table?.Alias?.Value));
    }

    public override void Visit(FunctionCall node)
    {
        if (node.CallTarget == null && node.FunctionName.Value.ToUpperInvariant() is
            "SUM" or "COUNT" or "COUNT_BIG" or "MAX" or "MIN" or "AVG")
            Aggregates.Add(node.FunctionName.Value);
        var parts = node.CallTarget is MultiPartIdentifierCallTarget target
            ? target.MultiPartIdentifier.Identifiers.Select(i => i.Value).ToArray() : [];
        identifiers[node.FirstTokenIndex] = (node.FunctionName.LastTokenIndex,
            "function:" + node.FunctionName.Value.ToUpperInvariant());
        objects.Add((parts, null));
    }

    // A reported qualifier can be a physical object name or the SQL alias.
    public int Compare(FormulaSignature source)
    {
        if (Shape != source.Shape || objects.Count != source.objects.Count) return 0;
        int score = representations.SequenceEqual(source.representations) ? 3 : 2;
        for (int i = 0; i < objects.Count; i++)
        {
            var plan = objects[i].Parts;
            var (sql, alias) = source.objects[i];
            if (!Compatible(plan, sql) && plan.Length > 0 && string.Equals(plan[^1], alias, StringComparison.OrdinalIgnoreCase))
            {
                if (plan.Length == 1) continue;
                plan = plan[..^1];
            }
            if (!Compatible(plan, sql)) return 0;
            if ((plan.Length == 0) != (sql.Length == 0)) score = 1;
            else if (plan.Length != sql.Length) score = Math.Min(score, 2);
        }
        return score;
    }

    public bool SameFunction(FormulaSignature source) =>
        Function != null && string.Equals(Function, source.Function, StringComparison.OrdinalIgnoreCase)
        && Compatible(objects[0].Parts, source.objects[0].Parts);

    private static bool Compatible(string[] a, string[] b) =>
        a.Reverse().Zip(b.Reverse()).All(p => string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase));
}
