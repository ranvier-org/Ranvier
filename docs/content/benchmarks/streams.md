---
title: Streams
order: 8
---

The charts measure two stream workloads: folding bursts of items from a running `stream`{fsharp}
and restarting a subscription when an upstream key changes.

Explore the recorded CI commits using the
[chart & measure guide](counters.md#interactive-chart-controls).

<div data-perf-tabs data-perf-data="streams"><p role="status">Loading recorded measurements…</p></div>
<link rel="stylesheet" href="/Ranvier/benchmarks/perf-charts.css">
<script src="/Ranvier/benchmarks/perf-charts.js"></script>

## What the scenarios measure

| Matrix / scenario | Variants / sub-rows | One operation |
| --- | --- | --- |
| **`stream-burst`** | `stream-burst-1`, `stream-burst-16`, `stream-burst-256` | Deliver `1`, `16`, or `256` items per round into a running sum observed by a `memo`{fsharp} and an `effect`{fsharp} — comparing batched `stream`{fsharp} (`createStreamFold`{fsharp}), batched and unbatched `AsyncSource`{fsharp} settles, and `.NET` `R3` / `System.Reactive` `Subject` + `Scan`. |
| **`stream-restart`** | `Ranvier (stream)`, `Ranvier (async memo, CancelPrevious)` | Write an upstream Phase-1 signal to cancel and restart a `stream`{fsharp} (delivering one item to the new subscription) vs cancelling and restarting an `asyncMemo`{fsharp}. |
