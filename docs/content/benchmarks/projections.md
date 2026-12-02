---
title: Projections
order: 6
---

The charts measure keyed `Projection<'K, 'V>`{fsharp} updates, `filter → sortBy → map` pipelines,
structural list reconciliation (`keyed-*`), and `NewKeyReader`{fsharp} delta overhead. Table and
detail scenarios exercise these operations in application-shaped workloads.

Explore the recorded CI commits using the
[chart & measure guide](counters.md#interactive-chart-controls).

<div data-perf-tabs data-perf-data="projections"><p role="status">Loading recorded measurements…</p></div>
<link rel="stylesheet" href="/Ranvier/benchmarks/perf-charts.css">
<script src="/Ranvier/benchmarks/perf-charts.js"></script>

## What the scenarios measure

| Matrix | Sub-rows | One operation |
| --- | --- | --- |
| **`project`** | `project-edit`, `project-reorder`, `project-chain`, `project-churn` | Over a 1,000-row keyed `Projection`{fsharp}: mutate 1 row (`project-edit`), reverse all 1,000 keys with equal values (`project-reorder`), mutate 1 row through `filter → sortBy → map` (`project-chain`), or replace the last key with `0` vs `1` `NewKeyReader`{fsharp} (`project-churn`). |
| **`keyed`** | `keyed-insert`, `keyed-remove`, `keyed-swap` | Alternately prepend, remove-middle, or swap-inner rows in a 1,000-row list — comparing Ranvier `fresh items` (untrimmable snapshot), `stable items` (prefix/suffix trim), and `memo-free rows` (`createProjectionOnce`{fsharp}) against `FSharp.Data.Adaptive` (`cmap`{fsharp}), `DynamicData` (`EditDiff`), and `Solid` (`mapArray`). |
| **`app`** | `app-table`, `app-detail` | Application-shaped 1,000-row workloads: toggling filter/sort views (`app-table`) and moving a selection that rebuilds 8 detail memo/effect pairs (`app-detail`). |

## Local BenchmarkDotNet classes

For pointwise cached row reads (`ProjectionBenchmarks.ReadRow`), multi-reader key-churn scaling
(`DeltaReaderBenchmarks`, `DeltaReaderChurnBenchmarks`), and `Lookup`{fsharp} / `Selector`{fsharp}
cell reuse (`LookupBenchmarks`), run:

```shell
dotnet run --project bench/Ranvier.Benchmarks -c Release -- --anyCategories Projection
```
