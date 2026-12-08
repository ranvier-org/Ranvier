---
title: Signals
description: Mutable reactive sources, pipe-last updates, capability wrappers, write batching, and untracked reads.
---

A `Signal<'T>`{fsharp} holds synchronous mutable state on a graph. A signal is always settled
(`Ready`{fsharp}). For values that can be pending or failed, see
[async sources](async-and-boundaries.md).

Inside an active graph, use `signal { return initial }`{fsharp} or `createSignal initial`{fsharp}.
To set the write comparer, use `signal { comparer cmp; return initial }`{fsharp}. You can also
pass the graph explicitly with `Signal(graph, initial)`{fsharp}. See [The graph](graph.md) for
activation and construction.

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
| `let! x = sig`{fsharp} / `sig.Value`{fsharp} / `sig.TryValue`{fsharp} | $O(1)$ | `0 B` | Returns value and links an observer edge when tracking is open. |
| `sig.Peek`{fsharp} | $O(1)$ | `0 B` | Returns stored value without recording a dependency. |
| `sig.Value <- v`{fsharp} / `sig |> Signal.update f`{fsharp} | $O(1)$ equal; $O(\text{observers})$ mark + $O(\text{affected})$ flush | `0 B` steady-state | Cuts off before marking if equal; otherwise marks observers and flushes effects. |
| `sig |> Signal.post v`{fsharp} / `port.Post v`{fsharp} | $O(1)$ | `0 B` steady-state | Thread-safe single-slot inbox coalescing (see [Streams and threading](streams-and-threading.md)). |

## Reading and updating

Inside [`Ranvier.CE`](memos-and-ce.md) builders, bind signals in Phase 1 with `let!`{fsharp} or
`and!`{fsharp} so the body runs with tracking closed. Imperative code can also read
`.Value`{fsharp}, read untracked via `.Peek`{fsharp}, or transform state with pipe-last
`Signal.update`{fsharp}:

```fsharp
count |> Signal.update ((+) 1)            // reads via .Peek (untracked), then writes 1
count |> Signal.update (fun n -> n * 10)  // writes 10
```

Because `Signal.update`{fsharp} reads the current state via `.Peek`{fsharp}, calling
`count |> Signal.update ((+) 1)`{fsharp} inside an event handler or effect body never subscribes
the caller to `count`{fsharp}.

Equality cutoff runs **before** observer notification. Writing an equal value keeps the stored
instance and leaves every observer untouched.

On .NET, the default `JsIdentityPolicy`{fsharp} compares primitives, strings, and structs by
value. It compares reference types such as records, lists, and arrays by identity, so writing the
same reference after an in-place mutation is cut off.

Use immutable updates such as `{ state with ... }`{fsharp}, `List.updateBy`{fsharp}, or
[keyed collections](collections.fsx). See [Equality and timing](equality-and-timing.md) and
[Benchmarks → Signals](../benchmarks/signals.md).

## Read-only signal wrappers

Expose a signal across a module or component boundary without write or `Post`{fsharp} access by
wrapping it in `ReadOnlySignal<'T>`{fsharp} via `src.AsReadOnly ()`{fsharp} or
`Signal.readOnly src`{fsharp}:

```fsharp
type CounterModel() =
    let count = signal { return 0 }
    member _.Count: ReadOnlySignal<int> = Signal.readOnly count
    member _.Increment() = count |> Signal.update ((+) 1)
```

`ReadOnlySignal<'T>`{fsharp} implements `IReactive<'T>`{fsharp}. That means
`let! n = model.Count`{fsharp} works directly in `memo`{fsharp}, `effect`{fsharp},
`asyncMemo`{fsharp}, and `boundary`{fsharp}.

The wrapper provides `ReadOnlySignal.get`{fsharp}, `peek`{fsharp}, `tryRead`{fsharp},
`map`{fsharp}, `map2`{fsharp}, `zip`{fsharp}, and `bind`{fsharp}.

To expose write-only cross-thread capability instead, return `Signal.createPort src`{fsharp}
(`SignalPort<'T>`{fsharp}).

:::warning Capability boundary only — not a performance optimisation
`ReadOnlySignal<'T>`{fsharp} (`src.AsReadOnly ()`{fsharp}, `Signal.readOnly src`{fsharp}) provides
**no performance optimisation** over `Signal<'T>`{fsharp}. It adds wrapper indirection and
unwrapping cost on reads and combinator setup.

Use it **only** to enforce stricter read-only API interfaces as a cheaper (`0 B` heap graph node,
$O(1)$) alternative to allocating a full identity `Memo<'T>`{fsharp} (`Signal.map id`{fsharp}).
Inside internal code, pass `Signal<'T>`{fsharp} directly.
:::

## Batching writes

`batched { ... }`{fsharp} (`batch (fun () -> ...)`{fsharp}) groups multiple writes in $O(1)$ and
defers collection passes and effects until the outermost batch exits.[^flush-clean] Each woken
effect runs at most once against the final values:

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

- **Memos stay consistent inside a batch:** reading `memo.Value`{fsharp} inside
  `batched { ... }`{fsharp} pulls and refreshes stale upstream memos immediately against the
  writes made so far.[^glitch-free]

- **Effects wait for exit:** mutable state written by an `effect`{fsharp} still holds its
  pre-batch value until the outermost `batched`{fsharp} exits (or `flush ()`{fsharp} is called
  explicitly).

- **Failed batches:** if a batch throws, the batch scope still closes cleanly and queued effects
  run on the next flush.[^failed-batch]

## Untracked reads

Static `let!`{fsharp} / `and!`{fsharp} binds close dependency tracking before the Phase-2
`Ranvier.CE`{fsharp} body runs.

Dynamic computations can still track reads. Examples include `effect { ... }`{fsharp} without
binds, sequential branches, and helpers called from tracked contexts. Wrap a read in
`untracked { ... }`{fsharp} (or `untrack (fun () -> ...)`{fsharp}) to prevent it from creating an
edge. Entering and restoring tracking state costs $O(1)$ (`0 B` scope)[^untracked-reads]:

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

Unlike `detail.Peek`{fsharp} (which returns whatever cached value `detail`{fsharp} last computed,
even if stale), `untracked { return detail.Value }`{fsharp} refreshes `detail`{fsharp} if stale
while still recording zero observer edges on the caller. Nested `untracked`{fsharp} blocks compose
cleanly, restoring outer tracking only when the outermost block exits.

[^flush-clean]: [`flush_returns_clean`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Scheduler.html#flush_returns_clean), [`queued_at_most_once_new_graph`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Scheduler.html#queued_at_most_once_new_graph), [`heap_flush_returns_clean`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.Scheduler.html#heap_flush_returns_clean).
[^glitch-free]: [`glitch_free_read`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.WholeGraph.html#glitch_free_read).
[^failed-batch]: [`failed_batch_leaves_queue`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#failed_batch_leaves_queue).
[^untracked-reads]: [`run_end_edges_are_latest_reads`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Runs.html#run_end_edges_are_latest_reads), [`untracked_read_reached`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.WholeGraph.html#untracked_read_reached).
