using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.ShowPlan;

public static class ShowPlanParser
{
    private static XmlReaderSettings Settings() => new()
    {
        Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null
    };

    public static async Task<ExecutionPlan> ParseAsync(Stream input, CancellationToken token = default)
    {
        using var reader = XmlReader.Create(input, Settings());
        return await ReadAsync(reader, token).ConfigureAwait(false);
    }

    public static async Task<ExecutionPlan> ParseTextAsync(string xml, CancellationToken token = default)
    {
        // Clipboard text is already decoded, even when its declaration says UTF-16.
        using var text = new StringReader(xml.TrimStart('\uFEFF', ' ', '\t', '\r', '\n'));
        using var reader = XmlReader.Create(text, Settings());
        return await ReadAsync(reader, token).ConfigureAwait(false);
    }

    private static async Task<ExecutionPlan> ReadAsync(XmlReader reader, CancellationToken token)
    {
        var document = await XDocument.LoadAsync(reader, LoadOptions.None, token).ConfigureAwait(false);
        var root = document.Root ?? throw new InvalidDataException("Missing document root.");
        if (root.Name.LocalName != "ShowPlanXML")
            throw new InvalidDataException("Expected a SQL Server ShowPlanXML document.");

        var statements = new List<PlanStatement>();
        int batchNumber = 0;
        foreach (var batch in root.Descendants(root.Name.Namespace + "Batch"))
        {
            batchNumber++;
            int ordinal = 0;
            foreach (var statement in batch.Descendants().Where(IsStatement))
            {
                token.ThrowIfCancellationRequested();
                var operators = new List<PlanOperator>();
                var queries = new List<QueryStatistics>();
                var pending = new Stack<(XElement Element, PlanOperator? Parent, QueryStatistics? Query)>();
                pending.Push((statement, null, null));
                while (pending.TryPop(out var item))
                {
                    token.ThrowIfCancellationRequested();
                    var (element, parent, query) = item;
                    if (element.Name.LocalName == "QueryPlan")
                    {
                        var stats = Child(element, "QueryTimeStats");
                        var grant = Child(element, "MemoryGrantInfo");
                        var exclusive = Flag(element, "ExclusiveProfileTimeActive");
                        query = new QueryStatistics(Int(element, "DegreeOfParallelism"), Long(stats, "CpuTime"),
                            Long(stats, "ElapsedTime"), grant == null ? null : Attributes(grant), exclusive)
                        {
                            InvalidProfileFlag = exclusive == null && Attr(element, "ExclusiveProfileTimeActive") != null,
                            CompileCpuMs = Long(element, "CompileCPU"),
                            CompileElapsedMs = Long(element, "CompileTime"),
                            UdfCpuMs = Long(stats, "UdfCpuTime"),
                            UdfElapsedMs = Long(stats, "UdfElapsedTime"),
                            Waits = Child(element, "WaitStats")?.Elements(element.Name.Namespace + "Wait")
                                .Select(w => new PlanWait(Attr(w, "WaitType"), Long(w, "WaitTimeMs"), Long(w, "WaitCount")))
                                .ToArray() ?? [],
                            MissingIndexes = ReadMissingIndexes(element).ToArray(),
                            Grant = ReadGrant(element, grant),
                            Evidence = ReadEvidence(element.Elements(element.Name.Namespace + "Warnings").Elements())
                        };
                        queries.Add(query);
                        parent = null;
                    }
                    if (element.Name.LocalName == "RelOp")
                    {
                        var op = ParseOperator(element, parent, query);
                        parent?.Children.Add(op);
                        element.AddAnnotation(op);
                        operators.Add(op);
                        parent = op;
                    }
                    foreach (var child in element.Elements().Reverse())
                        if (!IsStatement(child)) pending.Push((child, parent, query));
                }
                statements.Add(new(batchNumber, ++ordinal, Int(statement, "StatementId"),
                    Attr(statement, "StatementType") ?? statement.Name.LocalName,
                    Attr(statement, "StatementText"), operators, queries)
                {
                    Number = statements.Count + 1,
                    ReadXml = token => FormatFragment(statement, true, token),
                    Optimisation = Attr(statement, "StatementOptmLevel"),
                    EarlyAbort = Attr(statement, "StatementOptmEarlyAbortReason"),
                    RetrievedFromCache = Flag(statement, "RetrievedFromCache")
                });
                statement.AddAnnotation(statements[^1]);
            }
        }
        if (statements.Count == 0) throw new InvalidDataException("No ShowPlan statements found.");
        return new(Attr(root, "Version"), Attr(root, "Build"), statements)
        {
            ReadXml = cancellation => FormatXml(document, cancellation)
        };
    }

    // Index the formatted document in the same element order as the original tree.
    // Annotations identify the exact occurrence even when batches reuse statement and node IDs.
    private static PlanXml FormatXml(XDocument document, CancellationToken token)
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

    private static bool IsStatement(XElement e) => e.Name.LocalName.StartsWith("Stmt", StringComparison.Ordinal);

    // Stop at nested operators and plans so metadata belongs to its reporting node.
    private static IEnumerable<XElement> LocalElements(XElement node)
    {
        var pending = new Stack<XElement>(node.Elements().Reverse());
        while (pending.TryPop(out var element))
        {
            if (element.Name.LocalName is "RelOp" or "QueryPlan" || IsStatement(element)) continue;
            yield return element;
            foreach (var child in element.Elements().Reverse()) pending.Push(child);
        }
    }

    private static IEnumerable<ParameterComparison> ReadParameterComparisons(XElement[] local, XElement? obj)
    {
        if (obj == null) yield break;
        foreach (var compare in local.Where(e => e.Name.LocalName == "Compare"))
        {
            if (!compare.Ancestors().TakeWhile(a => a.Name.LocalName != "RelOp").Any(a => a.Name.LocalName == "Predicate"))
                continue;
            var operands = compare.Elements().ToArray();
            if (operands.Length != 2 || Attr(compare, "CompareOp") is not string comparison ||
                Child(operands[0], "Identifier") is not { } identifier ||
                Child(identifier, "ColumnReference") is not { } reference ||
                Attr(reference, "Table") != Attr(obj, "Table") || Attr(reference, "Alias") != Attr(obj, "Alias") ||
                Attr(reference, "Column") is not string column) continue;

            // A parameter may be wrapped in an implicit conversion under a computed constant.
            var scalar = operands[1];
            while (scalar != null)
            {
                if (Child(scalar, "Convert") is { } conversion && Flag(conversion, "Implicit") == true)
                    scalar = Child(conversion, "ScalarOperator");
                else if (Child(scalar, "Identifier") is { } id && Child(id, "ColumnReference") is { } value &&
                    Attr(value, "Table") == null && Attr(value, "Column") is string name)
                {
                    if (name.StartsWith('@'))
                    {
                        yield return new(column, comparison, name);
                        break;
                    }
                    scalar = Child(value, "ScalarOperator");
                }
                else break;
            }
        }
    }

    private static PlanOperator ParseOperator(XElement node, PlanOperator? parent, QueryStatistics? query)
    {
        var local = LocalElements(node).ToArray();
        var obj = local.FirstOrDefault(e => e.Name.LocalName == "Object");
        var predicates = local.Where(e => e.Name.LocalName is "SeekPredicates" or "Predicate" or "Residual"
            or "ProbeResidual" or "PassThru" or "StartupExpressionPredicate").ToArray();
        var warnings = local.Where(e => e.Name.LocalName == "Warnings" ||
            (e.Name.LocalName == "Convert" && Flag(e, "Implicit") == true)).ToArray();
        return new()
        {
            Evidence = ReadEvidence(local),
            Lookup = local.Any(e => e.Name.LocalName == "IndexScan" && Flag(e, "Lookup") == true),
            HasResidualPredicate = local.Any(e => e.Name.LocalName is "Residual" or "ProbeResidual" ||
                (e.Name.LocalName == "Predicate" && e.Parent?.Name.LocalName is "IndexScan" or "TableScan")),
            Query = query, Parent = parent, NodeId = Int(node, "NodeId"),
            Physical = Attr(node, "PhysicalOp"), Logical = Attr(node, "LogicalOp"),
            Database = Attr(obj, "Database"), Schema = Attr(obj, "Schema"),
            Table = Attr(obj, "Table"), Index = Attr(obj, "Index"), Alias = Attr(obj, "Alias"),
            ParameterComparisons = ReadParameterComparisons(local, obj).Distinct().ToArray(),
            PredicateText = local.Where(e => e.Name.LocalName == "Predicate")
                .Select(e => Attr(Child(e, "ScalarOperator"), "ScalarString")).FirstOrDefault(text => text != null),
            PredicateColumns = local.Where(e => e.Name.LocalName == "ColumnReference" &&
                    e.Ancestors().TakeWhile(a => a != node).Any(a => a.Name.LocalName is "RangeColumns" or "Predicate") &&
                    (Attr(e, "Table") == null || Attr(e, "Table") == Attr(obj, "Table")) &&
                    (Attr(e, "Alias") == null || Attr(e, "Alias") == Attr(obj, "Alias")))
                .Select(e => Attr(e, "Column")).OfType<string>().Distinct().ToArray(),
            AverageRowSize = Number(node, "AvgRowSize"),
            TableCardinality = Number(node, "TableCardinality"),
            EstimatedRowsWithoutRowGoal = Number(node, "EstimateRowsWithoutRowGoal"),
            JoinDetails = ReadJoinKeys(local).ToArray(),
            SortDetails = local.Where(e => e.Name.LocalName == "OrderByColumn")
                .Select(e => new PlanDetail(Flag(e, "Ascending") switch
                {
                    true => "Ascending", false => "Descending", null => "Order unspecified"
                }, ColumnName(Child(e, "ColumnReference")) ?? e.ToString())).ToArray(),
            DefinedValues = local.Where(e => e.Name.LocalName == "DefinedValue" && Child(e, "ScalarOperator") != null)
                .Select(e => new PlanDetail(ColumnName(Child(e, "ColumnReference")) ?? "Expression",
                    Attr(Child(e, "ScalarOperator"), "ScalarString") ?? e.ToString())).ToArray(),
            EstimatedRows = Number(node, "EstimateRows"),
            EstimatedRowsRead = Number(node, "EstimatedRowsRead"),
            EstimatedRebinds = Number(node, "EstimateRebinds"),
            EstimatedRewinds = Number(node, "EstimateRewinds"),
            EstimatedCpu = Number(node, "EstimateCPU"), EstimatedIo = Number(node, "EstimateIO"),
            EstimatedSubtreeCost = Number(node, "EstimatedTotalSubtreeCost"),
            EstimatedMode = Attr(node, "EstimatedExecutionMode"), Parallel = Flag(node, "Parallel"),
            Counters = local.Where(e => e.Name.LocalName == "RunTimeCountersPerThread")
                .Select(e => new ThreadCounters(Int(e, "Thread"), Long(e, "ActualRows"),
                    Long(e, "ActualRowsRead"), Long(e, "ActualExecutions"), Long(e, "ActualCPUms"),
                    Long(e, "ActualElapsedms"), Long(e, "ActualLogicalReads"), Long(e, "ActualPhysicalReads"),
                    Attr(e, "ActualExecutionMode"), Attributes(e))
                    {
                        ReadAheads = Long(e, "ActualReadAheads"),
                        EndOfScans = Long(e, "ActualEndOfScans")
                    }).ToArray(),
            OutputReferences = References(Child(node, "OutputList")?.Elements() ?? []),
            OuterReferences = References(local.Where(e => e.Name.LocalName == "OuterReferences").Elements()),
            OutputColumns = Child(node, "OutputList")?.Elements().Select(e => Attr(e, "Column") ?? e.ToString()).ToArray() ?? [],
            Predicates = predicates.Select(e => e.ToString()).ToArray(),
            PredicateDetails = predicates.SelectMany(ReadPredicateDetails).ToArray(),
            Warnings = warnings.Select(e => e.ToString()).ToArray(),
            WarningDetails = warnings.SelectMany(ReadWarningDetails).ToArray(),
            ReadLocalXml = token => FormatFragment(node, false, token),
            ReadSubtreeXml = token => FormatFragment(node, true, token),
            ReadXml = () => node.ToString()
        };
    }

    // Strip source indentation on the display copy only. Skip input trees unless requested.
    private static OutputColumn[] References(IEnumerable<XElement> elements) =>
        elements.Where(e => e.Name.LocalName == "ColumnReference" && Attr(e, "Column") != null)
            .Select(e => new OutputColumn(Attr(e, "Column")!, Attr(e, "Table"), Attr(e, "Alias"),
                Attr(e, "Schema"), Attr(e, "Database"))).ToArray();

    private static string FormatFragment(XElement node, bool includeChildren, CancellationToken token)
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

    private static string? ColumnName(XElement? column)
    {
        if (Attr(column, "Column") is not string name) return null;
        return (Attr(column, "Alias") ?? Attr(column, "Table")) is string source ? $"{source}.{name}" : name;
    }

    private static IEnumerable<PlanDetail> ReadJoinKeys(IEnumerable<XElement> local)
    {
        foreach (var element in local)
        {
            var label = element.Name.LocalName switch
            {
                "HashKeysBuild" => "Build key",
                "HashKeysProbe" => "Probe key",
                "InnerSideJoinColumns" => "Inner key",
                "OuterSideJoinColumns" => "Outer key",
                "OuterReferences" => "Outer reference",
                _ => null
            };
            if (label == null) continue;
            foreach (var column in element.Elements(element.Name.Namespace + "ColumnReference"))
                if (ColumnName(column) is string name) yield return new(label, name);
        }
    }

    private static IEnumerable<PlanDetail> ReadPredicateDetails(XElement predicate)
    {
        if (predicate.Name.LocalName == "SeekPredicates")
        {
            var ranges = predicate.Descendants().Where(e => e.Name.LocalName is "Prefix" or "StartRange" or "EndRange");
            bool found = false;
            foreach (var range in ranges)
            {
                found = true;
                var columns = Child(range, "RangeColumns")?.Elements().Select(c => Attr(c, "Column")).ToArray();
                var values = Child(range, "RangeExpressions")?.Elements().Select(e => Attr(e, "ScalarString")).ToArray();
                var comparison = Attr(range, "ScanType") switch
                {
                    "EQ" => "=", "GT" => ">", "GE" => ">=", "LT" => "<", "LE" => "<=",
                    var other => other
                };
                var text = columns is { Length: > 0 } && columns.All(c => c != null) &&
                    values?.Length == columns.Length && values.All(v => v != null) && comparison != null
                    ? $"{string.Join(", ", columns)} {comparison} {string.Join(", ", values)}"
                    : range.ToString();
                yield return new(range.Name.LocalName, text);
            }
            if (found) yield break;
        }
        yield return new(predicate.Name.LocalName, Attr(Child(predicate, "ScalarOperator"), "ScalarString") ?? predicate.ToString());
    }

    private static IEnumerable<PlanDetail> ReadWarningDetails(XElement warning)
    {
        static string Fields(XElement element) => string.Join(Environment.NewLine,
            element.Attributes().Where(a => !a.IsNamespaceDeclaration).Select(a => $"{a.Name.LocalName} = {a.Value}"));

        if (warning.Name.LocalName == "Convert")
        {
            yield return new("Implicit conversion", Attr(warning.Parent, "ScalarString") ?? Fields(warning));
            yield break;
        }

        var fields = Fields(warning);
        if (fields.Length > 0) yield return new("Warnings", fields);
        foreach (var item in warning.Elements())
        {
            if (item.Name.LocalName == "SpillOccurred" && Flag(item, "Detail") == false) continue;
            var text = Fields(item);
            yield return new(item.Name.LocalName, item.HasElements || text.Length == 0 ? item.ToString() : text);
        }
    }

    private static GrantEvidence? ReadGrant(XElement query, XElement? grant)
    {
        var warning = Child(query, "Warnings")?.Elements(query.Name.Namespace + "MemoryGrantWarning")
            .FirstOrDefault(e => Attr(e, "GrantWarningKind") == "Excessive Grant");
        if (grant == null && warning == null) return null;
        long? Value(string name) => Long(grant, name) ?? Long(warning, name);
        return new(Value("RequestedMemory"), Value("GrantedMemory"), Value("MaxUsedMemory"), warning != null);
    }

    private static IEnumerable<MissingIndexEvidence> ReadMissingIndexes(XElement query)
    {
        var ns = query.Name.Namespace;
        if (Child(query, "MissingIndexes") is not { } indexes) yield break;
        foreach (var group in indexes.Elements(ns + "MissingIndexGroup"))
        {
            if (Number(group, "Impact") is not double impact || impact is < 0 or > 100) continue;
            foreach (var index in group.Elements(ns + "MissingIndex"))
            {
                if (Attr(index, "Table") is not { Length: > 0 } table) continue;
                var name = string.Join(".", new[] { Attr(index, "Database"), Attr(index, "Schema"), table }
                    .Where(s => !string.IsNullOrWhiteSpace(s)));
                var columns = index.Elements(ns + "ColumnGroup").Select(g =>
                    $"{Attr(g, "Usage")} {string.Join(", ", g.Elements(ns + "Column").Select(c => Attr(c, "Name")))}").ToArray();
                yield return new(name, impact, columns);
            }
        }
    }

    private static PlanEvidence ReadEvidence(IEnumerable<XElement> elements)
    {
        var spills = new List<SpillEvidence>();
        var conversions = new HashSet<ConversionEvidence>();
        foreach (var e in elements)
        {
            var name = e.Name.LocalName;
            if (name == "Convert" && Flag(e, "Implicit") == true)
            {
                var predicate = e.Ancestors().TakeWhile(a => a.Name.LocalName != "RelOp")
                    .Any(a => a.Name.LocalName is "Predicate" or "SeekPredicates" or "Residual" or "ProbeResidual"
                        or "PassThru" or "StartupExpressionPredicate");
                var expression = Attr(e.Parent, "ScalarString") ?? $"Implicit conversion to {Attr(e, "DataType") ?? "unspecified type"}";
                conversions.Add(new(expression, null, predicate, false));
            }
            if (e.Parent?.Name.LocalName != "Warnings") continue;
            if (name == "PlanAffectingConvert" && Attr(e, "Expression") is string text &&
                text.TrimStart().StartsWith("CONVERT_IMPLICIT(", StringComparison.OrdinalIgnoreCase))
                conversions.Add(new(text, Attr(e, "ConvertIssue"), false, true));
            if (name == "SpillOccurred" && Flag(e, "Detail") == false) continue;
            if (name is "SpillToTempDb" or "SpillOccurred" or "SortSpillDetails" or "HashSpillDetails" or "ExchangeSpillDetails")
                spills.Add(new(name, Long(e, "SpillLevel"), Long(e, "SpilledThreadCount"),
                    Long(e, "WritesToTempDb"), Long(e, "ReadsFromTempDb")));
        }
        return spills.Count == 0 && conversions.Count == 0 ? PlanEvidence.Empty : new(spills, conversions.ToArray());
    }

    private static XElement? Child(XElement e, string name) => e.Element(e.Name.Namespace + name);
    private static Dictionary<string, string> Attributes(XElement e) =>
        e.Attributes().ToDictionary(a => a.Name.ToString(), a => a.Value);
    private static string? Attr(XElement? e, string name) => (string?)e?.Attribute(name);
    private static int? Int(XElement e, string name) => int.TryParse(Attr(e, name), CultureInfo.InvariantCulture, out var n) ? n : null;
    private static long? Long(XElement? e, string name) => long.TryParse(Attr(e, name), CultureInfo.InvariantCulture, out var n) ? n : null;
    private static double? Number(XElement e, string name) =>
        double.TryParse(Attr(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null;
    private static bool? Flag(XElement e, string name) => Attr(e, name)?.ToLowerInvariant() switch
    {
        "1" or "true" => true, "0" or "false" => false, _ => null
    };
}
