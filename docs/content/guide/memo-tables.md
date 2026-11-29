---
title: Memo tables
description: Bounded per-key reactive memoization with O(1) weighted LRU eviction, stamp cutoff, and passive disposal.
---

A `Memo<'T>` retains its last computed value even after disposal ([`disposed_memo_answers`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#disposed_memo_answers)). When a graph derives heavy payloads — parsed syntax trees, rendered buffers, query plans, or layout frames — across an open or large key space `'K`, keeping every value forever retains unbounded memory.

`MemoTable<'K, 'V>` memoizes a pure derivation `'K -> 'V` under an $O(1)$ intrusive LRU payload budget while keeping reactive dependency edges and downstream observer wiring live across payload eviction ([`memotable_inv_preserved`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#memotable_inv_preserved)).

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

Read a key with `table.Get key` (`MemoTable.get key table`), `table.TryGet key` (`MemoTable.tryGet key table`), or bind a pointwise descriptor inside any reactive computation expression with `MemoTable.at key table` and `MemoTable.tryAt key table`:

```fsharp
let firstToken (path: Signal<string>) (docs: MemoTable<string, ParsedDoc>) =
    memo {
        let! currentPath = path
        let! parsed = MemoTable.at currentPath docs
        return Array.tryHead parsed.Ast |> Option.defaultValue ""
    }
```

## Two cutoff tiers: stamps vs value comparers

When a resident payload is evicted to stay within `MaxWeight`, its per-key reactive slot stays wired into the graph. If an upstream signal later writes, the graph verifies whether the slot's output actually changed before waking downstream effects or memos. How an evicted slot answers that check depends on how the table was constructed:

| Factory / CE header | Retained when payload is evicted | Downstream cutoff after eviction |
| --- | --- | --- |
| `MemoTable.CreateByStamp` / `CreateByStampWeighted` (`stamp stampOf`) | Lightweight `'Stamp` (`8`–`32` bytes, e.g. content hash or revision) | **Exact**: recomputes `'Stamp`, drops the transient `'V` without storing it unless demanded, and suppresses downstream runs whenever the stamp is equal ([`recompute_evicted_cutoff_sound`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#recompute_evicted_cutoff_sound), [`resolve_check_evicted_cutoff_no_refill`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#resolve_check_evicted_cutoff_no_refill)). |
| `MemoTable.Create` / `CreateWeighted` (default or `comparer cmp`) | `0` payload bytes (no old `'V` retained) | **Resident-exact, evicted-conservative**: suppresses equal recomputations while resident; if an evicted slot's upstream source changes, downstream observers conservatively re-run and settle to the exact same state. |

:::tip Prefer `stamp` when downstream effects observe many keys
If `64` effects watch keys through an `8`-entry table and an upstream write leaves their hashes unchanged, `CreateByStamp` (`stamp`) runs **`0`** downstream effects, whereas `Create` (`comparer`) runs all `56` evicted readers because their old `'V` values were intentionally freed.
:::

## Entry budgets, weighted budgets and oversized values

Choose either a count budget (`maxEntries`, where every resident value has weight `1L`) or a custom weight budget (`maxWeight budget weigh`):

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

Two frames can occupy the same number of bytes and contain different pixels. Use byte length for the weight. Supply a stamp only when equal stamps guarantee interchangeable frames for every reader of the key.

- **Clean refill preserves graph state.** Reading a clean slot whose payload was evicted re-runs the pure body to reconstruct `'V` without perturbing observer announcements or reactive run counts ([`refill_clean_preserves_graph_and_unannounced`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#refill_clean_preserves_graph_and_unannounced)).
- **Pinned during nested reads.** A key being read is pinned on the evaluation stack until its `Get` / `TryGet` returns, so nested reads of other keys inside the same turn cannot evict or retire an active caller's slot ([`get_pin_survives_nested_eviction`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTableWitnesses.html#get_pin_survives_nested_eviction)).
- **Oversized values bypass storage cleanly.** When `weigh value > MaxWeight` (or `MaxEntries = 0`), the table returns the computed `'V` directly to the caller without double-evaluating the body and never retains it in the resident cache; negative weights clamp to `0L` ([`weigh_throw_and_clamp_contained`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTableWitnesses.html#weigh_throw_and_clamp_contained)).
- **Dormant slot retirement.** Unobserved (`ObserverCount = 0`), unpinned slots can be retired even while their payloads are resident. The dormant ring is bounded by `maxDormantNodes` (`maxDormant` in `memoTable`). Retiring excess dormant slots detaches their upstream edges so key churn over unbounded key spaces stays bounded in memory ([`memotable_retire_key_preserves_coherent`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#memotable_retire_key_preserves_coherent)).

Call `table.Evict key` (`MemoTable.evict key table`) to drop a specific unpinned idle payload on demand, or `table.Trim ()` (`MemoTable.trim table`) to enforce budgets immediately.

## Pure bodies and safe lazy slot creation

Like `createMemo`, a `MemoTable` body is **pure**: it may read any reactive source (and dynamically read other keys in the same or another `MemoTable`), but creating owned nodes (`createMemo`, `createEffect`, `onCleanup`, etc.) inside the body raises `InvalidOperationException` ([`memotable_body_pure_enforced`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#memotable_body_pure_enforced)).

Calling `table.Get key` from inside *another* pure `Memo<'T>` or `MemoTable` body is always allowed: lazy slot creation attaches to the table's captured scope rather than the caller's pure frame ([`memotable_create_slot_pure_caller_ok`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#memotable_create_slot_pure_caller_ok)).

## Cycle detection and recovery

Because keys can read other keys dynamically (for example, spreadsheet cells or module imports), a key may re-enter itself directly or mutually while active on the stack.

- **Default:** raises `CycleDetectedException` carrying the offending boxed `.Key` (surfaced as `Failed ex` by `TryGet` and `MemoTable.tryAt`).
- **With `onCycle`:** runs the supplied pure fallback `'K -> 'V` untracked and returns its value without poisoning valid outer keys, identically regardless of resident or evicted cache state ([`cycle_throw_and_recover_eviction_invariant`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTableWitnesses.html#cycle_throw_and_recover_eviction_invariant)).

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
                return deps |> List.sumBy table.Get
        }
    table
```

## Passive disposal

`MemoTable<'K, 'V>` implements `IDisposable` and attaches automatically to the enclosing `Owner` (such as a `createRoot` or `createMemoWith` scope) when created inside one.

Disposing a table is **passive** ([`memotable_dispose_passive_teardown`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.MemoTable.html#memotable_dispose_passive_teardown)):

1. Every slot detaches its upstream dependency edges, clears its cached `'V` and `'Stamp`, and zeroes `TotalWeight` and `SlotCount`.
2. Disposal does **not** synchronously notify or fault live downstream effects during teardown — an enclosing scope disposes its effects alongside the table cleanly.
3. Any subsequent call to `table.Get key` or `table.TryGet key` raises `ObjectDisposedException`.

## Performance

Instruction counts and allocation measurements for resident cache hits (`memotable-hit`), stamp vs value-comparer cutoff under eviction (`memotable-evict-cutoff`), and unbounded-key dormant churn (`memotable-churn`) are tracked on [Benchmarks → Memos](../benchmarks/memos.md) and [Instruction counts](../benchmarks/counters.md#later-scenarios).

## Multi-core incremental demand graphs (`Ranvier.Dag`)

`MemoTable<'K, 'V>` runs inside a single-owner `Ranvier.Graph`, tracking live reactive `Signal<'T>` and `Memo<'T>` reads with `Pending`/`Failed` boundary propagation and zero-allocation resident hits on both .NET and Fable.

When your workload is instead a **multi-core, pull-only demand pipeline** (such as a compiler frontend, static analyzer, or asset/build graph) that evaluates rules in parallel across worker fibers (`Fork`/`Join`), deduplicates concurrent in-flight keys, and cuts off downstream work via 128-bit content hashes and firewall projections, use the standalone [`Ranvier.Dag`](https://github.com/ranvier-org/Ranvier.Dag) package (`Ranvier.Dag` and `Ranvier.Dag.Traced` on NuGet). The two libraries complement each other cleanly: evaluate parallel batch queries in `Ranvier.Dag`, then publish settled outputs to a UI-thread `Ranvier.Graph` via `Graph.Dispatch` (see [Threading and dispatch](threading.md#multi-graph-and-parallel-topologies)).
