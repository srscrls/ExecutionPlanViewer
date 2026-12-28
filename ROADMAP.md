# SqlPlanAnalyser roadmap

## 1. File inspector

Initial implementation covers file selection, statement navigation, sortable operators, raw properties and highlighted XML.

## 2. ShowPlan coverage and validation

Actual and estimated samples from 2019, 2022 and 2025 passed [capture validation](VALIDATION.md). Expand the corpus with additional builds and workloads. Cover stored procedures, control flow, multiple query plans, parallelism, mixed modes and profiling options. Extend typed extraction for multiple objects, warnings, grants, conversions and execution estimates. Benchmark deep and wide plans and XML selection.

## 3. Trustworthy metrics

Analysis supports serial row, batch, mixed-mode and parallel timing with conservative coverage checks. The operator grid displays reliability and unavailable reasons. Validate the [timing decision table](TIMING.md) against controlled captures by profiling configuration and ExclusiveProfileTimeActive. Collect controlled captures for partially active workers, repeated executions and exchange timing. Retain reported counters. Expose individual and cumulative CPU and elapsed time only when supported, with provenance and reliability. Mark ambiguous results unavailable. Never sum parallel elapsed times as wall time.

The [resource metrics](METRICS.md) include statement CPU shares, row estimation errors, rows read versus returned, per-execution averages and worker skew. Expand coverage for repeated parallel input scans and multi-query attribution as evidence permits.

## 4. Desktop exploration

The ranked list and grid now share search, filters and linked selection. The grid supports individual column choices and presets. Next, build horizontal and vertical layouts in Visualisation. Render visible nodes with DrawingVisual, metric colours, timing labels and row-weighted flow lines. Link graph selection to the operator explorer. Add pan, zoom, fit, minimap, subtree collapse and semantic zoom. Measure responsiveness with thousands of operators.

Add SQL, filterable virtualised statistics, findings and full XML tabs.

## 5. Diagnostics

Introduce evidence-based rules for cardinality, excessive reads, lookups, loops, spools, skew, spills, grants, implicit conversions, residual predicates and missing indexes. Rank by measured impact and explain uncertainty. Operator type alone is insufficient evidence.

## 6. Further exploration

Evaluate CPU flame graphs, resource charts, cardinality heatmaps, thread charts, plan comparison and automatic collapse. Isolate future SqlClient connectivity for live monitoring and Query Store.
