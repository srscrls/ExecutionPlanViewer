using SqlPlanAnalyser.Core;
using Milliseconds = SqlPlanAnalyser.Analysis.Metric<long>;

namespace SqlPlanAnalyser.Analysis;

public static class SerialTimingAnalyser
{
    public static IReadOnlyList<OperatorTiming> AnalyseStatement(PlanStatement statement, CancellationToken token = default)
    {
        var results = new Dictionary<PlanOperator, OperatorTiming>();
        foreach (var group in statement.Operators.GroupBy(op => op.Query, ReferenceEqualityComparer.Instance))
        {
            token.ThrowIfCancellationRequested();
            AnalyseGroup(group.ToArray(), group.First().Query, false, results, token);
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
        Dictionary<PlanOperator, OperatorTiming> results, CancellationToken token)
    {
        var rejection = query == null ? null : ValidateSerialExecution(nodes, query);
        // ShowPlan stores parents before their inputs. Process children first without recursive calls.
        foreach (var op in nodes.Reverse())
        {
            token.ThrowIfCancellationRequested();
            var cpu = Measure(op, true, query, confirmedInclusiveRowProfile, rejection, results);
            var elapsed = Measure(op, false, query, confirmedInclusiveRowProfile, rejection, results);
            results[op] = new(op, cpu, elapsed);
        }
    }

    private static string? ValidateSerialExecution(PlanOperator[] nodes, QueryStatistics query)
    {
        if (nodes.All(op => op.Counters.Count == 0))
            return "No runtime counters were recorded for this query.";
        if (query.DegreeOfParallelism is not (0 or 1))
            return "Query DOP is missing or outside the supported serial range.";
        if (nodes.Count(op => op.Parent == null) != 1)
            return "Expected one complete operator tree.";
        var expected = new HashSet<PlanOperator> { nodes.Single(op => op.Parent == null) };
        foreach (var op in nodes)
        {
            var node = $"Node {op.NodeId}";
            if (!expected.Remove(op))
                return $"{node} is disconnected or out of order.";
            if (op.Parallel != false || op.Physical == "Parallelism")
                return $"{node} is parallel or lacks explicit serial evidence.";
            if (op.Counters.Count != 1 || op.Counters[0].Thread != 0)
                return $"{node} requires exactly one runtime record on thread 0.";
            if (op.Counters[0].Executions != 1)
                return $"{node} requires exactly one reported execution.";
            if (op.Counters[0].ExecutionMode != "Row")
                return $"{node} has missing or non-row actual execution mode.";
            foreach (var child in op.Children)
                if (child.Parent != op || !ReferenceEquals(child.Query, query) || !expected.Add(child))
                    return $"{node} has a duplicate or out-of-scope input.";
        }
        return expected.Count == 0 ? null : "Some inputs are missing from the operator list.";
    }

    private static TimingBreakdown Measure(PlanOperator op, bool cpu, QueryStatistics? query,
        bool confirmedInclusive, string? rejection, Dictionary<PlanOperator, OperatorTiming> results)
    {
        var field = cpu ? "ActualCPUms" : "ActualElapsedms";
        var counter = op.Counters.Count == 1 ? op.Counters[0] : null;
        var value = cpu ? counter?.CpuMs : counter?.ElapsedMs;
        var source = $"Node {op.NodeId}, thread {counter?.Thread?.ToString() ?? "unknown"}, RunTimeCountersPerThread/@{field}";
        var raw = value is long ms ? Milliseconds.Reported(ms, source)
            : Milliseconds.Unavailable(source, op.Counters.Count switch
            {
                0 => "This operator has no runtime counters.",
                1 => $"{field} is absent.",
                _ => "Multiple worker records. Inspect individual counters in Properties."
            });

        TimingBreakdown Reject(string reason)
        {
            var missing = Milliseconds.Unavailable(source, reason);
            return new(raw, missing, missing);
        }

        if (rejection != null) return Reject(rejection);
        if (query == null) return Reject("No enclosing QueryPlan.");
        if (value == null) return Reject(raw.UnavailableReason!);
        if (value < 0) return Reject("Negative runtime counter.");
        if (op.Children.Count == 0 && op.Physical is ("Index Scan" or "Clustered Index Scan"
            or "Index Seek" or "Clustered Index Seek" or "Table Scan" or "Constant Scan"
            or "Table-valued function" or "RID Lookup" or "Key Lookup"))
        {
            var leaf = Milliseconds.Reported(value.Value, $"{source}, serial leaf");
            return new(raw, leaf, leaf);
        }

        if (query.ExclusiveProfileTimeActive == true)
        {
            var self = Milliseconds.Reported(value.Value, $"{source}, ExclusiveProfileTimeActive=true");
            return new(raw, self, Milliseconds.Unavailable(source,
                "Exclusive intervals do not establish full subtree coverage."));
        }
        if (query.ExclusiveProfileTimeActive == null && !confirmedInclusive)
            return Reject("Inclusive profiling is unconfirmed. ExclusiveProfileTimeActive is absent.");

        var scope = query.ExclusiveProfileTimeActive == false
            ? "ExclusiveProfileTimeActive=false, serial row mode" : "caller-confirmed inclusive row profile";
        var subtree = Milliseconds.Reported(value.Value, $"{source}, {scope}");
        TimingBreakdown NoSelf(string reason) => new(raw, Milliseconds.Unavailable(source, reason), subtree);

        // Restrict subtraction to ordinary pull-based inputs with a known shape.
        int expectedInputs = op.Physical switch
        {
            "Sort" or "Stream Aggregate" or "Filter" or "Top" or "Compute Scalar" => 1,
            "Nested Loops" or "Merge Join" or "Hash Match" => 2,
            _ => 0
        };
        if (expectedInputs == 0 || expectedInputs != op.Children.Count)
            return NoSelf("Unsupported operator shape or duplicate inputs.");

        long remaining = value.Value;
        var inputs = new List<string>();
        foreach (var child in op.Children)
        {
            if (!results.TryGetValue(child, out var timing))
                return NoSelf("Incomplete or unordered operator tree.");
            var input = cpu ? timing.Cpu : timing.Elapsed;
            if (input.SubtreeMs.Value is not long duration)
                return NoSelf($"Child {child.NodeId} has no comparable {field} subtree measurement.");
            if (duration > remaining)
                return NoSelf("Direct child intervals exceed the parent measurement.");
            remaining -= duration;
            inputs.Add($"node {child.NodeId} ({duration} ms)");
        }
        return new(raw, Milliseconds.Derived(remaining,
            $"{source} ({value} ms) minus direct inputs {string.Join(", ", inputs)}, {scope}"), subtree);
    }
}
