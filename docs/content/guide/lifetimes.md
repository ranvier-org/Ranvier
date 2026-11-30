---
title: Lifetimes
description: Graph activation, hierarchical owner scopes, LIFO cleanups, and deterministic disposal.
---

Every reactive node belongs to a `Graph`{fsharp} (`new Graph ()`{fsharp} or `new Graph options`{fsharp}). Disposing a graph (`use graph = new Graph ()`{fsharp}) tears down its `Root`{fsharp} owner, detaches all dependency edges, and cancels running flights and streams in $O(\text{nodes})$ time.

| Option (`GraphOptions.Default`{fsharp}) | Role |
| --- | --- |
| `Equality`{fsharp} | Cutoff policy (`JsIdentityPolicy`{fsharp} default, or `StructuralPolicy`{fsharp}; see [Equality and timing](equality-and-timing.md)). |
| `ThreadAffinity`{fsharp} | `Guarded`{fsharp} (owning thread), `Serialised`{fsharp} ([Blazor Server](blazor-server.md)), or `Unchecked`{fsharp}. |
| `FlightPolicy`{fsharp} | Default overlap policy for `asyncMemo`{fsharp} (`CancelPrevious`{fsharp} default; see [Async and boundaries](async-and-boundaries.md)). |
| `Dispatcher`{fsharp} | Cross-thread inbox wakeup (`SynchronizationContext`{fsharp} when present, else `ManualDispatcher`{fsharp}). |

## Activating a graph

Cold source builders (`signal { ... }`{fsharp}, `root { ... }`{fsharp}, `createSignal`{fsharp}, `createAsyncSource`{fsharp}) resolve `Graph.Current`{fsharp}. Enter a graph scope in $O(1)$ (`0 B` struct scope) with the implicit `graph { ... }`{fsharp} computation expression (`open Ranvier.CE`{fsharp}), `use _ = graph.Activate ()`{fsharp}, or `graph.Run (fun () -> ...)`{fsharp} (available in C# via [`Ranvier.CSharp`](csharp.md)):

```fsharp
open Ranvier
open Ranvier.CE

use graph = new Graph ()

let count =
    graph {
        return signal { return 0 }
    }
```

**Source-bound computations infer their graph automatically — no `Activate ()`{fsharp} required.** Any Phase-1 `let!`{fsharp} or `and!`{fsharp} bind over an existing reactive source (`memo`{fsharp}, `effect`{fsharp}, `asyncMemo`{fsharp}, `stream`{fsharp}, `editable`{fsharp}, `draft`{fsharp}, `boundary`{fsharp}, `bridge`{fsharp}, or combinators such as `Signal.map`{fsharp}) resolves `source.Graph`{fsharp} directly:

```fsharp
// Outside `graph { ... }`: inferred from `count.Graph`
let doubled =
    memo {
        let! n = count
        return n * 2
    }

// `memoTable` with no static reactive bind can target an explicit graph header:
let parsed =
    memoTable {
        graph graph
        maxEntries 64
        let! text = memoTable.key
        return text.Trim()
    }
```

Activations stack and restore on `Dispose`{fsharp}. Under `ThreadAffinity.Guarded`{fsharp}, `Graph.Current`{fsharp} is thread-local to the activating thread; under `Serialised`{fsharp} and `Unchecked`{fsharp}, it flows with `ExecutionContext`{fsharp}. Separate threads or workers can each own an independent `Graph`{fsharp} and marshal updates across graphs via `bridge`{fsharp} or `dispatch targetGraph { ... }`{fsharp} (see [Streams and threading](streams-and-threading.md#multi-graph-and-parallel-topologies)).

## Roots and owners

Every derived or side-effecting node (`Memo`{fsharp}, `MemoTable`{fsharp}, `Effect`{fsharp}, `Boundary`{fsharp}, `AsyncMemo`{fsharp}, `StreamMemo`{fsharp}, `Timed`{fsharp}, `Projection`{fsharp}, `Lookup`{fsharp}) attaches at construction to `Graph.CurrentOwner`{fsharp}. `Signal<'T>`{fsharp} and `AsyncSource<'T>`{fsharp} are unowned values collected by the GC once unreferenced.

Create a disposable child scope in $O(1)$ with `root { ... }`{fsharp} (`createRoot`{fsharp}):

- A `unit`{fsharp} body returns the new `Owner`{fsharp} directly (`use scope = root { ... }`{fsharp}).
- Binding `let! o = root.owner`{fsharp} and ending with `return`{fsharp} returns a custom `'T`{fsharp} alongside the owner.
- An existing `scope: Owner`{fsharp} is itself a computation expression builder (`scope { ... }`{fsharp}, wrapping `runWithOwner scope`{fsharp}) that attaches new nodes or cleanups to a previously captured owner (obtained via `getOwner ()`{fsharp}, or `tryGetOwner ()`{fsharp} which returns `ValueNone`{fsharp} inside pure memos without faulting). Use `scope.Attach disposable`{fsharp} to tie non-reactive `IDisposable`{fsharp} handles to the same lifetime.

Disposing an `Owner`{fsharp} tears down its subtree in $O(\text{subtree})$ time, unlinking every upstream observer edge[^disposed-no-edges] so subsequent signal writes never wake disposed effects.[^disposed-effect] Disposal is idempotent[^retire-idempotent]:

```fsharp map replay code=collapsed
let count = signal { return 0 }
let mutable runs = 0
let scope =
    root {
        effect {
            let! n = count
            runs <- runs + 1
            printfn "count = %d" n
        }
    }

controls [
    button "Write 1" (fun () -> count.Value <- 1)
    |> describe "The root's effect responds while its owner is alive."
    |> expect "Effect runs before disposal" (fun () -> runs = 2)
    button "Dispose root" (fun () -> scope.Dispose ())
    |> describe "Disposal detaches the effect from count."
    |> expect "Disposal does not re-run the effect" (fun () -> runs = 2)
    button "Write 2" (fun () -> count.Value <- 2)
    |> describe "count updates, while the disposed effect stays silent."
    |> expect "Disposed effect never runs again" (fun () -> runs = 2 && count.Peek = 2)
]
```

A disposed `Memo<'T>`{fsharp} detaches its upstream sources and stops recomputing, while answering reads with its last cached value.[^disposed-memo] When cached values themselves must be freed on eviction or disposal, use a [`MemoTable<'K, 'V>`](memo-tables.md).

## Cleanup

Register teardown logic on the innermost active scope with `cleanup { ... }`{fsharp} (`onCleanup f`{fsharp}) in $O(1)$. Inside an `effect`{fsharp}, `boundary`{fsharp}, or `memo { owning; ... }`{fsharp}, each registered cleanup runs untracked **before the next re-run** and **on scope disposal**, executing at most once[^cleanup-once]:

```fsharp map replay code=collapsed
let user = signal { return "Ada" }
let mutable released = []
let scope =
    root {
        effect {
            let! name = user
            printfn "subscribe %s" name
            cleanup {
                released <- released @ [ name ]
                printfn "unsubscribe %s" name
            }
        }
    }

controls [
    button "Switch to Grace" (fun () -> user.Value <- "Grace")
    |> describe "Ada's cleanup runs before subscribing to Grace."
    |> expect "Previous subscription released" (fun () -> released = [ "Ada" ])
    button "Dispose" (fun () -> scope.Dispose ())
    |> describe "Disposal releases Grace and detaches the effect."
    |> expect "Final subscription released" (fun () -> released = [ "Ada"; "Grace" ])
]
```

- **LIFO interleaving:** cleanups and child scopes share a single reverse-acquisition stack[^lifo-order]: a cleanup registered *after* a child node runs *before* that child is disposed.
- **Pure scope guard:** calling `cleanup`{fsharp} inside a pure `memo`{fsharp} raises `InvalidOperationException`{fsharp};[^memo-scope-violation] add the `owning`{fsharp} header (`memo { owning; ... }`{fsharp}) when a derived computation owns resources.
- **Fault isolation & cleanup writes:** a throwing cleanup records its exception in `scope.Errors`{fsharp} (or `graph.Root.Errors`{fsharp} for computation scopes; inspect new entries via `scope.ErrorCount`{fsharp} and `scope.ErrorsFrom idx`{fsharp}) while remaining cleanups still run.[^cleanup-fault] Signal writes inside a cleanup are visible to the incoming re-run without scheduling a duplicate run.[^cleanup-writes] See [Benchmarks → Lifetimes](../benchmarks/lifetimes.md) for creation and teardown instruction counts.

[^disposed-no-edges]: [`disposed_no_edges_new_graph`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#disposed_no_edges_new_graph).
[^disposed-effect]: [`disposed_effect_never_runs`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#disposed_effect_never_runs).
[^retire-idempotent]: [`retire_unlinked_child_idempotent`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#retire_unlinked_child_idempotent).
[^disposed-memo]: [`disposed_memo_answers`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#disposed_memo_answers), [`disposed_memo_no_refresh`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Check.html#disposed_memo_no_refresh).
[^cleanup-once]: [`cleanup_once_new_graph`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#cleanup_once_new_graph), [`heap_ownership_guarantees`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Ownership.html#heap_ownership_guarantees).
[^lifo-order]: [`dispose_reverse_order`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#dispose_reverse_order), [`teardown_runs_in_reverse`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#teardown_runs_in_reverse), [`owners_in_order`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#owners_in_order).
[^memo-scope-violation]: [`memo_scope_violation_returns`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#memo_scope_violation_returns).
[^cleanup-fault]: [`cleanup_failure_contained`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#cleanup_failure_contained), [`teardown_continues`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#teardown_continues).
[^cleanup-writes]: [`in_cleanup_ignores_marks`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Marking.html#in_cleanup_ignores_marks), [`flush_survives_cleanup`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#flush_survives_cleanup).
