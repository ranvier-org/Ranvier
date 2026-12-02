---
title: Suspension
order: 7
---

The charts measure cancellation and scheduling under async `FlightPolicy`{fsharp} settings. They
also cover three-state boundary handling for `Pending`{fsharp} and `Failed`{fsharp}, and
propagation of the error's origin.

Explore the recorded CI commits using the
[chart & measure guide](counters.md#interactive-chart-controls).

<div data-perf-tabs data-perf-data="suspension"><p role="status">Loading recorded measurements…</p></div>
<link rel="stylesheet" href="/Ranvier/benchmarks/perf-charts.css">
<script src="/Ranvier/benchmarks/perf-charts.js"></script>

## What the scenarios measure

| Matrix / scenario | Variants / sub-rows | One operation |
| --- | --- | --- |
| **`flight`** | `CancelPrevious`, `KeepLatest`, `Queue`, `FinishCurrent`, `Drop`, `DropWhilePending` vs `R3` (`Switch`, `ThrottleFirstLast`, `Sequential`, `Drop`) | Trigger an `AsyncMemo`{fsharp} twice while open, then settle every started flight (sequential settled flights reuse their `CancellationTokenSource`{fsharp} via `TryReset`{fsharp} on .NET). |
| **`async`** | `async-resolve`, `async-recover` | Reload 32 2-source `boundary`{fsharp} suspense widgets into `Pending`{fsharp} and settle each (`async-resolve`), or fail one source inside an error boundary and settle a healthy replacement (`async-recover`). |
| **`fail-recompute`** | `Ranvier (succeeding)`, `Ranvier (failing)` | Recompute a memo and one downstream reader, contrasting the zero-allocation succeeding fast path (`0 B`) with throwing a fresh exception and recording `ErrorOrigin`{fsharp}. |

## Local BenchmarkDotNet classes

To measure transparent `Pending`{fsharp} unwind depth (`SuspensionBenchmarks`), clean vs pending
`BoundaryBenchmarks`, inline `AsyncSource.Settle`{fsharp} (`SettleBenchmarks`), and
`FailureChainBenchmarks`, run:

```shell
dotnet run --project bench/Ranvier.Benchmarks -c Release -- --anyCategories Suspension
```
