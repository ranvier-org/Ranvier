---
title: Fable (JavaScript) target
order: 1
---

**Status: Implemented, with Fable sources included in package builds.** Ranvier compiles with Fable (via `dotnet fickl`) and runs its shared test suite against the compiled engine under Node.js. CI also tests consumers of the packed sources. This page lists the platform differences, including cases where evaluation timing or equality differs.

The .NET build is the reference implementation. [Fable](https://fable.io) compiles the same engine
to JavaScript; the differences below matter when sharing code between targets.

## Current state

The shared test suite runs the compiled engine under Node.js with traced and untraced builds, using
both inline and promise delivery. It exercises these APIs and records the target differences below:

- signals, memos and effects;
- fixed-dependency signal and memo bindings;
- `batch`{fsharp}, `untrack`{fsharp} and `onCleanup`{fsharp};
- scope disposal and error boundaries;
- the equality cutoff;
- keyed projections, selectors and index projections;
- `AsyncSource`{fsharp}, and `AsyncMemo`{fsharp} through `createAsync`{fsharp}, `createAsyncWith`{fsharp}, `createAsyncWithPolicy`{fsharp} and `createOwningAsyncWithPolicy`{fsharp}, under all six flight policies, set for the graph or for one async memo;
- debounce and throttle through timed values;
- the Elmish bridge (`Mvu`{fsharp}) and the query layer;
- stream memos through `stream`{fsharp} (`createStream`{fsharp} and `createStreamFold`{fsharp}), with `StreamSource.create`{fsharp}, `ofObservable`{fsharp} and `ofAsyncIterable`{fsharp}. `ofAsyncEnumerable`{fsharp} and `ofChannel`{fsharp} are .NET only; `ofAsyncIterable`{fsharp} is Fable only. See [Streams](../guide/streams-and-threading.md#streams).

Ranvier's engine compiles with `dotnet fickl` in this repository, and the shared test suite runs against it under Node.js (`dotnet fsi build.fsx -- test-fable`), once untraced and once with the trace log compiled in. Tests that exercise a .NET-only facility, such as threads, garbage collection or `ObservableCollection`{fsharp}, are compiled out.

## Package sources and CI

Package builds of `Ranvier`, `Ranvier.Elmish`, `Ranvier.CSharp`, `Ranvier.Query`, `Ranvier.Wire` (`0.2.4`), `Fable.Ranvier.Dom` (`0.1.1`), and the view packages, including their `.Traced` variants, ship Fable sources and a standalone `fable/<package>.fsproj`. The core packages do not declare a `Fable.Core` package dependency — Fable projects reference their own `Fable.Core` alongside `Ranvier` and compile with `dotnet fickl`. CI compiles and runs locally packed package consumers across both targets. See [Getting started](../guide/getting-started.md#from-nuget) and [Views](../guide/getting-started.md#views).

## Known differences from .NET

These are the differences that exist today. Some may narrow; others follow from the JavaScript runtime and will remain.

**Graph dispatch is single-threaded.** Under Fable, `Graph.Dispatch`{fsharp} runs work inline,
`IsOnGraphThread`{fsharp} is always true, and `PendingWork`{fsharp} and `Pump ()`{fsharp} return zero. Thread-affinity checks,
cross-thread inbox machinery and internal locks are omitted. Promise completions still arrive on
later microtasks, as described below; pumping cannot make a promise settle synchronously. The .NET
threading and dispatcher contracts are unchanged; see [Streams and threading](../guide/streams-and-threading.md).

The generated JavaScript also erases the engine's internal source and observer slot wrappers to
their references. This changes the representation without changing the reactive API or adding a
new capability.

**Async results arrive on a later microtask.** Under Fable an async flight is a promise. A flight that has already completed when its body returns still reads as Pending on the first read and becomes ready once the microtask queue drains. On .NET the continuation runs inline and the first read is ready. Synchronous rendering, such as server-side rendering, sees the Pending state.

**A stream's end applies on a later microtask.** A stream memo observes the completion or failure of its source's `Run`{fsharp} task one microtask after the task settles. Until then the memo keeps its published state, and an item the source delivers in that window is still folded and published. On .NET a task completed on the graph thread, with continuations run synchronously, ends the stream before `SetResult`{fsharp} or `SetException`{fsharp} returns.

**Every `await` suspends.** A Fable `task`{fsharp} continues on a later microtask, outside every computation, so a read after an `await` is untracked even when the awaited promise had already resolved. On .NET a read after awaiting a completed task is tracked.
A signal write or an `AsyncSource`{fsharp} settle after an `await` in an async memo's body is recorded in the graph's
[input journal](../guide/tracing-and-journal.md#deterministic-journal-and-replay) as an external input. On .NET the continuation is part of the body, and the write
records no entry. Passed through `Journal.produce`{fsharp}, with the work captured before the `await`, it records a `Produced`{fsharp}
entry, and both replay modes apply it once. For the same reason an effect's continuation is not attributed to the
effect run, as it is on .NET: pass its writes, settles and messages through `Journal.produce`{fsharp}.

**Cancellation is recognised by type.** A rejection counts as cancelled when its reason is Fable's `OperationCanceledException`{fsharp}, as produced by a cancelled `TaskCompletionSource`{fsharp}. Other rejections read as Failed.

**Equality of value types differs.** The default cutoff compares primitives by value and everything else by reference on both targets, but value types compile differently under Fable:

- structs, struct tuples, `DateTime`{fsharp}, `DateTimeOffset`{fsharp}, `decimal`{fsharp} and `KeyValuePair`{fsharp} become objects, so a write of an equal value that is cut off on .NET propagates under Fable;
- `Some x`{fsharp} is erased to `x`{fsharp}, so writing `Some 1`{fsharp} over `Some 1`{fsharp} propagates on .NET and is cut off under Fable;
- `StructuralPolicy`{fsharp} cuts off `nan`{fsharp} over `nan`{fsharp} on .NET and propagates it under Fable.

**Exception types.** The engine raises `InvalidOperationException`{fsharp}, `ArgumentException`{fsharp} and `ArgumentNullException`{fsharp} as those types on both targets, so a type test on them works under Fable. `ObjectDisposedException`{fsharp} and `KeyNotFoundException`{fsharp} compile to a plain `Exception`{fsharp}: a type test on either is always false under Fable.

**A node read before its first value holds `null`{fsharp}.** `Peek`{fsharp} on a memo that has never run, or on an async memo that has never settled, returns `Unchecked.defaultof<'T>`{fsharp}. In generic code under Fable that is `null`{fsharp}, not `0`{fsharp} or `false`{fsharp}.

**Text formatting.** `string true`{fsharp} is `"True"`{fsharp} on .NET and `"true"`{fsharp} under Fable, and `%A` renders lists and tuples differently. Format with `%b`, `%d` and `%s`, or build the text by hand, where the output must match.

**Collections compare by structure.** A `ResizeArray`{fsharp} is a JavaScript array, compared element by element. A projection or lookup keyed by one treats two equal lists as the same key under Fable and as distinct keys on .NET. Key by a class for identity on both targets.

**A null function argument is never null.** Fable wraps a function passed to a multi-argument parameter in a closure. Passing `Unchecked.defaultof<_>`{fsharp} as `subtract`{fsharp} to `Projection.foldGroup`{fsharp} raises `ArgumentNullException`{fsharp} on .NET and is accepted under Fable, failing later when it is called.

**Trace records carry less.** A traced build runs under Fable, with three differences in what the log records:

- A node's creation site is not captured: `Trace.origin`{fsharp} gives a null `Site`{fsharp}, and a path falls back to the node's kind.
- A failure is recorded by its message alone, without the exception's type name.
- A value is rendered with Fable's `%A` in place of the .NET build's `ToString`{fsharp}, so an anonymous record reads `{ Qty = 2 }`{fsharp} rather than `{| Qty = 2 |}`{fsharp}.

**Loop bounds.** Fable re-evaluates the upper bound of `for i in a .. b`{fsharp} on every iteration. A bound that reads a signal, or anything else that can change inside the loop, iterates a different number of times under Fable. Bind the bound first.

## Not available under Fable

- The public constructors of `Memo<'T>`{fsharp} and `AsyncMemo<'T>`{fsharp}. Under Fable, create memos and async memos with `Ranvier.CE`{fsharp} (`memo`{fsharp}, `asyncMemo`{fsharp}) or the `Api`{fsharp} factories (`createMemo`{fsharp}, `createMemoWith`{fsharp}, `createAsync`{fsharp}, `createAsyncWith`{fsharp}).

```fsharp
open Ranvier
open Ranvier.CE

use graph = new Graph ()

graph {
    let count = signal { return 1 }
    let doubled = memo { let! n = count in return n * 2 }
    effect {
        let! d = doubled
        printfn "%d" d
    }
    count.Value <- 5
}
```

On both targets the effect prints `2`, then `10`. Computation expressions and factory functions work on both targets;
the public memo constructors do not.

- `Projection.AsObservableCollection`{fsharp}, since `ObservableCollection`{fsharp} is a .NET collection type.
- `Trace.dump`{fsharp}, which writes a file, and `TraceModel.parseDump`{fsharp}. `Trace.dumpText`{fsharp} gives the same text.
- `TimedClock.ofTimeProvider`{fsharp}, which adapts the .NET `TimeProvider`{fsharp}.
- `SynchronizationContextDispatcher`{fsharp}. There is no synchronisation context to capture and no other thread to marshal to.

## UI integration

Use [Ranvier.View](https://ranvier-org.github.io/Ranvier.View/view/) for template components and `Ranvier.View.Dom` for browser
mounting, hydration and document-head ownership. The [getting-started guide](https://ranvier-org.github.io/Ranvier.View/view/getting-started/)
includes a browser editor for standard components. Compiler-plugin extensions such as `Arms.Match`{fsharp}
require a local build.

For another UI toolkit, build an adapter on the public primitives, including
[fixed-dependency bindings](../guide/effects-and-bindings.md#one-source-bindings).
