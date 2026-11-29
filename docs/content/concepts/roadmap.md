---
title: Roadmap
order: 6
---

The guide describes current source. See [Installation](../guide/installation.md) for package
versions and builds. Exploratory items below have no delivery schedule.

## Implemented in current source

- **Reactive graph:** signals, lazy memos, bounded [memo tables](../guide/memo-tables.md), effects,
  equality cutoffs and fixed-source bindings. See [Getting started](../guide/getting-started.md),
  [Equality](../guide/equality.md) and [Bindings](../guide/bindings.md). For multi-core content-addressed
  demand pipelines, see standalone [Ranvier.Dag](https://github.com/ranvier-org/Ranvier.Dag) (`0.1.0`).
- **Ownership:** roots and owning computations dispose children and cleanups in reverse acquisition
  order. [Contracts](contracts.md) covers lifetime, failure propagation and thread access.
- **Async state:** pending propagation, boundaries, async sources, task flights with per-node
  policies and restarting stream memos. [Async and pending](../guide/async-and-pending.md)
  links the individual APIs. [Timed values](../guide/timing.md) control admission independently.
- **Collections:** keyed and index projections, direct edits, lookups, selectors, views and aggregates.
  Change readers have bounded independent cursors and reset recovery. See
  [Collections](../guide/collections.fsx) and [Aggregates](../guide/aggregates.fsx) for contracts and costs.
- **Editable state:** [editable values](../guide/editable.md), [drafts](../guide/drafts.md) and
  [forms](../guide/forms.md), plus an [MVU bridge](../guide/elmish.md) over selector memos.
- **Remote data:** [Ranvier.Query](../guide/queries.md) shares acquired query leases, retains refresh
  data and reconciles mutation receipts across loaded queries.
- **Persistence and replay:** [persisted inputs](https://ranvier-org.github.io/Ranvier.Persistence/guide/persistence/) restore signals and
  collections; the [input journal](../guide/journal.md) records external inputs for diagnostic
  replay and re-enactment. Read the restore limitations before combining snapshots and journal tails.
- **Diagnostics:** [tracing](../guide/tracing.md) records node creation, causal runs, pending work
  and failure provenance, with bounded-log checkpoints and export.
- **C# integration:** delegate factories, XAML property/error bindings, commands and observable
  collections. See [C#](../guide/csharp.md).
- **Wire codecs & DOM contracts:** `Ranvier.Wire` (`0.2.5`) shares depth/item-bounded JSON codecs across
  .NET and Fable; `Ranvier.Dom` and `Fable.Ranvier.Dom` (`0.1.1`) share generated WebKit DOM
  interfaces across native hosts and browsers.
- **Formal verification:** `proofs/` verifies graph propagation, equality cutoffs, bounded memo tables,
  ownership, scheduler bounds, concurrency guards, and collection boundary refinements in Rocq and Iris; see
  the [proof explorer](https://ranvier-org.github.io/Ranvier/proofs/).
- **Views & animation:** shared templates support DOM mounting, server HTML and hydration (`Ranvier.View`),
  motion over anime.js (`Ranvier.Anime` / `Fable.Ranvier.Anime`), and typed reactive CSS (`Ranvier.Css`).
- **Fable and deployment:** package builds include standalone Fable source projects compiled with
  `dotnet fickl`; CI validates packed Fable consumers and traced/untraced .NET 10 NativeAOT/trimming
  smoke checks. See [Installation](../guide/installation.md) and [Fable](../fable/index.md).

## Experimental source

[Ranvier.Mcp](../guide/mcp.md) exposes selected values and authorised Elmish messages from a
running graph. It is a source experiment and is not packed; traced provenance queries can inspect
the whole graph.

## Under consideration

- **Further collection incrementality:** sublinear persistent key storage to eliminate `Keys`
  array copies on non-tail insertions and arbitrary upstream reorders in sorted and extreme structures.
- **An F# `Async<'T>` adapter:** cold-workflow lifetime and restart contracts remain exploratory.
  See [The async graph](async-graph.md#not-implemented).
- **Reusable lenses and prisms:** application code can express deep writes; reusable focus paths
  over collections remain open.
- **Mixed traced/untraced primitives:** let individual graph branches pay for tracing
  ([#69](https://github.com/ranvier-org/Ranvier/issues/69)).

See [Ecosystem](ecosystem.md) for collection tradeoffs and host integrations.
