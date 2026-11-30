---
title: Tracing cost
order: 11
---

Tracing is a compile-time switch (`RanvierTrace=true` / `Ranvier$(RanvierSuffix)` — see [Tracing and journal](../guide/tracing-and-journal.md)). Untraced Release builds compile the per-graph event log out completely, producing identical steady-state `bytes/op` and library counters to an uninstrumented build.

Conversely, the **input journal** (`GraphOptions.Journal`{fsharp}) is compiled into the untraced library itself: when `Journal`{fsharp} is `None`{fsharp} (the default), each external write or settle pays one field load and null check (`0 B` steady-state overhead).

## Cost characteristics when `RanvierTrace=true`

| Dimension | Behaviour in `.Traced` builds |
| --- | --- |
| **Events per update** | Deterministic in graph shape: e.g. `14` events for a `signal → memo → effect` write and `~392` events for a 64-memo fan-out on both `.NET` and `Node.js`. |
| **Retained log memory** | Approximately `46–63 B` per event on `.NET` (`~97–100 B` on `Node.js`). Unbounded history grows linearly in total updates; calling `Trace.checkpoint graph`{fsharp} drops prior events while retaining live node labels and origins (`< 1 B/update` slope). |
| **Steady-state write time** | Recording causal edges, run spans, and formatted value previews adds ~`14×` (cutoff) to `~37–89×` (propagating writes) over nanosecond untraced primitives, plus log-entry allocations. Enable `.Traced` packages in development, test, and replay builds rather than latency-critical Release paths. |
| **Incremental vs full-log reads** | `Trace.eventsSince`{fsharp} reads from a sequence cursor in $O(\text{new events})$ (~`1.5–2 µs` for `1,400` new events regardless of retained history — used by live [signal maps](../guide/signal-maps.md)). Full-log queries (`Trace.events`{fsharp}, `Trace.why`{fsharp}, `Trace.snapshot`{fsharp}, `Trace.dumpText`{fsharp}) scale linearly with retained events; `Trace.history`{fsharp} scales quadratically in run count. |

## Instrumentation budget

Changes to `Trace`{fsharp} instrumentation are validated with the dual untraced/traced harness:

```shell
dotnet fsi --exec build.fsx -- perf trace <output-directory>
```

| Gate | Requirement |
| --- | --- |
| **Untraced parity** | Zero extra `bytes/op` or library-counter changes in untraced Release builds across all counter scenarios. |
| **Event determinism** | Event counts per update match across runs (`≤ 14.0` on `memo`, `≤ 392.1` on `fanout`). |
| **Bytes per event** | Within `≤ 66 B` (`memo`) / `49 B` (`fanout`) on `.NET` and `≤ 105 B` / `102 B` on `Node.js`. |
| **Checkpointed retention** | Bounded heap slope (`< 1 B/update`) across repeated `Trace.checkpoint`{fsharp} cycles. |
