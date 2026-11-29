---
title: Troubleshooting
order: 9
---

Search for an exception message, analyzer diagnostic, or runtime symptom below. Each entry gives the **Cause**, the **Fix**, and the full guide reference. See [Contracts](../concepts/contracts.md) for threading, error recovery, and ownership guarantees.

## Exceptions and analyzer diagnostics

### No ambient graph on this thread. Activate one with `use _ = graph.Activate ()`, or construct nodes against an explicit graph.

- **Cause:** Calling an ambient-graph helper (`signal`, `createSignal`, `createMemo`, `createAsyncSource`, `memoTable` without `graph g`) or triggering the first lazy evaluation of an unbound node on a thread with no active ambient `Graph`.
- **Fix:** Wrap setup in `graph { ... }` (on a `Graph` instance under `open Ranvier.CE`) or `use _ = graph.Activate ()`, pass `graph g` in a `memoTable` header, or bind inputs in Phase 1 (`let! x = src`) of `memo` / `effect` / `boundary` / `asyncMemo` / `stream` / `bridge` (which infer the `Graph` directly from bound sources without `Activate ()`).
- **See:** [Lifetimes](lifetimes.md) and [Memos and computation expressions](memos-and-ce.md).

### &lt;operation&gt; ran on thread N, but this graph is owned by thread M. Marshal through Graph.Dispatch, or set GraphOptions.ThreadAffinity to Unchecked if affinity is guaranteed some other way.

- **Cause:** Mutating, creating/disposing nodes, pumping, or pulling a stale node on a `Guarded` graph off its owning thread M — commonly after an `await` resumes on the thread pool or inside a timer callback. [RAN013](https://ranvier-org.github.io/Ranvier.View/analyzers/ran013/) flags off-thread writes statically.
- **Fix:** Marshal ordered commands via `Graph.Dispatch` (`dispatch graph { ... }`), post coalesced latest values via `SignalPort.Post` / `signal.Post`, or configure `ThreadAffinity.Unchecked` only when external locking guarantees single-threaded access.
- **See:** [Streams and threading](streams-and-threading.md) and [Contracts](../concepts/contracts.md#threading).

### &lt;operation&gt; ran on thread N outside the synchronisation context this Serialised graph was constructed on. Marshal through Graph.Dispatch.

- **Cause:** Accessing a `ThreadAffinity.Serialised` graph from `Task.Run` or a `ConfigureAwait(false)` continuation outside the `SynchronizationContext` captured at graph construction.
- **Fix:** Marshal work via `Graph.Dispatch` (`dispatch graph { ... }`) or the host component's `InvokeAsync`.
- **See:** [Blazor Server](blazor-server.md) and [Contracts](../concepts/contracts.md#serialised-hosts).

### &lt;operation&gt; ran on thread N while thread M was inside this Serialised graph. Two threads entered it at once.

- **Cause:** Genuine concurrent multi-thread entry into a `Serialised` graph (for example, re-entrant `SynchronizationContext` execution as in `dotnet/aspnetcore#69323`).
- **Fix:** Route external callers through `Graph.Dispatch` and never block synchronously inside the graph while waiting on another thread entering the same graph.
- **See:** [Blazor Server](blazor-server.md) and [Contracts](../concepts/contracts.md#serialised-hosts).

### NotReadyException

- **Cause:** Reading `.Value` on an `AsyncSource`, `AsyncMemo`, `StreamMemo`, or downstream `Memo` while its state is `Pending`, outside a suspense `Boundary`.
- **Fix:** Catch pending state with `boundary { pending (fun _ -> ...); ... }`, pattern-match `Reading<'T>` (`Ready` / `Pending` / `Failed`) via `.TryValue`, `TryRead`, or `let! r = tryRead source`, or check `.Status`.
- **See:** [Async and boundaries](async-and-boundaries.md).

### CycleDetectedException: A MemoTable dependency cycle was detected while evaluating key '&lt;k&gt;'.

- **Cause:** Evaluating slot `<k>` of a `MemoTable` recursively demanded `<k>` again (directly or through mutually recursive keys) while `<k>` was already active on the evaluation stack, with no `onCycle` recovery configured.
- **Fix:** Break the key dependency cycle, or supply a pure fallback via `onCycle (fun key -> fallback)` in `memoTable { ... }` (or `?onCycle` on `MemoTable.Create*`).
- **See:** [Memo tables](memo-tables.md).

### RAN016 / untracked `.Value` or `table.Get` inside Phase-2 `return` of a `Ranvier.CE` block

- **Cause:** Reading `source.Value` or `table.Get key` directly inside the Phase-2 body (after Phase-1 `let!` / `and!` binds) of `memo`, `effect`, `boundary`, `asyncMemo`, `stream`, `row`, or `bridge`. Phase 2 runs with dependency tracking closed, so direct `.Value` / `.Get` reads there record no edge (and throw if the read encounters a pending source).
- **Fix:** Bind every reactive dependency in Phase 1 using `let!` / `and!` — including memo-table keys via `let! v = table |> MemoTable.at key` (or `MemoTable.tryAt key`).
- **See:** [Memos and computation expressions](memos-and-ce.md) and [Memo tables](memo-tables.md).

### A memo created by createMemo created an owned node in its body: a memo, effect, async value, boundary, root, projection, lookup, selector or onCleanup.

- **Cause:** Allocating an owned node or `cleanup` inside a pure scope (`memo` without `owning`, `createMemo`, `createAsync`, `createEffectOn`'s `compute`, `createLookup` callbacks, or aggregate folders). [RAN010](https://ranvier-org.github.io/Ranvier.View/analyzers/ran010/) catches this statically.
- **Fix:** Move allocations to an owning scope (`root`, `effect`, `boundary`), or opt into per-run child ownership with `memo { owning; ... }` / `createMemoWith` (`OwningMemo` in C#).
- **See:** [Memos and computation expressions](memos-and-ce.md) and [Lifetimes](lifetimes.md).

### A projection's map (or row's reader) created an owned node

- **Cause:** Allocating owned nodes or `cleanup` inside a pure projection mapper (`createProjection`, `createIndexProjection`, `Projection.ofKeyed`, `Projection.map`) or inside the per-row `unit -> 'V` reader thunk returned by a factory projection.
- **Fix:** Use a factory projection (`createProjectionWith`, `createIndexProjectionWith`, `Projection.mapKeyedWith`, `Projection.mapWith`), allocate per-key nodes once in the outer factory scope, and return a pure `row { ... }` reader.
- **See:** [Collections](collections.fsx) and [Collection views and aggregates](collection-views-and-aggregates.fsx).

### The projection produced the key &lt;k&gt; twice in one pass / factory read a pending source / has no key &lt;k&gt;

- **Duplicate key `<k>`:** ensure `keyOf` yields unique keys per pass or deduplicate upstream.
- **Factory for key `<k>` read a pending source:** row factories run once untracked; move async reads inside the returned `row { ... }` reader, a child `memo`, or `TryValue` (`Reading<'T>`).
- **No key `<k>`:** `Get(k)` throws `KeyNotFoundException` when `<k>` is absent; use `TryGet(k)` / `TryRead(k)` or guard with `ContainsKey(k)` (note that collection-wide delta cursors `NewKeyReader ()` and `NewValueReader ()` take `unit` `()`, not a key).
- **See:** [Collections](collections.fsx).

### Cannot access a disposed object (`LookupOf`, `Projection`, `GroupByView`)

- **Cause:** Reading a `Lookup`, `Projection`, or an inner `Projection.groupBy` view after its owning scope was disposed — or after the last item in a `groupBy` group was removed.
- **Fix:** Do not retain references past their `Owner` lifetime, and re-acquire inner `groupBy` group views via `TryGet(groupKey)` rather than caching them across removals.
- **See:** [Lookups and selectors](lookups-and-selectors.fsx) and [Collection views and aggregates](collection-views-and-aggregates.fsx).

## Symptoms

- **An async value stays `Pending` forever:** `ManualDispatcher` is active without calling `graph.Pump ()`, or `ImmediateDispatcher` hit an off-thread `Guarded` check. Call `graph.Pump ()` in tests/CLI hosts or supply a UI `IGraphDispatcher`. See [Streams and threading](streams-and-threading.md) and [Testing](testing.md).
- **An exception inside an `effect` disappears:** effect exceptions record into `Effect.Error` / `Status.Error` instead of unwinding signal writers. Inspect `Error` (`effect { node; ... }`) or guard fallible reads with `boundary`. See [Effects and bindings](effects-and-bindings.md) and [Async and boundaries](async-and-boundaries.md).
- **A `Lookup` returns a stale value:** `affected prev next` returned `false` (or omitted a key) when the key's output actually changed. Widen `affected` to cover every potentially changed key. See [Lookups and selectors](lookups-and-selectors.fsx).
- **An `asyncMemo` ignores changes to a signal read after `await`:** dynamic tracking closes at the first suspending `await` ([RAN012](https://ranvier-org.github.io/Ranvier.View/analyzers/ran012/)). Bind all reactive inputs with `let!` / `and!` in Phase 1 before awaiting tasks. See [Async and boundaries](async-and-boundaries.md).
- **A `boundary` stays on its fallback in an infinite flight loop:** an `asyncMemo` or `AsyncSource` is being recreated inside a re-evaluating child scope ([RAN011](https://ranvier-org.github.io/Ranvier.View/analyzers/ran011/)). Hoist async node creation outside the re-running body so the boundary only reads it. See [Async and boundaries](async-and-boundaries.md).
- **An `effect` did not run inside `batched`:** `batched` (`batch`) defers flushes until the outermost block exits; assert after `batched` returns or call `flush ()`. See [Lifetimes](lifetimes.md) and [Effects and bindings](effects-and-bindings.md).
