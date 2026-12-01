---
title: Memos
order: 3
---

The charts cover pull-verified `Memo<'T>`{fsharp} chains, `.map` fusion, and diamond
reconvergence. They also measure $O(1)$ `createSelector`{fsharp} routing and bounded LRU
`MemoTable<'K, 'V>`{fsharp} caches.

Explore the recorded CI commits using the
[chart & measure guide](counters.md#interactive-chart-controls).

<div data-perf-tabs data-perf-data="memos"><p role="status">Loading recorded measurements…</p></div>
<link rel="stylesheet" href="/Ranvier/benchmarks/perf-charts.css">
<script src="/Ranvier/benchmarks/perf-charts.js"></script>

## What the scenarios measure

| Matrix / scenario | One operation | Key invariants |
| --- | --- | --- |
| **`chain`** (`chain`, `chain-map`, `chain-on`, `chain-affinity`) | Write the head signal of 4 chained derivations and read the tail | `chain` runs 4 `Memo`{fsharp} nodes (`MemoRecomputes = 4`); `chain-map` fuses unobserved linear `.map` links in untraced builds; `chain-on` splits Phase-1 key reads from Phase-2 compute; `chain-affinity` isolates `Guarded`{fsharp}, `Unchecked`{fsharp}, and `Serialised`{fsharp} entry checks. |
| **`shape-diamond`** | Write 1 signal read by 8 parallel memos joined by 1 tail memo | Hybrid push-mark / pull-verify evaluates each branch once and the join memo once (`MemoRecomputes = 9`, zero glitches). |
| **`select`** | Move the selected key across 1,000 rows observed by 1,000 effects | `createSelector`{fsharp} invalidates only the previous and next keys ($O(1)$, `EffectRuns = 2`) vs $O(N)$ per-row equality checks (`Ranvier (compare)`). |
| **`memotable`** (`memotable-hit`, `memotable-evict-cutoff`, `memotable-churn`) | Warm 64-entry hit; upstream write across 56 evicted slots under 64 effects; or fresh-key churn through a 16-resident / 16-dormant budget | `memotable-hit` probes and touches LRU in $O(1)$ (`0 B`); in `memotable-evict-cutoff`, `StampMemoTable` suppresses all 64 effect runs across evicted keys (`EffectRuns = 0`, `0 B`), whereas `ValueMemoTable` wakes evicted readers conservatively. |

## Local BenchmarkDotNet classes

To measure clean `CachedRead` / `CachedTrackedRead` floor latency, chain scaling across depths
`1..64` (`ChainBenchmarks`), `DiamondBenchmarks`, and `MemoTableBenchmarks`
(`CleanEvictedRefill`), run:

```shell
dotnet run --project bench/Ranvier.Benchmarks -c Release -- --filter "*MemoBenchmarks*" "*ChainBenchmarks*" "*DiamondBenchmarks*" "*MemoTableBenchmarks*"
```
