---
title: Signals
order: 2
---

The charts measure signal reads and writes, source equality cutoffs, and batched multi-signal
flushes. They also cover thread-affinity entry checks and the deterministic `debounce` and
`throttle` operators.

Explore the recorded CI commits using the
[chart & measure guide](counters.md#interactive-chart-controls).

<div data-perf-tabs data-perf-data="signals"><p role="status">Loading recorded measurements…</p></div>
<link rel="stylesheet" href="/Ranvier/benchmarks/perf-charts.css">
<script src="/Ranvier/benchmarks/perf-charts.js"></script>

## What the scenarios measure

| Matrix / scenario | One operation | Key invariants |
| --- | --- | --- |
| **`chain`** (`chain`, `chain-map`, `chain-on`, `chain-affinity`) | Write the head `Signal<int>`{fsharp} of a 4-stage chain and pull the tail | Compares standard `memo`{fsharp} nodes, fused `Signal.map`{fsharp} / `Memo.map`{fsharp} pipelines, split Phase-1 `createMemoOn`{fsharp}, and `Guarded`{fsharp} / `Unchecked`{fsharp} / `Serialised`{fsharp} thread-affinity entry checks (`0 B` steady-state). |
| **`cutoff`** | Write an equal value (`1` over `1`) to an observed signal | Stops at the source equality check before marking any observer (`EffectRuns = 0`, `0 B`). |
| **`batch`** | Write 8 signals inside `batched { ... }`{fsharp} read by one effect | Marks observers once and runs the shared effect a single time on batch exit (`EffectRuns = 1`, `Flushes = 1`). |
| **`timed-capture`** (`debounce`, `first`, `last`, `both`) | Write an input burst across 64 timed nodes without advancing the clock | Measures eager capture overhead while gating downstream admission. |
| **`timed-admit`** (`debounce`, `first`, `last`, `both`) | Write an input and advance the manual `TimedClock`{fsharp} past the deadline across 64 timed nodes | Measures timer firing and downstream publication across all four admission modes. |

## Local BenchmarkDotNet classes

For sub-nanosecond isolated `Read` / `Peek` / `StructuralPolicy` microbenchmarks
(`SignalBenchmarks` across `0..64` observers and `Guarded`/`Unchecked`/`Serialised` affinities,
plus `EqualityBenchmarks` comparing `JsIdentityPolicy`{fsharp} vs `StructuralPolicy`{fsharp}),
run:

```shell
dotnet run --project bench/Ranvier.Benchmarks -c Release -- --filter "*SignalBenchmarks*" "*EqualityBenchmarks*"
```
