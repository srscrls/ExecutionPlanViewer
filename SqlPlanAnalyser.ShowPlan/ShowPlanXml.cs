using System.Xml;
using System.Xml.Linq;
using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.ShowPlan;

internal static class ShowPlanXml
{
    internal static XmlReaderSettings Settings() => new()
    {
        Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null
    };

    // Index the formatted document in the same element order as the original tree.
    // Annotations identify the exact occurrence even when batches reuse statement and node IDs.
    internal static PlanXml FormatXml(XDocument document, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var text = document.ToString();
        var statements = new Dictionary<PlanStatement, int>(ReferenceEqualityComparer.Instance);
        var operators = new Dictionary<PlanOperator, int>();
        using var input = new StringReader(text);
        using var reader = XmlReader.Create(input, Settings());
        using var elements = document.Descendants().GetEnumerator();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (reader.NodeType != XmlNodeType.Element) continue;
            if (!elements.MoveNext() || elements.Current.Name.LocalName != reader.LocalName)
                throw new InvalidDataException("Could not locate the formatted plan elements.");
            int line = ((IXmlLineInfo)reader).LineNumber;
            if (elements.Current.Annotation<PlanStatement>() is { } statement) statements.Add(statement, line);
            if (elements.Current.Annotation<PlanOperator>() is { } op) operators.Add(op, line);
        }
        return new(text, statements, operators);
    }

    internal static bool IsStatement(XElement e) => e.Name.LocalName.StartsWith("Stmt", StringComparison.Ordinal);

    internal static string FormatFragment(XElement node, bool includeChildren, CancellationToken token)
    {
        var root = new XElement(node.Name, node.Attributes());
        var space = XNamespace.Xml + "space";
        var preserve = node.AncestorsAndSelf().Attributes(space).FirstOrDefault()?.Value == "preserve";
        var pending = new Stack<(XElement Source, XElement Target, bool Preserve)>();
        pending.Push((node, root, preserve));
        while (pending.TryPop(out var pair))
        {
            token.ThrowIfCancellationRequested();
            bool elementOnly = !pair.Preserve && pair.Source.HasElements &&
                !pair.Source.Nodes().OfType<XText>().Any(t => t is XCData || !string.IsNullOrWhiteSpace(t.Value));
            foreach (var child in pair.Source.Nodes())
            {
                if (child is not XElement element)
                {
                    if (!elementOnly || child is not XText) pair.Target.Add(child);
                    continue;
                }
                if (!includeChildren && (element.Name.LocalName is "RelOp" or "QueryPlan" || IsStatement(element))) continue;
                var copy = new XElement(element.Name, element.Attributes());
                pair.Target.Add(copy);
                var keepWhitespace = element.Attribute(space) is { } attr ? attr.Value == "preserve" : pair.Preserve;
                pending.Push((element, copy, keepWhitespace));
            }
        }

        var text = new System.Text.StringBuilder();
        using (var writer = XmlWriter.Create(text, new XmlWriterSettings
        {
            OmitXmlDeclaration = true,
            Indent = true,
            IndentChars = "    ",
            NewLineOnAttributes = true,
            NewLineHandling = NewLineHandling.Entitize
        }))
            root.WriteTo(writer);
        return text.ToString();
    }
}
