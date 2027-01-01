using Microsoft.SqlServer.TransactSql.ScriptDom;
using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Visualisation;

public sealed class ComputedExpression(PlanOperator op, PlanDetail definition)
{
    public PlanOperator Operator => op;
    public string Name => definition.Kind;
    public string Original => definition.Text;
    public string Label => $"{Name}  ·  #{op.NodeId} {op.Physical}";
    internal Dictionary<string, ComputedExpression> Inputs { get; } = new(StringComparer.Ordinal);
    internal HashSet<ExpressionLink> References { get; } = [];
    public IEnumerable<ExpressionLink> Usages => References;
    public IEnumerable<ExpressionLink> Dependencies => Inputs.Values.Select(e => new ExpressionLink(e.Operator, e.Name));
    public bool HasLinks => Inputs.Count + References.Count > 0;
    public string? Notice { get; internal set; }
    internal IList<TSqlParserToken> Tokens { get; } = ExpressionText.Tokenize(definition.Text);

    public string Resolve(CancellationToken cancellation = default)
    {
        if (Original.StartsWith('<')) return Original;
        // Bound the display size even when a DAG duplicates each input many times.
        var result = new System.Text.StringBuilder();
        var active = new HashSet<ComputedExpression> { this };
        var pending = new Stack<(ComputedExpression Expression, int Position)>();
        pending.Push((this, 0));
        while (pending.TryPop(out var frame))
        {
            cancellation.ThrowIfCancellationRequested();
            var (expression, position) = frame;
            var tokens = expression.Tokens;
            if (position == tokens.Count)
            {
                active.Remove(expression);
                if (expression != this) result.Append(')');
                continue;
            }
            if (result.Length > 128_000)
                return "/* Expansion exceeds preview size. Original follows. */\n" + Original;
            pending.Push((expression, position + 1));
            var name = ExpressionText.Reference(tokens, position);
            if (name != null && expression.Inputs.TryGetValue(name, out var input) &&
                !input.Original.StartsWith('<') && active.Add(input))
            {
                result.Append('(');
                pending.Push((input, 0));
            }
            else result.Append(tokens[position].Text);
        }
        return result.ToString();
    }
}
