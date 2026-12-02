---
title: Query reconciliation
order: 10
---

[`Ranvier.Query`](../guide/queries.md) stages multi-query optimistic or post-save patches into a
single atomic batch and retires superseded in-flight loads.

`QueryReconciliationBenchmarks` (`bench/Ranvier.Benchmarks/Queries.fs`) compares committing a
three-query dictionary edit (`index`, `section previews`, and `word detail`) against a minimal
hand-written immutable `List.map`{fsharp} model update over identical payloads.

## Overhead model

- **Coordination cost.** A staged `Commit`{fsharp} across three loaded queries allocates `1,976 B`
  (about `2 KB`) and adds about `0.5–0.7 µs` of bookkeeping. The allocation stays fixed from `10`
  to `10,000` previews.

- **List reconstruction.** Rebuilding the list dominates both paths at `1,000`–`10,000` previews.
  The query path takes `13%` longer at `1,000` items. At `10,000` items the difference is under
  `2%` and the confidence intervals overlap.

- **Query lifecycle.** `Ranvier.Query` supplies lease reference counting, flight fencing,
  cancellation, and error retention that the raw baseline omits.

See the [reconciliation signal map](../guide/queries.md#save-once-reconcile-loaded-queries).

## Reproducing locally

```shell
dotnet run --project bench/Ranvier.Benchmarks -c Release -- --filter "*QueryReconciliationBenchmarks*" --join
```
