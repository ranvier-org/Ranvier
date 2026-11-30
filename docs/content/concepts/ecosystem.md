---
title: Ecosystem
order: 4
---

Ranvier pairs fine-grained push-mark/pull-verify reactivity with a propagating [three-state async channel](architecture.md#three-state-channel) across .NET and [Fable](../fable/index.md), exposing both [`Ranvier.CE`](../guide/memos-and-ce.md) computation expressions for F# and delegate/XAML adapters in [`Ranvier.CSharp`](../guide/csharp.md).

## Packages

- **Core repository ([ranvier-org/Ranvier](https://github.com/ranvier-org/Ranvier)):** `Ranvier`{fsharp} and `Ranvier.Traced`{fsharp} (core graph, `Ranvier.CE`{fsharp}, `MemoTable`{fsharp}, [tracing and journal](../guide/tracing-and-journal.md)), [`Ranvier.CSharp`](../guide/csharp.md) (C# factories, `ReactiveBindings`{fsharp}, `ReactiveCommand`{fsharp}, `AsObservableCollection`{fsharp}), [`Ranvier.Query`](../guide/queries.md) (shared lease caching and mutation reconciliation), and [`Ranvier.Elmish`](../guide/integrations.md), [`Ranvier.Dom`](../guide/integrations.md), [`Ranvier.Wire`](../guide/integrations.md) (MVU bridge, shared DOM contracts, bounded JSON codecs).
- **[Ranvier.View](https://ranvier-org.github.io/Ranvier.View/) ([source](https://github.com/ranvier-org/Ranvier.View)):** reactive HTML/DOM templates, server rendering, hydration, anime.js motion, and F# analyzers (`RAN001`–`RAN016`).
- **[Ranvier.Css](https://ranvier-org.github.io/Ranvier.Css/) ([source](https://github.com/ranvier-org/Ranvier.Css)):** typed CSS rules, static extraction, and reactive view styles.
- **[Ranvier.Persistence](https://ranvier-org.github.io/Ranvier.Persistence/) ([source](https://github.com/ranvier-org/Ranvier.Persistence)):** persisted signals and keyed collections backed by Marten and KurrentDB.
- **[Ranvier.Dag](https://github.com/ranvier-org/Ranvier.Dag):** multi-core, content-addressed incremental demand graphs (`Session`{fsharp}, `Fork`{fsharp}/`Join`{fsharp}, 128-bit firewall hashes, weighted LRU eviction) for compilers and build pipelines; pairs with UI-thread `Ranvier.Graph`{fsharp} via `Graph.Dispatch`{fsharp}.

## Related libraries and tradeoffs

- **[FSharp.Data.Adaptive](https://fsprojects.github.io/FSharp.Data.Adaptive/):** adaptive sets (`aset`{fsharp}), maps (`amap`{fsharp}), and `alist`{fsharp} with a rich incremental operator algebra (compare side by side in the [desktop walkthrough](../blog/desktop-adaptive.md)). Ranvier trades full persistent-tree `alist`{fsharp} splicing ($O(\log N)$ Fenwick/tournament updates on filter, sort, and min/max; array copy on non-tail structural inserts — see [Collections](../guide/collections.fsx) and [Views and aggregates](../guide/collection-views-and-aggregates.fsx)) for hierarchical [ownership](contracts.md#ownership), bounded `MemoTable`{fsharp} eviction, and transparent `Pending`{fsharp}/`Failed`{fsharp} boundaries.
- **[R3](https://github.com/Cysharp/R3) and [System.Reactive](https://github.com/dotnet/reactive):** push event streams (`IObservable<'T>`{fsharp}) suited to discrete temporal pipelines; Ranvier settles derived state without diamond glitches and bridges external streams via [`stream { ... }`](../guide/streams-and-threading.md).
- **[SignalsDotnet](https://github.com/fedeAlterio/SignalsDotnet) and [Fable.Ripple](https://github.com/fable-hub/Fable.Ripple):** .NET MVVM signals and Fable-focused fine-grained DOM reactivity; both manage async loading explicitly per node rather than propagating a pending channel to boundaries.
- **[Solid 2](https://github.com/solidjs/solid/tree/next/documentation/solid-2.0):** inspired Ranvier's propagating pending channel and ownership model, with independent schedulers, APIs, and .NET/Fable targets.

## Diamonds without glitches

When two memos derive from one signal and a downstream node reads both, Ranvier marks readers first and pulls dependencies on demand so `d`{fsharp} runs **once** per write with consistent inputs:

```fsharp
open Ranvier
open Ranvier.CE

let a = signal { return 1 }
let b =
    memo {
        let! x = a
        return x + 1
    }
let c =
    memo {
        let! x = a
        return x * 10
    }
let d =
    memo {
        let! left = b
        and! right = c
        return left + right
    }

effect {
    let! total = d
    printfn "d = %d" total
}

a.Value <- 2   // logs d = 23 (after initial d = 12)
a.Value <- 3   // logs d = 34
```

By contrast, an unbuffered synchronous `Observable.CombineLatest(b, c, (+))`{fsharp} subscription over `BehaviorSubject<int>(1)`{fsharp} emits per leg (`12`{fsharp}, `13`{fsharp}, `23`{fsharp}, `24`{fsharp}, `34`{fsharp}), exposing transient states (`13`{fsharp}, `24`{fsharp}) where new `b`{fsharp} combines with stale `c`{fsharp}. Group related multi-signal updates in [`batched { ... }`](../guide/signals.md#batching-writes) so effects observe one atomic transition.

## Owners instead of hooks

Node identity in Ranvier belongs to the allocated object rather than a render-time hook call index. Owning bodies (`effect`{fsharp}, `boundary`{fsharp}, `memo { owning; ... }`{fsharp}) may create child computations inside `if`{fsharp} branches and `for`{fsharp} loops; each child attaches to the active [`Owner`](contracts.md#ownership) and is disposed in LIFO order before the body's next run, while signals and async sources live outside re-running bodies.

## Exploratory directions

- **`Ranvier.Mcp`{fsharp}:** experimental in-repo [MCP inspection bridge](../guide/integrations.md) over selected signals and Elmish messages (unpacked source experiment).
- **Sublinear persistent key storage:** eliminating `Keys`{fsharp} array shifts on arbitrary mid-collection structural inserts.
- **Selective branch tracing:** paying tracing overhead on opted-in subgraphs only ([#69](https://github.com/ranvier-org/Ranvier/issues/69)).
