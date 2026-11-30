---
title: Benchmarks
order: 1
---

Continuous CI benchmarks track Ranvier across every non-documentation `master` commit on `.NET`, `Node.js` (Fable), and `Node.js --jitless`, alongside head-to-head comparisons against adjacent reactive libraries (`FSharp.Data.Adaptive`, `R3`, `System.Reactive`, `SignalsDotnet`, `DynamicData`, `Fable.Ripple`, and `@solidjs/signals`).

Your choice of **Runtime**, **Metric**, **From** window, **Commit**, **Values**, and visible libraries persists automatically across all benchmark pages, and every page provides three live views derived from the recorded CI dataset:

1. **Library comparison** — grouped scenario matrices (including sub-rows for variants such as `chain-map`, `chain-on`, and `chain-affinity`) fused with inline commit-trend sparklines and net `Δ` badges.
2. **Trends** — synchronized multi-commit time-series panels with process min–max bands, step deltas, library-counter change markers (`▲`), comparator version markers (`▽`), and click-to-pin commit inspection.
3. **Data table** — dynamically derived summary tables of `instr/op`, `× Ranvier` ratios, `cycles/op`, `bytes/op`, `CPU ns (x64)`, net window deltas, and `Library counters/op` for any selected commit.

## Benchmark pages

| Page | Scenarios & focus |
| --- | --- |
| [Signals](signals.md) | Linear propagation (`chain` matrix), source equality `cutoff`, multi-write `batch`, and `timed-*` debounce/throttle nodes |
| [Memos](memos.md) | `chain` matrix (`memo`{fsharp}, `.map` fusion, Phase-1 `createMemoOn`, `ThreadAffinity`), `shape-diamond`, `select`, and `memotable-*` |
| [Effects](effects.md) | Sparse row `update`, `work-*` cutoff/form workloads, `derive-*`, `mvu-dispatch`, `editable-*`, and `shape-dynamic` |
| [Lifetimes](lifetimes.md) | Mounting (`create` / `create-on`) and tearing down (`dispose` / `dispose-on`) 1,000-row reactive scopes |
| [Projections](projections.md) | Keyed `Projection` (`project-*`), 1,000-row structural list reconciliation (`keyed-*`), and `app-*` views |
| [Suspension](suspension.md) | Async `flight` policies, `fail-recompute` error-channel propagation, and `async-*` suspense/error boundaries |
| [Streams](streams.md) | `stream-burst-*` (`1`, `16`, `256` items/round) and `stream-restart` against `AsyncSource`, `R3`, and `System.Reactive` |
| [Instruction counts](counters.md) | Full-suite interactive explorer, hardware counter methodology, and comparator mapping |
| [Query reconciliation](queries.md) | `Ranvier.Query` staged multi-query save reconciliation vs hand-written immutable updates |
| [Tracing cost](tracing.md) | Compile-time `RanvierTrace=true` event, memory, and timing overhead and instrumentation budgets |

## Recorded measures

| Measure | Leg | What it captures |
| --- | --- | --- |
| **Instructions (`instr/op`)** | `arm64-counters` | Retired CPU instructions per operation, $(m(2N) - m(N)) / N$, subtracting harness setup and loop overhead. Deterministic within `< 0.5%`; primary regression gate. |
| **Cycles (`cycles/op`)** | `arm64-counters` | CPU clock cycles per operation on hardware performance counters, capturing cache misses and pipeline stalls. |
| **Allocated bytes (`B/op`)** | `arm64-counters` | Managed heap bytes allocated per steady-state operation (`0 B` indicates zero GC pressure). |
| **Branch misses (`misses/op`)** | `arm64-counters` | Mispredicted conditional and indirect branches per operation. |
| **CPU time (`ns/op`)** | `x64-timing` | Process user + kernel CPU nanoseconds per operation on x64 Linux. |

## Running locally

Run either the hardware-counter harness (`bench/Ranvier.Counters` and `fable/Ranvier.Counters`) or the microbenchmark suite (`bench/Ranvier.Benchmarks`, BenchmarkDotNet `UnrollFactor = 16` + `MemoryDiagnoser`) from the repository root in `Release`:

```shell
# BenchmarkDotNet microbenchmarks (all or filtered by area / category)
dotnet run --project bench/Ranvier.Benchmarks -c Release -- --filter "*Memo*"
dotnet run --project bench/Ranvier.Benchmarks -c Release -- --anyCategories Signal,Memo,Effect,Projection

# Quick local smoke run
dotnet run --project bench/Ranvier.Benchmarks -c Release -- --short --filter "*Sentinel*"
```

## Interpreting measurements

- **Compare within one runtime and scenario.** `.NET` runs with tiered compilation and PGO disabled for deterministic counter attribution; `Node.js (jitless)` executes V8's bytecode interpreter without adaptive tier-up noise (the gated JS leg), while tiered `Node.js` reflects JIT-optimised throughput.
- **Watch allocations and library counters first.** Steady-state `0 B` allocation and deterministic library counters (`MemoRecomputes`, `EffectRuns`, `Flushes`) expose accidental closures or extra passes immediately, independent of runner clock speed.
- **Microbenchmarks isolate single mechanisms.** Application throughput is dominated by graph topology, cutoff rates, and the work inside computations rather than sub-nanosecond primitive reads.
