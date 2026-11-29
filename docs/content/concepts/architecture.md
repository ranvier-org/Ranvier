---
title: Architecture
order: 2
---

Ranvier separates **invalidation** from **evaluation**, propagates asynchronous readiness and failures across ordinary F# calls without wrapper-type colouring, and compiles the same core to both .NET and JavaScript ([Fable](../fable/index.md)).

## Push-mark, pull-verify

A graph transition runs in two synchronous phases:

1. **Push mark ($O(\text{reachable})$):** writing an unequal value to a `Signal<'T>` marks its direct observers **Dirty** and marks transitive downstream observers **Check**. Woken effects and collection passes enter the scheduler queue at most once ([`mark_keeps_queue_once`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Marking.html#mark_keeps_queue_once)). Equal signal writes stop immediately before marking any observer.
2. **Pull verify ($O(\text{stale upstream})$):** unobserved memos remain lazy. When a consumer reads a memo — or when the end-of-write flush drains collection passes and then effects ([`pass_runs_before_effect`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#pass_runs_before_effect), [`flush_returns_clean`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#flush_returns_clean)) — a **Check** node verifies its recorded sources in read order. If every upstream dependency settles without moving, the node clears its mark without running its body ([`resolve_clean_unmoved`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Check.html#resolve_clean_unmoved), [`cutoff`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#cutoff)).

Two-phase [`Ranvier.CE`](../guide/memos-and-ce.md) computations (`let! a = x and! b = y`) add an input-key cutoff ahead of evaluation: Phase 1 tracks the static inputs and compares the key, while Phase 2 runs with dependency tracking closed.

Every computation node exposes non-tracking `Status` bitflags (test individual flags with `HasFlag`):

| Flag | Meaning |
| --- | --- |
| `Status.None` | Settled value held, no pending re-run. |
| `Status.Pending` | Waiting on an unsettled upstream async source, flight, or stream. |
| `Status.Error` | Last run faulted; `.Value` rethrows the stored exception. |
| `Status.Uninitialized` | Lazy node has not yet been evaluated. |
| `Status.Stale` | Marked **Dirty** or **Check** since its last verification. |

## Three-state channel

Ordinary helper functions should not have to return `Reading<'T>` just because a caller reads async data:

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

1. Reading `.Value` (or binding `let!`) on a `Pending` node **first links the dependency edge**, then throws `NotReadyException` carrying the pending source.
2. The enclosing computation catches `NotReadyException`, marks itself `Status.Pending`, publishes nothing, and awaits notification along the linked edge.
3. When the pending source settles, the edge wakes the computation and its body **re-runs from the top**.

Linking before throwing is essential: if the read threw first, the computation would never subscribe to the settling source. Catching `NotReadyException` in user `try ... with` inside a tracked body still leaves that run `Pending` (except inside `untracked { ... }`).

### Why throw and re-run from the top

Four alternatives to `NotReadyException` were benchmarked and rejected:

- **`Reading<'T>` on every read:** zero-allocation, but colours every intermediate helper; shipped as explicit `.TryValue` / `tryRead` instead.
- **F# resumable state machines:** fails to compile across non-`inline` helpers (`FS3501`), unsupported for custom builders on Fable, and breaks snapshot consistency on mid-body resume.
- **Per-node mailboxes:** ~4.9 µs/hop on .NET 10 (slower than a ~3 µs 10-frame throw) and cannot settle synchronously; queues belong only at the cross-thread graph inbox.
- **Default-value sentinels:** `Unchecked.defaultof<'T>` is a valid `'T` and triggers `NullReferenceException` on reference types.

Re-running from the top prevents torn reads when another input changes while an async dependency is in flight (`c = s + a`, where `a` derives from `s`):

| Step | Event | Re-run from top | Naive mid-body resume |
| --- | --- | --- | --- |
| 1 | `s = 1`; `c` reads `s = 1`, suspends on `a` | `Pending` | `Pending`, holding `s = 1` |
| 2 | `s <- 2`; `a` starts a new flight for `2` | `Pending` (nothing published) | `Pending`, still holding `s = 1` |
| 3 | `a` settles at `20` | Re-reads `2 + 20 = 22` | Mixes old `1 + 20 = 21` |

### Three read modes and failure propagation

- **`.Value` / `let!`:** tracked transparent read; returns `'T`, throws `NotReadyException` when `Pending`, or rethrows the captured exception when `Failed`.
- **`.TryValue` / `tryRead src`:** tracked non-throwing read returning `Reading<'T>` (`Ready value`, `Pending`, or `Failed exn`). Engine graph traversals and boundary checks use this non-throwing path.
- **`.Peek`:** untracked $O(1)$ read of the last settled (**retained**) value; never suspends or refreshes a stale node.

Failure (`Status.Error`) is a settled outcome, not `Pending`. Intermediate memos rethrow the exact exception and preserve `ErrorOrigin` until an error boundary handles it. Changing any tracked input re-runs the failed node and clears the error on success.

## Boundaries

A `Boundary<'T>` intercepts `Pending` and/or `Failed` states escaping its body and returns an ordinary `'T` to downstream readers (see [Async and boundaries](../guide/async-and-boundaries.md)):

```fsharp
let view (report: AsyncMemo<string>) =
    boundary {
        pending (ValueOption.defaultValue "Loading...")
        failed (fun ex _ -> $"Unavailable: {ex.Message}")
        let! text = report
        return text
    }
```

| Configuration | Body `Pending` | Body `Failed` |
| --- | --- | --- |
| `pending fallback` (`createSuspense`) | Returns `fallback last` (`IsWaiting = true`) | Propagates `Failed` |
| `failed recover` (`createErrorBoundary`) | Propagates `Pending` | Returns `recover ex last` (`Caught = ex`) |
| Both (`createBoundary`) | Returns `fallback last` | Returns `recover ex last` |

`IsWaiting`, `Caught`, and `CaughtFrom` are tracked reads. Because a boundary owns nodes created inside its body and disposes them before each re-run, **construct `AsyncMemo` and `AsyncSource` nodes outside the boundary** and read them inside; creating and reading an async node inside the same boundary body restarts its flight on every settle.

## Flight policies

An `AsyncMemo<'T>` (`asyncMemo { ... }`) tracks reactive reads synchronously before its first suspending `await` and returns a `Task<'T>` (`ValueTask` cannot be awaited across multiple observers; `asyncMemo` converts `ValueTask` binds at the boundary). Non-cancelled `CancellationTokenSource` instances are pooled via `TryReset()`, and exceptions from superseded or disposed flights are always observed so `TaskScheduler.UnobservedTaskException` never fires.

When tracked inputs change while a flight is running, `FlightPolicy` (`GraphOptions.FlightPolicy` or per-node `policy p`) governs the overlap:

| Policy | Cancels prior `CancellationToken` | Discards superseded result | Overlapping input change behaviour |
| --- | --- | --- | --- |
| `CancelPrevious` *(default)* | Yes | Yes | Starts a new flight immediately. |
| `KeepLatest` | No | Yes | Starts a new flight without cancelling the old token. |
| `Queue` | No | No | Starts flights immediately; publishes results in start order. |
| `FinishCurrent` | No | No | Waits for current flight, then runs one trailing flight on latest inputs before settling. |
| `Drop` | No | — | Ignores input changes while a flight is active; publishes current flight. |
| `DropWhilePending` | No | — | Like `Drop`, but retries once against current inputs if the active flight faults. |

### Thread affinity, dispatchers, and targets

On .NET, tasks complete on thread-pool threads while each `Graph` enforces single-writer consistency via a lock-free inbox drained by `Graph.Pump ()`:

- **Affinity (`GraphOptions.ThreadAffinity`):** `Guarded` (default) restricts direct writes, stale reads, batches, and disposal to the constructing thread; `Serialised` guards mutual exclusion on a host `SynchronizationContext` across pool threads (such as [Blazor Server](../guide/blazor-server.md)); `Unchecked` omits runtime thread checks.
- **Dispatcher (`GraphOptions.Dispatcher`):** defaults to posting `Pump` to `SynchronizationContext.Current` when present at construction (WPF, WinForms, Avalonia, MAUI, Blazor Server), or `ManualDispatcher` in console and [test](../guide/testing.md) hosts. Cross-thread callers push values via `Signal.post` / `bridge` ($O(1)$, `0 B` coalesced) or `dispatch graph { ... }` (FIFO).
- **.NET vs Fable:** under [Fable](../fable/index.md), a graph executes in a single JavaScript context without thread locks or dispatcher hops. `JsIdentityPolicy` (default on both targets) matches JS `===` (primitives/strings/structs by value with IEEE `float`, reference types by identity); `.NET`-only callers can opt into `StructuralPolicy` (see [Equality and timing](../guide/equality-and-timing.md)).

## Dynamic topology

Every dynamic computation rebuilds its source list during execution, deduplicating repeated reads of the same source ([`run_end_edges_are_latest_reads`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#run_end_edges_are_latest_reads), [`sources_no_duplicate_edge`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.SourceList.html#sources_no_duplicate_edge)). When a conditional branch (`if`, `match!`, `for`) stops reading a source, its observer edge is unlinked at run end so writes to inactive branches wake nothing ([`sources_end_run_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.SourceList.html#sources_end_run_spec)).

- **Static topology (`let! a = x and! b = y`):** fixed edges wired once at construction (`0 B` struct `MergedPair`), skipping per-run edge diffing and inferring `Graph` directly from bound sources without `graph.Activate ()`.
- **Dynamic topology (sequential `let!`, `match!`, `for`):** prunes inactive branches at run end and supports data-dependent key selection (such as `MemoTable` cell dependencies).
- **Deterministic ownership:** all edges are strong references; lifetimes end deterministically when an enclosing `Owner` (`root`, `owner`, `effect`, `memo { owning; ... }`, `boundary`, or projection row) re-runs or is disposed in LIFO order ([Contracts](contracts.md#ownership), [Lifetimes](../guide/lifetimes.md)).
