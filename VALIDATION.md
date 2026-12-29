# Parser validation

The six [AdventureWorks samples](https://github.com/sergiisyrovatchenko/ExecutionPlanViewer/tree/d2a86efd923616ce5d80acf4a4d00011b7e411dc/Samples/AdventureWorks) are published SQL Server execution plans. Versions below come from ShowPlanXML.Build. Testing used saved XML, without replaying SQL. Each actual sample contains 12 batches, each estimate one batch including two StmtCond entries.

| Engine | Build | XML | Kind | Statements | Operators | Runtime records |
| --- | --- | --- | --- | ---: | ---: | ---: |
| 2019 | 15.0.4520.7 | 1.539 | Actual | 12 | 309 | 499 |
| 2019 | 15.0.4520.7 | 1.539 | Estimated | 22 | 290 | 0 |
| 2022 | 16.0.4335.5 | 1.564 | Actual | 12 | 308 | 498 |
| 2022 | 16.0.4335.5 | 1.564 | Estimated | 22 | 289 | 0 |
| 2025 | 17.0.5065.9 | 1.599 | Actual | 12 | 308 | 330 |
| 2025 | 17.0.5065.9 | 1.599 | Estimated | 22 | 289 | 0 |

All six passed. The capture tests check that estimated documents have no detected runtime statistics and actual documents have runtime evidence. The synthetic Coverage fixture checks a mixed document, a missing Compute Scalar timing, a measured zero and estimated cost ranking. Their runtime records are row mode. Two additional [PerformanceStudio fixtures](https://github.com/erikdarlingdata/PerformanceStudio/tree/9a13f8452b73e8b8a44154ee21e6d27f1843e921/tests/PlanViewer.Core.Tests/Plans) passed. The adaptive join example contains 7 operators and 47 runtime records. The explicitly synthetic parallel row-over-batch example contains 5 operators and 15 records. These supplement mode coverage and do not establish engine timing semantics.

CaptureTests checks fixed counts and builds, then independently traverses XML to compare batch and query counts, operator order, IDs, physical names, parent IDs, query times and each worker's ID, rows, CPU, elapsed time and execution mode. This does not validate all properties or every SQL Server update. Seek further captures for procedures, cursor variants, exclusive profiling and very large plans.

## Repeat from the repository root in PowerShell

The normal suite is offline after package restore. The following opt-in workflow downloads pinned public files into ignored build storage. Keep that directory dedicated to these samples, which are embedded only in the opt-in test assembly. Do not distribute the test assembly with external samples.

```powershell
$ErrorActionPreference = 'Stop'
$dir = New-Item -ItemType Directory -Force obj/captures
$aw = 'https://raw.githubusercontent.com/sergiisyrovatchenko/ExecutionPlanViewer/d2a86efd923616ce5d80acf4a4d00011b7e411dc/Samples/AdventureWorks'
$ps = 'https://raw.githubusercontent.com/erikdarlingdata/PerformanceStudio/9a13f8452b73e8b8a44154ee21e6d27f1843e921/tests/PlanViewer.Core.Tests/Plans'
foreach ($year in 2019,2022,2025) {
    foreach ($kind in 'Actual','Estimated') {
        $file = "SQL_${year}_$kind.sqlplan"
        Invoke-WebRequest "$aw/$file" -OutFile (Join-Path $dir $file)
    }
}
foreach ($file in 'parallel_row_over_batch_plan.sqlplan','adaptive_join_nested_loops_plan.sqlplan') {
    Invoke-WebRequest "$ps/$file" -OutFile (Join-Path $dir $file)
}
dotnet test SqlPlanAnalyser.Tests -c Release -p:ValidateCaptures=true
```

## Timing checks on external fixtures

The source navigation checks format all eight captures and verify operator and statement locations, including repeated IDs. SQL ranges are checked against statement length. The synthetic SourceLinks fixture tests the actual text selected for aliases, predicates and joins. Range checks alone cannot establish that an optimised operator matches a SQL reference.

The diagnostic capture tests also check AdventureWorks actual plans. They group spill markers with their details into three findings for 2019 and two each for 2022 and 2025. Each file contains 23 query-level PlanAffectingConvert entries. Only 21 expressions identify implicit conversions. The tests check that these remain query-scoped.

The opt-in suite also checks worker CPU and elapsed counters in the two PerformanceStudio fixtures. The adaptive join plan shows 840 ms summed CPU and a longest worker interval of 111 ms on batch scan node 5. The synthetic mixed plan shows 23 ms summed worker CPU at node 2, and 24 ms root self CPU only under explicit caller confirmation of inclusive row profiling. The default leaves root attribution unavailable. These checks validate arithmetic and scope handling on saved XML. They do not independently measure engine internals.

The resource regression checks adaptive scan node 5 against 3,264 output rows, 8,042,005 rows read, 50,377 logical reads, zero physical reads and 840 of 859 ms statement CPU. It separately verifies 8× row skew and 111/105× CPU and elapsed skew. The parallel cardinality comparison is estimated under the [single-pass assumption](METRICS.md).
