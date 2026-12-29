# Interpreting SQL Server execution times

The Analysis library supports serial and parallel plans under the conditions below. The operator grid uses AnalyseStatement to display reported, self and subtree times. It never assumes a missing profiling flag confirms inclusive timing.

## Statement comparisons

The timing window reads QueryTimeStats CPU and elapsed values directly, including UdfCpuTime and UdfElapsedTime when supplied. QueryPlan CompileCPU and CompileTime describe compilation and can come from a cached plan. The viewer has no separate parse CPU measure. It never adds compilation, UDF or wait durations to execution time.

Statement rows sum the fields of their own QueryPlan elements. An XML Batch can contain multiple statements. The viewer numbers statements consecutively across all batches. The overview uses the same arithmetic across the document. Sums are derived measurements, and elapsed sums can include overlap or nested work. They cannot establish end-to-end wall time. An absent query, missing field, negative value or overflow leaves the respective total unavailable. The overview also provides labelled UDF subtotals across reporting queries with coverage counts. Zero is a measurement.

The Statement panel lists query-level waits separately, sorted by WaitTimeMs. Operator time displays self CPU and elapsed time. Aggregated time uses supported subtree metrics. Raw counters display the original reported intervals. If either selected scope value is unavailable, the cards independently display the corresponding raw measurement when present, labelled Raw. That fallback affects presentation only. Missing counters remain unavailable, measured zeroes remain zero, and multiple worker intervals never become a scalar fallback. Subtree order and colour use subtree CPU alone. In raw and self views, the larger available duration sets the display order and colour. This comparison is a navigation aid. It never adds CPU to elapsed time. Avoid summing these across operators. Statement details group unavailable self CPU reasons so a single failed serial coverage check is visible even when it affects many nodes.

## Display defaults for missing instrumentation

Coverage is assessed for each query object using operator counters, query times, waits, spills and positive granted or used memory or an excessive grant warning. Grant fields set to zero alone do not establish execution. A missing operator record within an actual query is common in the saved Compute Scalar examples. For CPU and elapsed independently, the UI shows `0 ms*` only when no counter for that field exists on any thread of the operator. The underlying metric remains unavailable. Attribution failures with recorded timing retain their own explanation. No default is applied to estimates, per-execution averages or statement totals.

## Evidence and scope

The SSMS 22 ShowPlanXML schema (2004/07/showplan/showplanxml.xsd, QueryPlanType) defines an optional boolean ExclusiveProfileTimeActive. When true, both ActualCPUms and ActualElapsedms refer to time inside the iterator itself. The parser keeps this flag on each query, including separate queries inside a cursor. It preserves false and unknown separately. The flag supplies scope, never a missing measurement.

[Paul White's SQL Server 2022 experiment](https://www.sql.kiwi/2022/07/consistent-plan-timings-2022/) demonstrated exclusive row-mode measurement under a special preview configuration. That observation does not establish a released default. None of our six [AdventureWorks plans](VALIDATION.md) supplies the flag. Do not infer it from build, compatibility level, XML schema version or database settings. We have no controlled true-flag capture yet.

[Microsoft's profiling reference](https://learn.microsoft.com/en-us/sql/relational-databases/performance/query-profiling-infrastructure) describes standard profiling (including STATISTICS XML), and lighter collection with different counter coverage. Lightweight profiling is enabled by default from 2019 and can be disabled. CPU data may be absent. A file rarely identifies every collection setting. An estimated plan has no observed execution. A live snapshot may be incomplete.

## Timing interpretation

Apply independently to CPU and elapsed time for each thread and query. Interpret actual execution mode from the counter. Never substitute estimated execution mode. The conventional behavior below follows [Understanding Execution Plan Operator Timings](https://sqlperformance.com/2021/03/sql-performance/execution-plan-timings).

| Evidence | Interpretation | Future output |
| --- | --- | --- |
| Missing counter or unexecuted branch | No supported attribution | Keep any recorded zeros. Leave missing or inapplicable metrics unavailable. |
| Explicit exclusive flag true | Each reported interval applies to that iterator on that thread | Directly reported self time. No subtraction. |
| Ordinary serial row mode, no exclusive override | Same-thread descendants normally contribute to each parent interval | Preserve raw measurement. Consider derived self time only after validating the conditions below. |
| Ordinary batch mode | Counters normally measure local work | Preserve raw time. Use exclusive interpretation only with supported profiling semantics. |
| Mixed modes | A row parent can include the whole batch subtree while a batch child records only its own work | Direct child subtraction loses deeper work. Require verified scope at every boundary or withhold attribution. |
| Parallel operators or exchanges | Multiple overlapping intervals and potentially different task sets | Show workers separately. Withhold reconstructed wall time and cross-branch subtraction. |
| Unknown mode, contradictory evidence or incomplete profiling | Scope unresolved | Raw counters remain directly reported. Unsupported attribution is unavailable. |

False rules out a query-wide exclusive override. It does not establish that batch counters are inclusive. Absence leaves the override unknown. Neither is sufficient on its own to approve a calculation.

## Guardrails for future calculations

- **Serial subtraction.** Require known inclusive timing, a single common worker, a complete tree of disjoint child calls covering the same execution interval, and comparable inclusive measurements for each direct child. Only then is parent minus direct children a candidate derived self metric. Never subtract grandchildren again. Reject negative differences and inconsistent execution counts instead of clipping to zero. Millisecond quantisation can hide small work even when the result is nonnegative.
- **Subtrees.** A sum of verified exclusive CPU measurements requires complete coverage and unique attribution. Never sum inclusive parents with descendants. Serial elapsed reconstruction additionally requires nonoverlapping intervals and coverage of waits and transitions. For example, a row parent of 100 ms above batch nodes of 10 and 70 ms cannot be assigned 90 ms by removing only the first batch node.
- **Parallelism.** CPU can accrue concurrently. Sum only complete, comparable worker CPU contributions to a defined scope. Elapsed intervals may overlap or start at different times. A maximum is a longest reported worker interval, not guaranteed wall time. Thread 0 may contain coordinator work or startup delay from a blocking branch even with zero rows. Neither discard it automatically nor treat it as ordinary worker self time. Exchange waits and scheduling can dominate elapsed time.
- **Statement totals.** Prefer QueryTimeStats CPU and elapsed for the associated query. Never infer statement duration from the root operator. For future CPU share require a positive measured CPU denominator for the same scope and verified exclusive numerator. Missing work, rounding and profiling overhead can prevent shares summing to 100 percent.
- **Reliability.** Directly reported means a named XML field with scope. Derived means arithmetic on complete compatible evidence. Estimated requires an explicit assumption and separate label. Unavailable requires a reason. Preserve the original values and provenance in every case.

Before expanding coverage, compare more controlled captures with known profiling configurations, especially exclusive profiling, batch mode, mixed mode and exchanges.

## Serial execution

Call `TimingAnalyser.Analyse(statement, query)` with the exact QueryStatistics instance from statement.Queries. Query identity matters because two cursor operations can have identical statistics. Each result retains the original operator and separate ReportedMs, SelfMs and SubtreeMs metrics for CPU and elapsed time. Metric<T> carries a reliability category and provenance. Unavailable metrics always include an explanation. Estimates require an explicit opt-in and never replace absent measurements.

Serial analysis requires a single parent-first tree, query DOP 0 or 1, explicit Parallel=false everywhere and no exchanges. Multiple workers, a nonzero or unknown thread ID, or ambiguous topology invalidate serial attribution throughout the query. Missing records, unexecuted branches, repeated internal calls and unknown execution modes block the affected node and calculations requiring its interval. Independent branches retain their evidence. CPU and elapsed are checked separately.

An inclusive measurement at a node can still supply that node's subtree time when its own self time is unavailable. Never skip an uninstrumented child to subtract a deeper descendant. Repeated recognised leaves retain the thread's total across calls. Do not divide or multiply that total for self time or subtract it from a single parent execution. Statement CPU share stays unavailable for repeated calls.

- Recognised scan, seek, lookup, constant and table-valued function leaves use the same reported interval for local and subtree time within the visible plan.
- With ExclusiveProfileTimeActive=true, internal row-mode self time is reported directly. For supported serial operators, subtree CPU adds this local CPU to each complete direct input subtree once. Missing, lower-bound, repeated or overflowing inputs block composition. Internal elapsed subtree time remains unavailable. This evidence takes precedence over caller input.
- With explicit false on a row-mode operator, the measured interval is interpreted as inclusive. With an absent flag the default withholds both internal metrics. Only supply `confirmedInclusiveRowProfile: true` for a capture whose profiling semantics have been independently established. Never set this from server version alone.
- Serial row mode also supports Table Insert, Clustered Index Insert, Sequence Project and Segment with one direct input and Concatenation with at least two direct inputs.
- For inclusive unary Hash Match aggregates, Sort, Stream Aggregate, Filter, Top and Compute Scalar with one input, or Nested Loops, Merge Join and Hash Match with two, subtract each direct inclusive child once. The implementation checks the remaining balance before each subtraction to avoid overflow and rejects negative results. Other shapes retain the reported inclusive interval without a self calculation. These rules depend on ordinary synchronous child calls. An XML file cannot prove the precise scheduling or instrumentation of those calls.

### Optional estimates on serial row plans

**Estimate inclusive row times** passes `estimateInclusiveRows: true` to statement analysis. This option defaults off. It applies to row counters in a validated serial tree with no profiling flag and known Row or Batch modes on all instrumented operators. A malformed flag blocks this interpretation. Explicit profiling evidence takes precedence. Parallel plans remain excluded. In mixed plans, row totals already include inputs under this assumption. Do not add their children again. Estimated self subtraction stops at a batch input. A batch operator adds its local CPU to complete direct CPU subtrees once and inherits Estimated reliability from any estimated input. Batch elapsed stays local. Every assumed inclusive interval and residual is labelled Estimated, with its source and formula. These values cannot supply statement CPU share, diagnostic priority or evidence of material CPU consumption.

In this optional mode, a repeated row-mode internal operator with positive executions and a nonnegative counter retains that counter as an estimated inclusive total over its calls. Never multiply by the execution count. Withhold repeated self time unless the completed input checks below pass. A Compute Scalar with no runtime record and exactly one timed input carries that input's subtree value forward as an estimated lower bound (≥). This assumes synchronous inclusive input work. The scalar's additional work is unknown. Apply the rule separately to CPU and elapsed, including through consecutive unrecorded scalars. The bound can inform ranking but cannot enable a point estimate of self time, automatic folding or a reported value. An absent input time leaves the bound unavailable. Preserve conflicting measured intervals as captured, even if they decrease toward the root.

**Repeated row operators.** In opt-in serial estimation, use the unary and binary shapes listed above. Require thread zero, row mode, identical execution counts greater than one, and ActualEndOfScans equal to executions for the parent and every measured input. Subtract each direct input total once, independently for CPU and elapsed. Never also deduct descendants of a measured input. Missing, unsupported, negative or excessive inputs block the estimate. Equal counts cannot prove identical profiling boundaries. Zero means no difference at millisecond precision.

If a direct input is an unrecorded unary Compute Scalar over a matching measured row leaf, subtracting the leaf leaves both parent and unknown scalar work. Display only an estimated ceiling (≤) for the parent. Leave scalar self time unavailable. Exclude ceilings from heat, ranking and folding. Neither estimate supplies verified CPU, statement shares or diagnostic priority.

For example, an insert reporting 1002 ms CPU above a concatenation reporting 1001 ms has an estimated residual of 1 ms. If the concatenation inputs report 372, 335 and 294 ms, the estimated residual is 0 ms. Each direct input appears once. Never add the enclosing intervals to those inputs. Zero at millisecond resolution does not establish cost-free execution. A negative residual or missing direct input produces no self value.

### Local verification

The reduced SerialSort.sqlplan fixture comes from SQL Server 2025 build 17.0.1000.7 in tempdb with standard profiling. Reproduce the shape with the following query on a compatible server.

```sql
SET STATISTICS XML ON;
SELECT TOP (1) value
FROM GENERATE_SERIES(1, 250000)
ORDER BY value DESC
OPTION (MAXDOP 1, USE HINT('DISALLOW_BATCH_MODE'));
SET STATISTICS XML OFF;
```

The capture reported DOP 0, Parallel=0 and only thread 0. Both query and sort showed 33 ms CPU and elapsed. The input showed 10 ms each. Under the conventional inclusive interpretation, the regression test expects 23 ms of derived sort time for each metric. The query totals support this interpretation but cannot independently measure the residual. The flag was absent, so default analysis withholds the residual. Timings vary across runs. A second aggregate capture contained uninstrumented Compute Scalar operators, illustrating why incomplete records block subtraction. Branching and explicit exclusive cases use synthetic evidence.

## Batch and mixed-mode execution

Use ActualExecutionMode on each worker. The analyser follows the conventional local timing interpretation for actual Batch counters documented by [Paul White](https://sqlperformance.com/2021/03/sql-performance/execution-plan-timings). Neither a columnstore access nor an estimated mode proves a worker ran in batch mode. Explicit exclusive profiling remains consistent with that interpretation.

For a recognised batch leaf, local and visible subtree time coincide. For a supported internal batch shape, subtree CPU is local CPU plus the complete CPU subtree of each immediate input. Stop if an input lacks coverage or the sum would overflow. Keep local time even when composition fails. Internal batch elapsed remains local because a list of intervals does not establish complete elapsed coverage.

Each confirmed inclusive row parent subtracts only complete direct input subtrees. With 100 ms inclusive CPU above a 10 ms batch sort and 70 ms batch scan, the sort subtree consumes 80 ms and the row operator accounts for 20 ms. The matching elapsed subtraction is withheld because the internal batch subtree has no measured duration. A batch parent above an inclusive row input counts that input once. An unknown row scope blocks dependent calculations. These are interpretations of captured counters, subject to profiling overhead and millisecond rounding.

## Parallel execution

DOP above one selects worker analysis. The analyser retains original records on the operator and exposes raw scalar fields only for single records. Aggregated CPU is derived.

- Require an explicitly parallel operator, one distinct positive ID per worker, a worker count equal to DOP, one execution per worker and one consistent known actual mode. IDs need not be contiguous. DOP is a conservative coverage check, not proof that all operators actually used that many workers. Uneven participation, repeated executions and adaptive branches can therefore have unavailable results.
- A thread 0 record remains visible. Only exclude it from CPU when it reports zero executions and zero CPU with no positive row count. A nonzero startup offset must never become worker wall time.
- Compute CPU for each worker first. At every input look up that same thread ID. Never compensate for a negative worker residual with another worker. Block composition through an exchange, a coordinator-only operator, an incomplete worker set or unknown scope. Independently measured local batch CPU can still be available. Sum each CPU metric only when every worker has that metric and the total fits Int64.
- Self and subtree elapsed time are unavailable in parallel queries. Properties separately shows the maximum of complete nonnegative worker ActualElapsedms counters, excluding thread 0. This is the longest reported interval and can include descendants or waits. Use QueryTimeStats for query elapsed time. Missing CPU alone does not invalidate elapsed counters and vice versa.

The original SerialTimingAnalyser methods forward to TimingAnalyser. Existing clients receive the expanded interpretation. The desktop keeps caller-confirmed profiling separate from the optional estimates.
