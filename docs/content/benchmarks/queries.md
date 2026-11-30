---
title: Query reconciliation
order: 10
---

[`Ranvier.Query`](../guide/queries.md) stages multi-query optimistic or post-save patches into a single atomic batch and retires superseded in-flight loads. `QueryReconciliationBenchmarks` (`bench/Ranvier.Benchmarks/Queries.fs`) compares committing a three-query dictionary edit (`index`, `section previews`, and `word detail`) against a minimal hand-written immutable `List.map`{fsharp} model update over identical payloads.

## Overhead model

- **Constant coordination footprint:** Staged `Commit`{fsharp} across three loaded queries adds a fixed ~`2 KB` (`1,976 B`) of coordination allocation independent of collection size (`10` to `10,000` previews), plus sub-microsecond bookkeeping (~`0.5–0.7 µs`).
- **Linear payload dominance at scale:** By `1,000`–`10,000` preview items, list reconstruction dominates both paths (`+13%` at `1,000` items; overlapping confidence intervals within `< 2%` at `10,000` items), while `Ranvier.Query` supplies lease reference counting, flight fencing, cancellation, and error retention that the raw baseline omits. See the [reconciliation signal map](../guide/queries.md#save-once-reconcile-loaded-queries).

## Reproducing locally

```shell
dotnet run --project bench/Ranvier.Benchmarks -c Release -- --filter "*QueryReconciliationBenchmarks*" --join
```
