# Operator resources and cardinality

Use `ResourceAnalyser.AnalyseStatement(statement, token)` for the grid. Each OperatorAnalysis retains its source operator, [timing breakdown](TIMING.md) and resource metrics. Results stay in statement order. No metric changes the source counters.

The grid sorts by numeric value. Hover over a cell to see its value, reliability and calculation or unavailable reason. Properties shows the same explanations and the original worker records. R means reported, D derived, E estimated and ? unavailable. A reported optimizer estimate is labelled E because it predicts rows. A dash is distinct from an observed zero.

## CPU and execution scope

- **Statement CPU share** is 100 × operator self CPU / QueryTimeStats CPU. Require one query in the statement, the same query object, verified self CPU and a positive measured denominator. Reject shares outside 0–100%, estimated self CPU and repeated serial calls. No substitution of subtree CPU, summed operator times or optimizer costs. Rounding and unavailable measurements can prevent shares adding to 100%.
- **Counts** use a single thread 0 record for an explicitly serial operator. For parallel operators, require unique nonnegative thread IDs, a positive worker count matching DOP above one, no exchange and no executed coordinator. Exclude thread 0 from worker totals. A nonzero coordinator contribution invalidates the corresponding total. Each field needs complete nonnegative values with a sum fitting Int64. One missing field does not erase unrelated totals.
- **Per-execution averages** divide serial rows, rows read, logical reads, physical reads and reported CPU and elapsed milliseconds by positive ActualExecutions. Reported timing may include child work. These averages do not imply exclusive attribution. Worker execution counts do not establish a logical invocation count for parallel operators, so those averages remain unavailable.

## Rows

- **Cardinality error** is the larger count divided by the smaller. A factor of 1 means agreement. The explanation distinguishes overestimates from underestimates. Serial comparison uses actual rows per execution and EstimateRows. For example, 12 rows in four calls against an estimate of six per call gives a 2× overestimate.
- **Parallel comparison** uses summed output only when every worker reports exactly one execution and estimated rebinds and rewinds are both zero. This assumes one logical pass. The factor is labelled estimated. Other parallel invocation patterns remain unavailable. Zero counts and nonfinite factors retain their component counts without a multiplier.
- **Read / returned** is ActualRowsRead divided by ActualRows. Counts must be comparable, with positive output and at least as many rows read as returned. A scan reading 800 rows and returning 20 has a ratio of 40. This alone does not establish inefficiency.

## Worker distribution

For output rows, reported CPU and reported elapsed time separately, skew is the largest worker counter divided by the arithmetic mean over participating workers. One means balanced. Eight means the busiest worker has eight times the average. A worker that executed but returned zero rows counts in the mean. Require every worker to have executed, a positive mean and complete counters. Timing skew also requires consistent known actual modes. Reported counters can cover child work or waits. No worker duration sum or mean is displayed as wall-clock time. Thread 0 startup offsets are excluded.

The [adaptive join example](VALIDATION.md) illustrates why each distribution matters. All 3,264 rows on scan node 5 came from one of eight workers, while the busiest worker recorded 111 ms CPU against a 105 ms mean. The row skew is 8× and the CPU skew is about 1.06×.
