using SqlPlanAnalyser.Core;

namespace SqlPlanAnalyser.Visualisation;

public sealed class OperatorProperties
{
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
        static string Number(double? value) => value?.ToString("G10") ?? "—";
        Estimates =
        [
            new("Execution mode", op.EstimatedMode ?? "—"),
            new("Rows per execution", Number(op.EstimatedRows)),
            new("Rows read", Number(op.EstimatedRowsRead)),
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

    private static PlanDetail Column(OutputColumn column)
    {
        var qualifier = column.Alias ?? column.Table;
        var name = qualifier == null ? column.Name : $"{qualifier}.{column.Name}";
        var source = string.Join(".", new[] { column.Database, column.Schema, column.Table }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        return new(name, source);
    }
}
