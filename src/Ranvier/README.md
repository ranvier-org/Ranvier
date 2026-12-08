# Ranvier

Fine-grained reactive computation for .NET and Fable.

Ranvier connects signals, memos and effects in a reactive graph. Signals hold writable state.
Memos derive values and recompute on demand after their inputs change.

Effects run side effects after changes. Async sources carry an explicit Pending state, and
boundaries handle pending or failed reads.

```fsharp
open Ranvier
open Ranvier.CE

use graph = new Graph ()

graph {
    let count = signal { return 1 }

    let doubled = memo {
        let! c = count
        return c * 2
    }

    effect {
        let! d = doubled
        printfn "doubled = %d" d
    }

    count.Value <- 5
}
```

C# projects reference [Ranvier.CSharp](https://www.nuget.org/packages/Ranvier.CSharp), which adds
delegate-based factories and extension methods.

## Targets

`net10.0` and `netstandard2.1`. Applications on .NET 8 and .NET 9 use the `netstandard2.1` build.

Package builds from this source include F# sources for Fable's JavaScript target. The same core
APIs support signals, memos, effects, bindings and collections on both targets; see the
[Fable guide](https://ranvier-org.github.io/Ranvier.NET/guide/fable/).

## Graph activation and inference

A graph is a single-writer consistency domain. Use `graph { ... }` to make it current while
constructing nodes. Leaving the block restores the previous graph and keeps the new nodes alive.

Static bindings infer their graph from the bound sources, so they can wire nodes without an
explicit activation. See [The graph](https://ranvier-org.github.io/Ranvier.NET/guide/graph/).

## Choosing the right API

### 1. Ergonomic `Ranvier.CE` builders and two-phase compilation

Open `Ranvier.CE` alongside `Ranvier` in F# for the computation-expression surface (`signal`,
`memo`, `memoTable`, `effect`, `bridge`, `dispatch`, `row`, `asyncMemo`, `stream`, `editable`,
`draft`, `boundary`, `root`, `batched`, `untracked`, `cleanup`, plus implicit `graph { ... }` and
`owner { ... }` blocks).

Reactive builders (`memo`, `effect`, `bridge`, `asyncMemo`, `stream`) use **two-phase static
compilation**.

1. Phase-1 `let! ... and! ...` binds compile directly to fused static combinator nodes
   (`SignalMap`, `CreateOn`, `EffectOn`, `SplitBind`) in `O(1)` without requiring
   `graph.Activate ()`.

2. The Phase-2 body runs untracked, so helper calls cannot register stray dependencies.

Direct `create*` functions in `Ranvier.Api` remain available for dynamic or higher-order wiring.

### 2. Read/write capability narrowing

- **`SignalPort<'T>`** (`signal.CreatePort ()` / `Signal.createPort`): write-only capability
  handle that coalesces off-thread `Post` bursts into a single `0 B` steady-state inbox slot
  (`O(1)`).

- `ReadOnlySignal<'T>` (`signal.AsReadOnly ()` / `Signal.readOnly`) hides `.Value <-` and `.Post`
  across module boundaries.

The read-only wrapper enforces an API contract. It adds indirection and unwrapping cost over
`Signal<'T>`, and allocates `0 B` for a reactive node. This makes it cheaper than an identity
`Memo<'T>` (`Signal.map id`).


### 3. Cross-thread and cross-graph communication

Latest-state delivery takes `O(1)` time and `0 B` steady-state space.

- Use `signal.Post` or `SignalPort<'T>` to deliver raw off-thread values.

- Use `bridge target { let! x = src ... return f x }` (`bindSignalTo` or `bindMemoTo`) to project
  state across graphs with two-level input and output cutoff.

For ordered commands, multi-signal transactions, or results, use `dispatch graph { ... }`. Every
queued step executes in FIFO order inside one consistency domain, using `O(queued)` space.

- `Graph.Dispatch` runs fire-and-forget `unit` work.
- `Graph.DispatchAsync` returns `Task<'T>` when the builder uses `return` or `cancellation`.


### 4. Keyed state, collections, and companion packages

| Primitive | When to use | Cost profile |
| --- | --- | --- |
| `createSelector` | Single active key (`selectedId = rowId`) | `O(1)` per change (wakes at most `{prev, next}`), `O(observed keys)` space, `0` unobserved retention |
| `Lookup<'K, 'V>` | Open-domain push index with known `affected prev next` keys | `O(affected)` per transition, `O(1)` cell read & auto-eviction, `O(observed keys)` space |
| `MemoTable<'K, 'V>` (`memoTable`) | Large, open, or recursive pull-memoized key spaces under an LRU/weight budget | `O(1)` amortized hit, bounded `maxEntries`/`maxWeight`, optional `stamp` for eviction-invariant cutoff |
| `KeyedCollection<'K, 'V>` | Mutable finite keyed entity store with insertion order and change readers | `O(1)` amortized `AddOrUpdate` / `Remove` / `Get`, `O(N)` space |
| `Projection<'K, 'V>` + `row` | Ordered reactive views (`map`, `mapWith`, `filter`, `sortBy`, `groupBy`) and incremental aggregates (`sumBy`, `countBy`) | `O(1)` lazy per-row read (`0` extra nodes with `row { ... }`), `O(log N)` Fenwick/sort/tournament updates, `O(1)` invertible row folds |
| `Editable<'T>` (`editable` vs `draft`) | Locally overridable value seeded from upstream | `editable` drops its edit on unequal upstream seed; `draft` retains form edits across reloads until `Reset ()` |

For architectural layers built on top of the core graph:

- **[Ranvier.Elmish](https://www.nuget.org/packages/Ranvier.Elmish)** (`Mvu`): immutable Elmish
  `Model`/`Msg` loops projected through selectors and keyed row views.

- **[Ranvier.Query](https://www.nuget.org/packages/Ranvier.Query)**: shared keyed remote queries,
  stale-while-revalidate refresh, and batched mutation reconciliation.

- **[Ranvier.Dag](https://github.com/ranvier-org/Ranvier.Dag.NET)**: standalone multi-core,
  content-addressed incremental build/compiler task graphs without per-node UI observer tracking.

## Fixed-dependency bindings and ownership

`bindSignal source target write` and `bindMemo source target write` copy one source into an
external target in the flush. The writer receives the target and current value, runs untracked and
must not create reactive nodes.

A pending or failed memo leaves the target unchanged; an equal source value does not write again.
Both factories return `unit` and attach to the current owner. Use a memo before `bindMemo` to
derive a target value, or an effect for work with dynamic dependencies.

For cross-thread or cross-graph signal delivery, `signal.CreatePort ()` (`SignalPort<'T>`) and
`signal.Post value` (`Signal.post` / `SignalPort.post`) coalesce off-thread bursts into a single
`0 B` inbox slot (writing inline and superseding queued posts on the owning thread, or dropping
silently after target graph disposal).

`bindSignalTo`, `bindMemoTo`, and `Ranvier.CE.bridge target { ... }` wire reactive sources on one
graph directly into a target `Signal<'T>` or `SignalPort<'T>` with two-level input/output cutoff.

Owners dispose children and cleanups together in reverse acquisition order. A cleanup registered
after a child is created runs before that child is disposed, both on disposal and before a run's
owned resources are replaced. See
[Bindings](https://ranvier-org.github.io/Ranvier.NET/guide/effects-and-bindings/) and
[Cleanup](https://ranvier-org.github.io/Ranvier.NET/guide/lifetimes/#cleanup).

## Keyed row factories

`createProjectionWithOptions ProjectionOptions.CreateFirst keyOf factory source` creates added
rows before retiring removed rows. If a new factory throws, the pass disposes its additions and
keeps the previously applied rows, items and keys until a source change retries the pass.

`createProjectionOnce options keyOf factory source` stores one factory result per key without a
row memo. It suits a view object whose factory creates its own bindings.

`Keys`, `Count`, `Contains`, `Get`, `TryGet`, `NewKeyReader`, `length`, `isEmpty`, and positional
readers (`tryHead`, `tryLast`, `tryItem`, `head`, `last`, `item`) are supported.

`AsObservableCollection`, `NewValueReader`, all `Projection` view operators (`filter`, `choose`,
`map`, `mapWith`, `sortBy`, `sortByDescending`, `take`, `skip`, `sub`, `partition`, `distinctBy`,
`groupBy`), and fold/search/extreme aggregates raise `NotSupportedException`. Use
`createProjectionWith` when consumers need reactive row values. See
[Projections](https://ranvier-org.github.io/Ranvier.NET/guide/collections/#projections).

## Per-node equality

Ordinary factories use `GraphOptions.Equality`. Override a node's value cutoff with a typed
`IEqualityComparer<T>` via `createSignalWithComparer`, `createMemoWithComparer`,
`createOwningMemoWithComparer`, `createEffectOnWithComparer`, `createSuspenseWithComparer`,
`createErrorBoundaryWithComparer`, and `createBoundaryWithComparer` (or the C# `Reactive` comparer
overloads).

Pending, failed, waiting, and caught-error transitions still propagate; see
[Per-node equality](https://ranvier-org.github.io/Ranvier.NET/guide/equality-and-timing/#per-node-comparers).

## Bounded memo tables and multi-core demand graphs

`MemoTable<'K, 'V>` (`createMemoTable*`, `MemoTable.Create*`, and `memoTable { ... }`) memoizes
keyed reactive derivations under an entry or weight budget while keeping reactive dependency slots
alive for observed keys and retaining optional `'Stamp` cutoffs across payload eviction; see
[Memo tables](https://ranvier-org.github.io/Ranvier.NET/guide/memo-tables/).

For multi-core, content-addressed incremental build or compiler pipelines (`Session`,
`Fork`/`Join`, firewall rules, and generational cache eviction) without per-node UI observer
tracking, see standalone [Ranvier.Dag](https://github.com/ranvier-org/Ranvier.Dag.NET).

## Editable collections and change readers

```fsharp
open Ranvier
open Ranvier.CE

let prefix = signal { return "#" }
let items = createKeyedCollection (fun (id, _) -> id)
items.Edit(fun edit ->
    edit.AddOrUpdate(1, "write")
    edit.AddOrUpdate(2, "test"))
let titles =
    items.Rows
    |> Projection.mapWith (fun id item ->
        row {
            let! (_, text) = item
            and! p = prefix
            return $"{p}{id}: {text}"
        })
use reader = titles.NewValueReader ()
reader.Read () |> ignore // initial reset
items.AddOrUpdate(2, "retest")
let delta = reader.Read () // Changed for key 2
```

`Reactive.KeyedCollection<T, K>(keyOf)` is the C# factory. `Rows` supports the existing
map/filter/sort/group/aggregate operators.

Updating a live key writes its value directly, preserving key order without scanning the
collection. New keys append; `Remove` unlinks in O(1) via an intrusive doubly-linked list, and
net-empty append/remove batches reuse the prior key array.

Removing and re-adding a key creates a new row, reported as `Replaced` to a reader that saw the
old row. `Edit` batches synchronous writes and retains applied edits if its callback throws.

`NewKeyReader()` reports membership and order; `NewValueReader()` also reports `Changed` for
unequal settled values. See
[Collections](https://ranvier-org.github.io/Ranvier.NET/guide/collections/) and
[Collection views](https://ranvier-org.github.io/Ranvier.NET/guide/collection-views-and-aggregates/)
for reader cursors, observation lifetime, and incremental view costs.

## Tracing

`Ranvier.Traced` is the same assembly, namespaces and version built with the per-graph event log
and its queries. Reference it in place of `Ranvier` for development builds; see
[Tracing](https://ranvier-org.github.io/Ranvier.NET/guide/tracing-and-journal/).

## Links

- [Documentation](https://ranvier-org.github.io/Ranvier.NET/)
- [Source](https://github.com/ranvier-org/Ranvier.NET)
- [MIT License](https://github.com/ranvier-org/Ranvier.NET/blob/master/LICENSE)
