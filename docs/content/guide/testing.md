---
title: Testing async state
order: 11
description: Test async flights, cancellation, boundaries, off-thread pumps, and timed gates deterministically without sleeps.
---

Control when each async flight or timer settles on the test thread, then assert `Pending`{fsharp},
`Ready`{fsharp}, or `Failed`{fsharp} directly. For the runtime contracts under test, see
[Async sources, flights and boundaries](async-and-boundaries.md).

## Setup and fake services

Construct graphs with `ManualDispatcher`{fsharp} so completions on the test thread apply
synchronously while any off-thread completion waits deterministically for `graph.Pump ()`{fsharp}.

Replace remote IO with a fake recording each flight's input, `CancellationToken`{fsharp}, and
`TaskCompletionSource<'T>`{fsharp}. Construct the task completion source **without**
`TaskCreationOptions.RunContinuationsAsynchronously`{fsharp} so `SetResult`{fsharp} /
`SetException`{fsharp} run inline on the test thread:

```fsharp
open System
open System.Threading
open System.Threading.Tasks
open Expecto
open Ranvier
open Ranvier.CE

let newGraph (policy: FlightPolicy) =
    new Graph (
        { GraphOptions.Default with
            Dispatcher = Some (ManualDispatcher () :> IGraphDispatcher)
            FlightPolicy = policy }
    )

type Call<'T> =
    {
        Query: string
        Token: CancellationToken
        Reply: TaskCompletionSource<'T>
    }

let search (g: Graph) =
    g {
        let query = signal { return "a" }
        let calls = ResizeArray<Call<string list>>()

        let hits =
            asyncMemo {
                let! q = query
                let! ct = asyncMemo.cancellationToken
                let call = { Query = q; Token = ct; Reply = TaskCompletionSource<string list>() }
                calls.Add call
                return! call.Reply.Task
            }

        return query, calls, hits
    }
```

## Landing flights, cancellation, and queues

`Reading<'T>`{fsharp} (`TryValue`{fsharp}) uses structural equality (`Failed`{fsharp} compares
exception instances by reference). An `AsyncSource<'T>`{fsharp} needs no fake — drive it directly
with `Settle`{fsharp} and `Fail`{fsharp}:

```fsharp
testCase "flights land, cancel, and queue deterministically" <| fun () ->
    use g = newGraph FlightPolicy.CancelPrevious
    let query, calls, hits = search g

    Expect.equal hits.TryValue Pending "first read starts flight 0"
    calls[0].Reply.SetResult [ "ab"; "ac" ]
    Expect.equal hits.TryValue (Ready [ "ab"; "ac" ]) "flight 0 settled"

    query.Value <- "b"
    hits.TryValue |> ignore
    query.Value <- "c"
    hits.TryValue |> ignore
    Expect.isTrue calls[1].Token.IsCancellationRequested "superseded flight 1 cancelled"

    calls[1].Reply.SetResult [ "stale" ]
    Expect.equal hits.TryValue Pending "superseded result discarded"
    calls[2].Reply.SetException (TimeoutException "timed out")

    match hits.TryValue with
    | Failed ex -> Expect.equal ex.Message "timed out" "preserves original exception"
    | other -> failtestf "expected Failed, got %A" other
```

Under `FlightPolicy.Queue`{fsharp}, complete out-of-order replies to verify start-order
publication:

```fsharp
testCase "Queue publishes every flight in start order" <| fun () ->
    use g = newGraph FlightPolicy.Queue
    let query, calls, hits = search g
    let seen = ResizeArray<string list>()
    g { effect { let! items = hits in seen.Add items } }

    query.Value <- "b"
    calls[1].Reply.SetResult [ "b1" ]
    Expect.isEmpty seen "second flight waits behind first"
    calls[0].Reply.SetResult [ "a1" ]
    Expect.equal (List.ofSeq seen) [ [ "a1" ]; [ "b1" ] ] "applied in start order"
```

## Boundaries and retained values

Assert `(view.Value, view.IsWaiting)`{fsharp} together across initial fallback, settlement, and
refresh retention:

```fsharp
testCase "boundary retains previous result while refreshing" <| fun () ->
    use g = newGraph FlightPolicy.CancelPrevious
    let query, calls, hits = search g

    let results =
        g {
            return
                boundary {
                    pending (ValueOption.defaultValue [])
                    let! items = hits
                    return items
                }
        }

    Expect.equal (results.Value, results.IsWaiting) ([], true) "initial fallback"
    calls[0].Reply.SetResult [ "a1" ]
    Expect.equal (results.Value, results.IsWaiting) ([ "a1" ], false) "settled"
    query.Value <- "b"
    Expect.equal (results.Value, results.IsWaiting) ([ "a1" ], true) "retained during refresh"
```

## Work on other threads

Keep each test as a synchronous `testCase`{fsharp} on the graph's owning thread — in a
`task { ... }`{fsharp} test, continuations after `let!`{fsharp} can resume on another thread-pool
thread and trip `ThreadAffinity.Guarded`{fsharp} on the next write.

- **Real off-thread IO on .NET:** wait until `graph.PendingWork > 0`{fsharp}, then call
  `graph.Pump ()`{fsharp} on the test thread before asserting (see
  [Dispatcher selection](streams-and-threading.md#dispatcher-selection)).

- **Under [Fable](fable.md):** JavaScript promise continuations run on microtasks without using
  the cross-thread inbox (`PendingWork`{fsharp} stays `0`{fsharp}); yield to the microtask queue
  before asserting.

## Virtual time for debounce and throttle

Use an injected monotonic `TimedClock`{fsharp} to advance deadlines and fire callbacks
deterministically without `Thread.Sleep`{fsharp} or `Task.Delay`{fsharp}. See
[Equality, buffers and timing](equality-and-timing.md#debounce-and-throttle) for the publication
rules.

Supply the clock through `TimedOptions<'T>`{fsharp} with `debouncedWith`{fsharp} or
`throttled*With`{fsharp}, or use the `clock`{fsharp} CE header. On `net10.0`,
`TimedClock.ofTimeProvider`{fsharp} wraps
`Microsoft.Extensions.Time.Testing.FakeTimeProvider`{fsharp}. For `MapClock`{fsharp}, see
[Signal maps](signal-maps.md).
