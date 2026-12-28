using SqlPlanAnalyser.Core;
using SqlPlanAnalyser.Analysis;
using static SqlPlanAnalyser.Wpf.DurationConverter;

namespace SqlPlanAnalyser.Wpf;

internal static class StatementDetails
{
    public static string Describe(PlanStatement? statement, IReadOnlyList<OperatorAnalysis> rows)
    {
        if (statement == null) return "";
        var lines = new List<string>
        {
            $"Batch {statement.BatchNumber} · Statement {statement.Ordinal} · {statement.Kind}",
            $"Optimisation   {statement.Optimisation ?? "—"}",
            $"Early abort   {statement.EarlyAbort ?? "—"}",
            $"Retrieved from cache   {statement.RetrievedFromCache?.ToString() ?? "—"}"
        };
        int number = 0;
        foreach (var q in statement.Queries)
        {
            lines.Add($"\nQUERY {++number}    ·    DOP {q.DegreeOfParallelism?.ToString() ?? "—"}");
            lines.Add($"Elapsed   {Format(q.ElapsedMs)}    CPU   {Format(q.CpuMs)}");
            lines.Add($"Compile   {Format(q.CompileElapsedMs)}    CPU   {Format(q.CompileCpuMs)}");
            lines.Add($"UDF elapsed   {Format(q.UdfElapsedMs)}    CPU   {Format(q.UdfCpuMs)}");
            lines.Add("\nMEMORY GRANT");
            if (q.Grant == null) lines.Add("No grant information reported.");
            else
            {
                string Kb(long? n) => n == null ? "—" : $"{n:N0} KB";
                lines.Add($"Requested   {Kb(q.Grant.RequestedKb)}");
                lines.Add($"Granted   {Kb(q.Grant.GrantedKb)}    Peak   {Kb(q.Grant.UsedKb)}");
                if (q.MemoryGrant?.TryGetValue("GrantWaitTime", out var wait) == true && long.TryParse(wait, out var ms))
                    lines.Add($"Grant wait   {Format(ms)}");
            }
            lines.Add("\nWAITS    ·    duration    ·    count");
            if (q.Waits.Count == 0) lines.Add("No wait statistics reported.");
            foreach (var wait in q.Waits.OrderByDescending(w => w.TimeMs))
                lines.Add($"{wait.Type ?? "—"}    ·    {Format(wait.TimeMs)}    ·    {wait.Count?.ToString("N0") ?? "—"}");
        }
        if (rows.Count > 0)
        {
            lines.Add("\nOPERATOR TIMING COVERAGE");
            lines.Add($"Reported CPU   {rows.Count(r => r.Timing.Cpu.ReportedMs.Value != null)} of {rows.Count}");
            lines.Add($"Self CPU   {rows.Count(r => r.Timing.Cpu.SelfMs.Value != null)} of {rows.Count}");
            foreach (var group in rows.Where(r => r.Timing.Cpu.SelfMs.UnavailableReason != null)
                         .GroupBy(r => r.Timing.Cpu.SelfMs.UnavailableReason).OrderByDescending(g => g.Count()))
                lines.Add($"{group.Count()} affected · {group.Key}");
        }
        lines.Add("\n— indicates unavailable data. Compile values may be cached. Separate parse CPU is unavailable.");
        lines.Add("\nSQL\n" + statement.Sql);
        return string.Join(Environment.NewLine, lines);
    }
}
