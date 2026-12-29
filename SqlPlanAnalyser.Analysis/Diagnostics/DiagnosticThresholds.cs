using System.ComponentModel.DataAnnotations;

namespace SqlPlanAnalyser.Analysis;

public sealed record DiagnosticThresholds
{
    public static DiagnosticThresholds Default { get; } = new();

    [Display(Name = "Cardinality error factor"), Range(1.001, int.MaxValue)]
    public double CardinalityFactor { get; init; } = 10;

    [Display(Name = "Cardinality gap (rows)"), Range(1, int.MaxValue)]
    public int RowGap { get; init; } = 100;

    [Display(Name = "Rows read per row returned"), Range(1.001, int.MaxValue)]
    public double ReadFactor { get; init; } = 10;

    [Display(Name = "Excess rows read"), Range(1, int.MaxValue)]
    public int ExtraRows { get; init; } = 1000;

    [Display(Name = "Worker peak / mean"), Range(1.001, int.MaxValue)]
    public double SkewFactor { get; init; } = 1.5;

    [Display(Name = "Skew total rows"), Range(1, int.MaxValue)]
    public int SkewRows { get; init; } = 1000;

    [Display(Name = "Skew peak time (ms)"), Range(1, int.MaxValue)]
    public int SkewMs { get; init; } = 100;

    [Display(Name = "Lookup, loop input or spool logical reads"), Range(1, int.MaxValue)]
    public int WorkReads { get; init; } = 1000;

    [Display(Name = "Lookup, loop input or spool self CPU (ms)"), Range(1, int.MaxValue)]
    public int WorkCpu { get; init; } = 100;

    [Display(Name = "Loop inner executions"), Range(1, int.MaxValue)]
    public int InnerExecutions { get; init; } = 1000;

    [Display(Name = "Large grant (KB)"), Range(1, int.MaxValue)]
    public int GrantKb { get; init; } = 16384;

    [Display(Name = "Low grant use (maximum %)"), Range(0, 99)]
    public int UsedPercent { get; init; } = 20;

    [Display(Name = "Missing index estimated impact (%)"), Range(0, 100)]
    public int IndexImpact { get; init; } = 30;

    [Display(Name = "High priority self CPU (ms)"), Range(1, int.MaxValue)]
    public int HighCpu { get; init; } = 100;

    [Display(Name = "High priority logical reads"), Range(1, int.MaxValue)]
    public int HighReads { get; init; } = 10000;

    [Display(Name = "High priority rows read"), Range(1, int.MaxValue)]
    public int HighRows { get; init; } = 100000;

    [Display(Name = "High priority spill writes"), Range(1, int.MaxValue)]
    public int HighWrites { get; init; } = 1000;

    public void Validate() => Validator.ValidateObject(this, new(this), validateAllProperties: true);
}
