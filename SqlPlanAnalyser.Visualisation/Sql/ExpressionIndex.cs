using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Visualisation;

public static class ExpressionIndex
{
    public static IReadOnlyList<ComputedExpression> Build(PlanStatement statement, CancellationToken token = default)
    {
        var all = new List<ComputedExpression>();
        var byOperator = new Dictionary<PlanOperator, ComputedExpression[]>();
        foreach (var op in statement.Operators)
        {
            token.ThrowIfCancellationRequested();
            if (op.DefinedValues.Count == 0) continue;
            var expressions = op.DefinedValues.Select(d => new ComputedExpression(op, d)).ToArray();
            all.AddRange(expressions);
            byOperator.Add(op, expressions);
        }
        if (all.Count == 0) return all;
        var names = all.ToLookup(e => e.Name.Trim('[', ']'), StringComparer.Ordinal);
        foreach (var op in statement.Operators)
        {
            token.ThrowIfCancellationRequested();
            foreach (var reference in op.ExpressionReferences)
            {
                var owner = reference.DefinitionIndex is int i ? byOperator[op][i] : null;
                Connect(op, owner, reference.Column.Trim('[', ']'), reference.Role);
            }
            foreach (var predicate in op.PredicateDetails)
            {
                if (predicate.Text.StartsWith('<')) continue;
                var tokens = ExpressionText.Tokenize(predicate.Text);
                for (int i = 0; i < tokens.Count; i++)
                    if (ExpressionText.Reference(tokens, i) is string name)
                        Connect(op, null, name, predicate.Kind);
            }
            if (!byOperator.TryGetValue(op, out var definitions)) continue;
            foreach (var owner in definitions)
            {
                if (owner.Original.StartsWith('<')) continue;
                for (int i = 0; i < owner.Tokens.Count; i++)
                    if (ExpressionText.Reference(owner.Tokens, i) is string name && !owner.Inputs.ContainsKey(name))
                        Connect(op, owner, name, "Formula");
            }
        }
        return all;

        void Connect(PlanOperator consumer, ComputedExpression? owner, string name, string role)
        {
            if (!names.Contains(name)) return;
            ComputedExpression? found = null;
            foreach (var candidate in names[name])
            {
                if (candidate == owner || !InScope(candidate.Operator, consumer, name)) continue;
                if (found != null)
                {
                    if (owner != null) owner.Notice = "Ambiguous input left unchanged: " + name;
                    return;
                }
                found = candidate;
            }
            if (found == null) return;
            if (owner != null) owner.Inputs[name] = found;
            found.References.Add(new(consumer, owner == null ? role : "Used by " + owner.Name));
        }
    }

    private static bool InScope(PlanOperator definition, PlanOperator consumer, string name)
    {
        if (Below(definition, consumer)) return true;
        // A loops inner input can read explicitly correlated outputs of its outer input.
        for (var branch = consumer; branch.Parent is { } join; branch = join)
        {
            if (join.Physical == "Nested Loops" && join.Children is [var outer, var inner] && branch == inner &&
                join.OuterReferences.Any(c => c.Table == null && c.Alias == null && c.Name.Trim('[', ']') == name)
                && Below(definition, outer)) return true;
        }
        return false;
    }

    private static bool Below(PlanOperator definition, PlanOperator consumer)
    {
        for (PlanOperator? node = definition; node != null; node = node.Parent)
            if (node == consumer) return true;
        return false;
    }
}
