---
title: C#
order: 3
description: Using Ranvier from C# through the Ranvier.CSharp package.
---

`Ranvier.CSharp` wraps the reactive engine in idiomatic `Func`/`Action` delegates, LINQ operators, XAML `INotifyPropertyChanged` / `INotifyDataErrorInfo` bindings, and `ICommand` implementations — returning the engine's native `Signal<T>`, `Memo<T>`, `MemoTable<K, V>`, `AsyncMemo<T>`, `Boundary<T>`, and `Projection<K, V>` nodes with no F# option types exposed.

```bash
dotnet add package Ranvier.CSharp
```

```csharp
using Ranvier;
using Ranvier.CSharp;
using static Ranvier.CSharp.Reactive;
```

## At a glance

Every `Reactive.*` factory resolves the calling thread's ambient `Graph` (`graph.Run(...)` or `using var _ = graph.Activate()`):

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

Explicit constructors (`new Memo<int>(graph, _ => ...)`, `new Memo<int>(graph, seed, prev => ..., owning)`, `Boundary<T>.Suspense` / `Errors` / `Catching`) and `Graph.TryGetCurrent(out var current)` work without ambient activation.

## Factories, capabilities, and LINQ

| C# (`Reactive.*` & extensions) | F# equivalent / notes |
| --- | --- |
| `Signal(initial, [comparer])`, `signal.Update(f)` | `signal`, `createSignal` |
| `signal.AsReadOnly()` (`ReadOnlySignal<T>`) | `Signal.readOnly` — read-only capability handle (`Value`, `TryValue`, `Peek`) |
| `signal.CreatePort()` (`SignalPort<T>`), `port.Post(v)`, `signal.Post(v)` | `Signal.createPort` — thread-safe single-slot coalescing write handle |
| `BindSignalTo(src, targetOrPort)`, `BindMemoTo(src, targetOrPort)`, `src.BindTo(...)` | `bindSignalTo`, `bindMemoTo`, `SignalPort.bind*`; see [Effects and bindings](effects-and-bindings.md) |
| `Memo(compute, [seed], [comparer])`, `OwningMemo(compute, [comparer])` | `memo`, `createMemo`, `createMemoWith` |
| `MemoOn(read, compute, [comparer])`, `OwningMemoOn(read, compute, [comparer])` | Closed-window Phase 2: `compute` runs untracked on unequal settled keys |
| `MemoTable`, `MemoTableWeighted`, `MemoTableByStamp`, `MemoTableByStampWeighted` | `memoTable`, `MemoTable.Create*`; see [Memo tables](memo-tables.md) |
| `Editable(seed)`, `Draft(seed)` | `editable`, `draft`; see [Editable and forms](editable-and-forms.md) |
| `Effect(body)` (`IDisposable`), `EffectOn(compute, act, [comparer])` | `effect`, `createEffect`, `createEffectOn` |
| `Async(compute, [policy])`, `OwningAsync(compute, [policy])`, `AsyncSource<T>()` | `asyncMemo`, `createAsync*`, `createAsyncSource` |
| `AsyncOn(read, compute, [policy])`, `OwningAsyncOn(read, compute, [policy])` | Closed-window async flights over settled keys `(key, [previous,] token)` |
| `Stream(start)`, `StreamFold(seed, fold, start)`, `StreamOn`, `StreamFoldOn` | `stream`; see [Streams and threading](streams-and-threading.md#streams) for `StreamSources` |
| `Debounce`, `Throttle`, `ThrottleFirst`, `ThrottleLast` | `debounced*`, `throttled*`; see [Equality and timing](equality-and-timing.md) |
| `Suspense`, `ErrorBoundary`, `Boundary` (unseeded with `[comparer]`, or seeded with `previous`) | `boundary`, `createSuspense`, `createErrorBoundary`, `createBoundary` |
| `Batch`, `Untrack`, `OnCleanup`, `Flush`, `Root`, `CurrentOwner`, `RunWithOwner` | `batched`, `untracked`, `cleanup`, `flush`, `root`, `getOwner`, `runWithOwner` |
| `KeyedCollection<T, K>(keyOf)`, `Projection(src, keyOf, map)`, `IndexProjection(src, map)` | `createKeyedCollection`, `createProjection`, `createIndexProjection` |
| `Lookup(src, f, affected)`, `Selector(src)` | `createLookup`, `createSelector`; see [Lookups and selectors](lookups-and-selectors.fsx) |

### Read-only and write-only signal capabilities

 Narrow a `Signal<T>` across API boundaries without allocating extra graph nodes:

- **`ReadOnlySignal<T>` (`signal.AsReadOnly()`):** hides `.Value = ...`, `.Update(...)`, and `.Post(...)` behind a `struct` wrapper on .NET (`Id`, `Status`, `Graph`, `Value`, `TryValue`, `Peek`, `IReactive<T>`). **`ReadOnlySignal<T>` provides no performance gain over `Signal<T>`** — it adds thin wrapper/unwrapping indirection when passed through generic interfaces, and exists strictly to enforce a read-only API contract without allocating an identity `Memo<T>` (`signal.Select(x => x)`).
- **`SignalPort<T>` (`signal.CreatePort()`):** thread-safe write capability. Calling `port.Post(value)` (or `signal.Post(value)`) writes inline in `O(1)` on the owning thread (superseding any un-drained off-thread post) and coalesces off-thread bursts into one single-slot inbox item in `O(1)` time and `0 B` steady-state allocation. Disposed target graphs ignore posts silently. Use `source.BindTo(port)` (or `BindSignalTo` / `BindMemoTo`) to bridge settled values across graphs or threads.

### LINQ over reactive values

`RanvierExtensions` provides `Select`, `Zip`, `SelectMany`, and `SelectManyFold` on `Signal<T>`, `Memo<T>`, `AsyncMemo<T>`, `AsyncSource<T>`, and `StreamMemo<T>` with dependency tracking closed inside selector callbacks:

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

For `AsyncMemo<T>` / `AsyncSource<T>`, `source.SelectMany((val, ct) => LoadAsync(val, ct), [policy])` launches flights on unequal settled inputs. For `StreamMemo<K>`, `SelectMany` switches `StreamSource<T>` subscriptions and `SelectManyFold(seed, fold, start)` restarts accumulators per key.

## Per-node equality

Pass an `IEqualityComparer<T>` to `Signal`, `Memo`, `MemoOn`, `OwningMemo`, `OwningMemoOn`, `EffectOn`, or unseeded `Suspense` / `ErrorBoundary` / `Boundary` (seeded boundary overloads use `GraphOptions.Equality`; `null` comparers throw `ArgumentNullException`):

```csharp
var name = Signal("Ada", StringComparer.OrdinalIgnoreCase);
var label = Memo(() => name.Value.Trim(), StringComparer.OrdinalIgnoreCase);
EffectOn(() => label.Value, Console.WriteLine, StringComparer.OrdinalIgnoreCase);
```

Equal signal writes keep the existing value; equal memo outputs cache the new result while suppressing downstream notifications (pending/error transitions still propagate). See [Equality and timing](equality-and-timing.md).

### Bounded memo tables

Use `MemoTable`, `MemoTableWeighted`, `MemoTableByStamp`, or `MemoTableByStampWeighted` to cache per-key derivations under an entry or weight LRU budget (see [Memo tables](memo-tables.md)):

```csharp
var revision = Signal(1);
var parsed = MemoTableByStamp<string, (int Rev, byte[] Bytes), int>(
    maxEntries: 64,
    stampOf: frame => frame.Rev,
    compute: path => (revision.Value, System.Text.Encoding.UTF8.GetBytes($"{path}@{revision.Value}")));

var length = Memo(() => parsed.Get("readme.md").Bytes.Length);
```

Stamp variants retain `stampOf(value)` across payload eviction so downstream readers still cut off when an evicted key recomputes an equal stamp. Optional parameters configure `comparer` / `stampComparer`, `keyComparer`, `maxDormantNodes`, and `onCycle` (avoiding `CycleDetectedException` on recursive keys). Read via `Get(key)`, `TryGet(key)`, or `TryRead(key)`; manage residency via `Evict(key)` and `Trim()`.

## Async values and boundaries

`Async` and `AsyncSource<T>()` participate in the pending/error channel, caught by `Boundary`, `Suspense`, or `ErrorBoundary` (whose seeded overloads pass the last published value or `seed` to fallback/recovery handlers, e.g. `Suspense(() => name.Value, prev => prev, "Loading")`):

```csharp
var query = Signal("");
var results = Async(token => service.SearchAsync(query.Value, token));
var summary = Boundary(
    () => results.Value.Count == 0 ? "No matches" : string.Join(", ", results.Value),
    () => "Searching…",
    error => $"Search failed: {error.Message}");
```

- **Track before `await`:** read every reactive input before the first suspending `await` (or use `AsyncOn(read, (key, token) => ...)`).
- **Previous settled value:** in `Async((previous, token) => ...)`, await `previous.SettledOr(seed)` or `previous.TrySettled()` (`(HasValue, Value)`), which complete synchronously except while waiting behind an earlier flight under `FlightPolicy.Queue`.
- **Non-throwing reads & status:** inspect `Reading<T>` without boundaries via `TryValue`:

```csharp
if (results.TryValue.TryGetValue(out var list)) Console.WriteLine(list.Count);
else if (results.TryValue.TryGetError(out var error)) Console.WriteLine(error.Message);
else Console.WriteLine("pending");

var loadingAny = AnyPending(results, otherAsyncNode); // uses graph.TrackStatus(node)
```

## Collections

`Projection` and `IndexProjection` expose incremental LINQ-named operators (`Where`, `Select`, `OrderBy`, `GroupBy`, `Take`, `Skip`, `Slice`, `Sum`, `Count`, `Any`, `All`, `Aggregate(seed, folder)`, `Aggregate(zero, add, subtract)`), `TryGetValue(key, out var row)` (also on `Lookup`), and `AsObservableCollection()` for WPF, Avalonia, or MAUI list controls.

## Editable keyed collections

For item-by-item mutations without diffing a full snapshot sequence, construct `KeyedCollection<T, K>(keyOf)` inside an active graph:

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

`AddOrUpdate` updates an existing key's row in place or appends new keys; `Remove(key)` runs in `O(1)`; `Edit` batches synchronous mutations. Consume incremental key or settled-value deltas directly with `using var reader = titles.NewKeyReader()` or `titles.NewValueReader()` (`delta.IsReset`, `delta.Keys`, `delta.Changes`, `delta.Positional`); see [Collections](collections.fsx) and [Collection views and aggregates](collection-views-and-aggregates.fsx).

## Binding to XAML

Derive view models from `ReactiveObject` (which implements `INotifyPropertyChanged`, `INotifyDataErrorInfo`, and `IDisposable`, exposing `IsLoading` and `HasErrors`), or compose `new ReactiveBindings(sender, graph)` into an existing base class:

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

- **Loading & errors:** while a `Computed` property is pending, `Value` retains its last settled value (`default` before first settle) and `IsLoading` turns `true` (pass `loadingName` to `Computed(name, compute, loadingName)` for per-property loading notifications). On failure, `HasErrors` turns `true`, `ErrorsChanged` fires, and `GetErrors(name)` yields the exception message.
- **Propagating vs retaining pending state:** reading another bound property's `.Value` on the graph thread tracks it while keeping its last settled value during reloads; read `.Memo.Value` instead when the dependent property should enter loading/error state alongside it.
- **Cross-thread safety & lifetime:** handlers run on the `SynchronizationContext` captured at subscription; off-thread `Writable` setters marshal via `Graph.Dispatch`. Disposing `ReactiveBindings` disposes property memos, commands, and nodes created inside `Bindings.Run(...)`, leaving external signals passed to `Writable` intact.

## Commands

`Bindings.Command` (or standalone `Reactive.Command` on `Graph.Current`) creates a `ReactiveCommand` implementing `ICommand`:

```csharp
Save = Bindings.Command(
    (_, token) => repo.SaveAsync(draft.Value, token),
    () => IsValid && Load is { IsRunning: false },
    CommandPolicy.Disable);
```

- **Eligibility:** `CanExecute` (and tracked `CanRun` / `Enabled`, `IsRunning`, `Error`) evaluates lazily after construction, turning `false` when the predicate reads pending/failed state or while running under `CommandPolicy.Disable`. `CommandPolicy.CancelPrevious` keeps the command enabled and cancels the prior flight's token.
- **Execution:** `ExecuteAsync(parameter)` marshals to the graph thread and awaits completion plus state updates; `ICommand.Execute` stores exceptions in `Error` rather than faulting the UI context. Synchronous `Bindings.Command(param => ...)` batches writes automatically.

## Options and dispatch

Configure graphs with `GraphOptions.Default.WithFlightPolicy(...).WithDispatcher(...).WithThreadAffinity(...).WithEquality(...).WithJournal(...)`. Marshal off-thread work with `graph.Dispatch(() => ...)` or await results via `await graph.DispatchAsync(() => ..., cancellationToken)` (see [Streams and threading](streams-and-threading.md) and [Contracts](../concepts/contracts.md#awaiting-dispatched-work)).

## Tracing

For diagnostics (requiring `Ranvier.CSharp.Traced` or `-p:RanvierTrace=true` for queries; `Tracing.Named` compiles everywhere and `Tracing.Label` is `[Conditional("RANVIER_TRACE")]`):

```csharp
var count = Tracing.Named("count", () => Signal(1));
#if RANVIER_TRACE
Console.WriteLine(Tracing.Why(graph, "/count"));
var stateDoc = Tracing.StateDocument(graph, Tracing.Codecs());
#endif
```

`Tracing` mirrors F# `Trace` / `TraceJson` (`Origin`, `Why`, `WhyDepth`, `WhyNot`, `History`, `WaitingOn`, `Snapshot`, `EventsSince`, `Checkpoint`, `CheckpointOf`, `DumpText`, `Export`, `JsonlSink`, `MemorySink`, `Codec`, and `*Document`). See [Tracing and journal](tracing-and-journal.md).
