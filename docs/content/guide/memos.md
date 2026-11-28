---
title: Memos
---

`createMemo compute` returns a `Memo<'T>`, a derived value that recomputes when something it read
has changed. A memo is lazy: it runs on its first read, and its `Status` is `Uninitialized` until
then. `compute` receives the memo's [previous value](#the-previous-value); the examples before this section ignore it
with `fun _ ->`.

`Peek` returns the last computed value untracked, as stored, even when the memo is stale.
Use `untrack (fun () -> memo.Value)` for a current value without recording a dependency;
see [Untrack](untrack.md).

Writes leave this unobserved memo stale. **Peek** prints its stored value; **Read** refreshes it.
Watch the memo's run count as you step through the replay.

```fsharp map replay code=collapsed
let count = createSignal 1
let doubled = createMemo (fun _ -> count.Value * 2)
doubled.Value |> ignore

controls [
    button "Write 5" (fun () -> count.Value <- 5)
    |> describe "The write leaves doubled stale; its stored value is still 2."
    |> expect "The write leaves doubled stale; its stored value is still 2." (fun () -> doubled.Peek = 2)
    button "Peek" (fun () -> printfn "stored = %d" doubled.Peek)
    |> describe "Peek returns the stored 2 without running the memo."
    |> expect "Peek returns the stored 2 without running the memo." (fun () -> doubled.Peek = 2)
    button "Read" (fun () -> printfn "current = %d" doubled.Value)
    |> describe "Reading doubled refreshes it to 10."
    |> expect "Reading doubled refreshes it to 10." (fun () -> doubled.Peek = 10)
]
```

### Glitch-free

For well-behaved synchronous graphs (`well_behaved_program`), propagation is glitch-free ([`glitch_free_read`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.WholeGraph.html#glitch_free_read), [`convergence`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.WholeGraph.html#convergence)). In a diamond, where two memos read one signal and an effect reads both
memos, the effect runs once per write and always sees both memos at the same write. One exception: a memo
over a projection's keys or rows, or over a lookup's `Get`, read inside a `batch` or in a body after its own
write, can hold the value from before the write until the flush. See
[Laziness](projections.fsx#laziness) and [Lookups](lookups.fsx).

::::details Test your understanding

```fsharp
let a = createSignal 1
let plusOne = createMemo (fun _ -> a.Value + 1)
let timesTen = createMemo (fun _ -> a.Value * 10)
let seen = ResizeArray ()
createEffect (fun () -> seen.Add (plusOne.Value, timesTen.Value))
// How many values does seen have? What are the values?
a.Value <- 2
// How about now?
a.Value <- 3
// And now?
```

:::details Answers

1. `[(2, 10)]`
2. `[(2, 10); (3, 20)]`
3. `[(2, 10); (3, 20); (4, 30)]`

:::
::::

A memo read by several effects recomputes once per write.

::::details Test your understanding

```fsharp
let a = createSignal 1

let shared = createMemo (fun _ -> a.Value * 100)
// 1. How many times has shared run?
createEffect (fun () -> shared.Value |> ignore)
// 2. What about now?
createEffect (fun () -> shared.Value |> ignore)
// 3. and now?
a.Value <- 2
// 4. and now?
a.Value <- 3
// 5. and now?
```
:::details Answers
1. `0`
2. `1`
3. `1`
4. `2`
5. `3`
:::
::::

:::tip Visualise the tests above

```fsharp map replay code=collapsed
let value = createSignal 1
let plusOne = createMemo (fun _ -> value.Value + 1)
let timesTen = createMemo (fun _ -> value.Value * 10)
let seen = createMemo(fun _ -> plusOne.Value, timesTen.Value)
createEffect (fun () -> seen.Value |> ignore) // pull

let shared = createMemo (fun _ -> value.Value * 100)
createEffect (fun () -> shared.Value |> ignore)
createEffect (fun () -> shared.Value |> ignore)

controls [
    button "Set2" (fun _ -> value.Value <- 2)
    |> describe "Both branches settle before the shared reader observes the new pair."
    |> expect "Both branches settle before the shared reader observes the new pair." (fun () -> seen.Peek = (3, 20))
    button "Set3" (fun _ -> value.Value <- 3)
    |> describe "The shared memo runs once even though two effects read it."
    |> expect "The shared memo runs once even though two effects read it." (fun () -> seen.Peek = (4, 30) && shared.Peek = 300)
]
```
:::

### Pure and owning memos

:::info Pure

`createMemo` is a pure derivation. Its body may read anything and create signals, **but creating an
owned node** (a memo, effect, async value, boundary, root, projection, lookup or `onCleanup`) **fails**
the run with `InvalidOperationException`.

`untrack` blocks are included, and the run fails even when the body catches the exception ([`memo_scope_violation_returns`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#memo_scope_violation_returns)).
:::

:::tip Owning
`createMemoWith` is the owning memo. The **nodes and cleanups its body creates belong to the run
that created them**: they are disposed in reverse acquisition order before the next run and when the memo is disposed ([`dispose_reverse_order`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#dispose_reverse_order)).

A __read__ of the memo from one of those cleanups returns the __previous__ value.
:::

::::details Test your understanding

How many times does a string with `"release"` print?

```fsharp
let owningLog =
    use graph = new Graph ()
    use _ = graph.Activate ()
    let user = createSignal "ada"
    let log = ResizeArray ()

    let greeting =
        createMemoWith (fun _ ->
            let name = user.Value
            onCleanup (fun () -> log.Add $"release {name}")
            $"hello {name}")

    log.Add greeting.Value
    user.Value <- "grace"
    log.Add greeting.Value
    greeting.Dispose ()
    List.ofSeq log

owningLog |> List.iter (printfn "%s")
```

:::details Answer

`2`

```text
hello ada
release ada
hello grace
release grace
```

:::
::::

Construct `Memo (graph, compute)` directly for a pure memo, and `Memo (graph, compute, true)` for
an owning one. `createAsync` and `createAsyncWith` split the same way, as do `createAsyncWithPolicy` and
`createOwningAsyncWithPolicy`, and a boundary always owns
the nodes its body creates.

An owning computation replaces the nodes its body creates on every re-run. An async value created and
read in the same body restarts its flight each time it settles, and never settles. Create it outside
and read it inside; see
[Troubleshooting](troubleshooting.md#a-boundary-shows-its-fallback-forever-and-starts-a-flight-on-every-settle).

An owning memo's cleanups run untracked, whichever computation read the memo: a signal read by a
cleanup never becomes a dependency of the reader. A node created by a cleanup belongs to the memo
and is disposed before its next run.

The body runs once per discharge. A cleanup that writes one of the memo's sources and then reads
the memo runs the body at that read, and that run is the re-run: the memo holds one run's nodes.

### The previous value

`compute` receives the value the memo last published. Use it to accumulate a total, keep a running
maximum, or reuse part of a previous result.

The callback has type `'T voption -> 'T`:

- `ValueNone` on the first run.
- `ValueSome previous` after a value has been published. This is the same value `Peek` returns.

A total advances **once per run**, using the inputs read in that run. Several writes in a batch,
or before an unobserved memo is read, contribute only their final values.

Compare a single write with two writes in a batch. The total adds `10`, then adds only the
batch's final `2`.

```fsharp map replay code=collapsed
let amount = createSignal 5
let total = createMemo (fun previous -> ValueOption.defaultValue 0 previous + amount.Value)
createEffect (fun () -> printfn "total = %d" total.Value)

controls [
    button "Add 10" (fun () -> amount.Value <- 10)
    |> describe "The memo adds 10 to its previous total of 5."
    |> expect "The memo adds 10 to its previous total of 5." (fun () -> total.Peek = 15)
    button "Batch 1 then 2" (fun () -> batch (fun () -> amount.Value <- 1; amount.Value <- 2))
    |> describe "Only the batch's final 2 is added to the previous total of 15."
    |> expect "Only the batch's final 2 is added to the previous total of 15." (fun () -> total.Peek = 17)
]
```

::::details Test your understanding

What totals does the effect see? How many times does the memo run?

```fsharp
let totals, totalRuns =
    use graph = new Graph ()
    use _ = graph.Activate ()
    let amount = createSignal 5
    let total = createMemo (fun prev -> ValueOption.defaultValue 0 prev + amount.Value)
    let seen = ResizeArray ()
    createEffect (fun () -> seen.Add total.Value)

    amount.Value <- 10

    batch (fun () ->
        amount.Value <- 1
        amount.Value <- 2)

    List.ofSeq seen, total.Runs

printfn "totals seen: %A, runs: %d" totals totalRuns
```

:::details Answer

```text
totals seen: [5; 15; 17], runs: 3
```

The first run adds `5`. The next adds `10`. The batch contributes `2`, so the total becomes `17`;
the intermediate `1` is never added.

:::
::::

Returning the previous value unchanged triggers an [equality cutoff](#equality-cutoff): readers
do not re-run just because the memo ran.

::::details Test your understanding

The memo below keeps the highest reading so far. Which values does the effect see? Does the memo
run for readings that leave the maximum unchanged?

```fsharp
let highs, highestRuns =
    use graph = new Graph ()
    use _ = graph.Activate ()
    let reading = createSignal 20

    let highest =
        createMemo (fun prev ->
            match prev with
            | ValueSome best when best >= reading.Value -> best
            | _ -> reading.Value)

    let seen = ResizeArray ()
    createEffect (fun () -> seen.Add highest.Value)

    for r in [ 18; 25; 22; 19 ] do
        reading.Value <- r

    List.ofSeq seen, highest.Runs

printfn "highs seen: %A, memo runs: %d" highs highestRuns
```

:::details Answer

```text
highs seen: [20; 25], memo runs: 5
```

The memo runs initially and for all four writes. The effect sees only `20` and `25`, because the
other runs return the previous maximum.

:::
::::

:::details Reusing part of a previous result

A new value that reuses parts of the previous one wakes the memo's readers. A memo that selects
a reused part can cut off propagation there.
:::

:::details Pending sources, failures and owned nodes

A run that suspends on a pending source, or fails, publishes nothing. The next run receives the
same previous value. Writes made while a source is pending are folded together once, by the run
that completes.

With `createMemoWith`, the previous run's nodes are disposed before `compute` runs, including any
nodes held in the previous value.
:::

:::details Cost of passing the previous value

On .NET the previous-value argument uses a struct option. Under Fable, option representation
depends on the value: null and nested option values can require wrappers, so passing a generic
previous value is not an allocation-free guarantee across targets.

Historical measurements found changes within the reports' 5% noise threshold for a four-memo
chain. See the [counter methodology and follow-up](../benchmarks/counters.md#fable-core-follow-up)
for commits, instruction counts and allocation measurements.
:::

:::tip Accumulate in a memo
Effects take `unit -> unit`. If an effect needs an accumulated value, keep it in a memo and read
that memo from the effect.
:::

## Compute from a settled key

When a search box changes, whitespace edits may leave the query unchanged. Track the trimmed query and do the
work only when that key changes.

```fsharp
let searchLabel (query: Signal<string>) =
    createMemoOn (fun () -> query.Value.Trim()) (sprintf "Results for %s")
```

`read` runs with tracking open and must be pure. `compute` runs with tracking closed. Reads inside `compute`
add no dependencies. A synchronously thrown `NotReadyException` there fails the memo with
`InvalidOperationException`. If `read` goes pending or fails, the memo exposes that state and keeps the
previous key and computation outcome. Recovery to an equal key reuses the outcome.

| Computation | Graph output equality | Explicit output equality |
| --- | --- | --- |
| Pure | `createMemoOn read compute` | `createMemoOnWithComparer cmp read compute` |
| Owns children and cleanups | `createMemoWithOn read compute` | `createOwningMemoOnWithComparer cmp read compute` |

Input keys use the graph's equality policy in all four functions. An owning computation keeps its scope until
an unequal key settles or the node is disposed, even when two successive outputs compare equal.

## Compose existing nodes

| Operation | Signal input | Memo input | Result |
| --- | --- | --- | --- |
| Transform a value | `Signal.map f s` | `Memo.map f m` | A pure memo with a closed mapping function |
| Combine independent values | `Signal.map2 f a b` | `Memo.map2 f a b` | A pure memo of `f left right` |
| Pair independent values | `Signal.zip a b` | `Memo.zip a b` | A memo of an F# tuple |
| Follow a selected memo | `Signal.bind choose s` | `Memo.bind choose m` | A memo that follows the selected inner memo until the outer key changes |

The operators use the input's graph. Paired sources and a selected inner memo must share that graph. Binary
reads propagate pending and failure in left-to-right order. The bind callback runs untracked and can create
children owned for the lifetime of the settled key. An inner update leaves that selection in place.

```fsharp
let total (price: Signal<decimal>) (quantity: Signal<int>) =
    Signal.map2 (fun p q -> p * decimal q) price quantity
    |> Memo.map (sprintf "Total %M")
```

A chain such as `s |> Signal.map normalize |> Memo.map format` can fuse when the intermediate is unread,
unobserved and unclaimed, the owner is shared, and tracing and journaling are inactive. If `normalize`
produces an equal value, `format` stays asleep. Inspecting or sharing the intermediate materializes its node.
Pending state and the originating stage of a failure remain visible.

For an optional lookup, `createOptionMemo select` keeps the same `Some` instance while its payload compares
equal. See [selecting one element](collection-updates.fsx#selecting-one-element). The
[`memo` computation expression](computation-expressions.md#memos-and-effects) expresses maps, independent
inputs and switches with binds.

## Equality cutoff

When a memo recomputes to a value equal to its cached result, downstream readers are not re-run
([`cutoff`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#cutoff), [`check_cutoff_settled`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Check.html#check_cutoff_settled)): their pending checks resolve clean once every dependency settles unmoved
([`resolve_clean_unmoved`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Check.html#resolve_clean_unmoved)). See [Signals — Equality](signals.fsx#equality) for the interactive signal-and-memo
cutoff replay, and [Equality](equality.md) for policies and `WithComparer` factories.



## Dynamic dependencies

A memo or effect tracks its reads afresh on every run (`run` without nested self-reentry: [`run_end_edges_are_latest_reads`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#run_end_edges_are_latest_reads)). If a branch stops reading a source, that
source stops triggering the computation ([`sources_end_run_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.SourceList.html#sources_end_run_spec)). Taking the branch again restores the dependency.

Reading the same source twice in one run records one dependency ([`sources_no_duplicate_edge`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.SourceList.html#sources_no_duplicate_edge), [`observer_held_once`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.SourceList.html#observer_held_once)).

::::details Test your understanding

The effect initially reads `first`. Which writes add an entry to the log after it switches to
`second`? What happens when it switches back?

```fsharp
let branchLog =
    use graph = new Graph ()
    use _ = graph.Activate ()
    let useFirst = createSignal true
    let first = createSignal "a"
    let second = createSignal "x"
    let log = ResizeArray ()
    createEffect (fun () -> log.Add (if useFirst.Value then first.Value else second.Value))

    useFirst.Value <- false // now reads `second`
    first.Value <- "b" // not read by the last run: no re-run
    second.Value <- "y"
    useFirst.Value <- true // reads `first` again
    first.Value <- "c"
    List.ofSeq log

printfn "%A" branchLog
```

:::details Answer

```text
["a"; "x"; "y"; "b"; "c"]
```

Writing `"b"` to `first` adds nothing while the effect reads `second`. Switching back reads that
stored `"b"` and restores the dependency on `first`.

:::
::::

Toggle the branch to move the effect's edge between `first` and `second`. A write to the source off the branch wakes nothing.

```fsharp map replay code=collapsed
let useFirst = createSignal true
let first = createSignal "a"
let second = createSignal "x"
let mutable effectRuns = 0
createEffect (fun () ->
    effectRuns <- effectRuns + 1
    printfn "%s" (if useFirst.Value then first.Value else second.Value))

controls [
    button "Toggle branch" (fun () -> useFirst.Value <- not useFirst.Value)
    |> describe "The effect switches its dependency from first to second."
    |> expect "The effect switches its dependency from first to second." (fun () -> effectRuns = 2)
    button "Write first" (fun () -> first.Value <- first.Value + "!")
    |> describe "first is no longer a dependency, so its write leaves the effect alone."
    |> expect "first is no longer a dependency, so its write leaves the effect alone." (fun () -> effectRuns = 2)
    button "Write second" (fun () -> second.Value <- second.Value + "!")
    |> describe "second is now a dependency, so its write runs the effect."
    |> expect "second is now a dependency, so its write runs the effect." (fun () -> effectRuns = 3)
]
```

### Read a disposed memo

A disposed memo keeps its last computed value ([`disposed_memo_answers`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#disposed_memo_answers)). It detaches its upstream edges, stops recomputing and stops waking its readers,
even if it was stale when disposed ([`disposed_memo_no_refresh`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Check.html#disposed_memo_no_refresh), [`disposed_no_edges_new_graph`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#disposed_no_edges_new_graph)).

::::details Test your understanding

The source changes from `1` to `2`, but the memo is disposed before another read. What value does
it keep? How many times has it run?

```fsharp
let disposedValue, disposedRuns =
    use graph = new Graph ()
    use _ = graph.Activate ()
    let source = createSignal 1
    let tenfold = createMemo (fun _ -> source.Value * 10)
    tenfold.Value |> ignore
    source.Value <- 2
    tenfold.Dispose ()
    tenfold.Value, tenfold.Runs

printfn "value after disposal: %d, runs: %d" disposedValue disposedRuns
```

:::details Answer

```text
value after disposal: 10, runs: 1
```

Disposal keeps the stored `10`; it does not refresh the memo to `20`.

:::
::::

:::tip Bounded per-key memoization
When deriving large payloads across many keys under a memory budget — or releasing cached values on eviction and
disposal — use a [`MemoTable<'K, 'V>`](memo-tables.md) (`memoTable { ... }`) instead of retaining one `Memo<'V>` per key.
:::

## Performance

Instruction counts for memo chains and diamonds, compared with other libraries and followed across commits, are on
[Benchmarks → Memos](../benchmarks/memos.md#ci-instruction-counts).
