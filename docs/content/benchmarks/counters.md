---
title: Instruction counts
order: 9
---

Explore the complete counter suite across every measured `master` commit. Each scenario runs at
two operation scales ($N$ and $2N$) and reports $(m(2N) - m(N)) / N$ per operation so setup and
teardown outside the steady-state loop cancel out.

## Commit history explorer

Choose a **Runtime**, **Metric**, **From** window (defaulting to the last 30 measured commits),
**Commit**, **Values** (`Change since From`, `Per operation`, or `Relative to Ranvier`), and
**Scenario**. Click any point or SHA label on the chart to inspect that commit's library
breakdown:

<div class="rv-perf" data-perf-history><p role="status">Loading recorded measurements…</p></div>

## Full-suite matrices & dynamic table

Compare all scenario matrices side by side with inline commit-trend sparklines, or switch to
**Trends** and **Data table** for full time-series inspection and live numerical tables:

<div data-perf-tabs><p role="status">Loading recorded measurements…</p></div>
<link rel="stylesheet" href="/Ranvier/benchmarks/perf-charts.css">
<script src="/Ranvier/benchmarks/perf-charts.js"></script>

## Methodology

| Runtime | Execution protocol |
| --- | --- |
| **`.NET`** | Runs in isolated worker processes with tiered compilation, Dynamic PGO, and ReadyToRun disabled so retired instruction counts reflect compiled code changes rather than background tier promotion. |
| **`Node.js (jitless)`** | Runs `node --jitless --expose-gc --single-threaded` with fixed 32 MB semi-spaces. Because V8's interpreter executes identical bytecode regardless of prior heap history, `node-jitless` serves as the gated JavaScript signal. |
| **`Node.js / Fable`** | Settles each scenario under V8 tiering with `--min-semi-space-size=32 --max-semi-space-size=32`, reporting optimised JIT instruction counts and wall behavior. |

Every worker process measures Ranvier first, comparator libraries second, and a non-Ranvier
`control` workload (256-closure refill, sum, and array sort) last to detect runner-level drift.

## Interactive chart controls

- **Persistent preferences:** selected **Runtime**, **Metric**, **From** window, **Commit**,
  **Values**, **Order**, active view tab, and hidden libraries persist in browser storage across
  all benchmark pages.

- **Share a window.** Set `?from=` in the URL to override the stored window.

- **Scenario matrices & sparklines:** related variants (such as `chain`, `chain-map`, `chain-on`,
  and `chain-affinity`) are grouped as sub-rows inside a single matrix card, paired with an inline
  trend sparkline and net `Δ` badge over the active window.

- **Open a trend.** Click any sparkline to jump directly to its **Trends** panel.

- **Scrub across panels.** Hover or use `←`, `→`, `Home`, or `End` in a **Trends** panel to
  synchronize crosshairs across panels.

- **Read the markers.** Each panel displays step deltas (`Δ prev`), window deltas (`Δ From`),
  process min–max spreads, `▲` library-counter changes, `▽` comparator version upgrades, and `◆`
  accepted-regression notes.

- **Pin a commit.** Click or press `Enter`. Select `Start from <sha>` to re-anchor the window.

## Comparator mapping & semantic boundaries

Comparator packages float to current releases and record their exact version per commit (`▽` marks
version transitions on trend charts, and **From → Comparator versions** slices history from any
upgrade):

| Scenario matrix | Ranvier primitive | Comparator idioms |
| --- | --- | --- |
| `create`, `update`, `dispose` | `root` + 1,000 `effect` / `createEffectOn` rows | `FSharp.Data.Adaptive` `AVal.map2` + callback; `R3` / `System.Reactive` `CombineLatest`; `SignalsDotnet` `Effect`; `Fable.Ripple` `Signal.effect`; `Solid` `createEffect` |
| `chain` (`chain`, `-map`, `-on`, `-affinity`) | 4 `memo` / `Memo.map` / `createMemoOn` nodes | `Adaptive` `AVal.map`; `R3` / `Rx` `Select`; `SignalsDotnet` `Signal.Computed`; `Fable.Ripple` `Signal.computed` / `Signal.map`; `Solid` `createMemo` |
| `cutoff` | Equal `Signal` write before observer mark | `Adaptive` `cval`; `R3` `ReactiveProperty`; `Rx` `DistinctUntilChanged`; `SignalsDotnet` `Signal`; `Ripple` `Var`; `Solid` `createSignal` |
| `derive` (`derive-on`, `derive-effect`) | Split Phase-1 `createEffectOn` vs inline `Effect` | `Adaptive` `AVal.map`; `R3` / `Rx` `Select` + `DistinctUntilChanged`; `SignalsDotnet` / `Ripple` `Computed` + `Effect`; `Solid` `createEffect` |
| `work` (`-status`, `-value`, `-form`) | `createEffect` & `createEffectOn` | `Adaptive` `AVal.map` / `AVal.custom`; `R3` `DistinctUntilChanged`; `SignalsDotnet`, `Ripple`, and `Solid` effect & computed splits |
| `keyed` (`-insert`, `-remove`, `-swap`) | `createProjection` (`fresh`, `stable`, `memo-free`) | `Adaptive` `cmap` + `AMap.tryFind`; `DynamicData` `SourceCache.EditDiff` + `WatchValue`; `Solid` `mapArray` |
| `shape-diamond`, `shape-dynamic`, `select`, `batch` | `memo` join, dynamic `effect`, `createSelector`, `batched` | `Adaptive` `AVal.custom` / `bind` / `transact`; `R3` `Switch`; `SignalsDotnet` `AtomicOperation`; `Solid` `createProjection` & `flush` |
| `stream-burst-*`, `timed-*`, `flight` | `stream` fold, `debounced*` / `throttled*`, `asyncMemo` | `R3` & `Rx` `Subject` + `Scan`, `Debounce` / `Throttle*` on deterministic clocks, and `R3` `SelectAwait` policies |

:::note Semantic differences across engines
- **Push streams vs glitch-free pull-verify:** `R3` and `System.Reactive` push each write
  immediately without glitch-free diamond ordering or batch coalescing; `Solid` flushes effects
  synchronously via `flush()` at the end of each measured operation.

- **Keyed retention vs diffing:** Ranvier maintains persistent per-key readers (`Projection`),
  `Solid`'s `mapArray` mounts/disposes row scopes on membership changes, and `Adaptive` /
  `DynamicData` diff snapshots into change sets.
:::
