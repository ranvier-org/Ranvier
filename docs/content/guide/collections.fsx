(**
---
title: Collections
description: Decision matrix for keyed primitives, editable keyed collections, projections, row lifetimes, and delta readers.
---
*)
(*** hide ***)
#load "../../literate.fsx"

open Ranvier
open Ranvier.CE
open Ranvier.Docs.Maps

let graph = new Graph ()
let active = graph.Activate ()
(**
Ranvier separates collection membership and order from individual row values so an edit to one key
wakes only readers of that key.

Start with [Signals](signals.md), [Memos and computation expressions](memos-and-ce.md), and
[Lifetimes](lifetimes.md); for loading and errors, see
[Async and boundaries](async-and-boundaries.md).

## Choosing a keyed or collection primitive

| Primitive | Key space & ownership | Update & read cost | Retention & lifetime | Guide |
| --- | --- | --- | --- | --- |
| `MemoTable<'K, 'V>`{fsharp} (`memoTable`{fsharp}) | Open, large, or recursive key space; pull-only lazy slots | $O(1)$ amortized hit; per-slot reactive dependencies | Bounded weighted LRU payload eviction + `stamp`{fsharp} cutoff; `maxDormant`{fsharp} slot cap | [Memo tables](memo-tables.md) |
| `Lookup<'K, bool>`{fsharp} (`createSelector`{fsharp}) | Single active key `'K`{fsharp} over open key queries | $O(1)$ `2`-key flip (old and new key only); $O(1)$ per-key read | Lazy cells for observed keys only (`0` unobserved retention) | [Lookups and selectors](lookups-and-selectors.fsx) |
| `Lookup<'K, 'V>`{fsharp} (`createLookup`{fsharp}) | Shared state memo queried by key via `affected prev next`{fsharp} | $O(\text{affected})$ push invalidation; $O(1)$ per-key read | Lazy cells for observed keys only (`0` unobserved retention) | [Lookups and selectors](lookups-and-selectors.fsx) |
| `KeyedCollection<'K, 'V>`{fsharp} (`createKeyedCollection`{fsharp}) | Imperatively mutated finite map in insertion order | $O(1)$ `AddOrUpdate`{fsharp} / `Remove`{fsharp} per key without list copying | Retains all present keys until `Remove`{fsharp}, `Clear`{fsharp}, or `Dispose`{fsharp} | This page |
| `Projection<'K, 'V>`{fsharp} (`createProjection`{fsharp}, `store.Rows`{fsharp} + `row { ... }`{fsharp}) | Derived reactive map over finite keys (or slots) | $O(\Delta)$ key diff or $O(1)$ per-row recompute | `createProjectionWith`{fsharp} / `Projection.mapWith`{fsharp} own one child scope per live key | This page |
| `Projection`{fsharp} views & aggregates (`filter`{fsharp}, `sortBy`{fsharp}, `sumBy`{fsharp}, `tryMinBy`{fsharp}, `foldGroup`{fsharp}) | Derived views and `Memo<'S>`{fsharp} reductions over a `Projection`{fsharp} | $O(1)$ inverse-group updates; $O(\log N)$ Fenwick rank splice & tournament extremes | Owned by the creating scope (or per-group scope in `Grouping.aggregate`{fsharp}) | [Collection views and aggregates](collection-views-and-aggregates.fsx) |

## Editable keyed collections

Use `createKeyedCollection keyOf`{fsharp} when updates arrive one key at a time. Each live key
holds an intrusive doubly-linked node and row signal.

- `AddOrUpdate value`{fsharp} updates an existing key in $O(1)$ without scanning or copying a
  list, or appends a new key at the tail.

- `Remove key`{fsharp} unlinks a key in $O(1)$ and returns whether it was present.

- `Clear ()`{fsharp} retires all rows.

- `Edit`{fsharp} batches synchronous mutations into one flush.

- `Dispose ()`{fsharp} releases all rows and resets delta readers to empty.

Its `.Rows`{fsharp} property is a `Projection<'K, 'V>`{fsharp} supporting every
[view and aggregate](collection-views-and-aggregates.fsx).

For direct or CE reads, use `KeyedCollection.get`{fsharp}, `KeyedCollection.tryGet`{fsharp}
(`'V voption`{fsharp}), `KeyedCollection.tryRead`{fsharp} (`Reading<'V voption>`{fsharp}),
`KeyedCollection.at`{fsharp}, `KeyedCollection.tryAt`{fsharp}, and `KeyedCollection.keys`{fsharp}:
*)
type Todo = { Id: int; Title: string }

let store = createKeyedCollection (fun (t: Todo) -> t.Id)

store.Edit (fun s ->
    s.AddOrUpdate { Id = 1; Title = "Write" }
    s.AddOrUpdate { Id = 2; Title = "Review" })

let storeKeys = memo { let! ks = KeyedCollection.keys store in return ks }

let focusedTitle =
    memo {
        match! KeyedCollection.tryAt 2 store with
        | ValueSome todo -> return todo.Title
        | ValueNone ->
            let! fallback = KeyedCollection.at 1 store
            return fallback.Title
    }

let beforeRemove = storeKeys.Value, focusedTitle.Value
ignore (store.Remove 2)
let afterRemove = storeKeys.Value, focusedTitle.Value
beforeRemove, afterRemove
(**
```text
(([|1; 2|], "Review"), ([|1|], "Write"))
```

Editing an existing key updates only that row's readers in $O(1)$, and appending a key updates
`Keys`{fsharp} without recomputing surviving row memos:
*)
(*** map timeline code=collapsed ***)
let mapStore =
    let s = createKeyedCollection fst
    s.AddOrUpdate (1, "Write")
    s.AddOrUpdate (2, "Review")
    s.AddOrUpdate (3, "Publish")
    s

let mapTitles = mapStore.Rows |> Projection.map snd
let mutable row1Runs = 0
let mutable row2Runs = 0

let mapRow1 =
    createMemo (fun _ ->
        row1Runs <- row1Runs + 1
        mapTitles.Get 1)

let mapRow2 =
    createMemo (fun _ ->
        row2Runs <- row2Runs + 1
        mapTitles.Get 2)

effect { let! a = mapRow1 in printfn "row 1 = %s" a }
effect { let! b = mapRow2 in printfn "row 2 = %s" b }

controls
    [
        button "Rename key 2" (fun () -> mapStore.AddOrUpdate (2, "Review twice"))
        |> describe "Updating key 2 wakes only row 2; row 1 does zero recomputations."
        |> expect "Only row 2 recomputes." (fun () ->
            mapRow1.Peek = "Write"
            && mapRow2.Peek = "Review twice"
            && row1Runs = 1
            && row2Runs = 2)
        button "Append key 4" (fun () -> mapStore.AddOrUpdate (4, "Ship"))
        |> describe "Appending key 4 updates Keys without recomputing existing row memos."
        |> expect "Existing rows stay at 1 and 2 runs." (fun () ->
            mapTitles.Keys = [| 1; 2; 3; 4 |]
            && row1Runs = 1
            && row2Runs = 2)
    ]
(**
When your state lives in an immutable list or array inside a `Signal`{fsharp}, use
`Signal.update`{fsharp} with `List.updateBy`{fsharp} or `Array.updateBy`{fsharp} to preserve
unchanged element references. A no-op returns the original collection reference.

Use `memo { option ... }`{fsharp} (`createOptionMemo`{fsharp}) when selecting a single
`'A option`{fsharp} element on .NET so `Some`{fsharp} wrapper allocation does not wake downstream
readers when the inner value is unchanged.

## Projections

A `Projection<'K, 'V>`{fsharp} derives an ordered `Keys`{fsharp} array and one lazy reactive row
per key from an upstream sequence:

| Creator | Keyed by | Row evaluation & per-key lifetime |
| --- | --- | --- |
| `createProjection keyOf map source`{fsharp} | `keyOf item`{fsharp} | Pure `map item`{fsharp}, re-run when that key's item or a read dependency changes (`0` per-key scope). |
| `createProjectionWith keyOf factory source`{fsharp} | `keyOf item`{fsharp} | `factory`{fsharp} runs once per added key untracked in a per-key child `Owner`{fsharp} and returns a pure `unit -> 'V`{fsharp} reader (compose with `row { ... }`{fsharp}). |
| `createProjectionWithOptions ProjectionOptions.CreateFirst ...`{fsharp} | `keyOf item`{fsharp} | Creates added rows before retiring removed rows; rolls back newly created rows in reverse order if a factory throws. |
| `createProjectionOnce options keyOf factory source`{fsharp} | `keyOf item`{fsharp} | Stores the factory's result once per key without a row memo (for view handles that manage their own bindings). |
| `createIndexProjection`{fsharp} / `createIndexProjectionWith`{fsharp} | Slot index `int`{fsharp} | Solid-style `indexArray`: the row at slot `i`{fsharp} survives its item changing, and shortening drops trailing slots. |

*)
let todos =
    signal {
        return
            [
                { Id = 1; Title = "Write the guide" }
                { Id = 2; Title = "Review it" }
                { Id = 3; Title = "Publish" }
            ]
    }

let titles =
    createProjection (fun (t: Todo) -> t.Id) _.Title (fun () -> todos.Value)

let slots =
    createIndexProjection (fun (t: Todo) -> t.Title.ToUpper ()) (fun () -> todos.Value)

titles.Keys, slots.Get 0
(**
```text
([|1; 2; 3|], "WRITE THE GUIDE")
```

## Identity

`keyOf`{fsharp} determines whether an updated item keeps its row (key by stable ID) or creates a
fresh row (key by `id`{fsharp} for unkeyed semantics):

- **Structural equality.** Keys compare structurally (`HashIdentity.Structural`{fsharp})
  regardless of `GraphOptions.Equality`{fsharp}, while items and row values compare under the
  graph's [equality policy](equality-and-timing.md).

- **Key stability.** Keep `keyOf`{fsharp} a pure function of the item so passes can skip
  `keyOf`{fsharp} across unchanged prefix and suffix references; mutating a key field in place
  instead of publishing a new item can retain the old key.

- **Unique keys.** Duplicate keys in one pass raise `InvalidOperationException`{fsharp} (also
  recorded on `Projection.Error`{fsharp} for scheduled passes). Validate untrusted inputs at
  boundaries with `Projection.ensureUniqueKeys`{fsharp}:
*)
Projection.ensureUniqueKeys (fun (t: Todo) -> t.Id) todos.Value
(**
## The factory form

`createProjectionWith`{fsharp} separates per-key setup from reactive row reads.

The factory runs once per key, untracked, inside a child scope that lives until the key leaves:
retiring a key unlinks its scope while preserving sibling order, notifies live readers, and
disposes cleanups in reverse acquisition order.[^row-retire]

Return a `row { ... }`{fsharp} computation expression from the factory to fuse the per-key item
accessor (`unit -> 'T`{fsharp}) with external `IReactive<'A>`{fsharp} inputs into a zero-node
`unit -> 'V`{fsharp} reader:
*)
let tag = signal { return "Todo" }
let retired = ResizeArray<int>()

let badgedRows =
    createProjectionWith
        (fun (t: Todo) -> t.Id)
        (fun readTodo ->
            let id = (readTodo ()).Id
            onCleanup (fun () -> retired.Add id)

            row {
                let! todo = readTodo
                and! prefix = tag
                return $"{prefix} #{id}: {todo.Title}"
            })
        (fun () -> todos.Value)

let firstBadge = badgedRows.Get 1

todos
|> Signal.update (List.filter (fun t -> t.Id <> 3))

firstBadge, badgedRows.Keys, List.ofSeq retired
(**
```text
("Todo #1: Write the guide", [|1; 2|], [3])
```

:::warning Factory vs reader rules
Create owned nodes and `onCleanup`{fsharp} hooks in the factory body, never inside
`createProjection`{fsharp}'s `map`{fsharp} or a `row { ... }`{fsharp} reader (which are pure and
fail with `InvalidOperationException`{fsharp}). Conversely, read pending async sources inside the
`row { ... }`{fsharp} reader rather than synchronously in the one-shot factory body.

Note that `createProjectionOnce`{fsharp} omits row memos, so `NewValueReader`{fsharp},
`AsObservableCollection`{fsharp}, view combinators, and value aggregates raise
`NotSupportedException`{fsharp} on it; use `createProjectionWith`{fsharp} when rows feed views or
aggregates.
:::

## Reading a projection

Pointwise reads follow the unified naming across Ranvier's keyed types:

| Operation | CE descriptor | Behaviour |
| --- | --- | --- |
| `titles.Keys`{fsharp} / `Projection.keys titles`{fsharp} (`'K[]`{fsharp}), `titles.Count`{fsharp} | `Projection.keys titles`{fsharp} | Tracked read of membership and order alone (ignores per-row value edits). |
| `titles.Get key`{fsharp} / `Projection.get key titles`{fsharp} (`'V`{fsharp}) | `Projection.at key titles`{fsharp} | Tracked read of `key`{fsharp}'s row; raises `KeyNotFoundException`{fsharp}, `NotReadyException`{fsharp}, or the row's failure. |
| `titles.TryGet key`{fsharp} / `Projection.tryGet key titles`{fsharp} (`'V voption`{fsharp}) | `Projection.tryAt key titles`{fsharp} | Returns `ValueSome v`{fsharp} when present or `ValueNone`{fsharp} (tracking `Keys`{fsharp}) when absent; raises on pending/failed rows. |
| `titles.TryRead key`{fsharp} / `Projection.tryRead key titles`{fsharp} (`Reading<'V voption>`{fsharp}) | `tryRead (Projection.tryAt key titles)`{fsharp} | Non-throwing tracked read returning `Ready (ValueSome v)`{fsharp}, `Ready ValueNone`{fsharp}, `Pending`{fsharp}, or `Failed ex`{fsharp}. |
| `titles.Snapshot`{fsharp}, `AnyPending`{fsharp}, `PendingKeys`{fsharp}, `AsObservableCollection ()`{fsharp} | — | Untracked settled `IReadOnlyDictionary<'K, 'V>`{fsharp}, pending summaries, and `.NET` `ObservableCollection<'V>`{fsharp} adapter. |
*)
let titleCount = memo { let! ks = Projection.keys titles in return ks.Length }

let leadTitle =
    memo {
        match! Projection.tryAt 99 titles with
        | ValueSome title -> return title
        | ValueNone ->
            let! first = Projection.at 1 titles
            return first
    }

let safeRow2 =
    memo { let! reading = tryRead (Projection.tryAt 2 titles) in return reading }

let uiList = titles.AsObservableCollection ()

titleCount.Value, leadTitle.Value, titles.TryGet 99, safeRow2.Value, List.ofSeq uiList
(**
```text
(2, "Write the guide", ValueNone, Ready (ValueSome "Review it"), ["Write the guide"; "Review it"])
```

A projection with no observers is lazy; once observed, upstream writes schedule passes ahead of
woken effects.[^pass-before-effect]

## Reading changes

`NewKeyReader ()`{fsharp} returns a scope-owned `ProjectionReader<'K>`{fsharp} whose
`Read ()`{fsharp} reports coalesced membership and order changes (`Added`{fsharp},
`Removed`{fsharp}, `Replaced`{fsharp}) in $O(\Delta)$ time.[^key-coalesce]

`NewValueReader ()`{fsharp} adds `KeyChange.Changed`{fsharp} for unequal settled row values, with
membership changes taking precedence over `Changed`{fsharp}.[^membership-precedes]

The first read, projection disposal, or exceeding `max(64, N)` unread changes reports
`IsReset = true`{fsharp} with empty `Changes`{fsharp} — rebuild from
`delta.Keys`{fsharp}.[^reader-cap]

Otherwise `delta.Positional`{fsharp} lazily computes `RemoveAt`{fsharp}, `InsertAt`{fsharp}, and
`Move`{fsharp} edits via $O(N)$ prefix/suffix framing plus $O(M \log M)$ LIS over the changed
middle window.[^positional-frame]
*)
let keyReader = titles.NewKeyReader ()
let valueReader = titles.NewValueReader ()
ignore (keyReader.Read (), valueReader.Read ()) // initial reads report IsReset = true

todos
|> Signal.update (fun xs ->
    (xs
     |> List.filter (fun t -> t.Id <> 1)
     |> List.updateBy (fun (t: Todo) -> t.Id) 2 (fun t -> { t with Title = "Final review" }))
    @ [ { Id = 5; Title = "Ship" } ])

let keyDelta = keyReader.Read ()
let valueDelta = valueReader.Read ()

let sortChanges (d: ProjectionDelta<int>) =
    [ for c in d.Changes -> c.Key, c.Value ]
    |> List.sortBy fst

let seenVersion = titles.KeysVersion

todos
|> Signal.update (fun xs -> xs @ [ { Id = 6; Title = "Celebrate" } ])

sortChanges keyDelta, sortChanges valueDelta, titles.ChangedSince seenVersion
(**
```text
([(1, Removed); (5, Added)], [(1, Removed); (2, Changed); (5, Added)], ValueSome struct (2, 1, 2))
```

`KeysVersion`{fsharp} and `ChangedSince version`{fsharp} expose the single changed index window
`ValueSome struct (start, previousEnd, end)`{fsharp} in $O(1)$ after a pass (`ValueNone`{fsharp}
if more than one pass intervened).

For measured instruction counts across commits, see
[Benchmarks → Projections](../benchmarks/projections.md).

[^row-retire]: [`unlink_active_removes_child`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Collections.html#unlink_active_removes_child), [`owner_links_active_mid_unlink_spec`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.Collections.html#owner_links_active_mid_unlink_spec), [`notify_removed_wakes_observers`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Collections.html#notify_removed_wakes_observers), [`dispose_reverse_order`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Ownership.html#dispose_reverse_order).
[^pass-before-effect]: [`pass_runs_before_effect`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Collections.html#pass_runs_before_effect), [`run_passes_returns_clean`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Collections.html#run_passes_returns_clean).
[^key-coalesce]: [`key_changes_added_removed_cancels`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Deltas.html#key_changes_added_removed_cancels), [`key_changes_removed_added_replaces`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Deltas.html#key_changes_removed_added_replaces).
[^membership-precedes]: [`key_changes_membership_precedes_changed`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Deltas.html#key_changes_membership_precedes_changed).
[^reader-cap]: [`projection_reader_cap_resets`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Deltas.html#projection_reader_cap_resets).
[^positional-frame]: [`positional_frame_prefix_suffix`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Deltas.html#positional_frame_prefix_suffix).
*)
(*** hide ***)
mapStore.Dispose ()
store.Dispose ()
active.Dispose ()
graph.Dispose ()
