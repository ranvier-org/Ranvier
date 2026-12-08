---
title: Overview
order: 1
---

Build fine-grained reactive state for .NET and Fable: store mutable state in **signals**, derive
cached values with **memos** and **memo tables**, and run side effects with **effects** and
**bindings**.

:::tip Async state travels on its own channel
A node waiting on an async dependency is **pending** (`Reading<'T>.Pending`{fsharp}). Readers can
suspend, retain their previous result, or catch loading and errors at a `boundary`{fsharp} —
independent of whether a cached value is stale.
:::

## Choose a starting point

<div class="rv-cards">
<a class="rv-card" href="/Ranvier/guide/getting-started/"><strong class="rv-card__title">Getting started</strong><p>Install NuGet packages, configure conditional <code>.Traced</code> builds with <code>$(RanvierSuffix)</code>, build your first <code>Ranvier.CE</code> graph, and run examples.</p></a>
<a class="rv-card" href="/Ranvier/guide/graph/"><strong class="rv-card__title">The graph</strong><p>Understand graph configuration, ambient activation (<code>graph { ... }</code> and <code>Activate</code>), automatic source graph inference, and threading requirements.</p></a>
<a class="rv-card" href="/Ranvier/guide/csharp/"><strong class="rv-card__title">C# and XAML</strong><p>Use <code>Ranvier.CSharp</code> delegates, LINQ operators, <code>INotifyPropertyChanged</code> / <code>INotifyDataErrorInfo</code> view models, and <code>ReactiveCommand</code>.</p></a>
<a class="rv-card" href="/Ranvier/guide/blazor-server/"><strong class="rv-card__title">Blazor Server</strong><p>Bind per-circuit graphs safely across render turns and thread-pool continuations with <code>ThreadAffinity.Serialised</code>.</p></a>
<a class="rv-card" href="/Ranvier/guide/fable/"><strong class="rv-card__title">Fable (JavaScript)</strong><p>Compile the shared F# engine to JavaScript with <code>dotnet fickl</code> and review promise, microtask, and equality differences from .NET.</p></a>
<a class="rv-card" href="/Ranvier/guide/tooling/"><strong class="rv-card__title">Editor tooling &amp; analyzers</strong><p>Run the declaration-incremental <code>ranvierautocomplete</code> LSP in Ionide with static reactive graph hints, <code>Ranvier.Analyzers</code>, and <code>rfs</code>.</p></a>
</div>

| Section | Guides |
| --- | --- |
| **Core concepts** | [The graph](graph.md) · [Lifetimes](lifetimes.md) · [Signals](signals.md) · [Memos and CE](memos-and-ce.md) · [Memo tables](memo-tables.md) · [Effects and bindings](effects-and-bindings.md) · [Editable and forms](editable-and-forms.md) · [Equality and timing](equality-and-timing.md) |
| **Async, streams & threading** | [Async and boundaries](async-and-boundaries.md) · [Streams and threading](streams-and-threading.md) · [Testing](testing.md) |
| **Collections** | [Collections](collections.fsx) · [Collection views and aggregates](collection-views-and-aggregates.fsx) · [Lookups and selectors](lookups-and-selectors.fsx) |
| **Extensions** | [Queries and mutations](queries.md) · [Integrations](integrations.md) (`Elmish`, `Dom`, `Wire`, `Mcp`) |
| **Diagnostics & reference** | [Editor tooling and analyzers](tooling.md) · [Tracing and journal](tracing-and-journal.md) · [Signal maps](signal-maps.md) · [Troubleshooting](troubleshooting.md) |

## Decision matrices

Jump straight to the side-by-side comparison table for your state shape:

| Decision matrix | Question it answers |
| --- | --- |
| [Graph activation vs inference](graph.md#what-infers-a-graph-vs-what-requires-activation) | When `Ranvier` infers `Graph`{fsharp} automatically from bound sources vs when `graph { ... }`{fsharp}, `Activate ()`{fsharp}, or `graph g`{fsharp} is required |
| [Single-value & async primitives](editable-and-forms.md#choosing-a-single-value-or-async-primitive) | When to pick a signal, read-only handle, memo, editable/draft field, async memo, stream, timed node, or boundary |
| [Keyed & collection primitives](collections.fsx#choosing-a-keyed-or-collection-primitive) | When to pick `KeyedCollection`{fsharp}, `Projection`{fsharp} + `row`{fsharp}, `Lookup`{fsharp} / `Selector`{fsharp}, `MemoTable`{fsharp}, or `Ranvier.Query` |
| [Cross-thread & cross-graph primitives](streams-and-threading.md#choosing-a-cross-thread-or-cross-graph-primitive) | When to pick `SignalPort`{fsharp}, `bridge`{fsharp}, `bindSignalTo`{fsharp} / `bindMemoTo`{fsharp}, `Graph.Dispatch`{fsharp}, or `AsyncSource.Settle`{fsharp} |

## Ecosystem

Architecture, scheduling invariants, and formal proofs are documented under
[Concepts](../concepts/index.md) and [Ecosystem](../concepts/ecosystem.md) (for a desktop
comparison, see [Ranvier or Adaptive for a desktop app?](../blog/desktop-adaptive.md)).

Sibling repositories host [Views](https://ranvier-org.github.io/Ranvier.View.NET/),
[Typed CSS](https://ranvier-org.github.io/Ranvier.Css.NET/),
[Persistence](https://ranvier-org.github.io/Ranvier.Persistence.NET/), and
[Multi-core DAGs](https://github.com/ranvier-org/Ranvier.Dag.NET).
