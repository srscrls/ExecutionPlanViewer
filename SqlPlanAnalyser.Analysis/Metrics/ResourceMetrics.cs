namespace SqlPlanAnalyser.Analysis;

public sealed record ResourceMetrics
{
    public required Metric<double> StatementCpuPercent { get; init; }
    public required Metric<long> Rows { get; init; }
    public required Metric<long> RowsRead { get; init; }
    public required Metric<long> LogicalReads { get; init; }
    public required Metric<long> PhysicalReads { get; init; }
    public required Metric<long> Executions { get; init; }
    public required Metric<double> RowsPerExecution { get; init; }
    public required Metric<double> RowsReadPerExecution { get; init; }
    public required Metric<double> LogicalReadsPerExecution { get; init; }
    public required Metric<double> PhysicalReadsPerExecution { get; init; }
    public required Metric<double> ReportedCpuMsPerExecution { get; init; }
    public required Metric<double> ReportedElapsedMsPerExecution { get; init; }
    public required Metric<double> EstimatedRows { get; init; }
    public required Metric<double> ComparableRows { get; init; }
    public required Metric<double> CardinalityErrorFactor { get; init; }
    public required Metric<double> RowsReadPerRow { get; init; }
    public required Metric<double> RowSkew { get; init; }
    public required Metric<double> CpuSkew { get; init; }
    public required Metric<double> ElapsedSkew { get; init; }
}
