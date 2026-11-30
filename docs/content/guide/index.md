---
title: Overview
order: 1
---

Build fine-grained reactive state for .NET and Fable: store mutable state in **signals**, derive cached values with **memos** and **memo tables**, and run side effects with **effects** and **bindings**.

:::tip Async state travels on its own channel
A node waiting on an async dependency is **pending** (`Reading<'T>.Pending`{fsharp}). Readers can suspend, retain their previous result, or catch loading and errors at a `boundary`{fsharp} — independent of whether a cached value is stale.
:::

## Choose a starting point

- **Setup & first graph:** [Getting started](getting-started.md) covers NuGet packages, `.Traced` variants, Native AOT, your first `Ranvier.CE`{fsharp} graph, and runnable examples. For a desktop workflow comparison, see [Ranvier or Adaptive for a desktop app?](../blog/desktop-adaptive.md).
- **C# & Blazor:** [C#](csharp.md) covers `Ranvier.CSharp` delegates, LINQ combinators, XAML `ReactiveBindings`{fsharp}, and `ReactiveCommand`{fsharp}; [Blazor Server](blazor-server.md) covers `ThreadAffinity.Serialised`{fsharp} circuits. For JavaScript differences, see [Fable](../fable/index.md).
- **Core concepts:** [Lifetimes](lifetimes.md) (`Graph`{fsharp}, `Owner`{fsharp}, `root`{fsharp}, `cleanup`{fsharp}), [Signals](signals.md) (`Signal`{fsharp}, `ReadOnlySignal`{fsharp}, `SignalPort`{fsharp}), [Memos and computation expressions](memos-and-ce.md), [Memo tables](memo-tables.md), [Effects and bindings](effects-and-bindings.md), [Editable values and forms](editable-and-forms.md), and [Equality and timing](equality-and-timing.md).
- **Async, streams & threading:** [Async and boundaries](async-and-boundaries.md), [Streams and threading](streams-and-threading.md), and [Testing](testing.md).
- **Collections:** [Collections](collections.fsx), [Collection views and aggregates](collection-views-and-aggregates.fsx), and [Lookups and selectors](lookups-and-selectors.fsx).
- **Extensions:** [Queries and mutations](queries.md) (`Ranvier.Query`) and [Integrations](integrations.md) (`Ranvier.Elmish`, `Ranvier.Dom`, `Ranvier.Wire`, `Ranvier.Mcp`).
- **Diagnostics:** [Tracing and journal](tracing-and-journal.md), [Signal maps](signal-maps.md), and [Troubleshooting](troubleshooting.md).

## Decision matrices

Not sure which primitive fits your state shape? Jump straight to one of the three comparison tables:

1. [Single-value & async primitives](editable-and-forms.md#choosing-a-single-value-or-async-primitive) — `Signal`{fsharp}, `ReadOnlySignal`{fsharp}, `Memo`{fsharp}, `Editable`{fsharp} vs `Draft`{fsharp}, `AsyncSource`{fsharp}, `AsyncMemo`{fsharp}, `StreamMemo`{fsharp}, `Timed`{fsharp}, and `Boundary`{fsharp}.
2. [Keyed & collection primitives](collections.fsx#choosing-a-keyed-or-collection-primitive) — `KeyedCollection`{fsharp}, `Projection`{fsharp} + `row`{fsharp}, `Lookup`{fsharp} / `Selector`{fsharp}, `MemoTable`{fsharp}, and `Ranvier.Query`.
3. [Cross-thread & cross-graph primitives](streams-and-threading.md#choosing-a-cross-thread-or-cross-graph-primitive) — `SignalPort`{fsharp}, `bridge`{fsharp}, `bindSignalTo`{fsharp} / `bindMemoTo`{fsharp}, `Graph.Dispatch`{fsharp} / `dispatch`{fsharp}, and `AsyncSource.Settle`{fsharp}.

## Ecosystem

Architecture, scheduling invariants, and formal proofs are documented under [Concepts](../concepts/index.md) and [Ecosystem](../concepts/ecosystem.md). Sibling repositories host [Views](https://ranvier-org.github.io/Ranvier.View/), [Typed CSS](https://ranvier-org.github.io/Ranvier.Css/), [Persistence](https://ranvier-org.github.io/Ranvier.Persistence/), and [Multi-core DAGs](https://github.com/ranvier-org/Ranvier.Dag).
