using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SqlPlanAnalyser.Visualisation;

// Keep source text separate from captured XML and use only unique statement matches.
public sealed class ProcedureSource : TSqlFragmentVisitor
{
    private readonly List<(string Text, string Key)> candidates = [];
    private readonly string source;

    public ProcedureSource(string sql)
    {
        source = sql;
        using var reader = new StringReader(sql);
        var script = new TSql170Parser(true).Parse(reader, out var errors);
        if (errors.Count != 0) throw new InvalidDataException($"Cannot parse SQL source at line {errors[0].Line}.");
        script.Accept(this);
        if (candidates.Count == 0) throw new InvalidDataException("No query statements found in SQL source.");
    }

    public override void Visit(TSqlStatement node)
    {
        if (node is not (SelectStatement or InsertStatement or UpdateStatement or DeleteStatement or MergeStatement)) return;
        var text = source.Substring(node.StartOffset, node.FragmentLength);
        candidates.Add((text, Key(node.ScriptTokenStream.Skip(node.FirstTokenIndex)
            .Take(node.LastTokenIndex - node.FirstTokenIndex + 1))));
    }

    private static string Key(IEnumerable<TSqlParserToken> tokens) => string.Join("\u001f",
        tokens.Where(t => t.TokenType is not (TSqlTokenType.WhiteSpace or TSqlTokenType.SingleLineComment
            or TSqlTokenType.MultilineComment or TSqlTokenType.EndOfFile or TSqlTokenType.Semicolon))
            .Select(t => t.IsKeyword() ? t.Text.ToUpperInvariant() : t.Text));

    public string? Match(string captured)
    {
        if (string.IsNullOrWhiteSpace(captured)) return null;
        using var reader = new StringReader(captured);
        var parser = new TSql170Parser(true);
        var tokens = parser.GetTokenStream(reader, out var errors);
        if (errors.Count != 0) return null;
        var key = Key(tokens);
        if (key.Length == 0) return null;
        // A short, complete statement must never pick up a different WHERE clause.
        using var input = new StringReader(captured);
        parser.Parse(input, out var syntaxErrors);
        bool prefix = key.Length >= 64 && (syntaxErrors.Count > 0 || captured.TrimEnd().Length >= 3999);
        var matches = candidates.Where(c => c.Key == key || (prefix && c.Key.StartsWith(key, StringComparison.Ordinal)))
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0].Text : null;
    }
}
