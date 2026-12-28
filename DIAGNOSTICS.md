# Automatic performance diagnostics

Open [Diagnostics.sqlplan](SqlPlanAnalyser.Tests/Fixtures/Diagnostics.sqlplan) and select **Findings (6)**. This synthetic example has a sort spill and an index scan with five other findings. **Locate operator** selects the exact operator, clearing an excluding filter and revealing any hidden path. Inspect Properties for counters and XML for the original subtree. Query-level warnings stay with their query and have no operator link.

**Thresholds** edits cutoffs for the current session. Apply rechecks the full statement without changing selection, filters or folds. Restore defaults populates the editor. Cancel discards edits. Explicit warnings remain visible. A graph badge counts findings on that operator and shows the highest priority in red (high), amber (review) or blue (information). Hover to see titles. Query-wide findings appear only in Findings.

Checks run per selected statement, independently of grid filters, ranking and collapse state. A finding is a reason to investigate. Priority describes review order, and the reliability label describes the evidence. Neither identifies the time recoverable by changing a query. A clean list can reflect missing instrumentation.

## Review rules

The cutoffs below are application heuristics. They are not engine limits. The [metric safeguards](METRICS.md) apply before these checks.

| Check | Evidence required | Interpretation |
| --- | --- | --- |
| Cardinality error | A gap of at least 100 rows and a factor of at least 10, or a gap of at least 100 with one count zero | Compare estimated rows with observed rows per execution. For a parallel comparison, retain the estimated single-pass label. A zero count produces no invented multiplier. |
| Excessive rows read | At least 1,000 more rows read than returned, with a read-to-output ratio of at least 10 or zero output | Each count must be present. Compare access and residual predicates before considering changes. |
| Spill | A ShowPlan spill marker or sort, hash or exchange spill details | Group warning and detail elements by scope. Show the reported level, affected threads and tempdb counters when present. No inference from operator type or grant size. |
| Implicit conversion | A structured Convert with Implicit set, or a PlanAffectingConvert expression starting with CONVERT_IMPLICIT( | Predicate and plan warnings merit review. Other conversions are informational. Explicit conversions alone and unstructured SQL text do not trigger this check. Query warnings and operator occurrences can describe the same expression at different scopes. |
| Parallel worker skew | Maximum at least 1.5 times the worker mean, with at least 1,000 total output rows for row skew or a peak of at least 100 ms for the relevant timing field | Evaluate rows, reported CPU and elapsed intervals separately. Include a peak worker ID. Require valid coverage and exclude the coordinator. An imbalance in output does not prove uneven CPU consumption. |

For the following checks, material work means at least 1,000 logical reads or 100 ms of verified self CPU by default.

| Check | Evidence required | Interpretation |
| --- | --- | --- |
| Key lookup | Explicit key lookup or clustered index seek with Lookup set, plus material work | Check coverage and filtering against write cost. |
| Nested loops | Two inputs, at least 1,000 measured executions and material work on the inner input | Worker calls cannot establish logical execution counts. Priority reflects both loop and inner input. |
| Spool | Table or index spool with material work | Check reuse before proposing changes. |
| Residual predicate | Residual, ProbeResidual or scan/seek Predicate and the excessive reads test | The filter is a possible explanation for the same read gap. Seek keys alone do not qualify. |
| Excessive grant | Explicit Excessive Grant warning or at least 16,384 KB granted with peak use at most 20% | Missing peak use cannot establish underuse. |
| Possible grant shortfall | Positive grant below request and a spill in the same query | A spill does not identify its cause. |
| Potential missing index | Optimiser group impact at least 30% | Suggestions are estimates. Review columns against existing indexes and write costs. |

The parser recognises SpillToTempDb, SpillOccurred (excluding explicit false detail), SortSpillDetails, HashSpillDetails and ExchangeSpillDetails. Missing details are left unspecified. The parser retains evidence from query-level Warnings separately from local RelOp warnings. Estimated plans can still show conversion warnings.

## Priority and extension

Review findings become **High** when the operator has at least 100 ms of verified self CPU, 10,000 logical reads or 100,000 rows read. A spill with a reported WritesToTempDb value of at least 1,000 also qualifies. Conversion expressions outside predicates without a plan warning stay informational. Within priority, findings sort by self CPU, logical reads, then rows read. The same operator's measurements can appear on several findings. Do not add them together.

DiagnosticEngine.Evaluate consumes the selected PlanStatement and its existing OperatorAnalysis rows. The default rules are pure functions of a DiagnosticContext. Pass an alternate rule list to Evaluate to test or extend them. A null result means the rule has no finding at that scope. Keep XML extraction in ShowPlan, keep new source fields in Core and preserve reasons for unavailable metrics. Run the [capture checks](VALIDATION.md) when changing evidence extraction.
