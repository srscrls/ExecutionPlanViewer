# Interpreting SQL Server execution times

This is a specification for future analysis. The inspector only reads reported values.

## Evidence and scope

The SSMS 22 ShowPlanXML schema (2004/07/showplan/showplanxml.xsd, QueryPlanType) defines an optional boolean ExclusiveProfileTimeActive. When true, both ActualCPUms and ActualElapsedms refer to time inside the iterator itself. The parser keeps this flag on each query, including separate queries inside a cursor. It preserves false and unknown separately. The flag supplies scope, never a missing measurement.

[Paul White's SQL Server 2022 experiment](https://www.sql.kiwi/2022/07/consistent-plan-timings-2022/) demonstrated exclusive row-mode measurement under a special preview configuration. That observation does not establish a released default. None of our six [AdventureWorks plans](VALIDATION.md) supplies the flag. Do not infer it from build, compatibility level, XML schema version or database settings. We have no controlled true-flag capture yet.

[Microsoft's profiling reference](https://learn.microsoft.com/en-us/sql/relational-databases/performance/query-profiling-infrastructure) describes standard profiling (including STATISTICS XML), and lighter collection with different counter coverage. Lightweight profiling is enabled by default from 2019 and can be disabled. CPU data may be absent. A file rarely identifies every collection setting. An estimated plan has no observed execution. A live snapshot may be incomplete.

## Decision table for future analysis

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

Before enabling calculations, compare controlled serial row, batch, mixed and exchange plans under known capture configurations. Test repeated inner executions, short intervals, coordinator offsets, partial data and explicit exclusive profiling. The current tests validate extraction only.
