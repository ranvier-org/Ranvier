---
title: Getting started
order: 2
---

Install the package for your language or host, construct a `Graph`{fsharp}, and wire reactive state
with `Ranvier.CE`{fsharp} computation expressions or `Ranvier.CSharp` delegates.

## From NuGet

Runtime libraries target **`net10.0`** (recommended) and **`netstandard2.1`** (.NET 8/9 compatible;
omits `TimedClock.ofTimeProvider`{fsharp} and AOT annotations), and embed Fable sources compiled
with `dotnet fickl` (see [Fable](fable.md)).

| Package | Version | Purpose | Guide |
| --- | --- | --- | --- |
| `Ranvier` / `Ranvier.Traced` | `0.2.7` | Core graph, `Ranvier.CE`{fsharp}, signals, memos, memo tables, async, streams, collections, journal | [The graph](graph.md), [Memos and CE](memos-and-ce.md) |
| `Ranvier.CSharp` (`.Traced`) | `0.2.7` | C# delegates, LINQ operators, XAML `ReactiveBindings`{fsharp}, `ReactiveCommand`{fsharp} | [C#](csharp.md) |
| `Ranvier.Query` (`.Traced`) | `0.2.7` | Shared remote query cache, leases, staged mutations | [Queries](queries.md) |
| `Ranvier.Elmish` (`.Traced`) | `0.2.7` | MVU bridge (`Mvu`{fsharp}), selector memos, message journaling | [Integrations](integrations.md#elmish) |
| `Ranvier.Dom` / `Fable.Ranvier.Dom` (`.Traced`) | `0.1.2` | Shared WebKit-derived DOM contracts and host services (.NET + Fable) | [Integrations](integrations.md#reactive-dom) |
| `Ranvier.Wire` (`.Traced`) | `0.2.7` | Cross-target JSON wire codecs (.NET + Fable) with input bounds | [Integrations](integrations.md#wire-transport) |
| `Ranvier.Mcp` | source | Expose live graph snapshots, MVU messages, and trace tools over MCP | [Integrations](integrations.md#model-context-protocol) |
| `Ranvier.AutoComplete` / `Ranvier.FSharp.Agent` | `0.1.6` | Incremental F# LSP (`ranvierautocomplete`), Ionide `RanvierAnalysis`, and `rfs` CLI/MCP | [Editor tooling and analyzers](tooling.md) |
| `Ranvier.View` (+ `.Dom`, `.Anime`, `Ranvier.Analyzers`) | sibling | Reactive views, SSR/hydration, motion, and compile-time F# analyzers | [Ranvier.View](https://ranvier-org.github.io/Ranvier.View/) |
| `Ranvier.Css` (+ `.Bindings`, `.View`, `.Build`) | sibling | Typed CSS properties, composite utilities, static CSS extraction | [Ranvier.Css](https://ranvier-org.github.io/Ranvier.Css/) |
| `Ranvier.Persistence` (+ `.Marten`, `.KurrentDB`) | sibling | Persisted reactive inputs, snapshots, and journal restore | [Ranvier.Persistence](https://ranvier-org.github.io/Ranvier.Persistence/) |
| `Ranvier.Dag` | sibling | Multi-core content-addressed incremental demand graphs | [Ranvier.Dag](https://github.com/ranvier-org/Ranvier.Dag) |

::::tabs
:::tab F#
```bash
dotnet add package Ranvier
```
:::
:::tab C#
```bash
dotnet add package Ranvier.CSharp
```
:::
:::tab Queries & Elmish
```bash
dotnet add package Ranvier.Query
dotnet add package Ranvier.Elmish
```
:::
:::tab Conditional .Traced (.fsproj / .csproj)
```xml
<PropertyGroup>
  <RanvierTrace Condition="'$(RanvierTrace)' == '' and '$(Configuration)' == 'Debug'">true</RanvierTrace>
  <RanvierSuffix Condition="'$(RanvierTrace)' == 'true'">.Traced</RanvierSuffix>
  <DefineConstants Condition="'$(RanvierTrace)' == 'true'">$(DefineConstants);RANVIER_TRACE</DefineConstants>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Ranvier$(RanvierSuffix)" Version="0.2.7" />
</ItemGroup>
```
:::
::::

## Views and tooling

`Ranvier.View`, `Ranvier.View.Dom`, `Ranvier.View.Anime`, and `Ranvier.Analyzers` live in
[ranvier-org/Ranvier.View](https://github.com/ranvier-org/Ranvier.View) (`Fable.Ranvier.Anime`
lives in [ranvier-org/Ranvier.Anime](https://github.com/ranvier-org/Ranvier.Anime)). Their
[documentation](https://ranvier-org.github.io/Ranvier.View/) covers installation, the `Xantham.*`
feed, templates, server rendering, motion, and analyzer rules (`RAN001`–`RAN016`).

For declaration-incremental F# LSP checking, Ionide static reactive-graph hints
(`FSharp.ranvierAnalysis`), and `rfs`, see [Editor tooling and analyzers](tooling.md). Combine
views with [typed CSS](https://ranvier-org.github.io/Ranvier.Css/view/css/) and
[persisted inputs](https://ranvier-org.github.io/Ranvier.Persistence/guide/persistence/) when
building full browser or native apps.

## Native AOT and trimming

All packable runtime libraries (`Ranvier`, `Ranvier.CSharp`, `Ranvier.Elmish`, `Ranvier.Query`,
`Ranvier.Wire`, and `Ranvier.Dom`, plus their `.Traced` variants) carry trimming and Native AOT
annotations on `net10.0` and publish cleanly with `<PublishAot>true</PublishAot>`. CI publishes
traced and untraced Native AOT smoke apps with warnings as errors. View packages do not carry AOT
annotations.

Each runtime library ships an identical assembly under `<PackageId>.Traced` with the per-graph
event log compiled in. Define `<RanvierSuffix Condition="'$(RanvierTrace)' == 'true'">.Traced</RanvierSuffix>`
once (as in the tab above) so every `Ranvier*$(RanvierSuffix)` package switches dynamically without
duplicating `<PackageReference>` items (see [Tracing and journal](tracing-and-journal.md)).

In trimmed traced builds, payload previews format application values via `ToString`{fsharp} (up to
64 elements, 4 levels deep, 60 characters per line), so override `ToString`{fsharp} on custom
records or unions when diagnostic text matters.

## First graph

Open `Ranvier`{fsharp} and `Ranvier.CE`{fsharp}, then construct `use graph = new Graph ()`{fsharp}:

- **Root sources require an active graph:** wrap setup in `graph { ... }`{fsharp} (or
  `use _ = graph.Activate ()`{fsharp}) when creating root inputs such as `signal`{fsharp} and
  `createAsyncSource`{fsharp}, or when grouping writes in `batched { ... }`{fsharp}.

- **Derived builders infer their graph automatically:** `memo`{fsharp}, `effect`{fsharp},
  `boundary`{fsharp}, `asyncMemo`{fsharp}, `stream`{fsharp}, `editable`{fsharp}, `draft`{fsharp},
  and `bridge`{fsharp} resolve `source.Graph`{fsharp} directly from their Phase-1 `let!`{fsharp} /
  `and!`{fsharp} binds — even outside `graph { ... }`{fsharp} — and run their Phase-2
  `return`{fsharp} body with dependency tracking closed (see [The graph](graph.md)).

```fsharp
open Ranvier
open Ranvier.CE

use graph = new Graph ()

let qty, unitPrice =
    graph {
        return signal { return 1 }, createAsyncSource<int> ()
    }

// Outside `graph { ... }`: inferred from `qty` and `unitPrice`
let total =
    memo {
        let! q = qty
        and! p = unitPrice
        return q * p
    }

let summary =
    boundary {
        pending (fun _ -> "Quoting…")
        failed (fun ex _ -> $"Unavailable: {ex.Message}")
        let! t = total
        return $"Total: {t}"
    }

effect {
    let! text = summary
    printfn "%s" text
}

unitPrice.Settle 10 // prints: Total: 10

graph {
    batched {
        qty.Value <- 3
        unitPrice.Settle 8
    } // flushes once -> prints: Total: 24
}
```

Disposing `graph`{fsharp} tears down every node and runs registered `cleanup`{fsharp} actions. Step
through a minimal `signal`{fsharp} → `memo`{fsharp} → `effect`{fsharp} update on the live signal
map:

```fsharp map replay code=collapsed
let count = signal { return 1 }
let doubled = memo { let! c = count in return c * 2 }

effect {
    let! d = doubled
    printfn $"doubled = %d{d}"
}

controls [
    button "Set" (fun () -> count.Value <- 5)
    |> describe "The write refreshes doubled from 2 to 10."
    |> expect "The write refreshes doubled from 2 to 10." (fun () -> doubled.Peek = 10)
]
```

Next, explore [The graph](graph.md), [Lifetimes](lifetimes.md), [Signals](signals.md),
[Memos and computation expressions](memos-and-ce.md),
[Async and boundaries](async-and-boundaries.md), or [Collections](collections.fsx).

## Runnable examples

In this repository under [`examples/`](https://github.com/ranvier-org/Ranvier/tree/master/examples):

- **`examples/Ranvier.Query.Dictionary`** — multi-page dictionary navigation, scoped query leases,
  independent editor drafts, and post-navigation mutation reconciliation ([Queries](queries.md)).

- **`examples/Ranvier.Mcp.Sample`** — live cart state, Elmish commands, and traced
  `explain`/`node` diagnostics served over stdio MCP
  ([Integrations](integrations.md#model-context-protocol)).

- **`examples/Ranvier.FuncUI.Workload`** — desktop projection and per-row reactivity workload.

Browser UI playgrounds live in the
[Ranvier.View examples](https://ranvier-org.github.io/Ranvier.View/examples/), and incident
capture/replay is demonstrated in the
[shop replay recipe](https://ranvier-org.github.io/Ranvier.Persistence/guide/shop-replay/).

For full multi-project F# and C# desktop and console applications, clone
[Ranvier.Examples](https://github.com/shayanhabibi/Ranvier.Examples), which runs four complete
workflows both as self-checking console scenarios and as tabs of a shared Avalonia workbench:

| Workflow | Stack | Console target | Guides |
| --- | --- | --- | --- |
| Support workbench | F# | `run-fsharp-console` | [Async and boundaries](async-and-boundaries.md), [Editable and forms](editable-and-forms.md), [Queries](queries.md) |
| File processing | C# | `run-csharp-console` | [C#](csharp.md), [Streams and threading](streams-and-threading.md), [Equality and timing](equality-and-timing.md) |
| Data quality | F# | `run-data-console` | [Collections](collections.fsx), [Collection views](collection-views-and-aggregates.fsx), [Editable and forms](editable-and-forms.md) |
| Elmish expense review | F# + `Ranvier.Elmish` | `run-elmish-console` | [Integrations](integrations.md#elmish) |

```shell
git clone --recurse-submodules https://github.com/shayanhabibi/Ranvier.Examples.git
cd Ranvier.Examples
dotnet fsi --exec build.fsx -- build
dotnet fsi --exec build.fsx -- test
dotnet fsi --exec build.fsx -- run-fsharp-console
dotnet fsi --exec build.fsx -- run-csharp-desktop
```

Matching introductory order-pricing apps also run via
`dotnet run --project src/Ranvier.Examples.FSharp.Console -- intro` (and `.CSharp.Console`,
`.FSharp.Desktop -- --intro`, `.CSharp.Desktop -- --intro`). See
[Ranvier or Adaptive for a desktop app?](../blog/desktop-adaptive.md) for architectural trade-offs.
