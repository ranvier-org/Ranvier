---
title: Effects, bindings and bridges
description: Push reactive state to external targets, single-source writers, and peer graphs.
---

Use an effect, a binding, or a cross-graph bridge when reactive state needs to drive external work rather than produce a cached value for downstream readers (for derived values, see [Memos and computation expressions](memos-and-ce.md)).

## Effects

`effect` connects reactive inputs to side effects such as logging, DOM mutations, or external subscriptions. With Phase-1 `let!` / `and!` binds, the compiler builds a static split effect (`EffectOn`): Phase 1 reads and compares the settled key, and Phase 2 runs untracked inside an owning scope only when that key moves.

```fsharp
open Ranvier
open Ranvier.CE

let attachSubscription (channel: Signal<string>) (page: Signal<int>) (subscribe: string -> int -> System.IDisposable) =
    effect {
        let! name = channel |> withComparer System.StringComparer.OrdinalIgnoreCase
        and! number = page
        let sub = subscribe name number
        cleanup { sub.Dispose () }
    }
```

Choose the `effect` shape that matches your dependency structure:

- **Static Phase-1 key (`let! ... and! ...`):** resolves `source.Graph` directly without `graph.Activate ()`. An equal key (under the graph policy or `withComparer cmp`), a `Pending` input, or a `Failed` input leaves the previous Phase-2 action and its cleanups in place. Add `debounce` or `throttle*` in the header to gate rapid key bursts (see [Equality, buffers and timing](equality-and-timing.md#debounce-and-throttle)).
- **Dynamic reads:** sequential `let!` chains (`let! k = a` followed by `let! v = lookup k`) or bindless `effect { ... }` / `createEffect` re-collect dependencies dynamically on each run.
- **Previous values:** `effect` has no `previous` token. When an action needs `(prev, current)` deltas, compute them upstream with `memo.previous` or `memo.previousOr seed` in a `memo`.

### Flush timing, cleanups, and handles

Outside a batch or an active flush, an effect runs immediately on creation, and writes flush dependent effects synchronously before `signal.Value <- v` returns ([`flush_returns_clean`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#flush_returns_clean), [`queued_at_most_once_new_graph`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#queued_at_most_once_new_graph), [`heap_flush_returns_clean`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Scheduler.html#heap_flush_returns_clean)). Inside `batched { ... }`, woken effects wait until the outermost batch exits (see [Lifetimes and scopes](lifetimes.md)).

- **Cleanups (`cleanup { ... }` / `onCleanup`):** registered LIFO on the current run's scope, running untracked before the next action run and when the enclosing owner is disposed ([`disposed_effect_never_runs`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#disposed_effect_never_runs), [`queued_effect_disposed_skipped`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#queued_effect_disposed_skipped)).
- **Handles (`node` / `new Effect`):** `effect` returns `unit` by default. Add the `node` header (`effect { node; ... }`, or `createEffectNode`) to obtain an `INode` for inspecting `Id` and `Status` (such as `Status.Stale` inside a batch). Construct `new Effect (graph, body)` when you need `Runs`, `Error`, or independent `Dispose ()`.
- **Feedback writes:** an effect that writes a signal it reads re-runs in the active flush until the value converges ([`flush_reruns_dirty`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#flush_reruns_dirty), [`marks_survive_body_end`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#marks_survive_body_end)).

:::warning Contained effect errors
An unhandled exception in an effect body is stored in `Effect.Error` and marks `Status.Error`. It does **not** escape `signal.Value <- v` or `flush ()`, and sibling effects queued in the same flush still run ([`body_failure_contained`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#body_failure_contained), [`drain_continues`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#drain_continues), [`drain_no_escape`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#drain_no_escape)). Inspect `Effect.Error`, `graph.Root.Errors`, or [Tracing and journal](tracing-and-journal.md) when testing for failures.
:::

## One-source bindings

When a view property or external sink copies a single `Signal<'T>` or `Memo<'T>` on the same graph, `bindSignal source target write` and `bindMemo source target write` attach a fixed single-edge observer in $O(1)$ without dynamic source-list tracking ([`direct_link_preserves_well_formed`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#direct_link_preserves_well_formed), [`world_direct_link_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Collections.html#world_direct_link_spec)):

```fsharp
open Ranvier
open Ranvier.CE

type Label () =
    member val Text = "" with get, set

let wireLabel (g: Graph) =
    g {
        let name = signal { return "Ada" }
        let label = Label ()
        bindSignal name label (fun target value -> target.Text <- value)
        name.Value <- "Grace"
        return label.Text // "Grace"
    }
```

- **Untracked leaf writer:** `write` runs untracked on the next flush (coalescing multiple writes inside a `batched` block into one write of the latest value) and must not create reactive nodes or register cleanups.
- **Cutoff and unready states:** `source`'s equality policy or per-node comparer suppresses equal writes before `write` runs ([`signal_update_noop`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Check.html#signal_update_noop), [`cutoff`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#cutoff)). While a `Memo<'T>` is `Pending` or `Failed`, `target` retains its last written value.
- **Lifetime:** disposed automatically with the enclosing owner ([`direct_unlink_preserves_well_formed`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#direct_unlink_preserves_well_formed)). Compare instruction counts in [Benchmarks → Effects](../benchmarks/effects.md#bindingbenchmarks).

## Cross-graph bridges

To forward derived state from a worker graph into a `Signal<'T>` or write-only `SignalPort<'T>` (`target.CreatePort ()` / `Signal.createPort target`) on another graph or thread without allocating per-event closures:

- **One-source forwarders:** `bindSignalTo source target` (`SignalPort.bindSignal source port`) and `bindMemoTo source target` (`SignalPort.bindMemo source port`) resolve `source.Graph` directly without `Activate ()`, ignore `Pending` / `Failed` / equal memo states, and coalesce off-thread bursts in $O(1)$ time and `0 B` steady-state memory.
- **Projected multi-source bridges (`bridge target { ... }`):** combines tracked Phase-1 inputs (`let!`, `and!`, `withComparer`, `tryRead`) with a closed Phase-2 projection and **two-level cutoff** — Phase-1 input key equality plus Phase-2 output equality (`comparer cmp` or the source graph's equality policy) before posting to the target port ([`bridge_ce_projected_cutoff_and_unready_guard`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Concurrency.html#bridge_ce_projected_cutoff_and_unready_guard)). Equal projected outputs never wake the target graph's dispatcher. Optional `debounce` / `throttle*` (and `clock`) headers rate-limit Phase-1 bursts on the source graph, and `node` returns the bridge as an `INode`.

```fsharp
let connectWorker (workerA: Signal<int>) (workerB: Signal<int>) (uiSummary: SignalPort<string>) =
    bridge uiSummary {
        comparer System.StringComparer.Ordinal
        throttleLast (System.TimeSpan.FromMilliseconds 16.)
        let! a = workerA
        and! b = workerB
        return $"total = {a + b}"
    }
```

For FIFO ordered commands or multi-signal atomic transactions across threads, use `dispatch` instead; see [Streams, threading and multi-graph dispatch](streams-and-threading.md#choosing-a-cross-thread-or-cross-graph-primitive).

### Watch cross-graph cutoff on the signal map

`worker` runs as a separate peer graph feeding `uiTick` through `gate`. Press **Minor tick (14)** to see Phase 2 project `14 / 10 = 1` and suppress the cross-graph post; press **Next bucket (23)** to see `2` surge across the dashed bridge link into `uiTick`:

```fsharp map timeline
let worker = peerGraph "worker"
let rawTick = Trace.named "rawTick" (fun () -> worker { return signal { return 10 } })
let uiTick = signal { return 0 }
let gate =
    bridge uiTick {
        node
        let! x = rawTick
        return x / 10
    }
let label =
    memo {
        let! b = uiTick
        return $"Bucket {b}"
    }
effect {
    let! s = label
    printfn "%s" s
}

controls [
    button "Minor tick (14)" (fun () -> rawTick.Value <- 14)
    |> describe "Bucket stays 1: bridge suppresses the cross-graph post."
    |> expect "uiTick stays at 1" (fun () -> uiTick.Peek = 1 && label.Peek = "Bucket 1")
    button "Next bucket (23)" (fun () -> rawTick.Value <- 23)
    |> describe "Bucket moves to 2: bridge surges across the dashed graph link."
    |> expect "uiTick updates to 2" (fun () -> uiTick.Peek = 2 && label.Peek = "Bucket 2")
]
```
