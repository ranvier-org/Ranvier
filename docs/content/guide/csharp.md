---
title: C#
order: 3
description: Using Ranvier from C# through the Ranvier.CSharp package.
---

`Ranvier.CSharp` wraps the reactive engine in idiomatic `Func`{csharp}/`Action`{csharp} delegates,
LINQ operators, XAML `INotifyPropertyChanged`{csharp} / `INotifyDataErrorInfo`{csharp} bindings,
and `ICommand`{csharp} implementations.

The package returns the engine's native `Signal<T>`{csharp}, `Memo<T>`{csharp},
`MemoTable<K, V>`{csharp}, `AsyncMemo<T>`{csharp}, `Boundary<T>`{csharp}, and
`Projection<K, V>`{csharp} nodes with no F# option types exposed.

```bash
dotnet add package Ranvier.CSharp
```

```csharp
using Ranvier;
using Ranvier.CSharp;
using static Ranvier.CSharp.Reactive;
```

## At a glance

Static factories such as `Reactive.Signal`{csharp} and `Reactive.Memo`{csharp} use the calling
thread's ambient graph. C# lambdas are opaque delegates. The factory does not run them at
construction to discover which graph owns their inputs.

Activate the graph around factory calls with `graph.Run(() => ...)`{csharp} or
`using var _ = graph.Activate()`{csharp}. See [The graph](graph.md).

```csharp
using var graph = new Graph();

graph.Run(() =>
{
    var count = Signal(1);
    var doubled = Memo(() => count.Value * 2);
    using var log = Effect(() => Console.WriteLine($"doubled {doubled.Value}"));

    count.Value = 2;      // prints: doubled 2, then doubled 4
    count.Update(n => n + 3);
});
```

```fsharp map replay code=collapsed
let count = signal { return 1 }
let doubled = memo { let! c = count in return c * 2 }
effect {
    let! d = doubled
    printfn "doubled %d" d
}

controls [
    button "Set count to 2" (fun () -> count.Value <- 2)
    |> describe "The count write refreshes doubled to 4."
    |> expect "The count write refreshes doubled to 4." (fun () -> doubled.Peek = 4)
]
```

- **Source extensions.** `sig.Select(...)`{csharp}, `Zip`{csharp}, `SelectMany`{csharp}, and
  `BindTo`{csharp} use the source's graph without activation. Collection operators such as
  `items.Rows.Select(...)`{csharp} use the projection's graph.

- **Explicit graph.** Pass the graph directly to `new Signal<T>(graph, ...)`{csharp},
  `new Memo<int>(graph, _ => ...)`{csharp},
  `new Memo<int>(graph, seed, prev => ..., owning)`{csharp}, or
  `new ReactiveBindings(sender, graph)`{csharp}. The explicit-graph forms of
  `Boundary<T>.Suspense`{csharp}, `Errors`{csharp}, and `Catching`{csharp} also work without
  activation.

Use `Graph.TryGetCurrent(out var current)`{csharp} to check whether a graph is active.

## Factories, capabilities, and LINQ

| C# (`Reactive.*`{csharp} & extensions) | F# equivalent / notes |
| --- | --- |
| `Signal(initial, [comparer])`{csharp}, `signal.Update(f)`{csharp} | `signal`{fsharp}, `createSignal`{fsharp} |
| `signal.AsReadOnly()`{csharp} (`ReadOnlySignal<T>`{csharp}) | `Signal.readOnly`{fsharp} — read-only capability handle (`Value`{csharp}, `TryValue`{csharp}, `Peek`{csharp}) |
| `signal.CreatePort()`{csharp} (`SignalPort<T>`{csharp}), `port.Post(v)`{csharp}, `signal.Post(v)`{csharp} | `Signal.createPort`{fsharp} — thread-safe single-slot coalescing write handle |
| `BindSignalTo(src, targetOrPort)`{csharp}, `BindMemoTo(src, targetOrPort)`{csharp}, `src.BindTo(...)`{csharp} | `bindSignalTo`{fsharp}, `bindMemoTo`{fsharp}, `SignalPort.bind*`{fsharp}; see [Effects and bindings](effects-and-bindings.md) |
| `Memo(compute, [seed], [comparer])`{csharp}, `OwningMemo(compute, [comparer])`{csharp} | `memo`{fsharp}, `createMemo`{fsharp}, `createMemoWith`{fsharp} |
| `MemoOn(read, compute, [comparer])`{csharp}, `OwningMemoOn(read, compute, [comparer])`{csharp} | Closed-window Phase 2: `compute`{csharp} runs untracked on unequal settled keys |
| `MemoTable`{csharp}, `MemoTableWeighted`{csharp}, `MemoTableByStamp`{csharp}, `MemoTableByStampWeighted`{csharp} | `memoTable`{fsharp}, `MemoTable.Create*`{fsharp}; see [Memo tables](memo-tables.md) |
| `Editable(seed)`{csharp}, `Draft(seed)`{csharp} | `editable`{fsharp}, `draft`{fsharp}; see [Editable and forms](editable-and-forms.md) |
| `Effect(body)`{csharp} (`IDisposable`{csharp}), `EffectOn(compute, act, [comparer])`{csharp} | `effect`{fsharp}, `createEffect`{fsharp}, `createEffectOn`{fsharp} |
| `Async(compute, [policy])`{csharp}, `OwningAsync(compute, [policy])`{csharp}, `AsyncSource<T>()`{csharp} | `asyncMemo`{fsharp}, `createAsync*`{fsharp}, `createAsyncSource`{fsharp} |
| `AsyncOn(read, compute, [policy])`{csharp}, `OwningAsyncOn(read, compute, [policy])`{csharp} | Closed-window async flights over settled keys `(key, [previous,] token)`{csharp} |
| `Stream(start)`{csharp}, `StreamFold(seed, fold, start)`{csharp}, `StreamOn`{csharp}, `StreamFoldOn`{csharp} | `stream`{fsharp}; see [Streams and threading](streams-and-threading.md#streams) for `StreamSources`{csharp} |
| `Debounce`{csharp}, `Throttle`{csharp}, `ThrottleFirst`{csharp}, `ThrottleLast`{csharp} | `debounced*`{fsharp}, `throttled*`{fsharp}; see [Equality and timing](equality-and-timing.md) |
| `Suspense`{csharp}, `ErrorBoundary`{csharp}, `Boundary`{csharp} (unseeded with `[comparer]`{csharp}, or seeded with `previous`{csharp}) | `boundary`{fsharp}, `createSuspense`{fsharp}, `createErrorBoundary`{fsharp}, `createBoundary`{fsharp} |
| `Batch`{csharp}, `Untrack`{csharp}, `OnCleanup`{csharp}, `Flush`{csharp}, `Root`{csharp}, `CurrentOwner`{csharp}, `RunWithOwner`{csharp} | `batched`{fsharp}, `untracked`{fsharp}, `cleanup`{fsharp}, `flush`{fsharp}, `root`{fsharp}, `getOwner`{fsharp}, `runWithOwner`{fsharp} |
| `KeyedCollection<T, K>(keyOf)`{csharp}, `Projection(src, keyOf, map)`{csharp}, `IndexProjection(src, map)`{csharp} | `createKeyedCollection`{fsharp}, `createProjection`{fsharp}, `createIndexProjection`{fsharp} |
| `Lookup(src, f, affected)`{csharp}, `Selector(src)`{csharp} | `createLookup`{fsharp}, `createSelector`{fsharp}; see [Lookups and selectors](lookups-and-selectors.fsx) |

### Read-only and write-only signal capabilities

Narrow a `Signal<T>`{csharp} across API boundaries without allocating extra graph nodes:

#### `ReadOnlySignal<T>`{csharp} (`signal.AsReadOnly()`{csharp})

The read-only handle hides `.Value = ...`{csharp}, `.Update(...)`{csharp}, and
`.Post(...)`{csharp} behind a `struct`{csharp} wrapper on .NET (`Id`{csharp}, `Status`{csharp},
`Graph`{csharp}, `Value`{csharp}, `TryValue`{csharp}, `Peek`{csharp}, `IReactive<T>`{csharp}).

Use this handle to enforce a read-only contract without allocating an identity `Memo<T>`{csharp}
(`signal.Select(x => x)`{csharp}). It offers no performance gain over `Signal<T>`{csharp}. Passing
the handle through generic interfaces adds a thin layer of wrapping and unwrapping.

#### `SignalPort<T>`{csharp} (`signal.CreatePort()`{csharp})

Use a port to give callers a thread-safe write capability. Calling `port.Post(value)`{csharp} (or
`signal.Post(value)`{csharp}) writes inline in $O(1)$ on the owning thread (superseding any
un-drained off-thread post).

Off-thread bursts coalesce into one single-slot inbox item in $O(1)$ time and `0 B` steady-state
allocation. Disposed target graphs ignore posts silently.

Use `source.BindTo(port)`{csharp} (or `BindSignalTo`{csharp} / `BindMemoTo`{csharp}) to bridge
settled values across graphs or threads.

### LINQ over reactive values

`RanvierExtensions`{csharp} provides `Select`{csharp}, `Zip`{csharp}, `SelectMany`{csharp}, and
`SelectManyFold`{csharp} on `Signal<T>`{csharp}, `Memo<T>`{csharp}, `AsyncMemo<T>`{csharp},
`AsyncSource<T>`{csharp}, and `StreamMemo<T>`{csharp} with dependency tracking closed inside
selector callbacks:

```csharp
var active = Signal(true);
var retail = Signal(15m);
var wholesale = Signal(10m);
var spread = retail.Zip(wholesale, (a, b) => a - b);

var selected =
    from useRetail in active
    from price in (useRetail ? retail.Select(p => p) : wholesale.Select(p => p))
    select price;
```

For `AsyncMemo<T>`{csharp} / `AsyncSource<T>`{csharp},
`source.SelectMany((val, ct) => LoadAsync(val, ct), [policy])`{csharp} launches flights on unequal
settled inputs.

For `StreamMemo<K>`{csharp}, `SelectMany`{csharp} switches `StreamSource<T>`{csharp} subscriptions
and `SelectManyFold(seed, fold, start)`{csharp} restarts accumulators per key.

## Per-node equality

Pass an `IEqualityComparer<T>`{csharp} to `Signal`{csharp}, `Memo`{csharp}, `MemoOn`{csharp},
`OwningMemo`{csharp}, `OwningMemoOn`{csharp}, `EffectOn`{csharp}, or unseeded `Suspense`{csharp} /
`ErrorBoundary`{csharp} / `Boundary`{csharp}.

Seeded boundary overloads use `GraphOptions.Equality`{csharp}. A `null`{csharp} comparer throws
`ArgumentNullException`{csharp}.

```csharp
var name = Signal("Ada", StringComparer.OrdinalIgnoreCase);
var label = Memo(() => name.Value.Trim(), StringComparer.OrdinalIgnoreCase);
EffectOn(() => label.Value, Console.WriteLine, StringComparer.OrdinalIgnoreCase);
```

Equal signal writes keep the existing value; equal memo outputs cache the new result while
suppressing downstream notifications (pending/error transitions still propagate). See
[Equality and timing](equality-and-timing.md).

### Bounded memo tables

Use `MemoTable`{csharp}, `MemoTableWeighted`{csharp}, `MemoTableByStamp`{csharp}, or
`MemoTableByStampWeighted`{csharp} to cache per-key derivations under an entry or weight LRU
budget (see [Memo tables](memo-tables.md)):

```csharp
var revision = Signal(1);
var parsed = MemoTableByStamp<string, (int Rev, byte[] Bytes), int>(
    maxEntries: 64,
    stampOf: frame => frame.Rev,
    compute: path => (revision.Value, System.Text.Encoding.UTF8.GetBytes($"{path}@{revision.Value}")));

var length = Memo(() => parsed.Get("readme.md").Bytes.Length);
```

Stamp variants retain `stampOf(value)`{csharp} across payload eviction so downstream readers still
cut off when an evicted key recomputes an equal stamp.

Optional parameters configure `comparer`{csharp} / `stampComparer`{csharp}, `keyComparer`{csharp},
`maxDormantNodes`{csharp}, and `onCycle`{csharp} (avoiding `CycleDetectedException`{csharp} on
recursive keys). Read via `Get(key)`{csharp}, `TryGet(key)`{csharp}, or `TryRead(key)`{csharp};
manage residency via `Evict(key)`{csharp} and `Trim()`{csharp}.

## Async values and boundaries

`Async`{csharp} and `AsyncSource<T>()`{csharp} participate in the pending/error channel, caught by
`Boundary`{csharp}, `Suspense`{csharp}, or `ErrorBoundary`{csharp}.

Seeded overloads pass the last published value or `seed`{csharp} to fallback/recovery handlers,
e.g. `Suspense(() => name.Value, prev => prev, "Loading")`{csharp}.

```csharp
var query = Signal("");
var results = Async(token => service.SearchAsync(query.Value, token));
var summary = Boundary(
    () => results.Value.Count == 0 ? "No matches" : string.Join(", ", results.Value),
    () => "Searching…",
    error => $"Search failed: {error.Message}");
```

- **Track before `await`{csharp}:** read every reactive input before the first suspending
  `await`{csharp} (or use `AsyncOn(read, (key, token) => ...)`{csharp}).

- **Previous settled value:** in `Async((previous, token) => ...)`{csharp}, await
  `previous.SettledOr(seed)`{csharp} or `previous.TrySettled()`{csharp}
  (`(HasValue, Value)`{csharp}), which complete synchronously except while waiting behind an
  earlier flight under `FlightPolicy.Queue`{csharp}.

- **Non-throwing reads:** inspect `Reading<T>`{csharp} without boundaries via `TryValue`{csharp}:

- **Loading status:** use `AnyPending`{csharp} to track whether any of the supplied nodes are
  pending.

```csharp
if (results.TryValue.TryGetValue(out var list)) Console.WriteLine(list.Count);
else if (results.TryValue.TryGetError(out var error)) Console.WriteLine(error.Message);
else Console.WriteLine("pending");

var loadingAny = AnyPending(results, otherAsyncNode); // uses graph.TrackStatus(node)
```

## Collections

`Projection`{csharp} and `IndexProjection`{csharp} expose incremental LINQ-named operators
(`Where`{csharp}, `Select`{csharp}, `OrderBy`{csharp}, `GroupBy`{csharp}, `Take`{csharp},
`Skip`{csharp}, `Slice`{csharp}, `Sum`{csharp}, `Count`{csharp}, `Any`{csharp}, `All`{csharp},
`Aggregate(seed, folder)`{csharp}, `Aggregate(zero, add, subtract)`{csharp}).

Use `TryGetValue(key, out var row)`{csharp} to read a row by key (also available on
`Lookup`{csharp}). Use `AsObservableCollection()`{csharp} for WPF, Avalonia, or MAUI list
controls.

## Editable keyed collections

For item-by-item mutations without diffing a full snapshot sequence, construct
`KeyedCollection<T, K>(keyOf)`{csharp} inside an active graph:

```csharp
var items = KeyedCollection<(int Id, string Title), int>(item => item.Id);
items.Edit(edit =>
{
    edit.AddOrUpdate((1, "Write"));
    edit.AddOrUpdate((2, "Test"));
});
var titles = items.Rows.Select(item => item.Title);
items.AddOrUpdate((2, "Retest"));
```

`AddOrUpdate`{csharp} updates an existing key's row in place or appends new keys;
`Remove(key)`{csharp} runs in $O(1)$; `Edit`{csharp} batches synchronous mutations.

Consume incremental key or settled-value deltas directly with
`using var reader = titles.NewKeyReader()`{csharp} or `titles.NewValueReader()`{csharp}
(`delta.IsReset`{csharp}, `delta.Keys`{csharp}, `delta.Changes`{csharp},
`delta.Positional`{csharp}); see [Collections](collections.fsx) and
[Collection views and aggregates](collection-views-and-aggregates.fsx).

## Binding to XAML

Derive view models from `ReactiveObject`{csharp} (which implements
`INotifyPropertyChanged`{csharp}, `INotifyDataErrorInfo`{csharp}, and `IDisposable`{csharp},
exposing `IsLoading`{csharp} and `HasErrors`{csharp}), or compose
`new ReactiveBindings(sender, graph)`{csharp} into an existing base class:

```csharp
public sealed class WeatherViewModel : ReactiveObject
{
    readonly BoundSignal<string> city;
    readonly Signal<int> attempt;
    readonly BoundValue<string> forecast;

    public WeatherViewModel(Graph graph, IWeatherService weather) : base(graph)
    {
        city = Bindings.Writable(nameof(City), "Oslo");
        attempt = Bindings.Run(() => Signal(0));
        var celsius = Bindings.Run(() => Async(token =>
        {
            _ = attempt.Value;
            return weather.TemperatureAsync(city.Value, token);
        }));
        forecast = Bindings.Computed(nameof(Forecast), () => $"{City}: {celsius.Value} °C");
    }

    public string City { get => city.Value; set => city.Value = value; }
    public string Forecast => forecast.Value;
    public void Retry() => attempt.Value++;
}
```

- **Loading:** while a `Computed`{csharp} property is pending, `Value`{csharp} retains its last
  settled value (`default`{csharp} before first settle) and `IsLoading`{csharp} turns
  `true`{csharp} (pass `loadingName`{csharp} to `Computed(name, compute, loadingName)`{csharp} for
  per-property loading notifications).

- **Errors:** on failure, `HasErrors`{csharp} turns `true`{csharp}, `ErrorsChanged`{csharp} fires,
  and `GetErrors(name)`{csharp} yields the exception message.

- **Propagating vs retaining pending state:** reading another bound property's `.Value`{csharp} on
  the graph thread tracks it while keeping its last settled value during reloads; read
  `.Memo.Value`{csharp} instead when the dependent property should enter loading/error state
  alongside it.

- **Cross-thread access:** handlers run on the `SynchronizationContext`{csharp} captured at
  subscription; off-thread `Writable`{csharp} setters marshal via `Graph.Dispatch`{csharp}.

- **Lifetime:** disposing `ReactiveBindings`{csharp} disposes property memos, commands, and nodes
  created inside `Bindings.Run(...)`{csharp}, leaving external signals passed to
  `Writable`{csharp} intact.

## Commands

`Bindings.Command`{csharp} (or standalone `Reactive.Command`{csharp} on `Graph.Current`{csharp})
creates a `ReactiveCommand`{csharp} implementing `ICommand`{csharp}:

```csharp
Save = Bindings.Command(
    (_, token) => repo.SaveAsync(draft.Value, token),
    () => IsValid && Load is { IsRunning: false },
    CommandPolicy.Disable);
```

- **Eligibility:** `CanExecute`{csharp} (and tracked `CanRun`{csharp} / `Enabled`{csharp},
  `IsRunning`{csharp}, `Error`{csharp}) evaluates lazily after construction, turning
  `false`{csharp} when the predicate reads pending/failed state or while running under
  `CommandPolicy.Disable`{csharp}.

- **Replacing a running command:** `CommandPolicy.CancelPrevious`{csharp} keeps the command
  enabled and cancels the prior flight's token.

- **Execution:** `ExecuteAsync(parameter)`{csharp} marshals to the graph thread and awaits
  completion plus state updates.

- **UI execution:** `ICommand.Execute`{csharp} stores exceptions in `Error`{csharp} rather than
  faulting the UI context. Synchronous `Bindings.Command(param => ...)`{csharp} batches writes
  automatically.

## Options and dispatch

Configure graphs with
`GraphOptions.Default.WithFlightPolicy(...).WithDispatcher(...).WithThreadAffinity(...).WithEquality(...).WithJournal(...)`{csharp}.

Marshal off-thread work with `graph.Dispatch(() => ...)`{csharp} or await results via
`await graph.DispatchAsync(() => ..., cancellationToken)`{csharp} (see
[Streams and threading](streams-and-threading.md) and
[Contracts](../concepts/contracts.md#awaiting-dispatched-work)).

## Tracing

For diagnostics, reference `Ranvier.CSharp$(RanvierSuffix)`
(`<RanvierSuffix Condition="'$(RanvierTrace)' == 'true'">.Traced</RanvierSuffix>`) and define
`RANVIER_TRACE` when traced (`Tracing.Named`{csharp} compiles everywhere and
`Tracing.Label`{csharp} is `[Conditional("RANVIER_TRACE")]`{csharp}):

```csharp
var count = Tracing.Named("count", () => Signal(1));
#if RANVIER_TRACE
Console.WriteLine(Tracing.Why(graph, "/count"));
var stateDoc = Tracing.StateDocument(graph, Tracing.Codecs());
#endif
```

`Tracing`{csharp} mirrors F# `Trace`{fsharp} / `TraceJson`{fsharp} (`Origin`{csharp},
`Why`{csharp}, `WhyDepth`{csharp}, `WhyNot`{csharp}, `History`{csharp}, `WaitingOn`{csharp},
`Snapshot`{csharp}, `EventsSince`{csharp}, `Checkpoint`{csharp}, `CheckpointOf`{csharp},
`DumpText`{csharp}, `Export`{csharp}, `JsonlSink`{csharp}, `MemorySink`{csharp}, `Codec`{csharp},
and `*Document`{csharp}). See [Tracing and journal](tracing-and-journal.md).
