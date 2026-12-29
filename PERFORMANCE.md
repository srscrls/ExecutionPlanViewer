# Execution plan profiling

Run the [profile tool](tools/PlanProfile.cs) from the repository root on Windows with the .NET 10 SDK. It opens supplied files through Infrastructure and always generates a 10,000-operator binary tree in memory. It does not connect to a database or execute plan SQL.

```powershell
dotnet run --file tools/PlanProfile.cs -c Release
dotnet run --file tools/PlanProfile.cs -c Release -- obj/captures/SQL_2025_Actual.sqlplan obj/large-generated.sqlplan
```

The second command uses optional local inputs. The first file is from [the capture suite](VALIDATION.md). The second is a local SQL Server 2025 actual plan. To reproduce its workload on a test server with GENERATE_SERIES support, generate the following query in PowerShell and capture its actual XML in SSMS. Save the resulting statement plan as obj/large-generated.sqlplan. Shape and counter availability can change with engine version and configuration.

```powershell
$parts = foreach ($i in 1..350) {
    "SELECT MAX(value) AS n FROM GENERATE_SERIES(1,$($i+10)) WHERE value % 3 = 1"
}
($parts -join " UNION ALL ") + " OPTION(MAXDOP 1);"
```

## Measurements

One local Release run on Windows with SDK 10.0.405. Values are median / 95th percentile in milliseconds. Loading covers the entire document including file access. Other stages use the largest statement in each file.

| Stage | AdventureWorks 195 operators | Generated SQL 1,401 operators | Synthetic tree 10,000 operators |
| --- | ---: | ---: | ---: |
| Load and parse | 55.06 / 68.81 | 53.21 / 64.33 | N/A |
| Timing and resources | 0.62 / 1.10 | 6.87 / 16.07 | 115.54 / 145.40 |
| Layout | 0.09 / 0.10 | 0.87 / 2.68 | 2.84 / 12.79 |
| Rank | 0.06 / 0.06 | 0.43 / 1.04 | 5.41 / 9.09 |
| Automatic collapse decisions | 0.04 / 0.04 | 0.38 / 0.62 | 1.17 / 1.33 |
| Fit and render | 3.93 / 4.17 | 2.96 / 3.12 | 6.22 / 6.91 |
| Navigate and render | 3.27 / 4.38 | 4.90 / 5.96 | 4.26 / 4.53 |

The AdventureWorks file reports build 17.0.5065.9. The generated query ran on build 17.0.1000.7 in tempdb using STATISTICS XML. The synthetic case exercises in-memory analysis and layout only before rendering. It does not measure XML load time.

Each stage gets three warmups and 20 measured iterations, with 40 for navigation. The harness ranks on rows returned. The collapse measurement uses precomputed values with the root selected. Visible counts were 184, 1,401 and 10,000 respectively. A branch stays visible if evidence is missing or the threshold is not met. Rendering uses fully expanded layouts with row weighting, an 800 × 360 graph and a cached 250 × 120 minimap. Navigation centres successive targets 113 indices apart and renders the canvas into a 96 DPI bitmap.

## Horizontal layout feasibility

A placement simulation compared the current one-lane-per-leaf layout with a compact alternative on fully expanded trees from a local capture. Both used 212 × 108 cards, 28 units between rows and the same horizontal spacing. The alternative records the top and bottom occupied positions at each depth, shifts each subsequent sibling down only enough to clear prior branches at shared depths, and centres parents between the first and last input. It preserves sibling order and can reuse space where branches end at different depths.

| Operators | Current height | Simulated height | Longest vertical segment before | After |
| ---: | ---: | ---: | ---: | ---: |
| 32 | 1,196 | 856 | 816 | 544 |
| 107 | 4,868 | 2,063 | 3,406 | 1,301 |
| 208 | 10,716 | 4,673 | 5,790 | 2,006 |

These are rounded layout units at 100% zoom. This evaluation did not change the renderer. A compact mode should keep the existing layout as a comparison, check node and connector clearance, preserve selection during folds, and benchmark deep trees for memory use. Equally deep, wide branches have less room to share rows.

## Interpretation and limits

The 10,000-node analysis stage took the most time. The app runs analysis and layout outside the dispatcher. Rendering checks all node and connector bounds, draws only visible elements and groups very small nodes into screen cells. The minimap caches its drawing across viewport changes. Row widths are quantised to share frozen pens.

These are local, warm-cache, offscreen measurements. They exclude desktop composition, input latency, the grid, XML formatting, and initial minimap construction. They cannot establish sustained interactive frame rates. Re-run on the target machine and representative workloads before treating any result as a budget. Future work should measure allocations during analysis and dispatcher time during grid refresh and filtering.
