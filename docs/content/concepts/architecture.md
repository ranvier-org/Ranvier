---
title: Architecture
order: 2
---

Ranvier separates **invalidation** from **evaluation**. Ordinary F# calls propagate asynchronous
readiness and failures without requiring wrapper return types. The same core compiles to .NET and
JavaScript ([Fable](../guide/fable.md)).

## Push-mark, pull-verify

A graph transition runs in two synchronous phases:

1. **Push mark ($O(\text{reachable})$).** Equal writes to a `Signal<'T>`{fsharp} stop immediately.
   An unequal write marks direct observers **Dirty** and transitive downstream observers
   **Check**. Each woken effect or collection pass enters the scheduler queue at most
   once.[^mark-queue-once]

2. **Pull verify ($O(\text{stale upstream})$).** A **Check** node verifies its recorded sources in
   read order. A consumer read or the end-of-write flush triggers verification. If every
   dependency settles without moving, the node clears its mark without running its
   body.[^resolve-clean]

Unobserved memos stay lazy. At the end of a write, the flush drains collection passes before
effects.[^flush-order]

Two-phase [`Ranvier.CE`](../guide/memos-and-ce.md) computations such as
`let! a = x and! b = y`{fsharp} add an input-key cutoff before evaluation. Phase 1 tracks the
static inputs and compares the key. Phase 2 runs with dependency tracking closed.

Every computation node exposes non-tracking `Status`{fsharp} bitflags (test individual flags with
`HasFlag`{fsharp}):

| Flag | Meaning |
| --- | --- |
| `Status.None`{fsharp} | Settled value held, no pending re-run. |
| `Status.Pending`{fsharp} | Waiting on an unsettled upstream async source, flight, or stream. |
| `Status.Error`{fsharp} | Last run faulted; `.Value`{fsharp} rethrows the stored exception. |
| `Status.Uninitialized`{fsharp} | Lazy node has not yet been evaluated. |
| `Status.Stale`{fsharp} | Marked **Dirty** or **Check** since its last verification. |

## Three-state channel

Ordinary helper functions should not have to return `Reading<'T>`{fsharp} just because a caller
reads async data:

```fsharp
open Ranvier
open Ranvier.CE

let displayName (u: User) = $"{u.FirstName} {u.LastName}"
let greeting (user: AsyncMemo<User>) =
    memo {
        let! u = user
        return "Hi " + displayName u
    }
```

Ranvier pairs **persistent node status** with **control-flow unwinding**:

1. Reading `.Value`{fsharp} (or binding `let!`{fsharp}) on a `Pending`{fsharp} node **first links
   the dependency edge**, then throws `NotReadyException`{fsharp} carrying the pending source.

2. The enclosing computation catches `NotReadyException`{fsharp}, marks itself
   `Status.Pending`{fsharp}, publishes nothing, and awaits notification along the linked edge.

3. When the pending source settles, the edge wakes the computation and its body **re-runs from the
   top**.

Linking before throwing is essential: if the read threw first, the computation would never
subscribe to the settling source.

Catching `NotReadyException`{fsharp} in user `try ... with`{fsharp} inside a tracked body still
leaves that run `Pending`{fsharp} (except inside `untracked { ... }`{fsharp}).

### Why throw and re-run from the top

Four alternatives to `NotReadyException`{fsharp} were benchmarked and rejected:

- **`Reading<'T>`{fsharp} on every read:** zero-allocation, but colours every intermediate helper;
  shipped as explicit `.TryValue`{fsharp} / `tryRead`{fsharp} instead.

- **F# resumable state machines:** fails to compile across non-`inline`{fsharp} helpers
  (`FS3501`), unsupported for custom builders on Fable, and breaks snapshot consistency on
  mid-body resume.

- **Per-node mailboxes:** ~4.9 µs/hop on .NET 10 (slower than a ~3 µs 10-frame throw) and cannot
  settle synchronously; queues belong only at the cross-thread graph inbox.

- **Default-value sentinels:** `Unchecked.defaultof<'T>`{fsharp} is a valid `'T`{fsharp} and
  triggers `NullReferenceException`{fsharp} on reference types.

Re-running from the top prevents torn reads when another input changes while an async dependency
is in flight (`c = s + a`{fsharp}, where `a`{fsharp} derives from `s`{fsharp}):

| Step | Event | Re-run from top | Naive mid-body resume |
| --- | --- | --- | --- |
| 1 | `s = 1`{fsharp}; `c`{fsharp} reads `s = 1`{fsharp}, suspends on `a`{fsharp} | `Pending`{fsharp} | `Pending`{fsharp}, holding `s = 1`{fsharp} |
| 2 | `s <- 2`{fsharp}; `a`{fsharp} starts a new flight for `2`{fsharp} | `Pending`{fsharp} (nothing published) | `Pending`{fsharp}, still holding `s = 1`{fsharp} |
| 3 | `a`{fsharp} settles at `20`{fsharp} | Re-reads `2 + 20 = 22`{fsharp} | Mixes old `1 + 20 = 21`{fsharp} |

### Three read modes and failure propagation

- **`.Value`{fsharp} / `let!`{fsharp}:** tracked transparent read; returns `'T`{fsharp}, throws
  `NotReadyException`{fsharp} when `Pending`{fsharp}, or rethrows the captured exception when
  `Failed`{fsharp}.

- **`.TryValue`{fsharp} / `tryRead src`{fsharp}:** tracked non-throwing read returning
  `Reading<'T>`{fsharp} (`Ready value`{fsharp}, `Pending`{fsharp}, or `Failed exn`{fsharp}).
  Engine graph traversals and boundary checks use this non-throwing path.

- **`.Peek`{fsharp}:** untracked $O(1)$ read of the last settled (**retained**) value; never
  suspends or refreshes a stale node.

Failure (`Status.Error`{fsharp}) is a settled outcome, not `Pending`{fsharp}. Intermediate memos
rethrow the exact exception and preserve `ErrorOrigin`{fsharp} until an error boundary handles it.
Changing any tracked input re-runs the failed node and clears the error on success.

## Boundaries

A `Boundary<'T>`{fsharp} intercepts `Pending`{fsharp} and/or `Failed`{fsharp} states escaping its
body and returns an ordinary `'T`{fsharp} to downstream readers (see
[Async and boundaries](../guide/async-and-boundaries.md)):

```fsharp
let view (report: AsyncMemo<string>) =
    boundary {
        pending (ValueOption.defaultValue "Loading...")
        failed (fun ex _ -> $"Unavailable: {ex.Message}")
        let! text = report
        return text
    }
```

| Configuration | Body `Pending`{fsharp} | Body `Failed`{fsharp} |
| --- | --- | --- |
| `pending fallback`{fsharp} (`createSuspense`{fsharp}) | Returns `fallback last`{fsharp} (`IsWaiting = true`{fsharp}) | Propagates `Failed`{fsharp} |
| `failed recover`{fsharp} (`createErrorBoundary`{fsharp}) | Propagates `Pending`{fsharp} | Returns `recover ex last`{fsharp} (`Caught = ex`{fsharp}) |
| Both (`createBoundary`{fsharp}) | Returns `fallback last`{fsharp} | Returns `recover ex last`{fsharp} |

`IsWaiting`{fsharp}, `Caught`{fsharp}, and `CaughtFrom`{fsharp} are tracked reads.

A boundary owns the nodes created inside its body and disposes them before each re-run.
**Construct `AsyncMemo`{fsharp} and `AsyncSource`{fsharp} nodes outside the boundary** and read
them inside. Creating and reading an async node in the same boundary body restarts its flight on
every settle.

## Flight policies

An `AsyncMemo<'T>`{fsharp} (`asyncMemo { ... }`{fsharp}) tracks reactive reads synchronously
before its first suspending `await`{fsharp}. It returns a `Task<'T>`{fsharp} so multiple observers
can await it. The builder converts `ValueTask`{fsharp} binds at the boundary because a
`ValueTask`{fsharp} cannot be awaited across multiple observers.

Ranvier pools non-cancelled `CancellationTokenSource`{fsharp} instances via `TryReset()`{fsharp}.
It observes exceptions from superseded or disposed flights so they never raise
`TaskScheduler.UnobservedTaskException`{fsharp}.

When tracked inputs change while a flight is running, `FlightPolicy`{fsharp}
(`GraphOptions.FlightPolicy`{fsharp} or per-node `policy p`{fsharp}) governs the overlap:

| Policy | Cancels prior `CancellationToken`{fsharp} | Discards superseded result | Overlapping input change behaviour |
| --- | --- | --- | --- |
| `CancelPrevious`{fsharp} *(default)* | Yes | Yes | Starts a new flight immediately. |
| `KeepLatest`{fsharp} | No | Yes | Starts a new flight without cancelling the old token. |
| `Queue`{fsharp} | No | No | Starts flights immediately; publishes results in start order. |
| `FinishCurrent`{fsharp} | No | No | Waits for current flight, then runs one trailing flight on latest inputs before settling. |
| `Drop`{fsharp} | No | — | Ignores input changes while a flight is active; publishes current flight. |
| `DropWhilePending`{fsharp} | No | — | Like `Drop`{fsharp}, but retries once against current inputs if the active flight faults. |

### Thread affinity, dispatchers, and targets

On .NET, tasks complete on thread-pool threads while each `Graph`{fsharp} enforces single-writer
consistency via a lock-free inbox drained by `Graph.Pump ()`{fsharp}:

**Thread affinity.** Choose the entry rules with `GraphOptions.ThreadAffinity`{fsharp}.

- `Guarded`{fsharp} (the default) restricts direct writes, stale reads, batches, and disposal to
  the constructing thread.

- `Serialised`{fsharp} enforces mutual exclusion on a host `SynchronizationContext`{fsharp} across
  pool threads, as in [Blazor Server](../guide/blazor-server.md).

- `Unchecked`{fsharp} omits runtime thread checks.

**Dispatch.** By default, `GraphOptions.Dispatcher`{fsharp} posts `Pump`{fsharp} to the
`SynchronizationContext.Current`{fsharp} captured at construction (WPF, WinForms, Avalonia, MAUI,
Blazor Server). Without a context, console and [test](../guide/testing.md) hosts use
`ManualDispatcher`{fsharp}.

Cross-thread callers can coalesce state updates with `Signal.post`{fsharp} or `bridge`{fsharp}
($O(1)$, `0 B` coalesced). For FIFO delivery, use `dispatch graph { ... }`{fsharp}.

**Fable.** Under [Fable](../guide/fable.md), a graph runs in one JavaScript context without thread
locks or dispatcher hops.

Both targets default to `JsIdentityPolicy`{fsharp}, which follows JS `===`: primitives, strings,
and structs compare by value (IEEE equality for `float`{fsharp}), and reference types compare by
identity. .NET callers can opt into `StructuralPolicy`{fsharp}. See
[Equality and timing](../guide/equality-and-timing.md).

## Dynamic topology

Every dynamic computation rebuilds its source list during execution, deduplicating repeated reads
of the same source.[^dynamic-sources] When a conditional branch (`if`{fsharp}, `match!`{fsharp},
`for`{fsharp}) stops reading a source, its observer edge is unlinked at run end so writes to
inactive branches wake nothing.[^sources-end-run]

- **Static topology (`let! a = x and! b = y`{fsharp}):** fixed edges wired once at construction
  (`0 B` struct `MergedPair`{fsharp}), skipping per-run edge diffing and inferring `Graph`{fsharp}
  directly from bound sources without `graph.Activate ()`{fsharp}. See
  [The graph](../guide/graph.md).

- **Dynamic topology (sequential `let!`{fsharp}, `match!`{fsharp}, `for`{fsharp}):** prunes
  inactive branches at run end and supports data-dependent key selection (such as
  `MemoTable`{fsharp} cell dependencies).

- **Deterministic ownership:** all edges are strong references; lifetimes end deterministically
  when an enclosing `Owner`{fsharp} (`root`{fsharp}, `owner`{fsharp}, `effect`{fsharp},
  `memo { owning; ... }`{fsharp}, `boundary`{fsharp}, or projection row) re-runs or is disposed in
  LIFO order ([Contracts](contracts.md#ownership), [Lifetimes](../guide/lifetimes.md)).

[^mark-queue-once]: [`mark_keeps_queue_once`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Marking.html#mark_keeps_queue_once).
[^flush-order]: [`pass_runs_before_effect`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Collections.html#pass_runs_before_effect), [`flush_returns_clean`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Scheduler.html#flush_returns_clean).
[^resolve-clean]: [`resolve_clean_unmoved`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Check.html#resolve_clean_unmoved), [`cutoff`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Runs.html#cutoff).
[^dynamic-sources]: [`run_end_edges_are_latest_reads`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Runs.html#run_end_edges_are_latest_reads), [`sources_no_duplicate_edge`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.SourceList.html#sources_no_duplicate_edge).
[^sources-end-run]: [`sources_end_run_spec`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.SourceList.html#sources_end_run_spec).
