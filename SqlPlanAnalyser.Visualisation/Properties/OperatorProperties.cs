using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Visualisation;

public sealed class OperatorProperties
{
    public PlanOperator Operator { get; }
    public bool HasJoin => Operator.JoinDetails.Count > 0;
    public bool HasSort => Operator.SortDetails.Count > 0;
    public bool HasObjectDetails => ObjectDetails.Count > 0;
    public bool HasOutputs => Outputs.Count > 0;
    public bool HasPredicates => Predicates.Count > 0;
    public bool HasWarnings => Warnings.Count > 0;
    public string DefinitionsTitle => $"Defined values ({Operator.DefinedValues.Count})";
    public bool HasDefinitions => Operator.DefinedValues.Count > 0;
    public bool HasWorkers => Operator.Counters.Count > 1;
    public string WorkersTitle => $"Worker statistics ({Operator.Counters.Count})";
    public IReadOnlyList<PlanDetail> Memory { get; }
    public bool HasMemory => Memory.Count > 0;
    public IReadOnlyList<PlanDetail> Runtime { get; }
    public IReadOnlyList<PlanDetail> Estimates { get; }
    public IReadOnlyList<PlanDetail> ObjectDetails { get; }
    public IReadOnlyList<PlanDetail> Outputs { get; }
    public IReadOnlyList<PlanDetail> Predicates { get; }
    public IReadOnlyList<PlanDetail> Warnings { get; }

    public string OutputsTitle => $"Output columns ({Outputs.Count})";
    public string PredicatesTitle => $"Predicates ({Predicates.Count})";
    public string WarningsTitle => $"Warnings ({Warnings.Count})";

    public OperatorProperties(PlanOperator op)
    {
        Operator = op;
        var memory = new List<PlanDetail>();
        foreach (var worker in op.Counters)
        {
            foreach (var (key, label) in MemoryFields)
                if (worker.Attributes.TryGetValue(key, out var amount))
                    memory.Add(new($"Thread {worker.Thread?.ToString() ?? "—"} · {label}", $"{amount} KB"));
        }
        Memory = memory;
        var modes = op.Counters.Select(c => c.ExecutionMode).OfType<string>().Distinct().ToArray();
        var runtime = new List<PlanDetail>();
        if (modes.Length > 0) runtime.Add(new("Execution mode", string.Join(", ", modes)));
        if (op.Parallel.HasValue) runtime.Add(new("Parallel", op.Parallel.Value ? "Yes" : "No"));
        if (op.Counters.Count == 1 && op.Counters[0].ReadAheads is long reads)
            runtime.Add(new("Read-ahead reads", $"{reads:N0}"));
        Runtime = runtime;

        static string Number(double? value) => value?.ToString("G10") ?? "—";
        Estimates =
        [
            new("Execution mode", op.EstimatedMode ?? "—"),
            new("Rows per execution", Number(op.EstimatedRows)),
            new("Rows read", Number(op.EstimatedRowsRead)),
            new("Rows without row goal", Number(op.EstimatedRowsWithoutRowGoal)),
            new("Table cardinality", Number(op.TableCardinality)),
            new("Average row size (B)", Number(op.AverageRowSize)),
            new("Rebinds", Number(op.EstimatedRebinds)),
            new("Rewinds", Number(op.EstimatedRewinds)),
            new("CPU cost", Number(op.EstimatedCpu)),
            new("I/O cost", Number(op.EstimatedIo)),
            new("Subtree cost", Number(op.EstimatedSubtreeCost))
        ];

        var fields = new List<PlanDetail>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) fields.Add(new(label, value));
        }
        Add("Database", op.Database);
        Add("Schema", op.Schema);
        Add("Table", op.Table);
        Add("Alias", op.Alias);
        Add("Index", op.Index);
        if (op.Lookup) Add("Lookup", "Yes");
        ObjectDetails = fields;

        Outputs = op.OutputReferences.Count == op.OutputColumns.Count
            ? op.OutputReferences.Select(Column).ToArray()
            : op.OutputColumns.Select(name => new PlanDetail(name, "")).ToArray();
        Predicates = op.PredicateDetails.Select(detail => detail with
        {
            Kind = detail.Kind switch
            {
                "Prefix" => "Seek prefix",
                "StartRange" => "Seek start",
                "EndRange" => "Seek end",
                "SeekPredicates" => "Seek predicates",
                "ProbeResidual" => "Probe residual",
                "PassThru" => "Pass through",
                "StartupExpressionPredicate" => "Startup expression",
                _ => detail.Kind
            }
        }).ToArray();
        Warnings = op.WarningDetails;
    }

    private static readonly (string Key, string Label)[] MemoryFields =
    [
        ("InputMemoryGrant", "Input grant"),
        ("OutputMemoryGrant", "Output grant"),
        ("UsedMemoryGrant", "Used grant")
    ];

    private static PlanDetail Column(OutputColumn column)
    {
        var qualifier = column.Alias ?? column.Table;
        var name = qualifier == null ? column.Name : $"{qualifier}.{column.Name}";
        var source = string.Join(".", new[] { column.Database, column.Schema, column.Table }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        return new(name, source);
    }
}
