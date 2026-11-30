---
title: Architecture
order: 2
---

Ranvier separates **invalidation** from **evaluation**, propagates asynchronous readiness and failures across ordinary F# calls without wrapper-type colouring, and compiles the same core to both .NET and JavaScript ([Fable](../guide/fable.md)).

## Push-mark, pull-verify

A graph transition runs in two synchronous phases:

1. **Push mark ($O(\text{reachable})$):** writing an unequal value to a `Signal<'T>`{fsharp} marks its direct observers **Dirty** and marks transitive downstream observers **Check**. Woken effects and collection passes enter the scheduler queue at most once.[^mark-queue-once] Equal signal writes stop immediately before marking any observer.
2. **Pull verify ($O(\text{stale upstream})$):** unobserved memos remain lazy. When a consumer reads a memo — or when the end-of-write flush drains collection passes and then effects[^flush-order] — a **Check** node verifies its recorded sources in read order. If every upstream dependency settles without moving, the node clears its mark without running its body.[^resolve-clean]

Two-phase [`Ranvier.CE`](../guide/memos-and-ce.md) computations (`let! a = x and! b = y`{fsharp}) add an input-key cutoff ahead of evaluation: Phase 1 tracks the static inputs and compares the key, while Phase 2 runs with dependency tracking closed.

Every computation node exposes non-tracking `Status`{fsharp} bitflags (test individual flags with `HasFlag`{fsharp}):

| Flag | Meaning |
| --- | --- |
| `Status.None`{fsharp} | Settled value held, no pending re-run. |
| `Status.Pending`{fsharp} | Waiting on an unsettled upstream async source, flight, or stream. |
| `Status.Error`{fsharp} | Last run faulted; `.Value`{fsharp} rethrows the stored exception. |
| `Status.Uninitialized`{fsharp} | Lazy node has not yet been evaluated. |
| `Status.Stale`{fsharp} | Marked **Dirty** or **Check** since its last verification. |

## Three-state channel

Ordinary helper functions should not have to return `Reading<'T>`{fsharp} just because a caller reads async data:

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

1. Reading `.Value`{fsharp} (or binding `let!`{fsharp}) on a `Pending`{fsharp} node **first links the dependency edge**, then throws `NotReadyException`{fsharp} carrying the pending source.
2. The enclosing computation catches `NotReadyException`{fsharp}, marks itself `Status.Pending`{fsharp}, publishes nothing, and awaits notification along the linked edge.
3. When the pending source settles, the edge wakes the computation and its body **re-runs from the top**.

Linking before throwing is essential: if the read threw first, the computation would never subscribe to the settling source. Catching `NotReadyException`{fsharp} in user `try ... with`{fsharp} inside a tracked body still leaves that run `Pending`{fsharp} (except inside `untracked { ... }`{fsharp}).

### Why throw and re-run from the top

Four alternatives to `NotReadyException`{fsharp} were benchmarked and rejected:

- **`Reading<'T>`{fsharp} on every read:** zero-allocation, but colours every intermediate helper; shipped as explicit `.TryValue`{fsharp} / `tryRead`{fsharp} instead.
- **F# resumable state machines:** fails to compile across non-`inline`{fsharp} helpers (`FS3501`), unsupported for custom builders on Fable, and breaks snapshot consistency on mid-body resume.
- **Per-node mailboxes:** ~4.9 µs/hop on .NET 10 (slower than a ~3 µs 10-frame throw) and cannot settle synchronously; queues belong only at the cross-thread graph inbox.
- **Default-value sentinels:** `Unchecked.defaultof<'T>`{fsharp} is a valid `'T`{fsharp} and triggers `NullReferenceException`{fsharp} on reference types.

Re-running from the top prevents torn reads when another input changes while an async dependency is in flight (`c = s + a`{fsharp}, where `a`{fsharp} derives from `s`{fsharp}):

| Step | Event | Re-run from top | Naive mid-body resume |
| --- | --- | --- | --- |
| 1 | `s = 1`{fsharp}; `c`{fsharp} reads `s = 1`{fsharp}, suspends on `a`{fsharp} | `Pending`{fsharp} | `Pending`{fsharp}, holding `s = 1`{fsharp} |
| 2 | `s <- 2`{fsharp}; `a`{fsharp} starts a new flight for `2`{fsharp} | `Pending`{fsharp} (nothing published) | `Pending`{fsharp}, still holding `s = 1`{fsharp} |
| 3 | `a`{fsharp} settles at `20`{fsharp} | Re-reads `2 + 20 = 22`{fsharp} | Mixes old `1 + 20 = 21`{fsharp} |

### Three read modes and failure propagation

- **`.Value`{fsharp} / `let!`{fsharp}:** tracked transparent read; returns `'T`{fsharp}, throws `NotReadyException`{fsharp} when `Pending`{fsharp}, or rethrows the captured exception when `Failed`{fsharp}.
- **`.TryValue`{fsharp} / `tryRead src`{fsharp}:** tracked non-throwing read returning `Reading<'T>`{fsharp} (`Ready value`{fsharp}, `Pending`{fsharp}, or `Failed exn`{fsharp}). Engine graph traversals and boundary checks use this non-throwing path.
- **`.Peek`{fsharp}:** untracked $O(1)$ read of the last settled (**retained**) value; never suspends or refreshes a stale node.

Failure (`Status.Error`{fsharp}) is a settled outcome, not `Pending`{fsharp}. Intermediate memos rethrow the exact exception and preserve `ErrorOrigin`{fsharp} until an error boundary handles it. Changing any tracked input re-runs the failed node and clears the error on success.

## Boundaries

A `Boundary<'T>`{fsharp} intercepts `Pending`{fsharp} and/or `Failed`{fsharp} states escaping its body and returns an ordinary `'T`{fsharp} to downstream readers (see [Async and boundaries](../guide/async-and-boundaries.md)):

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

`IsWaiting`{fsharp}, `Caught`{fsharp}, and `CaughtFrom`{fsharp} are tracked reads. Because a boundary owns nodes created inside its body and disposes them before each re-run, **construct `AsyncMemo`{fsharp} and `AsyncSource`{fsharp} nodes outside the boundary** and read them inside; creating and reading an async node inside the same boundary body restarts its flight on every settle.

## Flight policies

An `AsyncMemo<'T>`{fsharp} (`asyncMemo { ... }`{fsharp}) tracks reactive reads synchronously before its first suspending `await`{fsharp} and returns a `Task<'T>`{fsharp} (`ValueTask`{fsharp} cannot be awaited across multiple observers; `asyncMemo`{fsharp} converts `ValueTask`{fsharp} binds at the boundary). Non-cancelled `CancellationTokenSource`{fsharp} instances are pooled via `TryReset()`{fsharp}, and exceptions from superseded or disposed flights are always observed so `TaskScheduler.UnobservedTaskException`{fsharp} never fires.

When tracked inputs change while a flight is running, `FlightPolicy`{fsharp} (`GraphOptions.FlightPolicy`{fsharp} or per-node `policy p`{fsharp}) governs the overlap:

| Policy | Cancels prior `CancellationToken`{fsharp} | Discards superseded result | Overlapping input change behaviour |
| --- | --- | --- | --- |
| `CancelPrevious`{fsharp} *(default)* | Yes | Yes | Starts a new flight immediately. |
| `KeepLatest`{fsharp} | No | Yes | Starts a new flight without cancelling the old token. |
| `Queue`{fsharp} | No | No | Starts flights immediately; publishes results in start order. |
| `FinishCurrent`{fsharp} | No | No | Waits for current flight, then runs one trailing flight on latest inputs before settling. |
| `Drop`{fsharp} | No | — | Ignores input changes while a flight is active; publishes current flight. |
| `DropWhilePending`{fsharp} | No | — | Like `Drop`{fsharp}, but retries once against current inputs if the active flight faults. |

### Thread affinity, dispatchers, and targets

On .NET, tasks complete on thread-pool threads while each `Graph`{fsharp} enforces single-writer consistency via a lock-free inbox drained by `Graph.Pump ()`{fsharp}:

- **Affinity (`GraphOptions.ThreadAffinity`{fsharp}):** `Guarded`{fsharp} (default) restricts direct writes, stale reads, batches, and disposal to the constructing thread; `Serialised`{fsharp} guards mutual exclusion on a host `SynchronizationContext`{fsharp} across pool threads (such as [Blazor Server](../guide/blazor-server.md)); `Unchecked`{fsharp} omits runtime thread checks.
- **Dispatcher (`GraphOptions.Dispatcher`{fsharp}):** defaults to posting `Pump`{fsharp} to `SynchronizationContext.Current`{fsharp} when present at construction (WPF, WinForms, Avalonia, MAUI, Blazor Server), or `ManualDispatcher`{fsharp} in console and [test](../guide/testing.md) hosts. Cross-thread callers push values via `Signal.post`{fsharp} / `bridge`{fsharp} ($O(1)$, `0 B` coalesced) or `dispatch graph { ... }`{fsharp} (FIFO).
- **.NET vs Fable:** under [Fable](../guide/fable.md), a graph executes in a single JavaScript context without thread locks or dispatcher hops. `JsIdentityPolicy`{fsharp} (default on both targets) matches JS `===` (primitives/strings/structs by value with IEEE `float`{fsharp}, reference types by identity); `.NET`-only callers can opt into `StructuralPolicy`{fsharp} (see [Equality and timing](../guide/equality-and-timing.md)).

## Dynamic topology

Every dynamic computation rebuilds its source list during execution, deduplicating repeated reads of the same source.[^dynamic-sources] When a conditional branch (`if`{fsharp}, `match!`{fsharp}, `for`{fsharp}) stops reading a source, its observer edge is unlinked at run end so writes to inactive branches wake nothing.[^sources-end-run]

- **Static topology (`let! a = x and! b = y`{fsharp}):** fixed edges wired once at construction (`0 B` struct `MergedPair`{fsharp}), skipping per-run edge diffing and inferring `Graph`{fsharp} directly from bound sources without `graph.Activate ()`{fsharp}.
- **Dynamic topology (sequential `let!`{fsharp}, `match!`{fsharp}, `for`{fsharp}):** prunes inactive branches at run end and supports data-dependent key selection (such as `MemoTable`{fsharp} cell dependencies).
- **Deterministic ownership:** all edges are strong references; lifetimes end deterministically when an enclosing `Owner`{fsharp} (`root`{fsharp}, `owner`{fsharp}, `effect`{fsharp}, `memo { owning; ... }`{fsharp}, `boundary`{fsharp}, or projection row) re-runs or is disposed in LIFO order ([Contracts](contracts.md#ownership), [Lifetimes](../guide/lifetimes.md)).

[^mark-queue-once]: [`mark_keeps_queue_once`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Marking.html#mark_keeps_queue_once).
[^flush-order]: [`pass_runs_before_effect`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#pass_runs_before_effect), [`flush_returns_clean`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#flush_returns_clean).
[^resolve-clean]: [`resolve_clean_unmoved`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Check.html#resolve_clean_unmoved), [`cutoff`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#cutoff).
[^dynamic-sources]: [`run_end_edges_are_latest_reads`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#run_end_edges_are_latest_reads), [`sources_no_duplicate_edge`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.SourceList.html#sources_no_duplicate_edge).
[^sources-end-run]: [`sources_end_run_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.SourceList.html#sources_end_run_spec).
