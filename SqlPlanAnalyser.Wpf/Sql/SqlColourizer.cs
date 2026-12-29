using System.Windows.Media;
using SqlPlanAnalyser.Visualisation;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SqlPlanAnalyser.Wpf;

internal sealed class SqlColourizer : DocumentColorizingTransformer
{
    public SqlLink Target { get; set; } = new("");
    public IList<TSqlParserToken> Tokens { get; set; } = [];

    protected override void ColorizeLine(DocumentLine line)
    {
        foreach (var span in Target.Outputs) Highlight(span, Brushes.PaleGreen);
        foreach (var span in Target.Candidates) Highlight(span, Brushes.LightSkyBlue);
        foreach (var span in Target.Predicates) Highlight(span, Brushes.Khaki);

        void Highlight(SqlRange span, Brush background)
        {
            int start = Math.Max(line.Offset, span.Start);
            int end = Math.Min(line.EndOffset, span.Start + span.Length);
            if (end > start)
                ChangeLinePart(start, end, element => element.TextRunProperties.SetBackgroundBrush(background));
        }
        int low = 0, high = Tokens.Count;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (Tokens[mid].Offset < line.Offset) low = mid + 1;
            else high = mid;
        }
        for (int i = Math.Max(0, low - 1); i < Tokens.Count; i++)
        {
            var token = Tokens[i];
            if (token.Offset >= line.EndOffset) break;
            var brush = token.TokenType switch
            {
                TSqlTokenType.SingleLineComment or TSqlTokenType.MultilineComment => Brushes.SeaGreen,
                TSqlTokenType.AsciiStringLiteral or TSqlTokenType.UnicodeStringLiteral => Brushes.Firebrick,
                TSqlTokenType.Variable => Brushes.DarkViolet,
                TSqlTokenType.Integer or TSqlTokenType.Real or TSqlTokenType.Numeric => Brushes.DarkCyan,
                _ => token.IsKeyword() ? Brushes.MediumBlue : null
            };
            int start = Math.Max(token.Offset, line.Offset);
            int end = Math.Min(line.EndOffset, token.Offset + (token.Text?.Length ?? 0));
            if (brush != null && end > start)
                ChangeLinePart(start, end, element => element.TextRunProperties.SetForegroundBrush(brush));
        }
    }
}
