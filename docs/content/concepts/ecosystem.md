---
title: Ecosystem
order: 4
---

Ranvier uses push-mark/pull-verify to track changes on .NET and [Fable](../guide/fable.md). Its
[three-state async channel](architecture.md#three-state-channel) propagates readiness and failures
on both targets.

F# callers can use [`Ranvier.CE`](../guide/memos-and-ce.md) computation expressions.
[`Ranvier.CSharp`](../guide/csharp.md) provides delegate and XAML adapters.

## Packages

| Repository | Packages | Scope |
| --- | --- | --- |
| [ranvier-org/Ranvier.NET](https://github.com/ranvier-org/Ranvier.NET) | `Ranvier`, [`Ranvier.CSharp`](../guide/csharp.md), [`Ranvier.Query`](../guide/queries.md), [`Ranvier.Elmish`](../guide/integrations.md), [`Ranvier.Dom`](../guide/integrations.md), [`Ranvier.Wire`](../guide/integrations.md) (+ `.Traced`) | Core reactive graph, `Ranvier.CE`{fsharp}, `MemoTable`{fsharp}, C# bindings, shared query cache, MVU bridge, DOM contracts, JSON codecs, and [tracing/journal](../guide/tracing-and-journal.md) |
| [ranvier-org/ranvier-fsharp](https://github.com/ranvier-org/ranvier-fsharp) | `Ranvier.AutoComplete`, `Ranvier.FSharp.Agent`, `Ranvier.FSharp.Checker`, `Ranvier.FSharp.Server` | Declaration-incremental F# LSP (`ranvierautocomplete`), Ionide `RanvierAnalysis`, and `rfs` CLI/MCP daemon ([Editor tooling](../guide/tooling.md)) |
| [Ranvier.View](https://ranvier-org.github.io/Ranvier.View.NET/) ([source](https://github.com/ranvier-org/Ranvier.View.NET)) | `Ranvier.View`, `Ranvier.View.Dom`, `Ranvier.Analyzers` | Reactive HTML/DOM templates, server rendering, hydration, motion, and compile-time F# analyzers (`RAN001`–`RAN016`) |
| [Ranvier.Css](https://ranvier-org.github.io/Ranvier.Css.NET/) ([source](https://github.com/ranvier-org/Ranvier.Css.NET)) | `Ranvier.Css`, `Ranvier.Css.View`, `Ranvier.Css.Build` | Typed CSS rules, static extraction, and reactive view styles |
| [Ranvier.Persistence](https://ranvier-org.github.io/Ranvier.Persistence.NET/) ([source](https://github.com/ranvier-org/Ranvier.Persistence.NET)) | `Ranvier.Persistence`, `.Marten`, `.KurrentDB` | Persisted signals and keyed collections backed by Marten and KurrentDB |
| [Ranvier.Dag](https://github.com/ranvier-org/Ranvier.Dag.NET) | `Ranvier.Dag` | Multi-core, content-addressed incremental demand graphs (`Session`{fsharp}, `Fork`{fsharp}/`Join`{fsharp}, 128-bit firewall hashes, weighted LRU eviction) |

## Related libraries and tradeoffs

| Library | Model & strengths | Tradeoff vs Ranvier |
| --- | --- | --- |
| [FSharp.Data.Adaptive](https://fsprojects.github.io/FSharp.Data.Adaptive/) | Persistent adaptive sets (`aset`{fsharp}), maps (`amap`{fsharp}), and sublinear `alist`{fsharp} splicing ([desktop comparison](../blog/desktop-adaptive.md)) | Ranvier uses array-backed `Keys`{fsharp} with $O(\log N)$ Fenwick/tournament views ([Collections](../guide/collections.fsx)), trading general mid-list splicing for hierarchical [ownership](contracts.md#ownership), bounded `MemoTable`{fsharp} eviction, and propagating `Pending`{fsharp}/`Failed`{fsharp} boundaries |
| [R3](https://github.com/Cysharp/R3) & [System.Reactive](https://github.com/dotnet/reactive) | Push event streams (`IObservable<'T>`{fsharp}) for discrete temporal pipelines | Ranvier settles derived state without diamond glitches and ingests external event streams via [`stream { ... }`](../guide/streams-and-threading.md) |
| [SignalsDotnet](https://github.com/fedeAlterio/SignalsDotnet) & [Fable.Ripple](https://github.com/fable-hub/Fable.Ripple) | .NET MVVM signals and Fable fine-grained DOM reactivity | Both manage async loading explicitly per node rather than propagating a three-state async channel to boundaries |
| [Solid 2](https://github.com/solidjs/solid/tree/next/documentation/solid-2.0) | JavaScript reactive graph with propagating async state and ownership | Inspired Ranvier's pending channel and owner model; Ranvier implements independent schedulers, APIs, and dual .NET/Fable targets |

## Diamonds without glitches

When two memos derive from one signal and a downstream node reads both, Ranvier marks readers
first and pulls dependencies on demand so `d`{fsharp} runs **once** per write with consistent
inputs:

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

By contrast, an unbuffered synchronous `Observable.CombineLatest(b, c, (+))`{fsharp} subscription
over `BehaviorSubject<int>(1)`{fsharp} emits per leg (`12`{fsharp}, `13`{fsharp}, `23`{fsharp},
`24`{fsharp}, `34`{fsharp}), exposing transient states (`13`{fsharp}, `24`{fsharp}) where new
`b`{fsharp} combines with stale `c`{fsharp}.

Group related multi-signal updates in [`batched { ... }`](../guide/signals.md#batching-writes) so
effects observe one atomic transition.

## Owners instead of hooks

Each allocated Ranvier node has its own identity, independent of render-time hook order. An owning
body (`effect`{fsharp}, `boundary`{fsharp}, or `memo { owning; ... }`{fsharp}) can create child
computations inside `if`{fsharp} branches and `for`{fsharp} loops.

Each child attaches to the active [`Owner`](contracts.md#ownership). Before the body's next run,
the owner disposes its children in LIFO order. Signals and async sources live outside re-running
bodies.

## Exploratory directions

- **`Ranvier.Mcp`{fsharp}:** experimental in-repo
  [MCP inspection bridge](../guide/integrations.md) over selected signals and Elmish messages
  (unpacked source experiment).

- **Sublinear persistent key storage:** eliminating `Keys`{fsharp} array shifts on arbitrary
  mid-collection structural inserts.

- **Selective branch tracing:** paying tracing overhead on opted-in subgraphs only
  ([#69](https://github.com/ranvier-org/Ranvier.NET/issues/69)).
