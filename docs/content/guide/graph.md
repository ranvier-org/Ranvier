---
title: The graph
description: Graph construction, configuration, ambient activation, source-bound graph inference, and runtime requirements.
---

Every reactive node in Ranvier belongs to a `Graph`{fsharp} (`new Graph ()`{fsharp} or
`new Graph options`{fsharp}). A `Graph`{fsharp} is a **single-writer consistency domain** that
owns:

- Monotonic node IDs and the top-level `graph.Root`{fsharp} [owner scope](lifetimes.md).
- Synchronous push-mark / pull-verify scheduling, collection pass queues, and effect flushes.
- The lock-free cross-thread inbox and `IGraphDispatcher`{fsharp} wakeup policy.
- Default equality cutoff (`Equality`{fsharp}), async overlap (`FlightPolicy`{fsharp}), and thread
  affinity (`ThreadAffinity`{fsharp}).
- Optional [input journaling and trace recording](tracing-and-journal.md).

```fsharp
open Ranvier
open Ranvier.CE

use graph = new Graph ()

let price, qty =
    graph {
        return signal { return 12m }, signal { return 2 }
    }

// Outside `graph { ... }`: inferred directly from `price.Graph` and `qty.Graph`
let total =
    memo {
        let! p = price
        and! q = qty
        return p * decimal q
    }
```

### Why there is no implicit global graph

Calling an ambient constructor when no graph is active throws `InvalidOperationException`{fsharp}
instead of allocating a hidden process-wide graph on demand. A graph nobody constructed has no
owner responsible for disposing it, so its effects, timers, and subscriptions would outlive the
window, request, or unit test that created them.

Constructing `use graph = new Graph ()`{fsharp} explicitly gives each desktop window,
[Blazor Server circuit](blazor-server.md), background worker, or parallel test an isolated
scheduler and deterministic $O(\text{nodes})$ teardown on `graph.Dispose ()`{fsharp}.

## Configuring a graph

Pass a `GraphOptions`{fsharp} value built from `GraphOptions.Default`{fsharp} when constructing a
graph that needs non-default equality, thread affinity, async overlap, inbox dispatch, or input
journaling:

| Option (`GraphOptions.Default`{fsharp}) | Builder method | Default & role |
| --- | --- | --- |
| `Equality`{fsharp} | `.WithEquality policy`{fsharp} | `JsIdentityPolicy ()`{fsharp} (`===` semantics; opt into `StructuralPolicy ()`{fsharp} or custom `IEqualityPolicy`{fsharp}; see [Equality and timing](equality-and-timing.md)). |
| `ThreadAffinity`{fsharp} | `.WithThreadAffinity mode`{fsharp} | `Guarded`{fsharp} on .NET (owning-thread check), `Serialised`{fsharp} for context-bound circuits, or `Unchecked`{fsharp} (default under [Fable](fable.md)). |
| `FlightPolicy`{fsharp} | `.WithFlightPolicy policy`{fsharp} | `CancelPrevious`{fsharp} overlap rule for `asyncMemo`{fsharp} flights (see [Async and boundaries](async-and-boundaries.md)). |
| `Dispatcher`{fsharp} | `.WithDispatcher disp`{fsharp} | Captures `SynchronizationContext.Current`{fsharp} when present at construction; falls back to `ManualDispatcher`{fsharp} otherwise. |
| `Journal`{fsharp} | `.WithJournal journal`{fsharp} | `None`{fsharp}; attach an `IInputJournal`{fsharp} for deterministic replay (see [Tracing and journal](tracing-and-journal.md)). |

::::tabs
:::tab F#
```fsharp
open Ranvier

let options =
    GraphOptions.Default
        .WithEquality(StructuralPolicy ())
        .WithFlightPolicy(FlightPolicy.KeepLatest)

use graph = new Graph (options)
```
:::
:::tab C#
```csharp
using Ranvier;

var options = GraphOptions.Default
    .WithEquality(new StructuralPolicy())
    .WithFlightPolicy(FlightPolicy.KeepLatest);

using var graph = new Graph(options);
```
:::
::::

## Activating a graph

Root sources (`signal`{fsharp}, `createSignal`{fsharp}, `createAsyncSource`{fsharp},
`createKeyedCollection`{fsharp}) and ambient scope helpers (`root`{fsharp}, `cleanup`{fsharp},
`batched`{fsharp}, `untracked`{fsharp}) have no upstream reactive input from which to infer a
graph, so they read `Graph.Current`{fsharp}.

### Three ways to activate `Graph.Current`

1. **`graph { ... }`{fsharp} computation expression (recommended in F#):**

   With `open Ranvier.CE`{fsharp}, any `Graph`{fsharp} instance is itself a computation expression
   builder supporting `let`{fsharp}, `use`{fsharp}, `for`{fsharp}, `while`{fsharp},
   `try/with`{fsharp}, `try/finally`{fsharp}, and `return`{fsharp}. The graph stays active for the
   block and remains alive after the block returns.

2. **Lexical `use _ = graph.Activate ()`{fsharp} (`using var _ = graph.Activate();`{csharp}):**

   Makes `graph`{fsharp} ambient from that line until the `IDisposable`{fsharp} scope exits —
   convenient at the top of a test, script, or constructor body.

3. **Callback `graph.Run(fun () -> ...)`{fsharp} (`graph.Run(() => ...)`{csharp}):**

   Activates `graph`{fsharp}, runs the delegate, and restores the prior ambient graph before
   returning. This is the primary entry point for [`Ranvier.CSharp`](csharp.md) `Reactive.*`{csharp}
   factories.

::::tabs
:::tab F# (`graph { ... }` and `Activate`)
```fsharp
open Ranvier
open Ranvier.CE

use graph = new Graph ()

// Block expression returning initialized sources:
let count =
    graph {
        return signal { return 0 }
    }

// Or lexical `use` activation for the remainder of a scope:
let makePair (g: Graph) =
    use _ = g.Activate ()
    let a = signal { return 1 }
    let b = signal { return 2 }
    a, b
```
:::
:::tab C# (`Run` and `Activate`)
```csharp
using Ranvier;
using Ranvier.CSharp;
using static Ranvier.CSharp.Reactive;

using var graph = new Graph();

var count = graph.Run(() => Signal(0));

void WireLogging(Graph g, Signal<int> source)
{
    using var _ = g.Activate();
    Effect(() => Console.WriteLine(source.Value));
}
```
:::
::::

### Automatic hosting inside graph turns

You do **not** need to call `Activate ()`{fsharp} again once execution is already inside a turn
hosted by the graph. A graph automatically sets itself as `Graph.Current`{fsharp} while running:

- An `effect`{fsharp}, `boundary`{fsharp}, `memo { owning; ... }`{fsharp}, or `root`{fsharp} body.
- The synchronous prefix of `asyncMemo`{fsharp} (before its first suspending `await`).
- `dispatch graph { ... }`{fsharp} (`graph.Dispatch`{fsharp} / `graph.DispatchAsync`{fsharp}),
  `graph.Batch`{fsharp}, `graph.Untrack`{fsharp}, `graph.CreateRoot`{fsharp}, a flush, or a stale
  pull.

To probe whether an ambient graph is active without throwing, read `Graph.TryCurrent`{fsharp}
(`Graph voption`{fsharp}) in F# or `Graph.TryGetCurrent(out var current)`{csharp} in C#.

### Stacking, shadowing, and placement

- **Clock-ordered stack:** `Activate ()`{fsharp} pushes onto a stack rather than overwriting a
  global variable. If a library helper activates `graphB`{fsharp} while `graphA`{fsharp} is active,
  `Graph.Current`{fsharp} resolves to `graphB`{fsharp} and restores `graphA`{fsharp} when
  `graphB`{fsharp}'s handle disposes — even if an exception unwinds the call.

- **Cross-graph stale pulls:** if code running under an activated `graphB`{fsharp} reads a stale
  memo belonging to `graphA`{fsharp} (for example, via `.Peek`{fsharp} or untracked inspection on
  the same thread), `graphA`{fsharp} hosts its own recomputation with `Graph.Current = graphA`{fsharp}
  and restores `graphB`{fsharp} on exit.

- **Activate at setup boundaries, not inner loops:** `Activate ()`{fsharp} allocates a small stack
  entry to support nesting and `ExecutionContext`{fsharp} flow, whereas `batched`{fsharp},
  `untracked`{fsharp}, and `owner`{fsharp} are `0 B` scopes. Activate once around model setup, and
  let derived nodes infer their graph from upstream inputs.

## Graph inference

Most derived and side-effecting primitives in F# **do not require `graph { ... }`{fsharp} or
`graph.Activate ()`{fsharp}**. Whenever a computation binds an upstream reactive value at the top
of its builder, Ranvier extracts `source.Graph`{fsharp} directly at construction time.

### What infers a graph vs what requires activation

| Category | Primitives & syntax | How `Graph`{fsharp} is resolved | Needs `Activate ()`{fsharp}? |
| --- | --- | --- | --- |
| **Static Phase-1 `Ranvier.CE` binds** | `let! x = src`{fsharp} and `and! y = other`{fsharp} in `memo`{fsharp}, `effect`{fsharp}, `boundary`{fsharp}, `asyncMemo`{fsharp}, `stream`{fsharp}, `editable`{fsharp}, `draft`{fsharp}, `bridge`{fsharp} (including `tryRead`{fsharp}, `withComparer`{fsharp}, `debounced*`{fsharp}/`throttled*`{fsharp}, `Projection.at`{fsharp}, `KeyedCollection.at`{fsharp}, `Lookup.at`{fsharp}, `MemoTable.at`{fsharp}) | Extracted directly from `src.Graph`{fsharp} (`and!`{fsharp} verifies both arms share one graph) | **No** |
| **Dynamic sequential `let!` at top of CE** | `let! k = src`{fsharp} followed by dependent `let!`{fsharp}, `if`{fsharp}/`match!`{fsharp}, `for`{fsharp}, or `return!`{fsharp} (including `let! prev = memo.previous`{fsharp} before `let! x = src`{fsharp}) | Extracted from the first top-level reactive `let!`{fsharp} (probing past `memo.previous*`{fsharp}) | **No** |
| **`memoTable` with top-level reactive bind** | `memoTable { maxEntries 64; let! k = memoTable.key; and! rev = revision; ... }`{fsharp} | Probed from `revision.Graph`{fsharp} | **No** |
| **Module combinators & C# LINQ** | `Signal.map`{fsharp}, `map2`{fsharp}, `zip`{fsharp}, `bind`{fsharp}; `Memo.map*`{fsharp}; `Projection.ofSignal`{fsharp}, `Projection.map*`{fsharp}; `bindSignal*`{fsharp}, `bindMemo*`{fsharp}; C# `sig.Select(...)`{csharp}, `Zip`{csharp}, `SelectMany`{csharp}, `BindTo`{csharp} | Extracted from the input node's `.Graph`{fsharp} | **No** |
| **Explicit `Graph` header / methods / ctors** | `memoTable { graph g; ... }`{fsharp}; `dispatch g { ... }`{fsharp}; `g.Batch`{fsharp}, `g.Untrack`{fsharp}, `g.Pump`{fsharp}; `Signal(g, v)`{fsharp}, `AsyncSource(g)`{fsharp}, `KeyedCollection(g, keyOf)`{fsharp}, C# `new Memo<T>(g, ...)`{csharp}, `new ReactiveBindings(sender, g)`{csharp} | Passed explicitly by the caller | **No** |
| **Cold root sources** | `signal { ... }`{fsharp}, `createSignal`{fsharp}, `createAsyncSource`{fsharp}, `createKeyedCollection`{fsharp} | Reads `Graph.Current`{fsharp} | **Yes** |
| **Ambient scope & batch helpers** | `root { ... }`{fsharp}, `scope { ... }`{fsharp} (`runWithOwner`{fsharp}), `cleanup`{fsharp}, `batched`{fsharp}, `untracked`{fsharp}, `flush ()`{fsharp}, `getOwner ()`{fsharp} | Reads `Graph.Current`{fsharp} | **Yes** (unless already inside a turn) |
| **Bindless CEs & C# `Reactive.*` factories** | `effect { printfn "init" }`{fsharp}, `createMemo`{fsharp}, `createEffect`{fsharp}; C# `Signal(...)`{csharp}, `Memo(...)`{csharp}, `Effect(...)`{csharp}, `Async(...)`{csharp}, `Boundary(...)`{csharp} | Reads `Graph.Current`{fsharp} (opaque delegates cannot be probed before lazy evaluation) | **Yes** |
| **Control flow wrapping the first `let!`** | `memo { if flag then let! x = a ... }`{fsharp}, or `try`{fsharp} / `use`{fsharp} / `for`{fsharp} placed *above* the first `let!`{fsharp} | Outer step hides `let!`{fsharp} from construction probing; falls back to `Graph.Current`{fsharp} | **Yes** (or hoist `let!`{fsharp} to the top) |
| **Key-only `memoTable` without `graph g`** | `memoTable { maxEntries 64; let! k = memoTable.key; return parse k }`{fsharp} | `memoTable.key`{fsharp} is not tied to a graph; falls back to `Graph.Current`{fsharp} unless `graph g`{fsharp} is set | **Yes** (or add `graph g`{fsharp}) |

### Keeping inference active in module functions

Because `let!`{fsharp} and `and!`{fsharp} infer `source.Graph`{fsharp}, domain modules and view
helpers can accept `Signal<'T>`{fsharp} or `Memo<'T>`{fsharp} parameters and build derived graphs
without threading `Graph`{fsharp} parameters or requiring callers to activate a graph first:

```fsharp
module Pricing =
    open Ranvier
    open Ranvier.CE

    // Inferred from `subtotal.Graph` and `taxRate.Graph` — no `Graph` parameter needed:
    let totalWithTax (subtotal: Signal<decimal>) (taxRate: Signal<decimal>) =
        memo {
            let! sub = subtotal
            and! rate = taxRate
            return sub * (1m + rate)
        }

    // Key-only `memoTable` has no reactive `let!`, so pass `graph g` explicitly:
    let currencyFormatter (g: Graph) =
        memoTable {
            graph g
            maxEntries 32
            let! code = memoTable.key
            return code.Trim().ToUpperInvariant()
        }
```

:::tip Place reactive `let!` binds before `if`, `match`, `use`, or `try`
When a builder starts with `if`{fsharp}, `match`{fsharp}, `try ... with`{fsharp},
`try ... finally`{fsharp}, `use`{fsharp}, or `for`{fsharp} *before* its first reactive
`let!`{fsharp}, construction-time probing cannot inspect the un-evaluated branch (and would have to
dispose any `use`{fsharp} resource opened during probing), forcing a fallback to
`Graph.Current`{fsharp}.

Bind reactive inputs at the top of the block first so the builder infers `source.Graph`{fsharp}
and compiles static Phase-1 edges:

```fsharp
// Avoid: `if` hides `a` and `b` from graph inference unless `Graph.Current` is active
let FallbackToAmbient (useMetric: bool) (a: Signal<float>) (b: Signal<float>) =
    memo {
        if useMetric then
            let! x = a
            return x
        else
            let! y = b
            return y * 0.453592
    }

// Preferred: top-level `let!` infers `Graph` without activation
let InferredDirectly (useMetric: bool) (a: Signal<float>) (b: Signal<float>) =
    if useMetric then
        memo { let! x = a in return x }
    else
        memo { let! y = b in return y * 0.453592 }
```
:::

## Requirements and invariants

### 1. Single-graph direct edges

Every direct dependency edge (`let!`{fsharp}, `and!`{fsharp}, `return!`{fsharp}, `map2`{fsharp},
`zip`{fsharp}, `bindSignal`{fsharp} / `bindMemo`{fsharp}, and `memoTable { graph g; let! x = src }`{fsharp})
requires all participating nodes to belong to the **exact same `Graph`{fsharp} instance**:

- Combining inputs from two different graphs raises
  `InvalidOperationException ("Cannot combine nodes belonging to different graphs.")`{fsharp}.
- Returning a `Memo<'U>`{fsharp} owned by another graph from `return!`{fsharp} / `Memo.bind`{fsharp}
  raises `InvalidOperationException ("The Memo returned by bind belongs to a different Graph.")`{fsharp}.

To connect two separate graphs (such as a background worker graph and a UI graph), cross the
boundary explicitly with:

- **`SignalPort<'T>`{fsharp} + `bindSignalTo`{fsharp} / `bindMemoTo`{fsharp} / `bridge target { ... }`{fsharp}**
  for $O(1)$, `0 B` coalesced latest-value forwarding with equality cutoff (see
  [Effects, bindings and bridges](effects-and-bindings.md#cross-graph-bridges)).
- **`dispatch targetGraph { ... }`{fsharp}** (`targetGraph.Dispatch`{fsharp} /
  `DispatchAsync`{fsharp}) for FIFO ordered commands and multi-signal `batched`{fsharp}
  transactions (see [Streams and threading](streams-and-threading.md)).

### 2. Thread and context affinity

On .NET, `GraphOptions.ThreadAffinity`{fsharp} governs which threads may enter the graph directly
and how `Activate ()`{fsharp} travels across `await` boundaries (see
[Contracts — Threading](../concepts/contracts.md#threading)):

- **`ThreadAffinity.Guarded`{fsharp} (default on .NET):** the thread that constructs `new Graph ()`{fsharp}
  owns it. Direct writes, node creation, stale pulls, batches, `Pump ()`{fsharp}, and
  `Dispose ()`{fsharp} from any other thread raise `InvalidOperationException`{fsharp}. Ambient
  `Activate ()`{fsharp} applies **only on the activating thread** — if an `async` / `task` method
  resumes on a thread-pool thread after `await`, `Graph.Current`{fsharp} is absent there and updates
  must marshal via `dispatch graph { ... }`{fsharp} or `SignalPort.Post`{fsharp}.

- **`ThreadAffinity.Serialised`{fsharp}:** designed for single-circuit hosts that hop pool threads
  on one `SynchronizationContext`{fsharp} (such as [Blazor Server](blazor-server.md)). Ambient
  activation flows with `ExecutionContext`{fsharp}, while every graph entry verifies the
  construction `SynchronizationContext`{fsharp} and enforces single-thread mutual exclusion.

- **`ThreadAffinity.Unchecked`{fsharp} and [Fable](fable.md):** skips runtime thread checks when
  single-threaded access is guaranteed externally (or in single-threaded JavaScript, where
  `IsOnGraphThread`{fsharp} is always `true`{fsharp} and `Dispatch`{fsharp} runs inline).

### 3. Pumping `ManualDispatcher` in console, worker, and test hosts

When `new Graph ()`{fsharp} is constructed on a thread with a `SynchronizationContext`{fsharp}
(WPF, WinForms, Avalonia, MAUI, Blazor Server), off-thread `AsyncMemo`{fsharp} completions,
timers, stream items, `SignalPort`{fsharp} posts, and `Dispatch`{fsharp} callbacks automatically
schedule inbox drains on that context.

When `SynchronizationContext.Current`{fsharp} is `null`{fsharp} — in console apps, CLI tools,
background worker threads, and unit tests — `Graph`{fsharp} defaults to `ManualDispatcher`{fsharp}.
Off-thread completions wait safely in the inbox (`graph.PendingWork > 0`{fsharp}) until the owning
thread calls `graph.Pump ()`{fsharp} (see
[Dispatcher selection](streams-and-threading.md#dispatcher-selection) and [Testing](testing.md)).

### 4. Owner attachment and re-entering saved `Owner` scopes

Inferring `source.Graph`{fsharp} skips `Activate ()`{fsharp}, **not** lifetime ownership:

- Every derived or side-effecting node attaches at construction to `source.Graph.CurrentOwner`{fsharp}
  — which is `source.Graph.Root`{fsharp} at top level, or the innermost open `root`{fsharp},
  `scope`{fsharp}, or `owning`{fsharp} computation on that graph (see [Lifetimes](lifetimes.md)).
- Constructing an owned node inside a pure `memo`{fsharp}, `asyncMemo`{fsharp},
  `MemoTable`{fsharp}, or `row`{fsharp} body raises `InvalidOperationException`{fsharp} even when
  its graph was inferred from an upstream signal.
- `Owner`{fsharp} intentionally stores no back-reference to `Graph`{fsharp} to keep per-row and
  per-component scopes compact. Re-entering a saved `scope: Owner`{fsharp} (`scope { ... }`{fsharp}
  / `runWithOwner scope`{fsharp}) outside an active graph turn therefore requires activating its
  graph first (`graph { scope { ... } }`{fsharp}).

### 5. Deterministic disposal and contained errors

Disposing a graph (`use graph = new Graph ()`{fsharp} or `graph.Dispose ()`{fsharp}; inspect
`graph.IsDisposed`{fsharp}):

- Disposes `graph.Root`{fsharp} in reverse acquisition (LIFO) order, running all registered
  `cleanup`{fsharp} callbacks and detaching observer edges.
- Cancels in-flight `AsyncMemo`{fsharp} tokens and active `StreamMemo`{fsharp} subscriptions.
- Faults queued `DispatchAsync`{fsharp} waiters with `ObjectDisposedException`{fsharp} and turns
  later `SignalPort.Post`{fsharp} calls into silent no-ops.

Exceptions thrown by `cleanup`{fsharp} callbacks or fire-and-forget `graph.Dispatch`{fsharp} items
never abort teardown or inbox draining; inspect them via `graph.Root.Errors`{fsharp},
`graph.Root.ErrorCount`{fsharp}, and `graph.Root.ErrorsFrom index`{fsharp} (see
[Contracts — Error recovery](../concepts/contracts.md#error-recovery)).

## Watch graph inference and batched turns on the signal map

`price`{fsharp} and `qty`{fsharp} are created on the active graph, while `subtotal`{fsharp},
`summary`{fsharp}, and `effect`{fsharp} infer the same graph through their Phase-1 `let!`{fsharp} /
`and!`{fsharp} binds and coalesce updates inside `batched`{fsharp}:

```fsharp map replay code=collapsed
let price = signal { return 10 }
let qty = signal { return 2 }

let subtotal =
    memo {
        let! p = price
        and! q = qty
        return p * q
    }

let summary =
    memo {
        let! total = subtotal
        return $"Total = {total}"
    }

let mutable prints = 0

effect {
    let! text = summary
    prints <- prints + 1
    printfn "%s" text
}

controls [
    button "Single write (qty <- 3)" (fun () -> qty.Value <- 3)
    |> describe "Updating qty refreshes subtotal and summary once."
    |> expect "Single write settles at Total = 30" (fun () ->
        summary.Peek = "Total = 30" && prints = 2)
    button "Batched writes (price <- 15, qty <- 4)" (fun () ->
        batched {
            price.Value <- 15
            qty.Value <- 4
        })
    |> describe "Batched writes coalesce both updates into one graph flush."
    |> expect "Batch flushes once to Total = 60" (fun () ->
        summary.Peek = "Total = 60" && prints = 3)
]
```
