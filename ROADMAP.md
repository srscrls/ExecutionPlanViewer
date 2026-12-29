# SqlPlanAnalyser roadmap

## 1. File inspector

Initial implementation covers file selection, statement navigation, sortable operators, raw properties and highlighted XML.

## 2. ShowPlan coverage and validation

Actual and estimated samples from 2019, 2022 and 2025 passed [capture validation](VALIDATION.md). Expand the corpus with additional builds and workloads. Cover stored procedures, control flow, multiple query plans, parallelism, mixed modes and profiling options. Extend typed extraction for multiple objects, warnings, grants, conversions and execution estimates. Benchmark deep and wide plans and XML selection.

## 3. Trustworthy metrics

Analysis supports serial row, batch, mixed-mode and parallel timing with conservative coverage checks. The operator grid displays reliability and unavailable reasons. Validate the [timing decision table](TIMING.md) against controlled captures by profiling configuration and ExclusiveProfileTimeActive. Collect controlled captures for partially active workers, repeated executions and exchange timing. Retain reported counters. Expose individual and cumulative CPU and elapsed time only when supported, with provenance and reliability. Mark ambiguous results unavailable. Never sum parallel elapsed times as wall time.

The [resource metrics](METRICS.md) include statement CPU shares, row estimation errors, rows read versus returned, per-execution averages and worker skew. Expand coverage for repeated parallel input scans and multi-query attribution as evidence permits.

## 4. Desktop exploration

The ranked list, grid and graphical plan share selection. The renderer supports horizontal and vertical layouts, flow arrows, metric colours, timing labels, culling, pan, zoom, fit, detail levels, interactive minimap, manual and automatic subtree collapse and optional row-weighted connectors. [Performance profiling](PERFORMANCE.md) covers saved plans and a synthetic stress case. Evaluate an optional compact layout using the [placement simulation](PERFORMANCE.md#horizontal-layout-feasibility). Next, measure allocation costs during analysis and dispatcher time during grid refresh.

The Properties panel compares timing calculations, lists worker counters and shows operator-specific sections. The integrated Statements view compares statements across batches and opens by default for multi-statement plans. The Statement panel beside the diagram shows waits, query details and captured SQL. Separate SQL and operator XML windows follow selection. Scans, seeks and explicit joins have conservative SQL links. Validate additional query shapes before extending navigation to more operators.

## 5. Diagnostics

The [diagnostic engine](DIAGNOSTICS.md) checks cardinality, excessive reads, worker skew, spills and implicit conversions. It also checks lookups, repeated loops, spools, grants, residual predicates and missing indexes. Thresholds are session-scoped and graphic badges link findings to operators by identity. Rank by measured impact and explain uncertainty. Operator type alone is insufficient evidence.

## 6. Further exploration

Evaluate CPU flame graphs, resource charts, cardinality heatmaps, thread charts, plan comparison and automatic collapse. Isolate future SqlClient connectivity for live monitoring and Query Store.
