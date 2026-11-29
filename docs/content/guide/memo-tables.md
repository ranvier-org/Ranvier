---
title: Memo tables
description: Bounded per-key reactive memoization with O(1) weighted LRU eviction, stamp cutoff, and passive disposal.
---

A `Memo<'T>` retains its last computed value even after disposal ([`disposed_memo_answers`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#disposed_memo_answers)). When deriving heavy payloads — syntax trees, rendered buffers, query plans, or layout frames — across a large or open key space `'K`, retaining every value forever grows memory without bound.

`MemoTable<'K, 'V>` memoizes a pure derivation `'K -> 'V` under an $O(1)$ intrusive LRU budget while keeping reactive dependency edges and downstream observer wiring live across payload eviction ([`memotable_inv_preserved`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#memotable_inv_preserved)):

```fsharp
open Ranvier
open Ranvier.CE

type ParsedDoc = { Hash: uint64; Ast: string array }

let parseTable (revision: Signal<int>) (loadSource: string -> int -> ParsedDoc) =
    memoTable {
        maxEntries 64
        stamp (fun (doc: ParsedDoc) -> doc.Hash)
        let! path = memoTable.key
        and! rev = revision
        return loadSource path rev
    }
```

Choose the read surface that matches whether a missing key should allocate a slot or throw on `Pending`/`Failed`:

- **`table.Get key : 'V`** (`MemoTable.get key table`, bindable via `MemoTable.at key table`) — creates/evaluates the slot on demand, returning `'V` or raising on `Pending` / `Failed`.
- **`table.TryGet key : 'V voption`** (`MemoTable.tryGet key table`, bindable via `MemoTable.tryAt key table`) — tracked read when a **live slot** already exists (`ValueSome v`), or `ValueNone` untracked without creating a slot.
- **`table.TryRead key : Reading<'V>`** (`MemoTable.tryRead key table`, bindable via `tryRead (MemoTable.at key table)`) — non-throwing tracked read that creates/evaluates the slot on demand and returns `Ready v`, `Pending`, or `Failed ex`.

## Two cutoff tiers: stamps vs value comparers

When an entry's payload is evicted to stay within `MaxWeight`, its lightweight reactive slot remains wired into the graph. How an evicted slot answers a subsequent upstream write depends on its cutoff tier:

| Tier / CE header | Retained on eviction | Downstream cutoff after eviction |
| --- | --- | --- |
| `stamp stampOf` (`MemoTable.CreateByStamp*`, optional `stampComparer cmp`) | Lightweight `'Stamp` (`8`–`32 B`, e.g. content hash or length) | **Exact**: recomputes `'Stamp` and suppresses downstream observer runs whenever the stamp compares equal ([`recompute_evicted_cutoff_sound`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#recompute_evicted_cutoff_sound), [`resolve_check_evicted_cutoff_no_refill`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#resolve_check_evicted_cutoff_no_refill)). |
| Default or `comparer cmp` (`MemoTable.Create*`) | `0` payload bytes | **Resident-exact, evicted-conservative**: cuts off equal outputs while resident; evicted slots conservatively wake downstream readers on upstream change. |

Step through the timeline below: loading `"b"` and `"c"` into a `2`-entry table evicts `"a"` into its dashed stamp-retained state (`⌗7` for `"a:alpha"`). Writing `"bravo"` (same length `7`) verifies `"a"`'s stamp and cuts off the downstream effect without re-running it:

```fsharp map timeline
let suffix = signal { return "alpha" }
let cache =
    memoTable {
        maxEntries 2
        stamp (fun (s: string) -> s.Length)
        let! k = memoTable.key
        let! s = suffix
        return $"{k}:{s}"
    }
let mutable effectRuns = 0
effect {
    let! v = MemoTable.at "a" cache
    effectRuns <- effectRuns + 1
    printfn "%s" v
}

controls [
    button "Load b & c (evict a)" (fun () ->
        cache.Get "b" |> ignore
        cache.Get "c" |> ignore)
    |> expect "a's payload is evicted while b and c stay resident" (fun () ->
        cache.PeekResident "a" = ValueNone && cache.ResidentCount = 2 && effectRuns = 1)
    button "Same-length write (bravo)" (fun () ->
        suffix.Value <- "bravo")
    |> expect "Equal stamp (7) suppresses downstream effect re-run across eviction" (fun () ->
        effectRuns = 1)
]
```

## Entry budgets, weighted budgets and oversized values

Bound resident memory by entry count (`maxEntries n`, weight `1L` each) or byte/cost weight (`maxWeight budget weigh`), and optionally cap unobserved skeleton slots with `maxDormant n`:

```fsharp
let frameCache (scale: Signal<float>) (render: int -> float -> byte array) =
    memoTable {
        maxWeight (16L * 1024L * 1024L) (fun (bytes: byte array) -> int64 bytes.LongLength)
        maxDormant 256
        let! frameId = memoTable.key
        and! zoom = scale
        return render frameId zoom
    }
```

- **Clean refill:** reading an evicted clean slot reconstructs `'V` without perturbing observer announcements or reactive run counts ([`refill_clean_preserves_graph_and_unannounced`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#refill_clean_preserves_graph_and_unannounced)).
- **Stack pinning:** active keys stay pinned across nested `Get` / `TryRead` calls so inner lookups cannot evict an active caller's slot ([`get_pin_survives_nested_eviction`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTableWitnesses.html#get_pin_survives_nested_eviction)).
- **Oversized values & dormant retirement:** values with `weigh v > MaxWeight` (or `maxEntries 0`) return directly without evicting warm entries (retaining `'Stamp` when stamped; negative weights clamp to `0L`: [`weigh_throw_and_clamp_contained`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTableWitnesses.html#weigh_throw_and_clamp_contained)). Unobserved slots (`ObserverCount = 0`) beyond `maxDormant` detach upstream edges passively ([`memotable_retire_key_preserves_coherent`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#memotable_retire_key_preserves_coherent)). Call `table.Evict key` or `table.Trim ()` for explicit eviction, and `table.Dispose ()` (or enclosing `Owner` teardown) for passive disposal ([`memotable_dispose_passive_teardown`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#memotable_dispose_passive_teardown)).

`MemoTable` bodies run in `ScopeMode.Pure` ([`memotable_body_pure_enforced`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#memotable_body_pure_enforced)), while calling `table.Get` from inside another pure `memo` is always safe because lazy slots attach to the table's internal scope ([`memotable_create_slot_pure_caller_ok`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#memotable_create_slot_pure_caller_ok)).

## Cycle detection and recovery

Keys that depend on other keys dynamically (such as spreadsheet formulas or module imports) raise `CycleDetectedException` on re-entry by default, or recover cleanly via `onCycle` untracked without poisoning outer keys ([`cycle_throw_and_recover_eviction_invariant`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTableWitnesses.html#cycle_throw_and_recover_eviction_invariant)). Bind recursive lookups in Phase 1 with `for` + `let! v = MemoTable.at dep table` so every dynamic cell edge is tracked (avoiding `RAN016` untracked Phase-2 reads):

```fsharp
let evalCell (formulas: Map<string, Signal<string list>>) =
    let rec table: MemoTable<string, int> =
        memoTable {
            maxEntries 128
            onCycle (fun _ -> 0)
            let! cellId = memoTable.key
            match Map.tryFind cellId formulas with
            | None -> return 0
            | Some depsSig ->
                let! deps = depsSig
                let mutable sum = 0
                for dep in deps do
                    let! v = MemoTable.at dep table
                    sum <- sum + v
                return sum
        }
    table
```

## Complexity

| Operation | Time | Space / Allocation |
| --- | --- | --- |
| `Get` / `TryGet` / `TryRead` (clean resident hit) | $O(1)$ | `0 B` (intrusive LRU touch + edge track) |
| Miss, stale refresh, or clean refill | $O(\text{compute} + \text{deps} + \text{evicted})$ ($O(\text{deps})$ amortized) | Bounded by `MaxWeight` + `MaxDormantNodes` |
| Evicted `stamp` check on upstream write | $O(\text{compute} + \text{deps})$ | `0` downstream observer runs when `'Stamp` is equal |
| `Evict key` / `Trim ()` / passive `Dispose ()` | $O(1)$ evict; $O(\text{slots})$ trim or passive teardown | Releases all cached `'V` and `'Stamp` payloads |

See [Benchmarks → Memos](../benchmarks/memos.md) for `memotable-hit`, `memotable-evict-cutoff`, and `memotable-churn` instruction counts.

## Multi-core incremental demand graphs (Ranvier.Dag)

`MemoTable<'K, 'V>` runs inside a single-owner `Ranvier.Graph`, tracking live `Signal<'T>` and `Memo<'T>` reads with `Pending`/`Failed` propagation on both .NET and Fable. When your workload is a **multi-core, pull-only demand pipeline** (compiler frontends, static analyzers, or build graphs) evaluating rules in parallel via `Fork`/`Join` with 128-bit content-hash firewalls, pair [`Ranvier.Dag`](https://github.com/ranvier-org/Ranvier.Dag) with a UI-thread `Ranvier.Graph` via `Graph.Dispatch` (see [Streams and threading](streams-and-threading.md#multi-graph-and-parallel-topologies)).
