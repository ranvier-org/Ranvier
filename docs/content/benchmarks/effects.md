---
title: Effects
order: 4
---

The charts measure scheduled `Effect`{fsharp} flushes, split Phase-1 `createEffectOn`{fsharp}
cutoffs, and dynamic branch switching. Application scenarios compare `Mvu`{fsharp} with per-field
signals and measure `Editable<'T>`{fsharp} form fields.

Explore the recorded CI commits using the
[chart & measure guide](counters.md#interactive-chart-controls).

<div data-perf-tabs data-perf-data="effects"><p role="status">Loading recorded measurements…</p></div>
<link rel="stylesheet" href="/Ranvier/benchmarks/perf-charts.css">
<script src="/Ranvier/benchmarks/perf-charts.js"></script>

## What the scenarios measure

| Matrix / scenario | One operation | Key invariants |
| --- | --- | --- |
| **`update`** (`update`, `update-on`) | Increment every 10th of 1,000 row signals (100 writes/op) | Compares standard `Effect`{fsharp} rows against split Phase-1/Phase-2 `createEffectOn`{fsharp} rows (`0 B` steady-state). |
| **`derive`** (`derive-on`, `derive-effect`) | Write a new source value whose derived key (`v >>> 30`) is unchanged | `derive-on` cuts off after Phase 1 without running the action; `derive-effect` re-runs the unsplit effect body on every write. |
| **`work`** (`work-status`, `work-value`, `work-form`) | Update 100 of 1,000 labelled rows (`90%` vs `0%` cutoff) or 125 8-field validated forms | Shows when splitting Phase-1 derivation (`createEffectOn`{fsharp} / `effect { let! ... }`{fsharp}) pays off (high cutoff on `work-status` and `work-form`) vs adding an extra check when every write changes output (`work-value`). |
| **`mvu-dispatch`** | Change 1 field of a 64-field model with 64 readers | Contrasts $O(1)$ per-field `Signal`{fsharp} writes (`EffectRuns = 1`, `0 B`) against immutable model copy + `Mvu.Dispatch`{fsharp} (`MemoRecomputes = 64`, `EffectRuns = 1`). |
| **`editable`** (`editable-edit`, `editable-upstream`) | Apply 100 local `.Value` edits vs 100 upstream seed writes across 1,000 `Editable`{fsharp} nodes | Local edits run in `0 B` without re-evaluating the upstream seed memo; upstream writes clear overrides and refresh both memos. |
| **`shape-dynamic`** | Alternate flipping a selector signal and writing active branch signals across 64 effects | Measures dynamic dependency pruning and relinking when branch topology switches. |

## Local BenchmarkDotNet classes

For single-source fan-out (`EffectBenchmarks`), 8–256 field scaling (`FieldWriteBenchmarks`),
`EditableBenchmarks`, and one-source `bindSignal`{fsharp} / `bindMemo`{fsharp} vs `Effect`{fsharp}
comparisons (`BindingLifecycleBenchmarks`, `BindingUpdateBenchmarks`), run:

```shell
dotnet run --project bench/Ranvier.Benchmarks -c Release -- --anyCategories Effect,Model,Editable,Binding
```
