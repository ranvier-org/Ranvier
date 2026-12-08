---
title: Troubleshooting
order: 9
---

Search for an exception message, analyzer diagnostic, or runtime symptom below. Each entry gives
the **Cause**, the **Fix**, and the full guide reference. See
[Contracts](../concepts/contracts.md) for threading, error recovery, and ownership guarantees.

## Exceptions and analyzer diagnostics

### No ambient graph on this thread. Activate one with `use _ = graph.Activate ()`, or construct nodes against an explicit graph.

- **Cause:** Calling an ambient-graph helper (`signal`{fsharp}, `createSignal`{fsharp},
  `createMemo`{fsharp}, `createAsyncSource`{fsharp}, `memoTable`{fsharp} without
  `graph g`{fsharp}) or triggering the first lazy evaluation of an unbound node on a thread with
  no active ambient `Graph`{fsharp}.

- **Fix:** activate the graph during setup with `graph { ... }`{fsharp} on a `Graph`{fsharp}
  instance under `open Ranvier.CE`{fsharp}, or use `use _ = graph.Activate ()`{fsharp}.

- **Memo tables:** pass `graph g`{fsharp} in the `memoTable`{fsharp} header to supply the graph
  explicitly.

- **Source-bound expressions:** bind inputs in Phase 1 with `let! x = src`{fsharp}. The
  `memo`{fsharp}, `effect`{fsharp}, `boundary`{fsharp}, `asyncMemo`{fsharp}, `stream`{fsharp}, and
  `bridge`{fsharp} expressions infer the graph from those sources without `Activate ()`{fsharp}.

- **See:** [The graph](graph.md), [Lifetimes](lifetimes.md), and
  [Memos and computation expressions](memos-and-ce.md).

### Cannot combine nodes belonging to different graphs / The Memo returned by bind belongs to a different Graph

- **Cause:** an operation combines inputs from separate graphs, or a bind callback returns a memo
  owned by another graph.

- **Fix:** create the inputs and the returned memo on the same graph. If the graphs need separate
  lifetimes, bridge the settled value into a signal on the destination graph and use that signal
  there.

- **See:** [The graph](graph.md#requirements-and-invariants) and
  [Effects, bindings and bridges](effects-and-bindings.md#cross-graph-bridges).

### &lt;operation&gt; ran on thread N, but this graph is owned by thread M. Marshal through Graph.Dispatch, or set GraphOptions.ThreadAffinity to Unchecked if affinity is guaranteed some other way.

- **Cause:** Mutating, creating/disposing nodes, pumping, or pulling a stale node on a
  `Guarded`{fsharp} graph off its owning thread M — commonly after an `await` resumes on the
  thread pool or inside a timer callback.
  [RAN013](https://ranvier-org.github.io/Ranvier.View.NET/analyzers/ran013/) flags off-thread writes
  statically.

- **Fix:** Marshal ordered commands via `Graph.Dispatch`{fsharp}
  (`dispatch graph { ... }`{fsharp}), post coalesced latest values via `SignalPort.Post`{fsharp} /
  `signal.Post`{fsharp}, or configure `ThreadAffinity.Unchecked`{fsharp} only when external
  locking guarantees single-threaded access.

- **See:** [Streams and threading](streams-and-threading.md) and
  [Contracts](../concepts/contracts.md#threading).

### &lt;operation&gt; ran on thread N outside the synchronisation context this Serialised graph was constructed on. Marshal through Graph.Dispatch.

- **Cause:** Accessing a `ThreadAffinity.Serialised`{fsharp} graph from `Task.Run`{fsharp} or a
  `ConfigureAwait(false)`{fsharp} continuation outside the `SynchronizationContext`{fsharp}
  captured at graph construction.

- **Fix:** Marshal work via `Graph.Dispatch`{fsharp} (`dispatch graph { ... }`{fsharp}) or the
  host component's `InvokeAsync`{fsharp}.

- **See:** [Blazor Server](blazor-server.md) and
  [Contracts](../concepts/contracts.md#serialised-hosts).

### &lt;operation&gt; ran on thread N while thread M was inside this Serialised graph. Two threads entered it at once.

- **Cause:** Genuine concurrent multi-thread entry into a `Serialised`{fsharp} graph (for example,
  re-entrant `SynchronizationContext`{fsharp} execution as in `dotnet/aspnetcore#69323`).

- **Fix:** Route external callers through `Graph.Dispatch`{fsharp} and never block synchronously
  inside the graph while waiting on another thread entering the same graph.

- **See:** [Blazor Server](blazor-server.md) and
  [Contracts](../concepts/contracts.md#serialised-hosts).

### NotReadyException

- **Cause:** Reading `.Value`{fsharp} on an `AsyncSource`{fsharp}, `AsyncMemo`{fsharp},
  `StreamMemo`{fsharp}, or downstream `Memo`{fsharp} while its state is `Pending`{fsharp}, outside
  a suspense `Boundary`{fsharp}.

- **Fix:** Catch pending state with `boundary { pending (fun _ -> ...); ... }`{fsharp},
  pattern-match `Reading<'T>`{fsharp} (`Ready`{fsharp} / `Pending`{fsharp} / `Failed`{fsharp}) via
  `.TryValue`{fsharp}, `TryRead`{fsharp}, or `let! r = tryRead source`{fsharp}, or check
  `.Status`{fsharp}.

- **See:** [Async and boundaries](async-and-boundaries.md).

### CycleDetectedException: A MemoTable dependency cycle was detected while evaluating key '&lt;k&gt;'.

- **Cause:** Evaluating slot `<k>` of a `MemoTable`{fsharp} recursively demanded `<k>` again
  (directly or through mutually recursive keys) while `<k>` was already active on the evaluation
  stack, with no `onCycle`{fsharp} recovery configured.

- **Fix:** Break the key dependency cycle, or supply a pure fallback via
  `onCycle (fun key -> fallback)`{fsharp} in `memoTable { ... }`{fsharp} (or `?onCycle`{fsharp} on
  `MemoTable.Create*`{fsharp}).

- **See:** [Memo tables](memo-tables.md).

### RAN016 / untracked `.Value` or `table.Get` inside Phase-2 `return` of a `Ranvier.CE` block

- **Cause:** Reading `source.Value`{fsharp} or `table.Get key`{fsharp} directly inside the Phase-2
  body (after Phase-1 `let!`{fsharp} / `and!`{fsharp} binds) of `memo`{fsharp}, `effect`{fsharp},
  `boundary`{fsharp}, `asyncMemo`{fsharp}, `stream`{fsharp}, `row`{fsharp}, or `bridge`{fsharp}.
  Phase 2 runs with dependency tracking closed, so direct `.Value`{fsharp} / `.Get`{fsharp} reads
  there record no edge (and throw if the read encounters a pending source).

- **Fix:** Bind every reactive dependency in Phase 1 using `let!`{fsharp} / `and!`{fsharp} —
  including memo-table keys via `let! v = table |> MemoTable.at key`{fsharp} (or
  `MemoTable.tryAt key`{fsharp}).

- **See:** [Memos and computation expressions](memos-and-ce.md) and [Memo tables](memo-tables.md).

### A memo created by createMemo created an owned node in its body: a memo, effect, async value, boundary, root, projection, lookup, selector or onCleanup.

- **Cause:** Allocating an owned node or `cleanup`{fsharp} inside a pure scope (`memo`{fsharp}
  without `owning`{fsharp}, `createMemo`{fsharp}, `createAsync`{fsharp},
  `createEffectOn`{fsharp}'s `compute`{fsharp}, `createLookup`{fsharp} callbacks, or aggregate
  folders). [RAN010](https://ranvier-org.github.io/Ranvier.View.NET/analyzers/ran010/) catches this
  statically.

- **Fix:** Move allocations to an owning scope (`root`{fsharp}, `effect`{fsharp},
  `boundary`{fsharp}), or opt into per-run child ownership with `memo { owning; ... }`{fsharp} /
  `createMemoWith`{fsharp} (`OwningMemo`{fsharp} in C#).

- **See:** [Memos and computation expressions](memos-and-ce.md) and [Lifetimes](lifetimes.md).

### A projection's map (or row's reader) created an owned node

- **Cause:** Allocating owned nodes or `cleanup`{fsharp} inside a pure projection mapper
  (`createProjection`{fsharp}, `createIndexProjection`{fsharp}, `Projection.ofKeyed`{fsharp},
  `Projection.map`{fsharp}) or inside the per-row `unit -> 'V`{fsharp} reader thunk returned by a
  factory projection.

- **Fix:** Use a factory projection (`createProjectionWith`{fsharp},
  `createIndexProjectionWith`{fsharp}, `Projection.mapKeyedWith`{fsharp},
  `Projection.mapWith`{fsharp}), allocate per-key nodes once in the outer factory scope, and
  return a pure `row { ... }`{fsharp} reader.

- **See:** [Collections](collections.fsx) and
  [Collection views and aggregates](collection-views-and-aggregates.fsx).

### The projection produced the key &lt;k&gt; twice in one pass / factory read a pending source / has no key &lt;k&gt;

- **Duplicate key `<k>`:** ensure `keyOf`{fsharp} yields unique keys per pass or deduplicate
  upstream.

- **Factory for key `<k>` read a pending source:** row factories run once untracked; move async
  reads inside the returned `row { ... }`{fsharp} reader, a child `memo`{fsharp}, or
  `TryValue`{fsharp} (`Reading<'T>`{fsharp}).

- **No key `<k>`:** `Get(k)`{fsharp} throws `KeyNotFoundException`{fsharp} when `<k>` is absent;
  use `TryGet(k)`{fsharp} / `TryRead(k)`{fsharp} or guard with `ContainsKey(k)`{fsharp} (note that
  collection-wide delta cursors `NewKeyReader ()`{fsharp} and `NewValueReader ()`{fsharp} take
  `unit`{fsharp} `()`{fsharp}, not a key).

- **See:** [Collections](collections.fsx).

### Cannot access a disposed object (`LookupOf`, `Projection`, `GroupByView`)

- **Cause:** Reading a `Lookup`{fsharp}, `Projection`{fsharp}, or an inner
  `Projection.groupBy`{fsharp} view after its owning scope was disposed — or after the last item
  in a `groupBy`{fsharp} group was removed.

- **Fix:** Do not retain references past their `Owner`{fsharp} lifetime, and re-acquire inner
  `groupBy`{fsharp} group views via `TryGet(groupKey)`{fsharp} rather than caching them across
  removals.

- **See:** [Lookups and selectors](lookups-and-selectors.fsx) and
  [Collection views and aggregates](collection-views-and-aggregates.fsx).

## Symptoms

### An async value stays `Pending`{fsharp} forever

- **Cause:** `ManualDispatcher`{fsharp} is active without calling `graph.Pump ()`{fsharp}, or
  `ImmediateDispatcher`{fsharp} hit an off-thread `Guarded`{fsharp} check.

- **Fix:** Call `graph.Pump ()`{fsharp} in tests/CLI hosts or supply a UI
  `IGraphDispatcher`{fsharp}.

- **See:** [Streams and threading](streams-and-threading.md) and [Testing](testing.md).

### An exception inside an `effect`{fsharp} disappears

- **Cause:** The effect records exceptions in `Effect.Error`{fsharp} / `Status.Error`{fsharp}
  instead of unwinding signal writers.

- **Fix:** Inspect `Error`{fsharp} (`effect { node; ... }`{fsharp}) or guard fallible reads with
  `boundary`{fsharp}.

- **See:** [Effects and bindings](effects-and-bindings.md) and
  [Async and boundaries](async-and-boundaries.md).

### A `Lookup`{fsharp} returns a stale value

- **Cause:** `affected prev next`{fsharp} returned `false`{fsharp} (or omitted a key) when the
  key's output actually changed.

- **Fix:** Widen `affected`{fsharp} to cover every potentially changed key.

- **See:** [Lookups and selectors](lookups-and-selectors.fsx).

### An `asyncMemo`{fsharp} ignores changes to a signal read after `await`

- **Cause:** Dynamic tracking closes at the first suspending `await`
  ([RAN012](https://ranvier-org.github.io/Ranvier.View.NET/analyzers/ran012/)).

- **Fix:** Bind all reactive inputs with `let!`{fsharp} / `and!`{fsharp} in Phase 1 before
  awaiting tasks.

- **See:** [Async and boundaries](async-and-boundaries.md).

### A `boundary`{fsharp} stays on its fallback in an infinite flight loop

- **Cause:** An `asyncMemo`{fsharp} or `AsyncSource`{fsharp} is being recreated inside a
  re-evaluating child scope
  ([RAN011](https://ranvier-org.github.io/Ranvier.View.NET/analyzers/ran011/)).

- **Fix:** Hoist async node creation outside the re-running body so the boundary only reads it.

- **See:** [Async and boundaries](async-and-boundaries.md).

### An `effect`{fsharp} did not run inside `batched`{fsharp}

- **Cause:** `batched`{fsharp} (`batch`{fsharp}) defers flushes until the outermost block exits.

- **Fix:** Assert after `batched`{fsharp} returns or call `flush ()`{fsharp}.

- **See:** [Lifetimes](lifetimes.md) and [Effects and bindings](effects-and-bindings.md).
