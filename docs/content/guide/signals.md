---
title: Signals
description: Mutable reactive sources, pipe-last updates, capability wrappers, write batching, and untracked reads.
---

A `Signal<'T>` holds synchronous mutable state on a [`Graph`](lifetimes.md). Unlike an [async source](async-and-boundaries.md), a signal is always settled (`Ready`). Construct one inside an active graph with `signal { return initial }` (`createSignal initial`), override its write comparer with `signal { comparer cmp; return initial }`, or pass an explicit graph via `Signal(graph, initial)`:

```fsharp
open System
open Ranvier
open Ranvier.CE

let count = signal { return 0 }

let tag =
    signal {
        comparer StringComparer.OrdinalIgnoreCase
        return "draft"
    }
```

| Operation | Time | Allocation | Behaviour |
| --- | --- | --- | --- |
| `let! x = sig` / `sig.Value` / `sig.TryValue` | $O(1)$ | `0 B` | Returns value and links an observer edge when tracking is open. |
| `sig.Peek` | $O(1)$ | `0 B` | Returns stored value without recording a dependency. |
| `sig.Value <- v` / `sig |> Signal.update f` | $O(1)$ equal; $O(\text{observers})$ mark + $O(\text{affected})$ flush | `0 B` steady-state | Cuts off before marking if equal; otherwise marks observers and flushes effects. |
| `sig |> Signal.post v` / `port.Post v` | $O(1)$ | `0 B` steady-state | Thread-safe single-slot inbox coalescing (see [Streams and threading](streams-and-threading.md)). |

## Reading and updating

Inside [`Ranvier.CE`](memos-and-ce.md) builders, bind signals in Phase 1 with `let!` or `and!` so the body runs with tracking closed. Imperative code can also read `.Value`, read untracked via `.Peek`, or transform state with pipe-last `Signal.update`:

```fsharp
count |> Signal.update ((+) 1)            // reads via .Peek (untracked), then writes 1
count |> Signal.update (fun n -> n * 10)  // writes 10
```

Because `Signal.update` reads the current state via `.Peek`, calling `count |> Signal.update ((+) 1)` inside an event handler or effect body never subscribes the caller to `count`.

Equality cutoff runs **before** observer notification: writing an equal value leaves the stored instance and every observer untouched. Under the default `JsIdentityPolicy`, primitives, strings, and structs compare by value while reference types (records, lists, arrays) compare by reference identity on .NET — prefer immutable copy-and-update (`{ state with ... }`, `List.updateBy`, or [keyed collections](collections.fsx)) rather than mutating an object in place and writing the same reference back. See [Equality and timing](equality-and-timing.md) and [Benchmarks → Signals](../benchmarks/signals.md).

## Read-only signal wrappers

Expose a signal across a module or component boundary without write or `Post` access by wrapping it in `ReadOnlySignal<'T>` via `src.AsReadOnly ()` or `Signal.readOnly src`:

```fsharp
type CounterModel() =
    let count = signal { return 0 }
    member _.Count: ReadOnlySignal<int> = Signal.readOnly count
    member _.Increment() = count |> Signal.update ((+) 1)
```

`ReadOnlySignal<'T>` implements `IReactive<'T>` (so `let! n = model.Count` works directly in `memo`, `effect`, `asyncMemo`, and `boundary`) and provides `ReadOnlySignal.get`, `peek`, `tryRead`, `map`, `map2`, `zip`, and `bind`. To expose write-only cross-thread capability instead, return `Signal.createPort src` (`SignalPort<'T>`).

:::warning Capability boundary only — not a performance optimisation
`ReadOnlySignal<'T>` (`src.AsReadOnly ()`, `Signal.readOnly src`) provides **no performance optimisation** over `Signal<'T>` — in fact, it adds wrapper indirection and unwrapping cost on reads and combinator setup. Use it **only** to enforce stricter read-only API interfaces as a cheaper (`0 B` heap graph node, $O(1)$) alternative to allocating a full identity `Memo<'T>` (`Signal.map id`). Inside internal code, pass `Signal<'T>` directly.
:::

## Batching writes

`batched { ... }` (`batch (fun () -> ...)`) groups multiple writes in $O(1)$ and defers collection passes and effects until the outermost batch exits ([`flush_returns_clean`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#flush_returns_clean), [`queued_at_most_once_new_graph`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#queued_at_most_once_new_graph), [`heap_flush_returns_clean`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Scheduler.html#heap_flush_returns_clean)). Each woken effect runs at most once against the final values:

```fsharp map timeline
let a = signal { return 1 }
let b = signal { return 10 }
let left =
    memo {
        let! x = a
        return x * 2
    }
let right =
    memo {
        let! y = b
        return y + 5
    }
let total =
    memo {
        let! l = left
        and! r = right
        return l + r
    }
let mutable effectRuns = 0
effect {
    let! sum = total
    effectRuns <- effectRuns + 1
    printfn "total = %d" sum
}

controls [
    button "Unbatched writes" (fun () ->
        a.Value <- a.Peek + 1
        b.Value <- b.Peek + 10)
    |> expect "Separate writes run total and the effect twice" (fun () ->
        total.Peek = 29 && total.Runs = 3 && effectRuns = 3)
    button "Batched writes" (fun () ->
        batched {
            a.Value <- a.Peek + 1
            b.Value <- b.Peek + 10
        })
    |> expect "Batched writes coalesce into a single total and effect run" (fun () ->
        total.Peek = 41 && total.Runs = 4 && effectRuns = 4)
]
```

- **Memos stay consistent inside a batch:** reading `memo.Value` inside `batched { ... }` pulls and refreshes stale upstream memos immediately against the writes made so far ([`glitch_free_read`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.WholeGraph.html#glitch_free_read)).
- **Effects wait for exit:** mutable state written by an `effect` still holds its pre-batch value until the outermost `batched` exits (or `flush ()` is called explicitly). If a batch throws, the batch scope still closes cleanly and queued effects run on the next flush ([`failed_batch_leaves_queue`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#failed_batch_leaves_queue)).

## Untracked reads

Inside Phase-2 `Ranvier.CE` bodies (everything after static `let!` / `and!` binds), dependency tracking is **already closed** automatically. When writing dynamic computations (`effect { ... }` without binds, sequential branching, or helpers called from tracked contexts), wrap reads that must not create dependency edges in `untracked { ... }` (`untrack (fun () -> ...)`), which enters and restores tracking state in $O(1)$ (`0 B` scope) ([`run_end_edges_are_latest_reads`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#run_end_edges_are_latest_reads), [`untracked_read_reached`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.WholeGraph.html#untracked_read_reached)):

```fsharp
let audit (action: Signal<string>) (verbose: Signal<bool>) (detail: Memo<string>) =
    effect {
        let! act = action
        let extra =
            untracked {
                return if verbose.Value then $" ({detail.Value})" else ""
            }
        printfn "%s%s" act extra
    }
```

Unlike `detail.Peek` (which returns whatever cached value `detail` last computed, even if stale), `untracked { return detail.Value }` refreshes `detail` if stale while still recording zero observer edges on the caller. Nested `untracked` blocks compose cleanly, restoring outer tracking only when the outermost block exits.
