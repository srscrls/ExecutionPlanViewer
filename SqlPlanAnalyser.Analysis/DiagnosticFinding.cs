namespace SqlPlanAnalyser.Analysis;

public sealed record DiagnosticFinding(DiagnosticContext Context, FindingKind Kind, FindingPriority Priority,
    MetricReliability Reliability, string Title, string Evidence, string Source, string Recommendation)
{
    public string ReliabilityLabel => Reliability == MetricReliability.DirectlyReported ? "Reported" : Reliability.ToString();

    public string Impact
    {
        get
        {
            if (Context.Row is not { } row) return "";
            var measures = new List<string>();
            if (row.Timing.Cpu.SelfMs.Value is long cpu) measures.Add($"{cpu:N0} ms self CPU");
            if (row.Resources.LogicalReads.Value is long reads) measures.Add($"{reads:N0} logical reads");
            if (row.Resources.RowsRead.Value is long rows) measures.Add($"{rows:N0} rows read");
            return string.Join(" · ", measures);
        }
    }
}
