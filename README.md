# SqlPlanAnalyser

A Windows desktop inspector for estimated and actual SQL Server execution plans. It opens local files without connecting to SQL Server or running the SQL.

## Build, test and run

Install the .NET 10 SDK on Windows with the Windows Desktop runtime. From the repository root in PowerShell, run the following commands. Restore requires access to NuGet.org on a fresh machine.

```powershell
dotnet restore SqlPlanAnalyser.slnx
dotnet build SqlPlanAnalyser.slnx -c Release --no-restore
dotnet test SqlPlanAnalyser.slnx -c Release --no-build
dotnet run --project SqlPlanAnalyser.Wpf -c Release --no-build
```

Alternatively open SqlPlanAnalyser.slnx in a .NET 10 capable Visual Studio and set SqlPlanAnalyser.Wpf as the startup project.

## Try the inspector

1. Choose **Open plan** and open [Actual.sqlplan](SqlPlanAnalyser.Tests/Fixtures/Actual.sqlplan).
2. Click a column header to sort. Select the scan and inspect the two runtime records under **Properties**. The first worker reports zero physical reads. The second omits that counter.
3. Choose **Properties → View operator XML**. Switch operators and toggle **Include child operators** to inspect the formatted subtree.
4. Open [Estimated.sqlplan](SqlPlanAnalyser.Tests/Fixtures/Estimated.sqlplan). Double-click the second row for the seek inside the procedure. The outer EXECUTE has no operators of its own.

### Inspect computed values

Open [Expressions.sqlplan](SqlPlanAnalyser.Tests/Fixtures/Expressions.sqlplan) and select the first statement. Choose **Computed values** beside **Statement** and search for `SUM`. Switch **Formatted** to **Resolved** to follow the calculation through both inputs. **Original** shows the captured scalar string. Copy and Expand use the displayed view.

Open **Dependencies and usages** to navigate to an input or consumer. Select the Compute Scalar and choose **Properties** to see its two definitions. Empty sections stay hidden. The Computed values panel's **Selected operator only** filter follows graph selection.

Open [FormulaLinks.sqlplan](SqlPlanAnalyser.Tests/Fixtures/FormulaLinks.sqlplan) and choose **Computed values**. Expand an expression in either inspector and choose **Show in SQL**. The aggregate links to Total through its resolved input. The scalar function links directly to Charge. The SQL window uses **Previous** and **Next** for ambiguous candidates.

Matching compares SQL structure, aliases, object names and argument order against the displayed statement. It tries the original formula first, then resolves intermediate definitions if needed. **Exact structure** refers to normalised syntax. **High** includes resolved expressions and comparisons that omit an implicit conversion. **Possible** includes incomplete qualification or a function name and argument count with unresolved inputs. These are inferred links. Missing or invalid SQL, optimiser rewrites and expressions inside unavailable views can leave a formula unmatched.

The matcher also compares CAST with default-style CONVERT and normalises trailing decimal zeros for navigation. If structure differs, **Possible** can point to qualified columns in one expression or on one line, derived outputs, aggregate inputs, or an expanded function or view. The reason appears beside the link. Shared inputs do not verify that the formulas produce the same result. Use Previous and Next to review competing locations. Some internal XML values, bit masks and range boundaries receive an explanation without a SQL link.

Resolved formulas are derived previews. Only unambiguous, unqualified references in the same operator or its input subtree are substituted. Cycles retain the repeated identifier. Very large expansions revert to the original formula. Missing scalar strings retain the XML for inspection. Usages describe references in the plan and cannot establish when or how often a scalar ran.

**Open plan** accepts both .sqlplan and .xml ShowPlan documents. **Paste XML** reads a complete copied document from the Windows clipboard. Both paths reject unrelated XML and DTDs. An import failure leaves the last plan open.

Multi-statement plans open in **Statements**. Single-statement plans open directly in **Execution Plan**. Click a row to select it without changing the diagram. Double-click the row, press Enter or choose **Open statement** to inspect it.

Use **Statements** or Escape to return to the overview. **Execution Plan** returns to the active diagram, even if you have highlighted another row. Switching views preserves the grid selection, sorting and scroll position, plus the active diagram's operator selection, zoom and position. Opening another statement replaces the active diagram.

**Statements** shows six summary cards above the sortable statement grid. The initial order follows statement number across all batches. Amber cells mark at least 50% of the column maximum and coral marks at least 80%. Elapsed totals may overlap, and UDF totals cover only reporting queries. Try [StatementReview.sqlplan](SqlPlanAnalyser.Tests/Fixtures/StatementReview.sqlplan).

On the main toolbar above the graph, toggle **Statement** to see the selected statement’s captured SQL, wait statistics and details. The panel shares space with Properties and Findings. Waits are sorted by duration and can overlap. Expand the statement, query and memory grant sections to inspect optimisation, early abort, DOP, execution and compile times, UDF times and grant usage. **View statement XML** opens a separate window that follows statement selection.

The statement dropdown and overview use the same document-wide statement numbers, starting at 1. Sorting preserves those numbers because SQL Server statement IDs can repeat across batches. The operator statistics grid shows self, subtree and raw elapsed and CPU times with automatic units. Scroll horizontally for statement CPU share, estimated and actual rows, cardinality error, read ratios, per-execution averages and worker skew. See [operator metrics](METRICS.md) for formulas and scope. Click a header to sort numerically. The ID and physical operator stay visible during horizontal scrolling. R means reported, D derived, E estimated and — unavailable. A dash is distinct from zero. Hover over a timing cell or select a row and read Properties for its source, calculation or reason for being unavailable.

**Properties** starts with the operator identity. For actual plans, **Runtime information** shows reported CPU and elapsed time, actual rows, logical reads and executions. Times can include input work. Expand **Resource metrics** for per-execution figures and skew. **Timing calculations** compares reported, self and subtree CPU and elapsed times. Hover over a value for the source or calculation. With multiple counter records, **Worker statistics** shows a sortable grid including thread 0 when present. Worker elapsed times may overlap. Expand **Estimated information** for row estimates, rebinds, rewinds, execution mode and costs. This section opens by default for estimated plans. **Object details** shows the database, schema, table, alias and index when supplied. **Output columns**, **Predicates** and **Warnings** show counts and copyable entries scoped to the selected operator. Warning entries include implicit conversions and individual spill details. Additional sections appear for join keys, sort order, defined expressions and per-thread memory grants where reported. **View operator XML** opens a separate window that follows selection. Toggle **Include child operators** to inspect the complete subtree. The XML viewer uses four-space indentation and one attribute per line. A dash means unavailable. In ranking cards and the diagram, milliseconds use small regular type, seconds use bold type, and minutes and hours use progressively larger bold type.

Try [SerialSort.sqlplan](SqlPlanAnalyser.Tests/Fixtures/SerialSort.sqlplan). The sort reports 33 ms. Its profiling flag is absent, so the grid withholds self time. The leaf reports 10 ms. Properties preserves the individual worker records and shows the longest supported worker interval. Parallel CPU totals require complete worker evidence. Operator wall-clock time remains unavailable for parallel queries.

## Runtime coverage

The status bar describes the file. The statement picker shows the selected statement's coverage. Queries with observed execution statistics are actual, including measured zeroes. An estimated label means no runtime evidence was found. A stripped actual plan may look identical. A document can contain a mixture of both, and a statement without a QueryPlan can have no plan to display.

For estimated statements, cards, ranking, colour and operator statistics use **estimated subtree cost** from ShowPlan. Larger costs include input costs and have no time units. Unknown cost displays a dash. Selecting an actual statement restores the time controls and grid columns.

For actual statements, `0 ms*` indicates an unrecorded CPU or elapsed counter. The asterisk distinguishes this display default from a measured zero. It never supplies data for calculations, ranking, colour, folding or findings. If SQL Server supplied worker counters but attribution is unsafe, the usual raw or unavailable display still applies.

## Follow a card into SQL or plan XML

Open [SourceLinks.sqlplan](SqlPlanAnalyser.Tests/Fixtures/SourceLinks.sqlplan). Choose **Operator statistics** to toggle the resizable lower grid. **SQL statement** opens a separate, resizable window that can stay open alongside the plan. The SQL window shows the selected table, alias and available ShowPlan predicate separately from the captured SQL. Hover for the full expression. If the captured source ends early, use **Load SQL** or **Paste SQL** to supply the matching procedure.

1. Double-click the clustered index seek in the graph or ranking. The SQL editor selects the table under alias `a`. **Column** selects `a.Code` and **Locate** returns to the table.
2. Click the hash join to select the matching condition `b.ParentId = a.Id`. SQL links use the written table names and aliases, independently of the order of physical inputs.
3. Open **View operator XML** from Properties. Switch statements to check that the viewer follows the correct operator when node IDs repeat.
4. Single-click a different operator to inspect Properties. An open SQL window tracks selection without taking focus. Close it and check that single-clicking leaves it closed.

AvalonEdit displays read-only text. [Microsoft ScriptDom](https://github.com/microsoft/SqlScriptDOM) (MIT) parses SQL locally for token colours and source ranges. A scan or seek can link to a unique named table. The index name itself often does not appear in SQL. **Column** requires one identified predicate column with one matching reference in WHERE or ON. Join navigation looks for one explicit ON condition with qualified references from both physical inputs. Blue highlights also identify possible outer references by table, alias and column, including correlated references in nested queries. Green highlights identify SELECT expressions referencing a join output by table alias and column. When aliases repeat, the viewer prefers SELECT scopes matching the most distinct outputs and keeps ties. Unqualified uses of those columns in the same scope appear in blue as possible matches. Use **Previous** and **Next** to step through them in source order.

SQL links are best-effort. Optimisation can reorder or eliminate joins, expand views and introduce extra operators. Missing text, ambiguous aliases, implicit joins, truncated SQL and unsupported syntax can prevent matching. A highlighted range is a candidate, not proof of a database binding. Operator XML navigation uses element identity and remains available independently of SQL parsing. Formatting can change whitespace and omit an XML declaration.

### Attach a local procedure when SQL is truncated

Double-click a scan or seek to select the matching table. Yellow highlights mark matching parameter comparisons in WHERE or ON. For example, a range on a timestamp can highlight both bounds. When several branches reuse an alias, the viewer looks for one SELECT containing all supported comparisons on that alias. It checks the column, operator and parameter together. Possible matches are highlighted in blue. Use **Previous** and **Next** to cycle through them. When no branch matches every parameter comparison, blue table references indicate object and alias matches only. Expressions introduced by optimisation may only appear in the ShowPlan hint.

In **SQL statement**, choose **Load SQL** for a .sql file or **Paste SQL** for clipboard text. Use the version that produced the plan. The application parses the source locally and never executes it. The script remains attached to the current plan in memory until you choose **Detach**, replace it or open another plan.

The editor shows a candidate only when one SELECT, INSERT, UPDATE, DELETE or MERGE matches the captured tokens. Matching ignores comments, whitespace and keyword casing. A long incomplete prefix can identify a candidate too. Repeated statements, dynamic SQL, incompatible versions, broken tokens or unsupported syntax may prevent a match. Check the source label. When no unique match exists, the editor keeps the captured SQL. The original XML, timings and analysis always remain unchanged.

## Review automatic findings

Choose **Findings** above the graph to see prioritised checks for cardinality errors, excessive rows read, tempdb spills, implicit conversions, worker skew, costly lookups and spools, repeated loop inputs, residual filters, memory grants and possible missing indexes. With an operator selected, the panel shows its findings. Select **All statement findings** to include other operators and query-level checks. Each entry shows its evidence and a suggested check. **Locate operator** reveals the affected node in the graph, grid and ranked list. Query-level warnings remain separate. Try the [six-finding example](SqlPlanAnalyser.Tests/Fixtures/Diagnostics.sqlplan) and see [diagnostic rules](DIAGNOSTICS.md) for thresholds and limitations.

## Explore a statement

- **Properties** and **Findings** toggle the right panel. Selecting the other button switches content. Both panels start closed.
- Diagram timing cards always show CPU and elapsed time on separate rows, even when the values match. Green **R** means directly reported, blue **D** derived and amber **E** estimated. The badge describes reliability, while the stripe indicates relative expense.
- Cards show **Raw CPU** or **Raw elapsed** when the selected scope is unavailable but SQL Server recorded a scalar value. These fallback values can include input work and do not contribute to ranking, colour or automatic folding. Choose **Raw counters · reported** to rank by the original counters.
- **Rank and colour by** offers **Actual rows** to compare rows returned even when timing counters are absent. The time modes show CPU and elapsed together. **Operator time · self** ranks only work attributed to the operator. **Aggregated time · subtree** ranks each branch including its inputs. **Raw counters · reported** shows original counters, which can include child work. Subtree rank and colour compare CPU against the largest matching subtree CPU. The other time modes use the larger available duration. The grid retains self times. Toggle **Ranking** above the graph to collapse or restore the sidebar and minimap. Equal values share a rank and retain plan order. A dash in the rank column means the metric is unavailable. **Ranked only** hides these entries while keeping measured zeroes.
- **Ctrl+F** focuses Search. Enter `scan items` in the Actual fixture to match the operator and table together, or `#1` to match an exact node ID. Terms are case-insensitive and can match physical and logical names, database, schema, table, index and output columns.
- **Order by node ID** lists cards in ascending node order. The rank and colour still reflect the selected metric. Clear the checkbox to return to metric order. Choose **Aggregated time · subtree** for descending subtree CPU.
- **High CPU** selects operators above 80% of the highest verified self CPU in the statement. **High/medium CPU** selects those above 60%. Both exclude estimates, unknowns and zeroes. Searching narrows the results without changing the threshold. Switch to **Operator time · self** to inspect these matches.
- Leave **Estimate inclusive row times** off for strict results. For serial plans without a profiling flag, including mixed row and batch plans, enabling it treats measured row intervals as inclusive and labels those subtree and self estimates **E**. For an unrecorded Compute Scalar, **≥** shows the estimated minimum subtree time supplied by its input. Repeated row operators with matching completed calls can estimate self time by deducting each direct input once. **≤** marks an estimated upper bound when the remainder includes unmeasured scalar work. These bounds receive no self-time rank or heat. The setting stays active across statements until cleared. A dash indicates unavailable attribution. A displayed zero can reflect millisecond precision. Hover over a card value to inspect the calculation.
- Use the filter beside Search to narrow both views by warnings, predicates, parallelism, actual execution mode or missing runtime records. The rank numbers reflect the matching set. **Clear filters** resets the search, operator filter and Ranked only option.
- Selecting an entry in either view brings it into view in the other and updates Properties and XML. Grid sorting is independent of rank order. A selection survives filtering when it still matches. If no operators match, the XML window follows the statement.
- **Columns** offers timing and resource presets, grouped checkboxes and **Show all columns**. Node ID and physical operator remain pinned. Drag headers to rearrange optional columns and drag the panel dividers to resize. Column choices last for this window session.

## Navigate the graphical plan

The graph above the grid shows the entire selected statement. Arrows point from inputs to consumers. The compact horizontal layout flows right to left. Drag the divider above the grid to resize the graph.

- Drag anywhere on the graph to pan. Roll the mouse wheel to zoom around the pointer or use **−** and **+** to zoom around the centre. **Fit** restores the overview and keeps it fitted when resizing. **Locate** centres the selected operator at 100%.
- Select a node, list entry or grid row to highlight the same operator in all three views. A blue outline marks the selection. Filtered operators stay dimmed for context. Clicking one clears filters and selects it. Node identity is independent of the displayed ID.
- **Properties** and **Findings** toggle the right panel. Selecting the other button switches content. Both panels start closed.
- Diagram timing cards always show CPU and elapsed time on separate rows, even when the values match. Green **R** means directly reported, blue **D** derived and amber **E** estimated. The badge describes reliability, while the stripe indicates relative expense.
- Cards show **Raw CPU** or **Raw elapsed** when the selected scope is unavailable but SQL Server recorded a scalar value. These fallback values can include input work and do not contribute to ranking, colour or automatic folding. Choose **Raw counters · reported** to rank by the original counters.
- **Rank and colour by** controls both the list and the graph. The stripe on each ranking card matches the graph. Colours show the metric relative to the largest matching value, with bands starting at 0% (teal), 20% (green), 40% (yellow), 60% (orange) and 80% (red). Changing a filter can rescale these colours. Grey means unavailable. High values alone do not imply an inefficient operator. Hover for the metric source or unavailable reason. Estimated statements use the largest matching estimated subtree cost as their colour maximum.
- Zoom in for operator and object names, both durations and their reliability codes. At low zoom, colour blocks replace text. Below 3%, nearby nodes share a three-pixel cell. The selected operator takes priority, then the highest ranked node. Zoom in to distinguish individual nodes.

## Explore large plans

- **Plan overview** shows the current layout, a blue viewport, a dot for the selection and orange collapsed branches. Click a destination to centre it, or drag the viewport. Clicking a fitted plan zooms in when necessary.
- Click the **−** or **+** button at the top right of a parent card to collapse or expand its inputs. At overview zoom, select the operator and use **Collapse** or **Expand** on the toolbar. Double-clicking the card body opens SQL. A stacked card with a + count represents hidden descendants. The grid and ranking still include them. Selecting a hidden operator reopens its path. **Expand all** also turns off automatic collapse.
- **Auto-collapse** is optional. On activation, statement changes and ranking metric changes, it folds branches where every operator is below 5% of the statement maximum. Unknown values, warnings and the selection protect paths. Zero maxima do not trigger folding. Filtering does not change the threshold. Manual folds persist within a statement. This is a visual aid, not a performance diagnosis.
- **Row widths** scales input lines by actual rows returned, using 1 + log10(1 + rows) up to a width of 9. Zero is thin and missing counts are dashed. Shared junctions have a neutral width. Global overviews simplify lines. No estimated row count substitutes for a missing actual count.

See [profiling results and instructions](PERFORMANCE.md) for large plan measurements.

## Scope

The parser reads a complete XML tree in memory. Operator XML preserves the source elements and attributes with regenerated formatting. Typed fields cover common ShowPlan structures and the first local Object. Consult XML for other details. See [capture validation](VALIDATION.md) for tested SQL Server builds and [timing semantics](TIMING.md) for interpretation limits.

## Finding your way around the solution

Folders group related files. Public namespaces stay at project level.

| Project | Where to start |
| --- | --- |
| Core | `Plans` contains the tree and statements, `Runtime` the reported counters, `Evidence` the diagnostic inputs and `Contracts` the external resource interfaces. |
| ShowPlan | `ShowPlanParser` maps SQL Server XML to Core models. `ShowPlanXml` handles XML reader settings and formatting. Keeping this project separate lets other consumers use Core without depending on the ShowPlan format. |
| Analysis | `Timing` interprets counters, `Metrics` calculates resource statistics, `Exploration` ranks and filters operators, `Statements` summarises queries and `Diagnostics` evaluates findings. |
| Visualisation | `Layout` handles geometry, visibility and folding. `Sql` matches source text. `Properties` prepares operator details. These features run without WPF. |
| Wpf | Start with App, MainWindow and MainViewModel. `Graph` renders the plan and minimap. `Statements`, `Properties`, `Sql` and `Diagnostics` contain related views. `Controls` and `Converters` hold shared UI code. |
| Infrastructure | Implements the Core contracts for file access and Windows dialogs. App wires up the implementations. SqlClient is reserved for future connections. |
| Tests | Tests are grouped by project. Shared sanitised plans live in `Fixtures`. |

The explicit Microsoft.Bcl.Cryptography reference overrides a transitive version flagged by NuGet (NU1903).
