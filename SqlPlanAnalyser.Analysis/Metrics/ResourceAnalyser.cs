using SqlPlanAnalyser.Core;
using Count = SqlPlanAnalyser.Analysis.Metric<long>;
using Ratio = SqlPlanAnalyser.Analysis.Metric<double>;

namespace SqlPlanAnalyser.Analysis;

public static class ResourceAnalyser
{
    public static IReadOnlyList<OperatorAnalysis> AnalyseStatement(PlanStatement statement, CancellationToken token = default,
        bool estimateInclusiveRows = false)
    {
        var coverage = new PlanCoverage([statement]);
        var timings = TimingAnalyser.AnalyseStatement(statement, token, estimateInclusiveRows);
        var singleQuery = statement.Queries.Count == 1 ? statement.Queries[0] : null;
        var results = new List<OperatorAnalysis>(timings.Count);
        foreach (var timing in timings)
        {
            token.ThrowIfCancellationRequested();
            var metrics = Measure(timing, singleQuery != null && ReferenceEquals(timing.Operator.Query, singleQuery));
            results.Add(new(timing, metrics) { HasRuntime = coverage.HasRuntimeFor(timing.Operator) });
        }
        return results;
    }

    private static ResourceMetrics Measure(OperatorTiming timing, bool singleQuery)
    {
        var op = timing.Operator;
        var parallel = op.Parallel == true;
        var records = parallel ? op.Counters.Where(c => c.Thread > 0).ToArray() : op.Counters;
        var coordinator = parallel ? op.Counters.FirstOrDefault(c => c.Thread == 0) : null;
        var rejection = Validate(op, records, coordinator);
        Count Total(string field, Func<ThreadCounters, long?> read, bool ignoreCoordinatorOffset = false)
        {
            if (rejection != null) return Count.Unavailable(field, rejection);
            if (!ignoreCoordinatorOffset && coordinator != null && read(coordinator) is not (null or 0))
                return Count.Unavailable(field, "Thread 0 has a nonzero counter outside the worker set.");
            long total = 0;
            foreach (var record in records)
            {
                if (read(record) is not long value || value < 0)
                    return Count.Unavailable(field, $"Missing or negative {field} on thread {record.Thread}.");
                if (record.Executions == 0 && value > 0)
                    return Count.Unavailable(field, "A non-executing worker has a positive counter.");
                if (value > long.MaxValue - total)
                    return Count.Unavailable(field, "The worker sum exceeds Int64.");
                total += value;
            }
            return parallel ? Count.Derived(total, $"Sum of {field} across {records.Count} workers, excluding thread 0")
                : Count.Reported(total, $"RunTimeCountersPerThread[0]/@{field}");
        }

        var rows = Total("ActualRows", c => c.Rows);
        var read = Total("ActualRowsRead", c => c.RowsRead);
        var logical = Total("ActualLogicalReads", c => c.LogicalReads);
        var physical = Total("ActualPhysicalReads", c => c.PhysicalReads);
        var executions = parallel
            ? Count.Unavailable("ActualExecutions", "Parallel worker calls do not establish logical execution count.")
            : Total("ActualExecutions", c => c.Executions);

        Ratio Average(Count counter)
        {
            var source = $"{counter.Provenance} / ActualExecutions";
            if (executions.Value is not long count || count <= 0)
                return Ratio.Unavailable(source, executions.UnavailableReason ?? "No executions were recorded.");
            if (counter.Value is not long value || value < 0)
                return Ratio.Unavailable(source, counter.UnavailableReason ?? "Negative resource counter.");
            return Ratio.Derived((double)value / count, source);
        }

        Ratio Skew(string field, Func<ThreadCounters, long?> select, Count total, bool timingCounter = false)
        {
            var source = $"Maximum worker {field} / mean across {records.Count} workers, excluding thread 0";
            if (!parallel) return Ratio.Unavailable(source, "Requires multiple parallel workers.");
            if (total.Value is not long sum || sum <= 0)
                return Ratio.Unavailable(source, total.UnavailableReason ?? "Worker mean is zero.");
            if (records.Any(c => c.Executions is not > 0))
                return Ratio.Unavailable(source, "Worker participation is incomplete.");
            if (timingCounter && (records[0].ExecutionMode is not ("Row" or "Batch") ||
                records.Any(c => c.ExecutionMode != records[0].ExecutionMode)))
                return Ratio.Unavailable(source, "Worker timing scopes differ or execution mode is unknown.");
            var max = records.Max(c => select(c)!.Value);
            return Ratio.Derived(max / ((double)sum / records.Count), source);
        }

        var average = Average(rows);
        var estimate = op.EstimatedRows is double n && n >= 0 && double.IsFinite(n)
            ? Ratio.Estimated(n, "RelOp/@EstimateRows per execution")
            : Ratio.Unavailable("EstimateRows", "No valid estimated row count.");
        var comparable = parallel && records.All(c => c.Executions == 1) &&
            op.EstimatedRebinds == 0 && op.EstimatedRewinds == 0 && rows.Value is long actual
            ? Ratio.Estimated(actual, "Assumes one logical pass from one call per worker and zero estimated rebinds and rewinds")
            : average;

        return new()
        {
            StatementCpuPercent = CpuShare(timing, singleQuery),
            Rows = rows, RowsRead = read, LogicalReads = logical, PhysicalReads = physical,
            Executions = executions, EstimatedRows = estimate,
            RowsPerExecution = average, RowsReadPerExecution = Average(read),
            LogicalReadsPerExecution = Average(logical), PhysicalReadsPerExecution = Average(physical),
            ReportedCpuMsPerExecution = Average(timing.Cpu.ReportedMs),
            ReportedElapsedMsPerExecution = Average(timing.Elapsed.ReportedMs),
            ComparableRows = comparable, CardinalityErrorFactor = ErrorFactor(comparable, estimate),
            RowsReadPerRow = ReadRatio(read, rows),
            RowSkew = Skew("ActualRows", c => c.Rows, rows),
            CpuSkew = Skew("ActualCPUms", c => c.CpuMs, Total("ActualCPUms", c => c.CpuMs), timingCounter: true),
            ElapsedSkew = Skew("ActualElapsedms", c => c.ElapsedMs,
                Total("ActualElapsedms", c => c.ElapsedMs, ignoreCoordinatorOffset: true), timingCounter: true)
        };
    }

    private static string? Validate(PlanOperator op, IReadOnlyList<ThreadCounters> records, ThreadCounters? coordinator)
    {
        if (op.Counters.Count == 0) return "No runtime records.";
        if (op.Parallel == null) return "Operator parallelism is unknown.";
        if (op.Parallel == false)
            return records.Count == 1 && records[0].Thread == 0 ? null : "Expected a single thread 0 record.";
        if (op.Physical == "Parallelism") return "Exchange records may represent different worker contexts.";
        if (op.Query?.DegreeOfParallelism is not > 1 || records.Count != op.Query.DegreeOfParallelism)
            return "Parallel worker count does not match query DOP.";
        if (op.Counters.Any(c => c.Thread is null or < 0) ||
            op.Counters.Select(c => c.Thread).Distinct().Count() != op.Counters.Count)
            return "Missing, negative or duplicate thread ID.";
        if (coordinator != null && coordinator.Executions != 0) return "Thread 0 may have executed work.";
        return null;
    }

    private static Ratio CpuShare(OperatorTiming timing, bool singleQuery)
    {
        const string formula = "100 × self CPU / QueryTimeStats CPU";
        if (!singleQuery) return Ratio.Unavailable(formula, "Requires one query in the statement.");
        if (timing.Operator.Query?.CpuMs is not long cpu || cpu <= 0)
            return Ratio.Unavailable(formula, "Statement CPU is missing or nonpositive.");
        if (timing.Cpu.SelfMs.Reliability == MetricReliability.Estimated)
            return Ratio.Unavailable(formula, "Estimated self CPU cannot establish a verified statement share.");
        if (timing.Operator.Counters is [{ Thread: 0, Executions: > 1 }])
            return Ratio.Unavailable(formula, "Repeated calls have no verified single-execution share.");
        if (timing.Cpu.SelfMs.Value is not long self)
            return Ratio.Unavailable(formula, timing.Cpu.SelfMs.UnavailableReason!);
        if (self < 0 || self > cpu) return Ratio.Unavailable(formula, "Self CPU falls outside statement CPU.");
        return Ratio.Derived(100d * self / cpu, $"{formula} ({self} / {cpu} ms)");
    }

    private static Ratio ErrorFactor(Ratio actual, Ratio estimate)
    {
        const string formula = "Larger row count / smaller row count";
        if (actual.Value is not double a || estimate.Value is not double e)
            return Ratio.Unavailable(formula, actual.UnavailableReason ?? estimate.UnavailableReason!);
        if (a == 0 || e == 0) return Ratio.Unavailable(formula, "A zero row count has no finite multiplicative comparison.");
        double factor = Math.Max(a, e) / Math.Min(a, e);
        if (!double.IsFinite(factor)) return Ratio.Unavailable(formula, "The error factor exceeds numeric range.");
        var direction = a == e ? "Exact estimate" : a > e ? "Underestimate" : "Overestimate";
        var source = $"{direction}. Actual {a:G6} vs estimate {e:G6}. {formula}. {actual.Provenance}";
        return actual.Reliability == MetricReliability.Estimated
            ? Ratio.Estimated(factor, source) : Ratio.Derived(factor, source);
    }

    private static Ratio ReadRatio(Count read, Count rows)
    {
        const string formula = "ActualRowsRead / ActualRows";
        if (read.Value is not long r || rows.Value is not long n)
            return Ratio.Unavailable(formula, read.UnavailableReason ?? rows.UnavailableReason!);
        if (n == 0) return Ratio.Unavailable(formula, "No rows returned.");
        if (r < n) return Ratio.Unavailable(formula, "More rows returned than read. Counters may cover different scopes.");
        return Ratio.Derived((double)r / n, formula);
    }
}
