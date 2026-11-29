---
title: Threading and dispatch
---

This page describes .NET threading. Under [Fable](../fable/index.md), graph work runs on the
JavaScript thread: `Dispatch` runs inline, `IsOnGraphThread` is true, and `PendingWork` and
`Pump ()` return zero. Thread-affinity checks and the cross-thread inbox are omitted. Promise
completions still arrive on later microtasks, so calling `Pump` does not make an async flight
ready synchronously.

Examples using tasks import the .NET types and construct a graph with a manual dispatcher:

```fsharp
open System
open System.Threading
open System.Threading.Tasks
open Ranvier

let newGraph () =
    new Graph ({ GraphOptions.Default with Dispatcher = Some (ManualDispatcher () :> IGraphDispatcher) })
```

With manual dispatch, pump on the owning thread to apply off-thread completions. See
[Work on other threads](testing.md#work-on-other-threads) for a deterministic test.

Under the default `Guarded` affinity, the constructing thread owns the graph. Use
`graph.Dispatch` for work from another thread. Async completions already use it.

`Dispatch` runs inline on the graph thread. Otherwise, it queues the work and asks the dispatcher
to wake that thread. With a manual dispatcher, call `graph.Pump ()` to apply queued work.

:::details Operation-by-operation threading contracts

| Operation | Contract |
|-----------|----------|
| `Signal.Value <- v` | Guarded. Under `ThreadAffinity = Guarded` (the default) a write from another thread raises `InvalidOperationException` and the value is unchanged ([`guarded_enter_iff_owner`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Concurrency.html#guarded_enter_iff_owner), [`guarded_enter_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Concurrency.html#guarded_enter_spec)). An equal write raises too. |
| `Signal.Post v` / `SignalPort.Post v` | Thread-safe from any thread. On the owning thread, supersedes any un-drained off-thread post and writes inline; off the owning thread, coalesces bursts in place (`0 B` steady-state allocation, at most `1` inbox item queued) and applies the latest value on `Pump ()` ([`signal_port_inv_and_coalesce`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Concurrency.html#signal_port_inv_and_coalesce), [`signal_port_inline_supersedes_pending`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Concurrency.html#signal_port_inline_supersedes_pending)). Silent no-op after target graph disposal. |
| `AsyncSource.Settle` / `Fail`, a completing `AsyncMemo` flight | Marshalled through `Graph.Dispatch`. Under `ImmediateDispatcher` and `Guarded` affinity, an off-thread call raises `Pump ran on thread` instead (see [Dispatcher selection](#dispatcher-selection)). |
| `StreamSink.Next` from another thread | Folds the item under a lock on the delivering thread, then requests one wake through `Graph.Dispatch` while none is outstanding. The graph publishes the latest state once per inbox drain; see [Streams](streams.md#threads). |
| `Graph.Dispatch work` | Runs `work` inline on the graph thread. From another thread, queues it in the graph's inbox and asks the dispatcher to wake the graph thread ([`post_queued_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Concurrency.html#post_queued_spec)). |
| `Graph.Pump ()` | Guarded. Runs the inbox in arrival order, then flushes effects, and returns the number of items run. An item that throws is recorded in `graph.Root.Errors`, and the rest still run ([`inbox_drain_fifo_fault_isolated`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Concurrency.html#inbox_drain_fifo_fault_isolated)). |
| `Graph.PendingWork` | The number of inbox items waiting for a pump. |
| `Creating a node`, `Signal.Value <-`, `Batch`, `Untrack`, `Flush`, `CreateRoot`, `OnCleanup`, `Dispose` | Guarded. Under `Guarded` affinity, every graph-mutating entry point raises `InvalidOperationException` before touching graph state. |
| `.Value`, `TryValue` | Guarded when the read recomputes a stale memo or boundary. A read of a current value is not guarded. |
| `Peek` | Not guarded. |
| `Graph.Current` | Flows with the async context of `graph.Activate ()`. A guarded graph is current on the activating thread only; an `Unchecked` or `Serialised` graph is current on every thread the activating context reaches. The `create*` functions elsewhere raise `No ambient graph on this thread`. |

:::

`ThreadAffinity = Unchecked` removes the guard; the host must allow only one thread at a time
to touch the graph. `ThreadAffinity = Serialised` suits a host that runs its work one item at a time on a
synchronisation context but on varying threads, such as a Blazor Server circuit; see
[Blazor Server](blazor-server.md).

`graph.AssertOnGraphThread operation` checks entry before application code touches graph state. Under `Serialised` an
entry from another context or while another thread is inside the graph raises. `graph.IsOnGraphThread` lets a
host test access, and `DispatchAsync` returns a task for work that needs to cross the boundary.

:::details Recognise an off-thread write

The write guard's message names both threads:

```text
A signal write ran on thread 12, but this graph is owned by thread 1. Marshal through Graph.Dispatch,
or set GraphOptions.ThreadAffinity to Unchecked if affinity is guaranteed some other way.
```

:::

### Dispatcher selection

`GraphOptions.Dispatcher` controls how queued work reaches the graph thread. By default:

- A captured `SynchronizationContext` receives the drain automatically, as on a UI thread.
- Without a context, the graph uses `ManualDispatcher`; call `graph.Pump ()` yourself.

:::details Dispatcher options

| `Dispatcher` | Behaviour |
|--------------|-----------|
| `None` (default), with a `SynchronizationContext` current at construction | A `SynchronizationContextDispatcher` posts the drain to that context. WPF, WinForms and Avalonia UI threads work this way with no further setup. |
| `None` (default), with no `SynchronizationContext` | `ManualDispatcher`. |
| `Some (ManualDispatcher ())` | The inbox is drained only when the graph thread calls `graph.Pump ()`. |
| `Some (ImmediateDispatcher ())` | Calls `Pump` on the thread that posted. Under `ThreadAffinity = Guarded` (the default), an off-thread post raises `Pump ran on thread ...` on that thread and the work stays queued. Under `Unchecked`, the drain runs on the posting thread. |

Work queued while a posted drain has yet to start joins that drain, so a burst of off-thread work reaches the
dispatcher as one post. Under `Serialised`, every queued item posts.

:::

A console app, server or test without a `SynchronizationContext` gets `ManualDispatcher`.
Under `ManualDispatcher`, an off-thread settle becomes visible only after `graph.Pump ()`. That
includes an `AsyncMemo` flight whose task completes on the thread pool:

::::details Test your understanding

The worker finishes before Pump runs. Is answer ready yet? How many inbox items does Pump apply?

```fsharp
let poolGraph = newGraph ()
let release = new ManualResetEventSlim (false)

let answer =
    poolGraph.Run (fun () ->
        createAsync (fun _ _ ->
            Task.Run (fun () ->
                release.Wait ()
                6 * 7)))

let inFlight = answer.TryValue
release.Set ()
SpinWait.SpinUntil ((fun () -> poolGraph.PendingWork > 0), TimeSpan.FromSeconds 5.) |> ignore
let beforePump = answer.TryValue, poolGraph.PendingWork
let ran = poolGraph.Pump ()
inFlight, beforePump, ran, answer.TryValue
```

:::details Answer

```text
(Pending, (Pending, 1), 1, Ready 42)
```

:::
::::

:::warning `ImmediateDispatcher` with off-thread settles

Under the default
`ThreadAffinity = Guarded`, an off-thread settle with `ImmediateDispatcher` raises
`Pump ran on thread ...` on the settling thread and leaves the work queued until the graph thread
calls `graph.Pump ()`. Under `Unchecked`, the drain runs on the settling thread and mutates the
graph there, which is safe only when every write already arrives on one thread.
When the settle is an `AsyncMemo` flight completing on the thread pool, the exception is raised in
the flight's continuation and reaches `TaskScheduler.UnobservedTaskException`.
:::

## Awaiting work from outside the graph

A caller on another thread (such as a request handler or tool host) can await
`graph.DispatchAsync(work, cancellationToken)` to run `work` inside the graph's consistency domain
and receive its result as a `Task<'T>` (or catch its exception as a faulted task). Cancelling the
token cancels the queued work while it waits in the inbox; disposing the graph faults queued items
with `ObjectDisposedException`. On the owning thread, `DispatchAsync` runs inline and returns an
already-completed task.

```fsharp
let increment (graph: Graph) (count: Signal<int>) (cancel: CancellationToken) : Task<int> =
    task {
        // The work runs on the graph's thread; await resumes on the caller/pool context.
        let! next =
            graph.DispatchAsync ((fun () ->
                count.Value <- count.Value + 1
                count.Value), cancel)

        return next
    }
```

See [Contracts](../concepts/contracts.md#awaiting-dispatched-work) for every waiting, cancellation,
and disposal case.

:::warning A console app that never calls `Pump`

The graph gets `ManualDispatcher`, the flight completes
on the thread pool, and the node stays `Pending`. Call `graph.Pump ()` from the graph thread (in a
loop, or after awaiting the work), or construct the graph on a thread with a
`SynchronizationContext`.
:::

## Multi-graph and parallel topologies

A `Graph` is a single-writer consistency domain, not a process-wide singleton. Keeping `signal.Value <- v`
strict under `ThreadAffinity.Guarded` preserves three invariants that auto-marshalling `.Value <-` would break:

1. **Zero-overhead owner writes:** `Guarded` checks a single thread-ID comparison (~22 ns, 0 B), whereas
   `ThreadAffinity.Serialised` pays an atomic `Interlocked.CompareExchange` enter/leave pair on every write (~2.2x slower)
   and still rejects concurrent entry.
2. **Synchronous read-your-own-writes:** code that writes `s.Value <- x` and immediately reads a dependent `memo.Value`
   observes `x` synchronously on the owning thread; silently queueing an off-thread write would leave `s.Value` stale on
   the next line.
3. **Glitch-free `batch` transactions:** `batched { a.Value <- 1; b.Value <- 2 }` only settles diamond observers atomically
   when the entire batch executes inside the target graph's drain.

When scaling work across multiple CPU cores, pick the topology that matches your consistency boundary:

- **Per-worker `Guarded` graphs feeding a UI or coordinator graph:** construct an independent `new Graph ()` on each worker
  thread for local reactive state (`0 B` uncontended propagation per thread). For single-signal latest-value delivery, pass a
  write-only `SignalPort<'T>` (`uiSignal.CreatePort ()`) or use `uiSignal.Post value`, `bindSignalTo` / `bindMemoTo`, or
  `Ranvier.CE.bridge uiSignal { ... }` (`0 B` steady-state off-thread coalescing, at most `1` inbox slot per signal; see
  [Bindings](bindings.md#cross-graph-signal-ports-and-bridges)). For multi-signal atomic updates, marshal a transaction via
  `targetGraph.Dispatch` or `dispatch targetGraph { batched { ... } }`. Under `Guarded` affinity, burst posts while a drain is
  already pending coalesce into a single `IGraphDispatcher.Post` wakeup (`PostDrainOnce`), and `Pump ()` flushes woken effects
  once after draining the queued batch.
- **Multi-core demand-driven query pipelines:** when parallel workers share content-addressed derived rules with `Fork`/`Join`
  and firewall cutoff rather than push effects, run the parallel derivation in [`Ranvier.Dag`](https://github.com/ranvier-org/Ranvier.Dag)
  and publish the final snapshot or summary into your `Ranvier.Graph` via `Dispatch`.
- **Single logical circuit hopping pool threads:** use `ThreadAffinity.Serialised` only when a host framework (such as a
  [Blazor Server](blazor-server.md) circuit) already serialises execution one turn at a time across arbitrary thread-pool threads.
