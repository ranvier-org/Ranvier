---
title: Lifetimes
order: 5
---

Mounting (`create`) and tearing down (`dispose`) 1,000-row hierarchical `Owner`{fsharp} scopes — derived live from recorded CI commits ([chart & measure guide](counters.md#interactive-chart-controls)):

<div data-perf-tabs data-perf-data="lifetimes"><p role="status">Loading recorded measurements…</p></div>
<link rel="stylesheet" href="/Ranvier/benchmarks/perf-charts.css">
<script src="/Ranvier/benchmarks/perf-charts.js"></script>

## What the scenarios measure

| Matrix | Sub-rows | One operation |
| --- | --- | --- |
| **`create`** | `create` (`Effect`{fsharp}), `create-on` (`createEffectOn`{fsharp}) | Construct one `root`{fsharp} scope owning a shared signal, 1,000 row signals, and 1,000 row effects (linking initial dependency edges on first run). Cost per root is independent of how many sibling roots already exist. |
| **`dispose`** | `dispose` (`Effect`{fsharp}), `dispose-on` (`createEffectOn`{fsharp}) | Dispose one 1,000-row `Owner`{fsharp} scope in LIFO order, unlinking all 2,000 observer edges cleanly without leaking entries in long-lived shared signals. |

## Local BenchmarkDotNet classes

For isolated single-node allocation footprints (`SizeOfProbe`), single `Signal`{fsharp} / `Memo`{fsharp} / `Effect`{fsharp} creation (`ConstructionBenchmarks`, `ReadingNodeBenchmarks`), nested child scopes (`ScopeBenchmarks`), and wide-source observer removal/churn (`ObserverRemoval` category), run:

```shell
dotnet run --project bench/Ranvier.Benchmarks -c Release -- --anyCategories Lifetime,ObserverRemoval
dotnet run --project bench/Ranvier.Benchmarks -c Release -- --filter "*SizeOfProbe*"
```
