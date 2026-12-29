using SqlPlanAnalyser.Core;
using Milliseconds = SqlPlanAnalyser.Analysis.Metric<long>;

namespace SqlPlanAnalyser.Analysis;

public static class TimingAnalyser
{
    public static IReadOnlyList<OperatorTiming> AnalyseStatement(PlanStatement statement, CancellationToken token = default,
        bool estimateInclusiveRows = false)
    {
        var results = new Dictionary<PlanOperator, OperatorTiming>();
        foreach (var group in statement.Operators.GroupBy(op => op.Query, ReferenceEqualityComparer.Instance))
        {
            token.ThrowIfCancellationRequested();
            AnalyseGroup(group.ToArray(), group.First().Query, false, results, token, estimateInclusiveRows);
        }
        return statement.Operators.Select(op => results[op]).ToArray();
    }

    // Pass the QueryStatistics instance from the statement. Equal statistics can belong to different queries.
    public static IReadOnlyList<OperatorTiming> Analyse(PlanStatement statement, QueryStatistics query,
        bool confirmedInclusiveRowProfile = false)
    {
        var nodes = statement.Operators.Where(op => ReferenceEquals(op.Query, query)).ToArray();
        if (nodes.Length == 0) return [];

        var results = new Dictionary<PlanOperator, OperatorTiming>();
        AnalyseGroup(nodes, query, confirmedInclusiveRowProfile, results, default);
        return nodes.Select(op => results[op]).ToArray();
    }

    private static void AnalyseGroup(PlanOperator[] nodes, QueryStatistics? query, bool confirmedInclusiveRowProfile,
        Dictionary<PlanOperator, OperatorTiming> results, CancellationToken token, bool estimateInclusiveRows = false)
    {
        var parallel = query?.DegreeOfParallelism > 1;
        var rejection = query == null ? null : ValidateExecution(nodes, query, parallel);
        // Never infer scope from version, matching durations or a partial set of workers.
        bool estimate = estimateInclusiveRows && rejection == null && !parallel &&
            query is { ExclusiveProfileTimeActive: null, InvalidProfileFlag: false } &&
            nodes.Any(n => n.Counters.FirstOrDefault()?.ExecutionMode == "Row") &&
            nodes.All(n => n.Counters.Count == 0 || n.Counters[0].ExecutionMode is "Row" or "Batch");
        var workers = new Dictionary<PlanOperator, Dictionary<int, TimingBreakdown>>();
        // ShowPlan stores parents before their inputs. Process children first without recursive calls.
        foreach (var op in nodes.Reverse())
        {
            token.ThrowIfCancellationRequested();
            if (parallel && rejection == null)
            {
                results[op] = AnalyseParallel(op, query!, confirmedInclusiveRowProfile, workers);
                continue;
            }
            var localRejection = rejection ?? SerialCounterIssue(op);
            var cpu = Measure(op, true, query, confirmedInclusiveRowProfile, localRejection, Raw(op, true),
                child => results[child].Cpu, op.Counters.FirstOrDefault()?.ExecutionMode, estimate);
            var elapsed = Measure(op, false, query, confirmedInclusiveRowProfile, localRejection, Raw(op, false),
                child => results[child].Elapsed, op.Counters.FirstOrDefault()?.ExecutionMode, estimate);
            results[op] = new(op, cpu, elapsed);
        }
    }

    private static string? ValidateExecution(PlanOperator[] nodes, QueryStatistics query, bool parallel)
    {
        if (nodes.All(op => op.Counters.Count == 0))
            return "No runtime counters were recorded for this query.";
        if (query.DegreeOfParallelism is null or < 0)
            return "Query DOP is missing or invalid.";
        if (nodes.Count(op => op.Parent == null) != 1)
            return "Expected one complete operator tree.";
        var expected = new HashSet<PlanOperator> { nodes.Single(op => op.Parent == null) };
        foreach (var op in nodes)
        {
            var node = $"Node {op.NodeId}";
            if (!expected.Remove(op))
                return $"{node} is disconnected or out of order.";

            foreach (var child in op.Children)
                if (child.Parent != op || !ReferenceEquals(child.Query, query) || !expected.Add(child))
                    return $"{node} has a duplicate or out-of-scope input.";
        }
        if (expected.Count != 0) return "Some inputs are missing from the operator list.";
        if (parallel) return null;
        foreach (var op in nodes)
        {
            var node = $"Node {op.NodeId}";
            if (op.Parallel != false || op.Physical == "Parallelism")
                return $"{node} is parallel or lacks explicit serial evidence.";
            if (op.Counters.Count > 1 || op.Counters.Any(c => c.Thread != 0))
                return $"{node} has ambiguous or non-serial worker records.";
        }
        return null;
    }

    private static string? SerialCounterIssue(PlanOperator op)
    {
        if (op.Counters.Count == 0) return "This operator has no runtime record.";
        var counter = op.Counters[0];
        if (counter.Executions is not > 0) return "This operator has no confirmed execution.";
        if (counter.ExecutionMode is not ("Row" or "Batch")) return "Missing or unknown actual execution mode.";
        if (counter.Executions > 1 && !IsLeaf(op))
            return "Repeated internal calls do not establish comparable input intervals.";
        return null;
    }

    private static bool IsLeaf(PlanOperator op) => op.Children.Count == 0 && op.Physical is
        ("Index Scan" or "Clustered Index Scan" or "Index Seek" or "Clustered Index Seek" or "Table Scan"
         or "Constant Scan" or "Columnstore Index Scan" or "Table-valued function" or "RID Lookup" or "Key Lookup");

    private static Milliseconds Raw(PlanOperator op, bool cpu)
    {
        var field = cpu ? "ActualCPUms" : "ActualElapsedms";
        var counter = op.Counters.Count == 1 ? op.Counters[0] : null;
        var value = cpu ? counter?.CpuMs : counter?.ElapsedMs;
        var source = $"Node {op.NodeId}, thread {counter?.Thread?.ToString() ?? "unknown"}, RunTimeCountersPerThread/@{field}";
        return value is long ms ? Milliseconds.Reported(ms, source)
            : Milliseconds.Unavailable(source, op.Counters.Count switch
            {
                0 => "This operator has no runtime counters.",
                1 => $"{field} is absent.",
                _ => "Multiple worker records. Inspect individual counters in Properties."
            });
    }

    private static TimingBreakdown Measure(PlanOperator op, bool cpu, QueryStatistics? query,
        bool confirmedInclusive, string? rejection, Milliseconds raw, Func<PlanOperator, TimingBreakdown?> inputFor,
        string? mode, bool estimate = false)
    {
        var source = raw.Provenance;
        var value = raw.Value;
        var field = cpu ? "ActualCPUms" : "ActualElapsedms";
        TimingBreakdown Reject(string reason)
        {
            var missing = Milliseconds.Unavailable(source, reason);
            return new(raw, missing, missing);
        }

        if (estimate && rejection != null && (mode == "Row" || op.Counters.Count == 0))
        {
            // Preserve the self-time rejection even when the aggregate has useful evidence.
            if (op.Physical == "Compute Scalar" && op.Counters.Count == 0 && op.Children.Count == 1 &&
                inputFor(op.Children[0])?.SubtreeMs.Value is long input)
            {
                var bound = Milliseconds.Estimated(input,
                    $"Assuming inclusive row timing, input node {op.Children[0].NodeId} supplies a lower bound. Scalar work is unmeasured.")
                    with { IsLowerBound = true };
                return Reject(rejection) with { SubtreeMs = bound };
            }
            if (op.Counters.Count == 1 && op.Counters[0].Executions > 1 && value is >= 0)
            {
                var counter = op.Counters[0];
                var total = Milliseconds.Estimated(value.Value,
                    $"{source}, assumed inclusive row total across {counter.Executions} calls.");
                var selfEstimate = RepeatedSelf(op, value.Value, source, inputFor);
                return new(raw, selfEstimate, total);
            }
        }
        if (rejection != null) return Reject(rejection);
        if (query == null) return Reject("No enclosing QueryPlan.");
        if (value == null) return Reject(raw.UnavailableReason!);
        if (value < 0) return Reject("Negative runtime counter.");
        if (IsLeaf(op))
        {
            var calls = op.Counters.Count == 1 ? op.Counters[0].Executions : null;
            var basis = calls > 1 ? $"total over {calls} executions" : "single execution";
            var leaf = Milliseconds.Reported(value.Value, $"{source}, {mode} leaf, {basis}");
            return new(raw, leaf, leaf);
        }

        if (mode == "Batch" || query.ExclusiveProfileTimeActive == true)
        {
            var basis = mode == "Batch" ? "batch-mode local counter" : "ExclusiveProfileTimeActive=true";
            var self = Milliseconds.Reported(value.Value, $"{source}, {basis}");
            if (cpu && (mode == "Batch" || query.DegreeOfParallelism <= 1) &&
                (SupportedInputs(op) || (mode == "Row" && SerialInputs(op))))
            {
                long sum = value.Value;
                bool estimatedInput = false;
                foreach (var child in op.Children)
                {
                    var input = inputFor(child)?.SubtreeMs;
                    if (RepeatedSerialInput(child) || input?.Value is not long duration || input.IsLowerBound ||
                        duration > long.MaxValue - sum)
                        return new(raw, self, Milliseconds.Unavailable(source,
                            $"Child {child.NodeId} has incomplete CPU coverage or the sum exceeds Int64."));
                    estimatedInput |= input.Reliability == MetricReliability.Estimated;
                    sum += duration;
                }
                var formulaSource = $"{self.Provenance} plus complete direct input CPU subtrees";
                return new(raw, self, estimatedInput
                    ? Milliseconds.Estimated(sum, $"{formulaSource}, including assumed inclusive row CPU")
                    : Milliseconds.Derived(sum, formulaSource));
            }
            return new(raw, self, Milliseconds.Unavailable(source,
                "Exclusive intervals do not establish full subtree coverage."));
        }
        if (query.InvalidProfileFlag)
            return Reject("ExclusiveProfileTimeActive has an invalid value.");
        if (query.ExclusiveProfileTimeActive == null && !confirmedInclusive && !estimate)
            return Reject("Inclusive profiling is unconfirmed. ExclusiveProfileTimeActive is absent.");

        var scope = estimate ? "Assumed inclusive serial row profiling. ExclusiveProfileTimeActive is absent."
            : query.ExclusiveProfileTimeActive == false
            ? "ExclusiveProfileTimeActive=false, row mode" : "caller-confirmed inclusive row profile";
        if (query.DegreeOfParallelism > 1 &&
            (!SupportedInputs(op) || op.Children.Any(c => inputFor(c)?.SubtreeMs.Value == null)))
            return Reject("Incomplete same-worker subtree or exchange boundary.");
        var subtree = estimate ? Milliseconds.Estimated(value.Value, $"{source}, {scope}")
            : Milliseconds.Reported(value.Value, $"{source}, {scope}");
        TimingBreakdown NoSelf(string reason) => new(raw, Milliseconds.Unavailable(source, reason), subtree);

        if (!SupportedInputs(op) && !(mode == "Row" && query.DegreeOfParallelism <= 1 && SerialInputs(op)))
            return NoSelf("Unsupported operator shape or duplicate inputs.");

        long remaining = value.Value;
        var inputs = new List<string>();
        foreach (var child in op.Children)
        {
            if (estimate && child.Counters.FirstOrDefault()?.ExecutionMode == "Batch")
                return NoSelf($"Child {child.NodeId} crosses a mode boundary. Estimated row self time is withheld.");
            if (inputFor(child)?.SubtreeMs.IsLowerBound == true)
                return NoSelf($"Child {child.NodeId} has only a lower bound. Its unmeasured work cannot be separated.");
            if (RepeatedSerialInput(child))
                return NoSelf($"Child {child.NodeId} executed repeatedly. Its interval cannot be matched to this call.");
            if (inputFor(child)?.SubtreeMs.Value is not long duration)
                return NoSelf($"Child {child.NodeId} has no comparable {field} subtree measurement.");
            if (duration > remaining)
                return NoSelf("Direct child intervals exceed the parent measurement.");
            remaining -= duration;
            inputs.Add($"node {child.NodeId} ({duration} ms)");
        }
        var formula = $"{source} ({value} ms) minus direct inputs {string.Join(", ", inputs)}, {scope}";
        return new(raw, estimate ? Milliseconds.Estimated(remaining, formula)
            : Milliseconds.Derived(remaining, formula), subtree);
    }

    private static OperatorTiming AnalyseParallel(PlanOperator op, QueryStatistics query, bool confirmedInclusive,
        Dictionary<PlanOperator, Dictionary<int, TimingBreakdown>> workers)
    {
        var source = $"Node {op.NodeId}, DOP {query.DegreeOfParallelism}";
        var rawCpu = Raw(op, true);
        var rawElapsed = Raw(op, false);
        var noWallTime = Milliseconds.Unavailable(source,
            "Parallel worker intervals may overlap. Operator wall-clock time is unknown.");
        var elapsed = new TimingBreakdown(rawElapsed, noWallTime, noWallTime);
        OperatorTiming Reject(string reason)
        {
            var missing = Milliseconds.Unavailable(source, reason);
            return new(op, new(rawCpu, missing, missing), elapsed) { LongestWorkerMs = missing };
        }

        if (op.Physical == "Parallelism")
            return Reject("An exchange separates worker contexts.");
        if (op.Parallel != true)
            return Reject("A coordinator or unspecified operator in a parallel DOP query lacks worker coverage.");
        var records = op.Counters;
        if (records.Any(c => c.Thread is null or < 0) ||
            records.Select(c => c.Thread).Distinct().Count() != records.Count)
            return Reject("Missing, negative or duplicate worker ID.");
        var active = records.Where(c => c.Thread > 0).ToArray();
        if (active.Length != query.DegreeOfParallelism || active.Any(c => c.Executions != 1))
            return Reject("Expected one execution per worker and a complete DOP-sized worker set.");
        var mode = active[0].ExecutionMode;
        if (mode is not ("Row" or "Batch") || active.Any(c => c.ExecutionMode != mode))
            return Reject("Workers have missing or inconsistent execution modes.");

        var longest = active.Any(c => c.ElapsedMs is null or < 0)
            ? Milliseconds.Unavailable(source, "Missing or negative worker elapsed counter.")
            : Milliseconds.Derived(active.Max(c => c.ElapsedMs!.Value),
                $"{source}, maximum worker ActualElapsedms excluding thread 0. Not wall-clock time.");
        var coordinator = records.SingleOrDefault(c => c.Thread == 0);
        if (coordinator != null && (coordinator.Executions != 0 || coordinator.CpuMs != 0 || coordinator.Rows > 0))
            return Reject("Thread 0 may have contributed CPU or executed work.") with { LongestWorkerMs = longest };

        var timings = new Dictionary<int, TimingBreakdown>();
        foreach (var record in active)
        {
            int id = record.Thread!.Value;
            var origin = $"{source}, thread {id}, ActualCPUms";
            var raw = record.CpuMs is long ms ? Milliseconds.Reported(ms, origin)
                : Milliseconds.Unavailable(origin, "Missing worker CPU counter.");
            timings[id] = Measure(op, true, query, confirmedInclusive, null, raw,
                child => workers.GetValueOrDefault(child)?.GetValueOrDefault(id), mode);
        }
        workers[op] = timings;

        Milliseconds Sum(string scope, Func<TimingBreakdown, Milliseconds> select)
        {
            long total = 0;
            foreach (var (id, timing) in timings)
            {
                var metric = select(timing);
                if (metric.Value is not long value)
                    return Milliseconds.Unavailable(source, $"Thread {id}: {metric.UnavailableReason}");
                if (value > long.MaxValue - total)
                    return Milliseconds.Unavailable(source, "Worker CPU sum exceeds Int64.");
                total += value;
            }
            return Milliseconds.Derived(total,
                $"{source}, sum of {mode} worker {scope} CPU, excluding thread 0. Example: {select(timings.First().Value).Provenance}");
        }

        var cpu = new TimingBreakdown(rawCpu, Sum("self", t => t.SelfMs), Sum("subtree", t => t.SubtreeMs));
        return new(op, cpu, elapsed) { LongestWorkerMs = longest };
    }

    private static Milliseconds RepeatedSelf(PlanOperator op, long total, string source,
        Func<PlanOperator, TimingBreakdown?> inputFor)
    {
        var calls = op.Counters[0].Executions;
        bool Matches(PlanOperator node) =>
            node.Counters is [{ Thread: 0, ExecutionMode: "Row" } counter] &&
            counter.Executions == calls && counter.EndOfScans == calls;
        if (!SupportedInputs(op) || !Matches(op))
            return Milliseconds.Unavailable(source, "Repeated calls require a supported shape and matching completed scans.");

        long remaining = total;
        bool ceiling = false;
        var inputs = new List<string>();
        foreach (var child in op.Children)
        {
            var subtree = inputFor(child)?.SubtreeMs;
            var measured = child;
            if (subtree?.IsLowerBound == true && child.Physical == "Compute Scalar" &&
                child.Counters.Count == 0 && child.Children is [var input] && IsLeaf(input))
            {
                measured = input;
                ceiling = true;
            }
            if (!Matches(measured) || !(IsLeaf(measured) || SupportedInputs(measured)) ||
                subtree?.Value is not long duration || duration < 0 || duration > remaining)
                return Milliseconds.Unavailable(source,
                    $"Input {child.NodeId} requires a compatible row total within the parent time and {calls} completed calls.");
            remaining -= duration;
            inputs.Add($"node {measured.NodeId} ({duration} ms)");
        }
        var note = ceiling ? " Upper bound only. The remainder includes unmeasured Compute Scalar work." : "";
        return Milliseconds.Estimated(remaining,
            $"{source} ({total} ms) minus {string.Join(" and ", inputs)}, assuming inclusive row timing over " +
            $"{calls} matching completed calls. Millisecond precision limits this estimate." + note)
            with { IsUpperBound = ceiling };
    }

    private static bool RepeatedSerialInput(PlanOperator child) =>
        child.Counters is [{ Thread: 0, Executions: > 1 }];

    private static bool SerialInputs(PlanOperator op) => op.Physical switch
    {
        "Table Insert" or "Clustered Index Insert" or "Sequence Project" or "Segment" => op.Children.Count == 1,
        "Concatenation" => op.Children.Count >= 2,
        _ => false
    };

    private static bool SupportedInputs(PlanOperator op)
    {
        // Restrict subtraction to ordinary pull-based inputs with a known shape.
        int expectedInputs = op.Physical switch
        {
            "Sort" or "Stream Aggregate" or "Filter" or "Top" or "Compute Scalar" => 1,
            "Hash Match" when op.Logical == "Aggregate" => 1,
            "Nested Loops" or "Merge Join" or "Hash Match" => 2,
            _ => 0
        };
        return expectedInputs > 0 && expectedInputs == op.Children.Count;
    }
}
