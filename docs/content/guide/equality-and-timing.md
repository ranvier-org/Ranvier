---
title: Equality, buffers and timing
description: Configure graph and per-node equality cutoffs, publish in-place buffers, and gate updates with debounce and throttle.
---

`GraphOptions.Equality` sets the default equality cutoff across a graph (`GraphOptions.Default.WithEquality policy` or a custom `IEqualityPolicy`), and individual nodes or Phase-1 inputs can override it with a typed `IEqualityComparer<'T>`:

- **`JsIdentityPolicy` (default):** JavaScript `===` semantics — primitives and strings by value, reference types by reference, `nan <> nan`.
- **`StructuralPolicy`:** `EqualityComparer<'T>.Default` — cuts off equal records, tuples, lists, `Some x`, and `nan` on .NET.

Writing the same object instance back is cut off on both targets. For separately constructed equal values, `.NET` and [Fable](../fable/index.md) compare as follows:

| Type | Default on .NET | Default under Fable | `StructuralPolicy`, both targets |
| --- | --- | --- | --- |
| `int`, `float`, `string`, `None` | Cut off | Cut off | Cut off |
| `nan` | Propagates | Propagates | Cut off on .NET, propagates under Fable |
| `DateTime`, `DateTimeOffset`, `decimal`, `KeyValuePair`, struct records/tuples | Cut off | Propagates | Cut off |
| `Some 1` | Propagates | Cut off | Cut off |
| Records, tuples, lists, `Some` of a record | Propagates | Propagates | Cut off |
| Class without custom equality, `'T[]` arrays | Propagates | Propagates | Propagates |

## Per-node comparers

Override equality on a single source, Phase-1 input key, or Phase-2 output without changing the rest of the graph:

```fsharp
open System
open Ranvier
open Ranvier.CE

let ci = StringComparer.OrdinalIgnoreCase

let configure (rawHost: Signal<string>) (fetchTag: string -> System.Threading.CancellationToken -> System.Threading.Tasks.Task<string>) =
    let name =
        signal {
            comparer ci
            return "Ada"
        }

    let badge =
        memo {
            comparer ci
            let! host = rawHost |> withComparer ci
            return host.Trim ()
        }

    let remoteTag =
        asyncMemo {
            comparer ci
            let! host = rawHost |> withComparer ci
            let! ct = asyncMemo.cancellationToken
            return! fetchTag host ct
        }

    name, badge, remoteTag
```

- **Signals (`signal { comparer cmp; ... }` / `createSignalWithComparer`):** rejects equal writes in place, keeping the stored instance ([`signal_update_noop`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Check.html#signal_update_noop)).
- **Phase-1 input keys (`src |> withComparer keyCmp`):** customizes input key equality on split `memo`, `effect`, `bridge`, `asyncMemo`, and `stream` blocks — either on a single `let!` source or on individual arms of `and!` (unwrapped arms keep the graph policy). An equal key skips Phase 2 and preserves owned scopes, flights, and streams (pre-CE: `createEffectOnWithComparer`).
- **Memos (`memo { comparer outCmp; ... }` / `createMemoWithComparer`, `createMemoOnWithComparer`, `createOwningMemo*WithComparer`):** caches the newly computed value and suppresses downstream observer marks when equal ([`cutoff`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Runs.html#cutoff), [`resolve_clean_unmoved`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Check.html#resolve_clean_unmoved)).
- **Async memos (`asyncMemo { comparer cmp; ... }` / `createAsync*WithComparer`, `createAsyncOnWithComparer`, `createOwningAsync*WithComparer`):** suppresses downstream wakes on equal settled `Ready -> Ready` refreshes (see [Settled-value cutoff](async-and-boundaries.md#settled-value-cutoff)).
- **Boundaries, bridges, and memo tables:** `boundary { comparer cmp; ... }` (`create*BoundaryWithComparer`), `bridge target { comparer cmp; ... }`, and `memoTable { comparer cmp; keyComparer kcmp; ... }` each accept typed comparers. `AsyncSource` has no cutoff, and `StreamMemo` uses `GraphOptions.Equality`.

Null comparers raise `ArgumentNullException` at construction. A throwing signal comparer aborts the write and surfaces to the writer; a throwing computed-node comparer fails that node ([`comparer_throw_contained`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Ownership.html#comparer_throw_contained)). From C#, see [C#](csharp.md).

## Buffers updated in place

Arrays compare by reference on .NET under both `JsIdentityPolicy` and `StructuralPolicy`: mutating `float32[]` in place and writing the same reference back is cut off, while allocating a new array above `85,000 B` hits the Large Object Heap (`3.9x` slower at `512 KB` and `199` Gen2 GCs per `1,000` ticks at `4 MB`). For large buffers (~`85 KB`+) or sparse element edits (~`37–40 ns` vs copying megabytes), publish in place with either a **version counter** or an **always-unequal comparer**:

```fsharp
open System.Collections.Generic
open Ranvier
open Ranvier.CE

let everyWrite<'T> =
    { new IEqualityComparer<'T[]> with
        member _.Equals(_, _) = false
        member _.GetHashCode _ = 0 }

let setupBuffer (integrate: float32[] -> unit) (upload: float32[] -> unit) =
    let positions =
        signal {
            comparer everyWrite
            return Array.zeroCreate<float32> 1_048_576
        }

    effect {
        let! buf = positions
        upload buf
    }

    // Per simulation tick (or increment a separate `version: Signal<int>` beside a plain array):
    integrate positions.Peek
    positions.Value <- positions.Peek
```

- **Downstream memos:** a `memo` returning that same `float32[]` reference cuts off under default equality; add `comparer everyWrite` if it passes the array on, or return a scalar summary (such as `Array.sum`).
- **Batching and thread safety:** multiple writes inside `batched { ... }` wake effects and [bindings](effects-and-bindings.md#one-source-bindings) once per flush. Ranvier's thread guard covers `positions.Value <- ...`, not concurrent element mutations across threads.

## Debounce and throttle

Timed nodes capture upstream changes eagerly on every mark and delay **publication** according to four rules (all four publish their first ready value immediately; zero duration propagates inline without allocating a timer):

| Mode | Pipe combinator / CE header | Admission rule |
| --- | --- | --- |
| Debounce | `debounced delay src` / `debounce delay` | Publishes the latest changed capture after `delay` of quiet; each unequal capture extends the deadline. |
| Leading throttle | `throttledFirst interval src` / `throttleFirst interval` | Admits the leading change and discards changes during `interval` (`0` timers; timestamp check only). |
| Trailing throttle | `throttledLast interval src` / `throttleLast interval` | Opens a fixed `interval` window on the first change and publishes the latest capture at expiry. |
| Leading + trailing | `throttled interval src` / `throttle interval` | Admits the leading change and the latest trailing change; trailing admission starts the next cooldown. |

:::warning Capture runs eagerly
Timing gates publication, not capture evaluation. Keep expensive projections and IO **downstream** of the timed gate — either in Phase 2 of a timed CE or in a node reading a `Timed<'T>`.
:::

In F#, gate an entire static Phase-1 key with a CE header (`debounce`, `throttle`, `throttleFirst`, `throttleLast`, plus optional `clock customClock`) on `memo`, `effect`, `bridge`, `asyncMemo`, or `stream`, or pipe individual inputs through `debounced*` / `throttled*` (and `*With options` accepting `TimedOptions<'T>` with `Clock` and `Comparer`):

```fsharp
let search (http: System.Net.Http.HttpClient) (query: Signal<string>) =
    asyncMemo {
        policy FlightPolicy.CancelPrevious
        debounce (System.TimeSpan.FromMilliseconds 250.)
        let! term = query
        let! ct = asyncMemo.cancellationToken
        return! http.GetStringAsync($"/api/search?q={term}", ct)
    }
```

Explicit-graph factories (`debounce*`, `throttle*` in `TimedCombinators`) and C# `Reactive.Debounce` / `Throttle*` build the same `Timed<'T>` node. `Pending` captures cancel held candidates (`Failed` captures publish immediately, preserving `ErrorOrigin`). `TimedClock.system` uses `Stopwatch` on .NET (`TimedClock.ofTimeProvider` is available on `net10.0`) and `performance.now()` under Fable; without a `SynchronizationContext`, call `graph.Pump ()` on the owning thread when real timers fire (see [Streams, threading and multi-graph dispatch](streams-and-threading.md#dispatcher-selection)).

## Watch admission on the signal map

Both replays inject deterministic `MapClock()` steps (`clock.Advance ms` advances simulated time rather than wall-clock time; see [Signal maps](signal-maps.md)).

### Debounce waits for quiet

Capture `1` at `0 ms` and `2` at `50 ms`: at `100 ms` output stays `0` because the second capture extended the quiet deadline to `150 ms`.

```fsharp map replay code=open code-max-height=24rem
let clock = MapClock()
let input = signal { return 0 }
let admitted =
    input
    |> debouncedWith { Clock = clock; Comparer = None } (System.TimeSpan.FromMilliseconds 100.)
effect {
    let! v = admitted
    printfn "admitted %d" v
}

controls [
    button "Capture 1" (fun () -> input.Value <- 1)
    |> expect "initial publication is held" (fun () -> admitted.Peek = 0)
    button "50 ms, capture 2" (fun () -> clock.Advance 50.; input.Value <- 2)
    |> expect "latest capture is held" (fun () -> admitted.Peek = 0)
    button "Advance time to 100 ms" (fun () -> clock.Advance 50.)
    |> expect "extended deadline has not expired" (fun () -> admitted.Peek = 0)
    button "Advance time to 150 ms" (fun () -> clock.Advance 50.)
    |> expect "latest capture publishes" (fun () -> admitted.Peek = 2)
]
```

### Compare the three throttle modes

`first` admits `1` immediately and drops `2` during its cooldown; `last` holds until `100 ms` and publishes `2`; `both` publishes `1` at `0 ms` and `2` at `100 ms`, starting a fresh cooldown from that trailing admission.

```fsharp map replay
let clock = MapClock()
let input = signal { return 0 }
let options = { Clock = clock; Comparer = None }
let interval = System.TimeSpan.FromMilliseconds 100.
let first = input |> throttledFirstWith options interval
let last = input |> throttledLastWith options interval
let both = input |> throttledWith options interval
effect {
    let! a = first
    and! b = last
    and! c = both
    printfn "%d / %d / %d" a b c
}

controls [
    button "Capture 1" (fun () -> input.Value <- 1)
    |> expect "leading modes publish immediately" (fun () -> (first.Peek, last.Peek, both.Peek) = (1, 0, 1))
    button "50 ms, capture 2" (fun () -> clock.Advance 50.; input.Value <- 2)
    |> expect "trailing modes hold the candidate" (fun () -> (first.Peek, last.Peek, both.Peek) = (1, 0, 1))
    button "Advance time to 100 ms" (fun () -> clock.Advance 50.)
    |> expect "trailing modes publish the latest capture" (fun () -> (first.Peek, last.Peek, both.Peek) = (1, 2, 2))
    button "Capture 3 at 100 ms" (fun () -> input.Value <- 3)
    |> expect "combined mode starts a new cooldown" (fun () -> (first.Peek, last.Peek, both.Peek) = (3, 2, 2))
    button "Advance time to 200 ms" (fun () -> clock.Advance 100.)
    |> expect "next trailing admissions publish" (fun () -> (first.Peek, last.Peek, both.Peek) = (3, 3, 3))
]
```
