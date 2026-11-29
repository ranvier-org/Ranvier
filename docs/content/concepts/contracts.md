---
title: Contracts
order: 3
---

These contracts define thread access, host serialisation, `DispatchAsync` completion, hierarchical node ownership, error containment, and equality cutoffs. Each invariant links to its machine-checked theorem in the [Rocq & Iris proof explorer](https://ranvier-org.github.io/Ranvier/proofs/) ([`proofs/README.md`](https://github.com/ranvier-org/Ranvier/blob/master/proofs/README.md)).

## Threading

A `.NET` graph belongs to the thread that constructed it (the **owning thread**), unless configured with `ThreadAffinity.Serialised` or `Unchecked`. Under [Fable](../fable/index.md), one graph runs in one JavaScript context: affinity checks are omitted, `Dispatch` runs inline, `IsOnGraphThread` is `true`, and `Pump ()` returns `0`.

| Operation | Thread | Off-thread under `Guarded` | Under `Serialised` |
| --- | --- | --- | --- |
| `signal.Value <- v`, `Signal.update` | Owning | Raises `InvalidOperationException` before equality check (even for equal writes). | Runs on construction `SynchronizationContext` when unheld; raises otherwise. |
| `signal.Post v` (`Signal.post`), `port.Post v` (`SignalPort.post`) | Any | Coalesces latest value into a single-slot inbox entry ($O(1)$, `0 B` steady-state); silent no-op if disposed. Inline on owning thread. | Inline on the thread currently inside the graph; coalesced in inbox otherwise. |
| `graph.Dispatch work`, `Journal.produce` | Any | Queues FIFO in lock-free inbox; inline on owning thread. | Inline on the thread inside the graph; queued to context otherwise. |
| `graph.DispatchAsync work` (`dispatch g`) | Any | Queues FIFO and returns `Task<'T>`; inline and already settled on owning thread. | As `Dispatch`. |
| `AsyncSource.Settle` / `Fail`, flight & stream items | Any | Queued FIFO in inbox; inline on owning thread. | As `Dispatch`. |
| `graph.Pump ()`, stale reads, node creation, `batched`, `flush`, `untracked`, `root`, `cleanup`, `Dispose`, `Journal.*` | Owning | Raises `InvalidOperationException`. Clean `.Value` / `.Peek` reads are unchecked. | As a write. |

### Scheduling and internal locks

- **Guard check:** `Guarded` compares `Thread.CurrentThread` against the constructing thread ([`guarded_enter_iff_owner`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Concurrency.html#guarded_enter_iff_owner), [`guarded_enter_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Concurrency.html#guarded_enter_spec)), catching multi-thread `SynchronizationContext` reuse ([aspnetcore#69323](https://github.com/dotnet/aspnetcore/issues/69323)).
- **Flush priority:** projection passes and lookup refreshes run *before* queued effects ([`pass_runs_before_effect`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#pass_runs_before_effect), [`run_passes_returns_clean`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#run_passes_returns_clean), [`core_queue_drain_refines_priority`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#core_queue_drain_refines_priority)), and each effect queues at most once per flush ([`flush_returns_clean`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#flush_returns_clean), [`queued_at_most_once_new_graph`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#queued_at_most_once_new_graph), [`heap_flush_returns_clean`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Scheduler.html#heap_flush_returns_clean)).
- **In-body writes:** writes inside an effect join the running flush until convergence ([`flush_survives_body`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#flush_survives_body), [`flush_reruns_dirty`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#flush_reruns_dirty)); writes inside a memo flush owed effects once the outermost read finishes ([`flush_survives_memo_run`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#flush_survives_memo_run), [`owed_settled`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#owed_settled)).
- **Drain coalescing:** under `Guarded`, off-thread inbox bursts post at most one pending `IGraphDispatcher.Post` callback ([`coalesced_drain_post_no_lost_drain`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Concurrency.html#coalesced_drain_post_no_lost_drain)). See [Streams and threading](../guide/streams-and-threading.md).
- **Lock-free user code:** memo/effect/boundary bodies, cleanups, comparers, dispatched work, and `IGraphDispatcher.Post` execute outside internal locks (only an off-thread stream memo `fold` runs under that stream's state lock).

## Serialised hosts

Construct graphs for thread-hopping serialised contexts (such as [Blazor Server](../guide/blazor-server.md) circuits) with `GraphOptions.Default.WithThreadAffinity Serialised` while on that `SynchronizationContext`:

- **Mutual exclusion & context check:** every entry checks `SynchronizationContext.Current` against the construction context and claims exclusive entry; concurrent entry from a second thread raises `InvalidOperationException` before mutating state ([`serialised_acquire_mutual_exclusion`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Concurrency.html#serialised_acquire_mutual_exclusion), [`serialised_acquire_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Concurrency.html#serialised_acquire_spec)). Same-thread nested entries succeed (`IsOnGraphThread = true`: [`serialised_reentrant_preserves_holder`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Concurrency.html#serialised_reentrant_preserves_holder)).
- **Queued delivery & re-post:** callers outside the held graph queue into the inbox ([`post_queued_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Concurrency.html#post_queued_spec)). A posted drain arriving while another thread holds the graph leaves items queued, and the holder re-posts a drain on exit ([`serialised_release_reposts_nonempty_inbox`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Concurrency.html#serialised_release_reposts_nonempty_inbox), [`serialised_release_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Concurrency.html#serialised_release_spec)).

## Awaiting dispatched work

`graph.DispatchAsync(work, ?cancellationToken)` (or `dispatch graph { return ... }`) executes `work` inside the graph's consistency domain and returns `Task<'T>`:

| Condition | `Task<'T>` outcome |
| --- | --- |
| `work` returns | Completes with the returned value after flushing woken effects (unless inside an outer `batched` block). |
| `work` throws | Faults the task with that exact exception; `graph.Root.Errors` is untouched and remaining inbox items still run. |
| Called on owning / active graph thread | Runs inline before returning; returned task is already completed or faulted. |
| Called off-thread | Queues FIFO behind earlier inbox items; continuations resume asynchronously on the thread pool outside the graph. |
| Graph disposed before or while waiting | Faults with `ObjectDisposedException`; `work` does not run ([`pending_dispatch_claim_exclusive`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Concurrency.html#pending_dispatch_claim_exclusive), [`pending_dispatch_close_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Concurrency.html#pending_dispatch_close_spec)). |
| `cancellationToken` cancelled before `work` starts | Transitions to `Canceled` immediately and skips `work`; cancellation after `work` starts completes with `work`'s outcome ([`pending_dispatch_claim_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Concurrency.html#pending_dispatch_claim_spec)). |

Never block synchronously (`.Result` / `.Wait()`) on `DispatchAsync` from the sole inbox-draining thread.

## Ownership

Every node except `Signal<'T>`, `ReadOnlySignal<'T>`, `SignalPort<'T>`, and `AsyncSource<'T>` attaches at construction to `Graph.CurrentOwner` (see [Lifetimes](../guide/lifetimes.md)):

| Constructed inside | Owner | Disposed when |
| --- | --- | --- |
| Top-level graph context | `graph.Root` | `graph.Dispose ()` |
| `root { ... }` (`createRoot`) / `owner { ... }` (`runWithOwner`) | That `Owner` scope | `owner.Dispose ()` or parent teardown |
| `effect`, `boundary`, `memo { owning; ... }` (`createMemoWith`) | Current computation run (or settled Phase-1 key) | Before next run/key change, or on node `Dispose` |
| `asyncMemo { owning; ... }` before first suspending `await` | Current flight | Before next flight starts, or on `AsyncMemo.Dispose` |
| Projection factory / pass (`source`, `keyOf`) | Per-key scope / pass scope | When key leaves projection ([`unlink_active_removes_child`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#unlink_active_removes_child), [`owner_links_active_mid_unlink_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Collections.html#owner_links_active_mid_unlink_spec)) or pass ends |
| Pure `memo`, pure `asyncMemo`, `MemoTable` body, row reader, or `Lookup` callback | **Forbidden** (`ScopeMode.Pure`) | Fails run with `InvalidOperationException`, even if caught or inside `untracked` ([`memo_scope_violation_returns`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#memo_scope_violation_returns)). Calling `MemoTable.Get` from a pure caller is permitted because lazy slots attach to the table's own internal scope ([`memotable_create_slot_pure_caller_ok`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#memotable_create_slot_pure_caller_ok)). |
| Cleanup (`cleanup { ... }` / `onCleanup`) | Enclosing discharging scope | Before next run, or immediately when scope is already disposing ([`late_registration_immediate`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#late_registration_immediate), [`late_attach_disposed`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#late_attach_disposed)) |

- **Unowned handles:** `Signal<'T>`, `AsyncSource<'T>`, `SignalPort<'T>`, and `ReadOnlySignal<'T>` (`Signal.readOnly`) hold no `Owner`. Note that `ReadOnlySignal<'T>` adds wrapper indirection with **no runtime speedup** over `Signal<'T>` — it exists solely to restrict write/post access across API boundaries as a `0 B`-node alternative to an identity `Memo<'T>`.
- **Collection & journal handles:** `NewKeyReader`, `NewValueReader`, `AsObservableCollection ()`, and `Journal.key*` attach to `CurrentOwner` and detach automatically on owner teardown.
- **LIFO deterministic teardown:** cleanups and child scopes tear down together in reverse acquisition order, untracked, idempotently, and at most once ([`dispose_reverse_order`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#dispose_reverse_order), [`teardown_runs_in_reverse`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#teardown_runs_in_reverse), [`owners_in_order`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#owners_in_order), [`cleanup_once_new_graph`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#cleanup_once_new_graph), [`heap_ownership_guarantees`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Ownership.html#heap_ownership_guarantees), [`disposed_no_edges_new_graph`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#disposed_no_edges_new_graph), [`retire_unlinked_child_idempotent`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#retire_unlinked_child_idempotent)).
- **Post-disposal answers:** a disposed `Memo<'T>` retains its last value without refreshing ([`disposed_memo_answers`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#disposed_memo_answers), [`disposed_memo_no_refresh`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Check.html#disposed_memo_no_refresh)); a disposed `MemoTable` frees all cached payloads passively ([`memotable_dispose_passive_teardown`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#memotable_dispose_passive_teardown)); a disposed `Effect` never runs again ([`disposed_effect_never_runs`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#disposed_effect_never_runs), [`queued_effect_disposed_skipped`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#queued_effect_disposed_skipped)); a pending `AsyncMemo` or `StreamMemo` cancels its token and faults readers with `ObjectDisposedException`.

## Error recovery

Failures persist per node (`Status.Error`) with dependencies intact so a subsequent upstream change re-runs the computation and clears the error (`AsyncSource` recovers at its next `Settle`). On a failed node, `.Value` rethrows with original stack trace, `TryValue` returns `Failed ex`, `Peek` returns the last pre-failure value, `ErrorOrigin` (untracked) names the originating node, and an error boundary's `Caught` / `CaughtFrom` (tracked) expose the handled failure (see [Tracing and journal](../guide/tracing-and-journal.md) and [Troubleshooting](../guide/troubleshooting.md)).

| Exception thrown by | Containment contract |
| --- | --- |
| `Memo`, `MemoTable` slot, `Boundary` handler | Node enters `Status.Error` ([`memo_failure_contained`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#memo_failure_contained)); intermediate memos propagate the same exception and `ErrorOrigin`. |
| `AsyncMemo` / `StreamMemo` | Active flight/stream faults node and cancels stream (superseded outcomes under `CancelPrevious`/`KeepLatest`, owed-trailing faults under `FinishCurrent`, and post-drop faults under `DropWhilePending` are observed and discarded; `UnobservedTaskException` never fires). |
| `Effect` body | Stored on `effect.Status` and `effect.Error`; remaining queued effects in the flush still run ([`body_failure_contained`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#body_failure_contained), [`drain_continues`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#drain_continues), [`drain_no_escape`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Scheduler.html#drain_no_escape)). |
| Cleanup callback | Stored in `owner.Errors` (`root`) or `graph.Root.Errors`; remaining cleanups and disposals still run ([`cleanup_failure_contained`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#cleanup_failure_contained), [`teardown_continues`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#teardown_continues)). |
| Queued `Dispatch` inbox item | Stored in `graph.Root.Errors`; remaining inbox items still drain ([`inbox_drain_fifo_fault_isolated`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Concurrency.html#inbox_drain_fifo_fault_isolated)). |
| `Signal` comparer | Rethrown to writer; stored value stays unchanged and observers stay asleep. |
| Derived node comparer (`Memo`, `Boundary`, row, `Lookup`, `EffectOn`) | Node enters `Status.Error`, keeps previous value, and wakes readers ([`comparer_throw_contained`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#comparer_throw_contained), [`memo_comparer_replaces_failure`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#memo_comparer_replaces_failure)). |

## Equality

Equality cutoffs determine whether writes and recomputations propagate (see [Equality and timing](../guide/equality-and-timing.md)):

- **Source write cutoff (`Signal<'T>`):** checked *before* marking; equal writes mark `0` observers. `AsyncSource.Settle` intentionally applies no cutoff so repeated settles always notify waiting readers.
- **Derived key & output cutoff (`Memo<'T>`, `Boundary<'T>`, Phase-1 `withComparer`, `MemoTable<'K, 'V>`):** checked *after* evaluation; equal outputs resolve downstream `Check` marks without running observer bodies ([`cutoff`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#cutoff), [`resolve_clean_unmoved`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Check.html#resolve_clean_unmoved)). Stamped `MemoTable` slots (`stamp stampOf`) retain `'Stamp` across LRU payload eviction for eviction-invariant cutoff ([`recompute_evicted_cutoff_sound`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#recompute_evicted_cutoff_sound)).
- **Policies (`GraphOptions.Equality`):** `JsIdentityPolicy` (default on .NET and Fable) compares primitives, strings, and `.NET` structs by value (`float` uses IEEE equality so `nan` writes are not cut off) and reference types by reference identity (`===`). `StructuralPolicy` uses `EqualityComparer<'T>.Default` on .NET. Per-node overrides use `comparer cmp` (signals and outputs) or `withComparer cmp` (Phase-1 inputs; see [Memos and computation expressions](../guide/memos-and-ce.md)).
