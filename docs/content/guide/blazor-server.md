---
title: Blazor Server
order: 4
---

Give each Blazor Server circuit its own `Graph`{fsharp} configured with
`ThreadAffinity.Serialised`{fsharp}.

A circuit processes one work item at a time on its renderer `SynchronizationContext`{fsharp},
while hopping across thread-pool threads between items; `Serialised`{fsharp} follows that context
and rejects concurrent multi-thread entry[^serialised-acquire].

:::info Blazor WebAssembly
Blazor WebAssembly runs on a single thread and works with the default
`ThreadAffinity.Guarded`{fsharp}.
:::

## One graph per circuit

Register the circuit graph and shared stores as scoped DI services so the graph is constructed on
the renderer's `SynchronizationContext`{fsharp}. Inside each component:

1. Create a `root`{fsharp} scope inside `graph { ... }`{fsharp} during `OnInitialized`{fsharp}.

2. Trigger `InvokeAsync(StateHasChanged)`{fsharp} from an `effect`{fsharp} observing
   `tryRead`{fsharp} of displayed nodes.

3. Dispose the component's `Owner`{fsharp} on `IDisposable.Dispose`{fsharp}, and marshal
   service-level `Graph.Dispose`{fsharp} through `graph.Dispatch`{fsharp}.

```fsharp
module Shop.Cart

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Components
open Microsoft.AspNetCore.Components.Rendering
open Microsoft.Extensions.DependencyInjection
open Ranvier
open Ranvier.CE

type CircuitGraph() =
    let graph = new Graph (GraphOptions.Default.WithThreadAffinity Serialised)
    member _.Graph = graph
    interface IDisposable with
        member _.Dispose() = graph.Dispatch (fun () -> graph.Dispose ())

type CartStore(circuit: CircuitGraph) =
    let lines = circuit.Graph { return signal { return List.empty<decimal> } }
    member _.Lines = lines
    member _.Add(price: decimal) = lines.Value <- price :: lines.Value

let addCart (services: IServiceCollection) =
    services.AddScoped<CircuitGraph>().AddScoped<CartStore> ()

type CartView = { Total: decimal; Count: int }

type CartSummary(circuit: CircuitGraph, cart: CartStore) =
    inherit ComponentBase()

    let graph = circuit.Graph
    let mutable scope: Owner option = None
    let mutable view: Memo<CartView> option = None
    let mutable shipping: AsyncMemo<decimal> option = None

    member private this.Rerender() = this.StateHasChanged ()
    member private this.RequestRender() = this.InvokeAsync (Action this.Rerender) |> ignore

    override this.OnInitialized() =
        graph {
            let owner = root {
                let summary = memo {
                    let! items = cart.Lines
                    return { Total = List.sum items; Count = items.Length }
                }

                let quote = asyncMemo {
                    let! current = summary
                    let! token = asyncMemo.cancellationToken
                    do! Task.Delay (200, token)
                    return if current.Total >= 50m then 0m else 4.99m
                }

                effect {
                    let! _ = tryRead summary
                    and! _ = tryRead quote
                    this.RequestRender ()
                }

                view <- Some summary
                shipping <- Some quote
            }

            scope <- Some owner
        }

    override this.BuildRenderTree(builder: RenderTreeBuilder) =
        match view, shipping with
        | Some summary, Some quote ->
            let cartView = summary.Value
            let delivery =
                match quote.TryValue with
                | Ready cost -> $"shipping %M{cost}"
                | Pending -> "shipping: calculating"
                | Failed ex -> $"shipping unavailable: %s{ex.Message}"

            builder.OpenElement (0, "p")
            builder.AddContent (1, $"%d{cartView.Count} items, %M{cartView.Total}, %s{delivery}")
            builder.CloseElement ()
            builder.OpenElement (2, "button")
            builder.AddAttribute (3, "onclick", EventCallback.Factory.Create (this, Action (fun () -> cart.Add 9.99m)))
            builder.AddContent (4, "Add")
            builder.CloseElement ()
        | _ -> ()

    interface IDisposable with
        member _.Dispose() = scope |> Option.iter _.Dispose()
```

```fsharp map replay code=collapsed
let desk = Desk<decimal>()
let lines = signal { return [ 9.99m ] }
let total = memo { let! xs = lines in return List.sum xs }
let shipping = createAsync (fun _ _ -> desk.Quote total.Value)
let view =
    boundary {
        pending (fun _ -> "shipping: calculating")
        let! cost = shipping
        return sprintf "shipping %M" cost
    }
effect {
    let! t = total
    and! v = view
    printfn "total %M, %s" t v
}

controls [
    button "Add five items" (fun () -> lines.Value <- lines.Value @ List.replicate 5 9.99m)
    |> describe "The new total starts another shipping quote and shows the loading fallback."
    |> expect "The new total starts another shipping quote and shows the loading fallback." (fun () -> desk.Pending = 1 && view.Peek = "shipping: calculating")
    button "Answer quote" (fun () -> desk.Settle (if total.Value >= 50m then 0m else 4.99m))
    |> describe "The total exceeds 50, so the settled shipping quote is free."
    |> expect "The total exceeds 50, so the settled shipping quote is free." (fun () -> shipping.Peek = 0m)
]
```

## Threading, dispatch, and common traps

- **Event handlers** run on the circuit's `SynchronizationContext`{fsharp}. A direct signal write
  such as `cart.Add`{fsharp} flushes effects inline.

- **Rendering** runs on the same context. `BuildRenderTree`{fsharp} reads glitch-free
  `summary.Value`{fsharp} and `quote.TryValue`{fsharp}.

- **Off-context access:** `Task.Run`{fsharp} or `ConfigureAwait(false)`{fsharp} continuations run
  outside the circuit's context; direct graph writes/reads there throw
  `ran on thread N outside the synchronisation context this Serialised graph was constructed on`.

- **Background updates:** built-in `asyncMemo`{fsharp} settlements automatically post back through
  the graph dispatcher; marshal manual background callbacks with `graph.Dispatch`{fsharp} (or
  `SignalPort.Post`{fsharp} for coalesced latest-value updates; see
  [Streams and threading](streams-and-threading.md)).

- **Concurrent circuit entry:** if two threads enter the circuit's context simultaneously (e.g.
  [dotnet/aspnetcore#69323](https://github.com/dotnet/aspnetcore/issues/69323)),
  `Serialised`{fsharp} throws `ran on thread N while thread M was inside this Serialised graph`
  without corrupting state (see [Contracts](../concepts/contracts.md#serialised-hosts)).

- **Queued vs inline writes:** under `Serialised`{fsharp}, `Graph.Dispatch`{fsharp}, C#
  `BoundSignal`{fsharp} setters, `ReactiveCommand.Execute`{fsharp}
  ([C# commands](csharp.md#commands)), and `Mvu.Dispatch`{fsharp}
  ([Elmish](integrations.md#elmish)) execute inline *only* when a thread is already inside the
  graph; called from a Blazor event handler outside the graph, they queue for the next posted
  drain. Write a `Signal`{fsharp} directly when the handler needs the updated value immediately.

[^serialised-acquire]: [`serialised_acquire_mutual_exclusion`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Pure.Concurrency.html#serialised_acquire_mutual_exclusion), [`serialised_acquire_spec`](https://ranvier-org.github.io/Ranvier.NET/proofs/Ranvier.Heap.Concurrency.html#serialised_acquire_spec).
