using System.Text;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SqlPlanAnalyser.Visualisation;

public static class ExpressionText
{
    public static IList<TSqlParserToken> Tokenize(string text)
    {
        using var reader = new StringReader(text);
        var tokens = new TSql170Parser(true).GetTokenStream(reader, out var errors);
        return errors.Count == 0 ? tokens : [new TSqlParserToken(TSqlTokenType.WhiteSpace, text)];
    }

    internal static string? Reference(IList<TSqlParserToken> tokens, int i)
    {
        if (tokens[i].TokenType is not (TSqlTokenType.Identifier or TSqlTokenType.QuotedIdentifier)) return null;
        string? Nearby(int step)
        {
            for (int j = i + step; j >= 0 && j < tokens.Count; j += step)
                if (tokens[j].TokenType is not (TSqlTokenType.WhiteSpace or TSqlTokenType.SingleLineComment
                    or TSqlTokenType.MultilineComment)) return tokens[j].Text;
            return null;
        }
        return Nearby(-1) == "." || Nearby(1) is "." or "(" ? null : tokens[i].Text.Trim('[', ']');
    }

    public static string Format(string text)
    {
        if (text.StartsWith('<')) return text;
        var tokens = Tokenize(text);
        if (tokens.Count <= 1 || tokens.Any(t => t.TokenType == TSqlTokenType.SingleLineComment)) return text;
        var output = new StringBuilder();
        var multiline = new Stack<bool>();
        int indent = 0;
        string previous = "";
        bool newline = false;
        foreach (var token in tokens)
        {
            if (token.TokenType is TSqlTokenType.WhiteSpace or TSqlTokenType.EndOfFile) continue;
            string part = token.Text;
            string key = part.ToUpperInvariant();
            if (key == "END" || (part == ")" && multiline.TryPop(out var split) && split))
            {
                indent = Math.Max(0, indent - 1);
                newline = true;
            }
            if (key is "WHEN" or "THEN" or "ELSE") newline = true;
            if (newline && output.Length > 0)
                output.AppendLine().Append(' ', Math.Min(indent, 24) * 4);
            else if (previous != "" && previous is not ("(" or ".") && part is not ("," or "." or ")")
                && !(part == "(" && (char.IsLetterOrDigit(previous[^1]) || previous.EndsWith(']'))
                    && previous.ToUpperInvariant() is not ("WHEN" or "THEN" or "ELSE" or "AND" or "OR" or "NOT")))
                output.Append(' ');
            output.Append(part);
            newline = false;
            if (key == "CASE") indent++;
            if (part == "(")
            {
                newline = text.Length > 70 && previous.ToUpperInvariant() is "CONVERT_IMPLICIT" or "CONVERT" or "COALESCE" or "ISNULL";
                multiline.Push(newline);
                if (newline) indent++;
            }
            if (part == "," && multiline.TryPeek(out var wrap)) newline = wrap;
            previous = part;
        }
        return output.ToString();
    }
}
