---
title: Concepts
order: 1
---

Understand dependency tracking, asynchronous propagation, lifetime invariants, and package boundaries here. For hands-on API walkthroughs, start with the [guide](../guide/index.md).

Ranvier is a fine-grained reactive computation library for .NET and Fable, written in F# with a first-class [C# facade](../guide/csharp.md). It models state as a directed graph of **signals** (mutable sources), **memos** and **memo tables** (cached derived values), and **effects** (scheduled side effects).

- **Automatic dependency tracking:** a computation depends on the sources read during its latest run.[^latest-reads]
- **Glitch-free pull verification:** derived values verify upstream inputs on demand so well-behaved synchronous graphs never observe mixed generations.[^glitch-free]
- **Equality cutoff:** recomputations that produce an equal output (or equal `MemoTable`{fsharp} stamp) stop downstream propagation.[^cutoff]
- **Three-state async channel:** `Pending`{fsharp} and `Failed`{fsharp} states propagate transparently through ordinary helpers until a boundary handles them; see [Async and boundaries](../guide/async-and-boundaries.md).

See the [Rocq & Iris proof explorer](https://ranvier-org.github.io/Ranvier/proofs/) for the machine-checked theorems and scope premises.

## Pages in this section

- [Architecture](architecture.md) — hybrid push-mark/pull-verify scheduling, the three-state `Ready`{fsharp}/`Pending`{fsharp}/`Failed`{fsharp} channel, suspense/error boundaries, task flight policies, thread dispatch, and dynamic topology.
- [Contracts](contracts.md) — normative guarantees for thread affinity, serialised hosts, `DispatchAsync`{fsharp}, hierarchical ownership, error containment, and equality cutoffs.
- [Ecosystem](ecosystem.md) — `ranvier-org` packages (`Ranvier.View`{fsharp}, `Ranvier.Css`{fsharp}, `Ranvier.Persistence`{fsharp}, `Ranvier.Dag`{fsharp}), tradeoffs beside `FSharp.Data.Adaptive`{fsharp}, Rx/R3, `SignalsDotnet`{fsharp}, and Solid 2, and exploratory work.

[^latest-reads]: [`run_end_edges_are_latest_reads`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#run_end_edges_are_latest_reads).
[^glitch-free]: [`glitch_free_read`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.WholeGraph.html#glitch_free_read), [`convergence`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.WholeGraph.html#convergence).
[^cutoff]: [`cutoff`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#cutoff), [`resolve_clean_unmoved`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Check.html#resolve_clean_unmoved).
