(**
---
title: Collection views and aggregates
description: Incremental filtered, sorted, paged, and grouped views and O(1) / O(log N) reactive aggregates over projections.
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
Collection views derive live `Projection` instances from an upstream [projection or `KeyedCollection.Rows`](collections.fsx), re-running user functions only for changed rows. Aggregates fold a projection into a `Memo<'S>` owned by the calling scope. Both require row memos and raise `NotSupportedException` on `createProjectionOnce`.

## Complexity

| Operator | Output | Sparse row edit / small delta cost | Dense burst / full reorder | Space |
| --- | --- | --- | --- | --- |
| `Projection.map`, `mapWith` | `Projection<'K, 'U>` | $O(1)$ per demanded changed row; $O(\Delta)$ key delta | $O(N)$ on reset | $O(N)$ |
| `Projection.filter`, `choose`, `partition` | `Projection` (or pair) | $O(\log N)$ Fenwick rank + `Keys` splice per flip ($O(1)$ `Some`→`Some` in `choose`) | $O(N)$ linear slot scan | $O(N)$ |
| `Projection.distinctBy` | `Projection<'K, 'V>` | $O(1)$ non-leader edit; $O(\log N)$ two-bucket + Fenwick splice on leader change | $O(N)$ bucket rebuild | $O(N)$ |
| `Projection.sortBy`, `sortByDescending` | `Projection<'K, 'V>` | $O(1)$ neighbour check if order holds; $O(\log N)$ binary search + slice shift per move | $O(N \log N)$ sort | $O(N)$ |
| `Projection.take`, `skip`, `sub` | `Projection<'K, 'V>` | $O(\text{window})$; shifting by $d$ creates/disposes at most $d$ rows | $O(\text{window})$ | $O(\text{window})$ |
| `Projection.groupBy` / `Grouping.aggregate` | `Grouping<'G, 'K, 'V>` / `Projection<'G, 'S>` | $O(1)$ untouched groups; $O(\lvert\text{src}\rvert + \lvert\text{dst}\rvert + G \log G)$ bucket move | $O(N + G)$ scan | $O(N + G)$ |
| `Projection.foldGroup`, `foldGroupBy`, `sumBy`, `countBy`, `exists`, `forall`, `tryAverageBy` (`averageBy`) | `Memo<'S>` | $O(1)$ inverse update (`subtract` old, `add` new); $O(\Delta)$ key delta | $O(N)$ (`NaN`/`Infinity` float fallback or reset) | $O(N)$ |
| `Projection.tryMinBy`, `tryMaxBy` (`minBy`, `maxBy`) | `Memo<'V option>` (`Memo<'V>`) | $O(1)$ when rank unchanged; $O(\log N)$ tournament tree sift on rank edit, removal, or tail append | $O(N)$ on non-tail insert or reorder | $O(N)$ |
| `Projection.tryFind`, `tryFindKey`, `tryPick` (`find`, `findKey`, `pick`) | `Memo<_ option>` (`Memo<_>`) | $O(1)$ non-flipping edit; $O(\log N)$ internal `filter`/`choose` Fenwick splice on flip | $O(N)$ | $O(N)$ |
| `Projection.fold` | `Memo<'S>` | $O(N)$ `folder` calls over cached values in `Keys` order (reads only changed rows) | $O(N)$ | $O(N)$ |
| `Projection.length`, `isEmpty`, `tryHead`, `tryLast`, `tryItem` (`head`, `last`, `item`) | `Memo<_>` | $O(1)$ (`length`/`isEmpty` ignore row edits; positional memos read only the indexed row) | $O(1)$ | $O(1)$ |

Per-row check cutoffs ([`row_slot_check_cutoff_skips_pass`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#row_slot_check_cutoff_skips_pass)), Fenwick rank splicing ([`filter_incremental_step_refines_scan`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#filter_incremental_step_refines_scan), [`fenwick_sum_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Collections.html#fenwick_sum_spec)), local sort reinsertion ([`sortview_insert_remove_refines_sort`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#sortview_insert_remove_refines_sort)), distinct bucket updates ([`distinct_bucket_update_refines_scan`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#distinct_bucket_update_refines_scan)), group moves ([`grouping_move_refines_scan`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#grouping_move_refines_scan)), tournament winner maintenance ([`tournament_winner_optimal_and_first`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#tournament_winner_optimal_and_first), [`tournament_point_update_refines_eval`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#tournament_point_update_refines_eval), [`sticky_holder_refines_extreme_scan`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#sticky_holder_refines_extreme_scan)), and direct row observers / companion disposal ([`direct_link_is_sources_add`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#direct_link_is_sources_add), [`adopt_companion_disposed_once`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Collections.html#adopt_companion_disposed_once)) are mechanically verified.

## Filtered, sorted, and paged views

- **Filtering & choosing:** `filter` keeps keys satisfying a predicate; `partition` splits a projection into matching and non-matching views over one shared predicate pass; `choose` unwraps `Some` values without waking `Keys` on `Some`-to-`Some` edits; `distinctBy` keeps the first key per projected bucket.
- **Sorting:** `sortBy` and `sortByDescending` preserve upstream order among equal sort keys, place `NaN` last on both .NET and Fable, and order `None` before `Some` (`after` in `sortByDescending`).
- **Mapping & paging:** `map` transforms changed rows lazily; `mapWith` runs once per key in a per-key scope and pairs with `row { ... }` to fuse external reactive inputs; `take`, `skip`, and `sub` track dynamic offset/count functions so a signal can drive paging.
- **Pending & failed rows:** Pending predicates or sort keys retain last settled membership/order (never-settled keys appear in `PendingKeys`); throwing predicates or sort keys exclude the key from `Keys` and raise on `Get` / `TryGet` of that view.
*)
type TaskItem = { Id: int; Title: string; Estimate: int; Done: bool }

let tasks =
    signal {
        return
            [
                { Id = 1; Title = "Spec"; Estimate = 3; Done = false }
                { Id = 2; Title = "Build"; Estimate = 5; Done = true }
                { Id = 3; Title = "Docs"; Estimate = 2; Done = false }
                { Id = 4; Title = "Release"; Estimate = 5; Done = false }
            ]
    }

let rows = createProjection (fun (t: TaskItem) -> t.Id) id (fun () -> tasks.Value)
let openRows = rows |> Projection.filter (fun t -> not t.Done)
let openEstimates = rows |> Projection.choose (fun t -> if t.Done then None else Some t.Estimate)
let byEstimate = openRows |> Projection.sortBy _.Estimate
let onePerEstimate = rows |> Projection.distinctBy _.Estimate
let doneSide, openSide = rows |> Projection.partition _.Done

let prefix = signal { return "Task" }

let rowBadges =
    openRows
    |> Projection.mapWith (fun id readTask ->
        row {
            let! t = readTask
            and! label = prefix
            return $"{label} #{id}: {t.Title} ({t.Estimate}h)"
        })

let page = signal { return 0 }
let visiblePage = byEstimate |> Projection.sub (fun () -> page.Value * 2) (fun () -> 2)

byEstimate.Keys, onePerEstimate.Keys, (doneSide.Keys, openSide.Keys), visiblePage.Keys, openEstimates.Get 1, rowBadges.Get 3
(**
```text
([|3; 1; 4|], [|1; 2; 3|], ([|2|], [|1; 3; 4|]), [|3; 1|], 3, "Task #3: Docs (2h)")
```

## Group rows

`Projection.groupBy` returns a `Grouping<'G, 'K, 'V>` (a `Projection<'G, Projection<'K, 'V>>`) ordered by each group's first upstream member. When a row changes group, it leaves its old inner view and joins its new one in a single pass while untouched groups stay asleep; emptied inner views are disposed, and never-settled or failed group keys appear in `UngroupedKeys` (`GroupOf key` queries a key's group).

`Grouping.aggregate` builds one aggregate `Memo<'S>` per active group inside that group's scope, disposing the memo if the group empties:
*)
let byDone = rows |> Projection.groupBy _.Done
let hoursByDone = byDone |> Grouping.aggregate (Projection.sumBy _.Estimate)

let openGroupHours =
    memo {
        let! hrs = Projection.tryAt false hoursByDone
        return ValueOption.defaultValue 0 hrs
    }

[ for flag in byDone.Keys -> flag, (byDone.Get flag).Keys ], hoursByDone.TryGet true, openGroupHours.Value
(**
```text
([(false, [|1; 3; 4|]); (true, [|2|])], ValueSome 5, 10)
```

## Incremental aggregates

Change one row's estimate, then remove another row. `sumBy` updates in $O(1)$ via inverse subtraction and addition, while `countBy` changes only when membership or predicate truth changes:
*)
(*** map replay code=collapsed ***)
let estimates = createSignal [ 1, 3; 2, 5; 3, 2 ]
let estimateRows = createProjection fst snd (fun () -> estimates.Value)
let estimateTotal = estimateRows |> Projection.sumBy id
let estimateCount = estimateRows |> Projection.countBy (fun _ -> true)
createEffect (fun () -> printfn "estimate = %d, tasks = %d" estimateTotal.Value estimateCount.Value)

controls
    [
        button "Estimate task 1 at 8" (fun () ->
            estimates.Value <-
                estimates.Value
                |> List.map (fun (key, estimate) -> key, (if key = 1 then 8 else estimate)))
        |> describe "One contribution grows by 5; membership stays at three tasks."
        |> expect "One contribution grows by 5; membership stays at three tasks." (fun () -> estimateTotal.Peek = 15 && estimateCount.Peek = 3)
        button "Remove task 2" (fun () ->
            estimates.Value <-
                estimates.Value
                |> List.filter (fun (key, _) -> key <> 2))
        |> describe "Removing the estimate of 5 leaves a total of 10 across two tasks."
        |> expect "Removing the estimate of 5 leaves a total of 10 across two tasks." (fun () -> estimateTotal.Peek = 10 && estimateCount.Peek = 2)
    ]
(**
- **Abelian inverse folds (`O(1)` per edit):** `foldGroup add subtract zero` and `foldGroupBy projection add subtract zero result` require `subtract (add s v) v = s` and return to `zero` when empty. `sumBy`, `countBy`, `exists` (`false` when empty), `forall` (`true` when empty), and `tryAverageBy` (`float`, `float32`, `decimal`; `averageBy` raises when empty) build on `foldGroupBy`.
- **Extremes, search, position, and general folds:** `tryMinBy` / `tryMaxBy` maintain a sticky-holder binary tournament winner tree in $O(\log N)$ (`minBy` / `maxBy` raise when empty). `tryFind`, `tryFindKey`, and `tryPick` return the first upstream match (`find`, `findKey`, `pick` raise). `length` and `isEmpty` track `Keys` alone, `tryHead` / `tryLast` / `tryItem` read a single position (`head` / `last` / `item` raise), and `fold` recomputes order-dependent results without an inverse in $O(N)$ over cached row values.
*)
let remainingHours = rows |> Projection.sumBy (fun t -> if t.Done then 0 else t.Estimate)
let doneCount = rows |> Projection.countBy _.Done
let anyDone = rows |> Projection.exists _.Done
let allDone = rows |> Projection.forall _.Done
let meanHours = rows |> Projection.tryAverageBy (fun t -> float t.Estimate)
let shortestId = rows |> Projection.tryMinBy _.Estimate |> Memo.map (Option.map _.Id)
let longestId = rows |> Projection.tryMaxBy _.Estimate |> Memo.map (Option.map _.Id)
let orderedIds = byEstimate |> Projection.fold (fun acc t -> acc @ [ t.Id ]) []
let totalCount = rows |> Projection.length
let topOpen = byEstimate |> Projection.tryHead |> Memo.map (Option.map fst)
let firstFiveHourKey = rows |> Projection.tryFindKey (fun t -> t.Estimate >= 5)

remainingHours.Value, doneCount.Value, (anyDone.Value, allDone.Value), meanHours.Value, (shortestId.Value, longestId.Value), orderedIds.Value, totalCount.Value, topOpen.Value, firstFiveHourKey.Value
(**
```text
(10, 1, (true, false), Some 3.75, (Some 3, Some 2), [3; 1; 4], 4, Some 3, Some 2)
```

External signals or memos read inside `add`, `subtract`, or `folder` are tracked and trigger an $O(N)$ re-fold of cached row values when they change; never create owned nodes inside aggregate callbacks (create them in the enclosing scope and read them inside):
*)
let hourlyRate = signal { return 100 }

let totalBudget =
    rows
    |> Projection.foldGroup
        (fun sum t -> sum + t.Estimate * hourlyRate.Value)
        (fun sum t -> sum - t.Estimate * hourlyRate.Value)
        0

let initialBudget = totalBudget.Value
hourlyRate.Value <- 150
initialBudget, totalBudget.Value
(**
```text
(1500, 2250)
```

Pending rows retain their last settled contribution until their next settle, while failed rows raise on aggregate reads and recover once settled. Disposing the aggregate `Memo<'S>` (or its enclosing scope) detaches all row observers and disposes any internal helper views.
*)
(*** hide ***)
active.Dispose ()
graph.Dispose ()
