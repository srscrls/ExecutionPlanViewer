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
3. Open **Operator XML** to inspect the selected subtree with syntax highlighting.
4. Open [Estimated.sqlplan](SqlPlanAnalyser.Tests/Fixtures/Estimated.sqlplan). Choose the second entry for the seek inside the procedure. The outer EXECUTE has no operators of its own.

The statement picker uses batch number and position because statement and node IDs can repeat. The grid shows self, subtree and raw elapsed and CPU milliseconds. Scroll horizontally for statement CPU share, estimated and actual rows, cardinality error, read ratios, per-execution averages and worker skew. See [operator metrics](METRICS.md) for formulas and scope. Click a header to sort numerically. The ID and physical operator stay visible during horizontal scrolling. R means reported, D derived, E estimated and ? unavailable. A dash is distinct from zero. Hover over a timing cell or select a row and read Properties for its source, calculation or reason for being unavailable.

Try [SerialSort.sqlplan](SqlPlanAnalyser.Tests/Fixtures/SerialSort.sqlplan). The sort reports 33 ms. Its profiling flag is absent, so the grid withholds self time. The leaf reports 10 ms. Properties preserves the individual worker records and shows the longest supported worker interval. Parallel CPU totals require complete worker evidence. Operator wall-clock time remains unavailable for parallel queries.

## Scope

The parser reads a complete XML tree in memory. Operator XML preserves the source elements and attributes with regenerated formatting. Typed fields cover common ShowPlan structures and the first local Object. Consult XML for other details. See [capture validation](VALIDATION.md) for tested SQL Server builds and [timing semantics](TIMING.md) for interpretation limits.

Core holds the data model. ShowPlan reads XML. Wpf provides the MVVM interface. The test suite covers parsing, timing and resource calculations. Analysis provides serial, batch, mixed-mode and parallel metrics with provenance and unavailable reasons. Visualisation is reserved for the [roadmap](ROADMAP.md). Infrastructure owns the Windows picker, file access and SqlClient for future connections. The WPF startup code injects IPlanPicker and IPlanSource defined in Core. The explicit Microsoft.Bcl.Cryptography reference overrides a transitive version flagged by NuGet (NU1903).
