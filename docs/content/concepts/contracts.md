---
title: Contracts
order: 3
---

These contracts define thread access, host serialisation, `DispatchAsync`{fsharp} completion,
hierarchical node ownership, error containment, and equality cutoffs. Each invariant links to its
machine-checked theorem in the
[Rocq & Iris proof explorer](https://ranvier-org.github.io/Ranvier.NET/proofs/)
([`proofs/README.md`](https://github.com/ranvier-org/Ranvier.NET/blob/master/proofs/README.md)).

## Threading

See [The graph](../guide/graph.md) for graph creation, activation, and source graph inference.

A `.NET` graph belongs to the thread that constructed it (the **owning thread**), unless
configured with `ThreadAffinity.Serialised`{fsharp} or `Unchecked`{fsharp}.

Under [Fable](../guide/fable.md), one graph runs in one JavaScript context: affinity checks are
omitted, `Dispatch`{fsharp} runs inline, `IsOnGraphThread`{fsharp} is `true`{fsharp}, and
`Pump ()`{fsharp} returns `0`{fsharp}.

| Operation | Thread | Off-thread under `Guarded`{fsharp} | Under `Serialised`{fsharp} |
| --- | --- | --- | --- |
| `signal.Value <- v`{fsharp}, `Signal.update`{fsharp} | Owning | Raises `InvalidOperationException`{fsharp} before equality check (even for equal writes). | Runs on construction `SynchronizationContext`{fsharp} when unheld; raises otherwise. |
| `signal.Post v`{fsharp} (`Signal.post`{fsharp}), `port.Post v`{fsharp} (`SignalPort.post`{fsharp}) | Any | Coalesces latest value into a single-slot inbox entry ($O(1)$, `0 B` steady-state); silent no-op if disposed. Inline on owning thread. | Inline on the thread currently inside the graph; coalesced in inbox otherwise. |
| `graph.Dispatch work`{fsharp}, `Journal.produce`{fsharp} | Any | Queues FIFO in lock-free inbox; inline on owning thread. | Inline on the thread inside the graph; queued to context otherwise. |
| `graph.DispatchAsync work`{fsharp} (`dispatch g`{fsharp}) | Any | Queues FIFO and returns `Task<'T>`{fsharp}; inline and already settled on owning thread. | As `Dispatch`{fsharp}. |
| `AsyncSource.Settle`{fsharp} / `Fail`{fsharp}, flight & stream items | Any | Queued FIFO in inbox; inline on owning thread. | As `Dispatch`{fsharp}. |
| `graph.Pump ()`{fsharp}, stale reads, node creation, `batched`{fsharp}, `flush`{fsharp}, `untracked`{fsharp}, `root`{fsharp}, `cleanup`{fsharp}, `Dispose`{fsharp}, `Journal.*`{fsharp} | Owning | Raises `InvalidOperationException`{fsharp}. Clean `.Value`{fsharp} / `.Peek`{fsharp} reads are unchecked. | As a write. |

### Scheduling and internal locks

- **Guard check:** `Guarded`{fsharp} compares `Thread.CurrentThread`{fsharp} against the
  constructing thread,[^guarded-enter] catching multi-thread `SynchronizationContext`{fsharp}
  reuse ([aspnetcore#69323](https://github.com/dotnet/aspnetcore/issues/69323)).

- **Flush priority:** projection passes and lookup refreshes run *before* queued
  effects,[^flush-priority] and each effect queues at most once per flush.[^flush-clean]

- Writes inside an effect join the running flush until convergence.[^flush-body]

- Writes inside a memo flush owed effects once the outermost read finishes.[^flush-memo]

- **Drain coalescing:** under `Guarded`{fsharp}, off-thread inbox bursts post at most one pending
  `IGraphDispatcher.Post`{fsharp} callback.[^coalesced-drain] See
  [Streams and threading](../guide/streams-and-threading.md).

- **Lock-free user code:** memo/effect/boundary bodies, cleanups, comparers, dispatched work, and
  `IGraphDispatcher.Post`{fsharp} execute outside internal locks (only an off-thread stream memo
  `fold`{fsharp} runs under that stream's state lock).

## Serialised hosts

Construct graphs for thread-hopping serialised contexts (such as
[Blazor Server](../guide/blazor-server.md) circuits) with
`GraphOptions.Default.WithThreadAffinity Serialised`{fsharp} while on that
`SynchronizationContext`{fsharp}:

- Each entry checks `SynchronizationContext.Current`{fsharp} against the construction context.

- Entry is exclusive. A second thread trying to enter raises `InvalidOperationException`{fsharp}
  before it can mutate state.[^serialised-acquire]

- The holder can enter again on the same thread
  (`IsOnGraphThread = true`{fsharp}).[^serialised-reentrant]

- Callers outside the held graph queue work in the inbox.[^post-queued]

- If a posted drain arrives while another thread holds the graph, the items stay queued. The
  holder re-posts the drain on exit.[^serialised-release]

## Awaiting dispatched work

`graph.DispatchAsync(work, ?cancellationToken)`{fsharp} (or
`dispatch graph { return ... }`{fsharp}) executes `work`{fsharp} inside the graph's consistency
domain and returns `Task<'T>`{fsharp}:

| Condition | `Task<'T>`{fsharp} outcome |
| --- | --- |
| `work`{fsharp} returns | Completes with the returned value after flushing woken effects (unless inside an outer `batched`{fsharp} block). |
| `work`{fsharp} throws | Faults the task with that exact exception; `graph.Root.Errors`{fsharp} is untouched and remaining inbox items still run. |
| Called on owning / active graph thread | Runs inline before returning; returned task is already completed or faulted. |
| Called off-thread | Queues FIFO behind earlier inbox items; continuations resume asynchronously on the thread pool outside the graph. |
| Graph disposed before or while waiting | Faults with `ObjectDisposedException`{fsharp}; `work`{fsharp} does not run.[^dispatch-close] |
| `cancellationToken`{fsharp} cancelled before `work`{fsharp} starts | Transitions to `Canceled`{fsharp} immediately and skips `work`{fsharp}; cancellation after `work`{fsharp} starts completes with `work`{fsharp}'s outcome.[^dispatch-claim] |

Never block synchronously (`.Result`{fsharp} / `.Wait()`{fsharp}) on `DispatchAsync`{fsharp} from
the sole inbox-draining thread.

## Ownership

Every node except `Signal<'T>`{fsharp}, `ReadOnlySignal<'T>`{fsharp}, `SignalPort<'T>`{fsharp},
and `AsyncSource<'T>`{fsharp} attaches at construction to `Graph.CurrentOwner`{fsharp} (see
[Lifetimes](../guide/lifetimes.md)):

| Constructed inside | Owner | Disposed when |
| --- | --- | --- |
| Top-level graph context | `graph.Root`{fsharp} | `graph.Dispose ()`{fsharp} |
| `root { ... }`{fsharp} (`createRoot`{fsharp}) / `owner { ... }`{fsharp} (`runWithOwner`{fsharp}) | That `Owner`{fsharp} scope | `owner.Dispose ()`{fsharp} or parent teardown |
| `effect`{fsharp}, `boundary`{fsharp}, `memo { owning; ... }`{fsharp} (`createMemoWith`{fsharp}) | Current computation run (or settled Phase-1 key) | Before next run/key change, or on node `Dispose`{fsharp} |
| `asyncMemo { owning; ... }`{fsharp} before first suspending `await`{fsharp} | Current flight | Before next flight starts, or on `AsyncMemo.Dispose`{fsharp} |
| Projection factory / pass (`source`{fsharp}, `keyOf`{fsharp}) | Per-key scope / pass scope | When key leaves projection[^unlink-active] or pass ends |
| Pure `memo`{fsharp}, pure `asyncMemo`{fsharp}, `MemoTable`{fsharp} body, row reader, or `Lookup`{fsharp} callback | **Forbidden** (`ScopeMode.Pure`{fsharp}) | Fails run with `InvalidOperationException`{fsharp}, even if caught or inside `untracked`{fsharp}.[^memo-pure] Calling `MemoTable.Get`{fsharp} from a pure caller is permitted because lazy slots attach to the table's own internal scope.[^memotable-pure-caller] |
| Cleanup (`cleanup { ... }`{fsharp} / `onCleanup`{fsharp}) | Enclosing discharging scope | Before next run, or immediately when scope is already disposing.[^late-cleanup] |

### Handles and teardown

- `Signal<'T>`{fsharp}, `AsyncSource<'T>`{fsharp}, `SignalPort<'T>`{fsharp}, and
  `ReadOnlySignal<'T>`{fsharp} hold no `Owner`{fsharp}.

- Use `Signal.readOnly`{fsharp} to restrict write and post access across an API boundary. The
  wrapper adds indirection and gives no runtime speedup over `Signal<'T>`{fsharp}. It provides a
  `0 B`-node alternative to an identity `Memo<'T>`{fsharp}.

- **Collection & journal handles:** `NewKeyReader`{fsharp}, `NewValueReader`{fsharp},
  `AsObservableCollection ()`{fsharp}, and `Journal.key*`{fsharp} attach to `CurrentOwner`{fsharp}
  and detach automatically on owner teardown.

- **LIFO deterministic teardown:** cleanups and child scopes tear down together in reverse
  acquisition order, untracked, idempotently, and at most once.[^lifo-teardown]

### After disposal

- A disposed `Memo<'T>`{fsharp} retains its last value without refreshing.[^disposed-memo]

- A disposed `MemoTable`{fsharp} passively frees all cached payloads.[^disposed-memotable]

- A disposed `Effect`{fsharp} never runs again.[^disposed-effect]

- A pending `AsyncMemo`{fsharp} or `StreamMemo`{fsharp} cancels its token and faults readers with
  `ObjectDisposedException`{fsharp}.

## Error recovery

A failed node keeps its dependencies and enters `Status.Error`{fsharp}. An upstream change re-runs
the computation and clears the error on success. An `AsyncSource`{fsharp} recovers at its next
`Settle`{fsharp}.

On a failed node, `.Value`{fsharp} rethrows with the original stack trace, `TryValue`{fsharp}
returns `Failed ex`{fsharp}, and `Peek`{fsharp} returns the last pre-failure value.

The untracked `ErrorOrigin`{fsharp} names the originating node. An error boundary exposes the
handled failure through its tracked `Caught`{fsharp} and `CaughtFrom`{fsharp} reads. See
[Tracing and journal](../guide/tracing-and-journal.md) and
[Troubleshooting](../guide/troubleshooting.md).

| Exception thrown by | Containment contract |
| --- | --- |
| `Memo`{fsharp}, `MemoTable`{fsharp} slot, `Boundary`{fsharp} handler | Node enters `Status.Error`{fsharp};[^memo-failure] intermediate memos propagate the same exception and `ErrorOrigin`{fsharp}. |
| `AsyncMemo`{fsharp} / `StreamMemo`{fsharp} | Active flight/stream faults node and cancels stream (superseded outcomes under `CancelPrevious`{fsharp}/`KeepLatest`{fsharp}, owed-trailing faults under `FinishCurrent`{fsharp}, and post-drop faults under `DropWhilePending`{fsharp} are observed and discarded; `UnobservedTaskException`{fsharp} never fires). |
| `Effect`{fsharp} body | Stored on `effect.Status`{fsharp} and `effect.Error`{fsharp}; remaining queued effects in the flush still run.[^effect-failure] |
| Cleanup callback | Stored in `owner.Errors`{fsharp} (`root`{fsharp}) or `graph.Root.Errors`{fsharp}; remaining cleanups and disposals still run.[^cleanup-failure] |
| Queued `Dispatch`{fsharp} inbox item | Stored in `graph.Root.Errors`{fsharp}; remaining inbox items still drain.[^inbox-fault] |
| `Signal`{fsharp} comparer | Rethrown to writer; stored value stays unchanged and observers stay asleep. |
| Derived node comparer (`Memo`{fsharp}, `Boundary`{fsharp}, row, `Lookup`{fsharp}, `EffectOn`{fsharp}) | Node enters `Status.Error`{fsharp}, keeps previous value, and wakes readers.[^comparer-failure] |

## Equality

Equality cutoffs determine whether writes and recomputations propagate (see
[Equality and timing](../guide/equality-and-timing.md)):

- A `Signal<'T>`{fsharp} checks equality before marking observers. Equal writes mark no observers.

- Every `AsyncSource.Settle`{fsharp} call notifies waiting readers, even for repeated values.

- `Memo<'T>`{fsharp}, `Boundary<'T>`{fsharp}, Phase-1 `withComparer`{fsharp}, and
  `MemoTable<'K, 'V>`{fsharp} check the key or output after evaluating it. Equal results clear
  downstream `Check`{fsharp} marks without running observer bodies.[^cutoff]

- Stamped `MemoTable`{fsharp} slots (`stamp stampOf`{fsharp}) retain `'Stamp`{fsharp} across LRU
  payload eviction, so eviction preserves the cutoff.[^evicted-cutoff]

### Choosing a comparer

`GraphOptions.Equality`{fsharp} sets the graph-wide policy.

- The default on .NET and Fable, `JsIdentityPolicy`{fsharp}, compares primitives, strings, and
  .NET structs by value. It compares reference types by identity (`===`). IEEE equality for
  `float`{fsharp} means that repeated `nan`{fsharp} writes propagate.

- On .NET, `StructuralPolicy`{fsharp} uses `EqualityComparer<'T>.Default`{fsharp}.

- To override the policy on one node, use `comparer cmp`{fsharp} for signals and outputs or
  `withComparer cmp`{fsharp} for Phase-1 inputs. See
  [Memos and computation expressions](../guide/memos-and-ce.md).

[^guarded-enter]: [`guarded_enter_iff_owner`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Concurrency.html#guarded_enter_iff_owner), [`guarded_enter_spec`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.Concurrency.html#guarded_enter_spec).
[^flush-priority]: [`pass_runs_before_effect`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Collections.html#pass_runs_before_effect), [`run_passes_returns_clean`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Collections.html#run_passes_returns_clean), [`core_queue_drain_refines_priority`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Collections.html#core_queue_drain_refines_priority).
[^flush-clean]: [`flush_returns_clean`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Scheduler.html#flush_returns_clean), [`queued_at_most_once_new_graph`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Scheduler.html#queued_at_most_once_new_graph), [`heap_flush_returns_clean`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.Scheduler.html#heap_flush_returns_clean).
[^flush-body]: [`flush_survives_body`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Scheduler.html#flush_survives_body), [`flush_reruns_dirty`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Scheduler.html#flush_reruns_dirty).
[^flush-memo]: [`flush_survives_memo_run`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Scheduler.html#flush_survives_memo_run), [`owed_settled`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Scheduler.html#owed_settled).
[^coalesced-drain]: [`coalesced_drain_post_no_lost_drain`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Concurrency.html#coalesced_drain_post_no_lost_drain).
[^serialised-acquire]: [`serialised_acquire_mutual_exclusion`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Concurrency.html#serialised_acquire_mutual_exclusion), [`serialised_acquire_spec`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.Concurrency.html#serialised_acquire_spec).
[^serialised-reentrant]: [`serialised_reentrant_preserves_holder`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Concurrency.html#serialised_reentrant_preserves_holder).
[^post-queued]: [`post_queued_spec`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.Concurrency.html#post_queued_spec).
[^serialised-release]: [`serialised_release_reposts_nonempty_inbox`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Concurrency.html#serialised_release_reposts_nonempty_inbox), [`serialised_release_spec`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.Concurrency.html#serialised_release_spec).
[^dispatch-close]: [`pending_dispatch_claim_exclusive`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Concurrency.html#pending_dispatch_claim_exclusive), [`pending_dispatch_close_spec`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.Concurrency.html#pending_dispatch_close_spec).
[^dispatch-claim]: [`pending_dispatch_claim_spec`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.Concurrency.html#pending_dispatch_claim_spec).
[^unlink-active]: [`unlink_active_removes_child`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Collections.html#unlink_active_removes_child), [`owner_links_active_mid_unlink_spec`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.Collections.html#owner_links_active_mid_unlink_spec).
[^memo-pure]: [`memo_scope_violation_returns`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#memo_scope_violation_returns).
[^memotable-pure-caller]: [`memotable_create_slot_pure_caller_ok`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.MemoTable.html#memotable_create_slot_pure_caller_ok).
[^late-cleanup]: [`late_registration_immediate`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#late_registration_immediate), [`late_attach_disposed`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#late_attach_disposed).
[^lifo-teardown]: [`dispose_reverse_order`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#dispose_reverse_order), [`teardown_runs_in_reverse`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#teardown_runs_in_reverse), [`owners_in_order`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#owners_in_order), [`cleanup_once_new_graph`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#cleanup_once_new_graph), [`heap_ownership_guarantees`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.Ownership.html#heap_ownership_guarantees), [`disposed_no_edges_new_graph`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#disposed_no_edges_new_graph), [`retire_unlinked_child_idempotent`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Collections.html#retire_unlinked_child_idempotent).
[^disposed-memo]: [`disposed_memo_answers`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#disposed_memo_answers), [`disposed_memo_no_refresh`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Check.html#disposed_memo_no_refresh).
[^disposed-memotable]: [`memotable_dispose_passive_teardown`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.MemoTable.html#memotable_dispose_passive_teardown).
[^disposed-effect]: [`disposed_effect_never_runs`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#disposed_effect_never_runs), [`queued_effect_disposed_skipped`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#queued_effect_disposed_skipped).
[^memo-failure]: [`memo_failure_contained`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#memo_failure_contained).
[^effect-failure]: [`body_failure_contained`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Scheduler.html#body_failure_contained), [`drain_continues`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Scheduler.html#drain_continues), [`drain_no_escape`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Scheduler.html#drain_no_escape).
[^cleanup-failure]: [`cleanup_failure_contained`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#cleanup_failure_contained), [`teardown_continues`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#teardown_continues).
[^inbox-fault]: [`inbox_drain_fifo_fault_isolated`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Concurrency.html#inbox_drain_fifo_fault_isolated).
[^comparer-failure]: [`comparer_throw_contained`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#comparer_throw_contained), [`memo_comparer_replaces_failure`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#memo_comparer_replaces_failure).
[^cutoff]: [`cutoff`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Runs.html#cutoff), [`resolve_clean_unmoved`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Check.html#resolve_clean_unmoved).
[^evicted-cutoff]: [`recompute_evicted_cutoff_sound`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.MemoTable.html#recompute_evicted_cutoff_sound).
