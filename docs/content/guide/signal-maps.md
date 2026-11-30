---
title: Signal maps
order: 8
description: Live, animated maps of the graph behind a docs example.
---

A signal map draws the live dependency graph behind an example. Writes flash, marks travel along edges, computations light up, and async flights start, settle, fail, or drop. Maps run the real Ranvier engine compiled to JavaScript with tracing enabled, driven directly by the [trace log](tracing-and-journal.md).

Use **Example code** to expand or collapse a map's source (keyboard-accessible and server-rendered when JavaScript is disabled).

## Reading a map

Press **Add tea**, then **Settle quote**. A cart's subtotal feeds a shipping quote answered by the buttons.

```fsharp map
let desk = Desk<int>()
let lines = createSignal [ "tea", 4, 1 ]

let subtotal =
    createMemo (fun _ ->
        lines.Value |> List.sumBy (fun (_, price, qty) -> price * qty))

let shipping = createAsync (fun _ _ -> desk.Quote subtotal.Value)
let total = createMemo (fun _ -> subtotal.Value + shipping.Value)
createEffect (fun () -> printfn $"total {total.Value}")

controls [
    button "Add tea" (fun () -> lines.Value <- lines.Value @ [ "tea", 4, 1 ])
    button "Settle quote" (fun () -> desk.Settle 5)
    button "Fail quote" (fun () -> desk.Fail "quote down")
]
```

Sources sit on the left and observers on the right; edges point from read sources to their observers, with the latest value shown above each node.

| Mark | Node |
| --- | --- |
| Solid circle | `Signal`{fsharp} (flashes on direct write or coalesced `SignalPort`{fsharp} drain) |
| Dashed circle | `AsyncSource`{fsharp} or `AsyncMemo`{fsharp} |
| Rounded rectangle | `Memo`{fsharp}, `Boundary`{fsharp}, or `Projection`{fsharp} |
| Box with header + key rows | Expanded `Projection`{fsharp}, `Lookup`{fsharp}, or `MemoTable`{fsharp} (`peer · name` caption on peer graphs) |
| Thick rounded rectangle | `Timed`{fsharp} (`debounce`{fsharp} or `throttle*`{fsharp}) |
| Dashed rounded rectangle | `StreamMemo`{fsharp} |
| Diamond | `Effect`{fsharp}, `Binding`{fsharp}, or `bridge`{fsharp} (with a dashed outgoing link to its target signal) |

| Look | State |
| --- | --- |
| Faded | Created and not yet run |
| Filled | Running |
| Spinning ring / fading ring | Flight in progress / superseded flight dropped |
| Dotted outline, dimmed value | Waiting on a pending source |
| Red outline and value | Failed (value shows the error message) |
| Dashed thick outline, `◷` caption | Timed admission window open; value above stays the published output |
| Doubled outline | Stream is open |
| Dashed key row (`–` or `⌗<stamp>`) | Evicted `MemoTable`{fsharp} slot (`⌗<stamp>` retains its stamp for cutoff) |

A dot travelling an edge is a staleness mark (bright when the source's value moved). Hover or focus any node for its path, state, residency/timing details, and run count; click or press Enter to view its `Trace.why`{fsharp} cause chain. Try timed windows in [Equality and timing](equality-and-timing.md#watch-admission-on-the-signal-map).

## Timelines and replays

`timeline` adds **Play**, **Step**, **Speed** (`0.25`–`4`, preserved across **Reset**; `speed=` sets the initial multiplier), and an event scrub bar. Try **Two quick writes** below to watch a superseded flight drop (`drop shipping (superseded)`), then **Settle quote**:

```fsharp map timeline
let desk = Desk<int>()
let qty = createSignal 1
let subtotal = createMemo (fun _ -> 4 * qty.Value)
let shipping = createAsync (fun _ _ -> desk.Quote subtotal.Value)
createEffect (fun () -> printfn $"shipping {shipping.Value}")

controls [
    button "Two quick writes" (fun () ->
        qty.Value <- qty.Value + 1
        qty.Value <- qty.Value + 1)
    button "Settle quote" (fun () -> desk.Settle 5)
]
```

Sliders write on movement and toggles on each flip:

```fsharp map timeline
let qty = createSignal 1
let gift = createSignal false
let subtotal = createMemo (fun _ -> 4 * qty.Value)
let total = createMemo (fun _ -> subtotal.Value + (if gift.Value then 2 else 0))
createEffect (fun () -> printfn $"total {total.Value}")

controls [
    sliderSignal "Qty" (1, 10) qty [ 3 ]
    toggleSignal "Gift wrap" gift [ true ]
]
```

`replay` runs setup and every control in order, opening at the end of setup ready to **Play** or scrub (highlighting each running binding's source lines):

```fsharp map replay
let desk = Desk<int>()
let lines = createSignal [ "tea", 4, 1 ]

let subtotal =
    createMemo (fun _ ->
        lines.Value |> List.sumBy (fun (_, price, qty) -> price * qty))

let shipping = createAsync (fun _ _ -> desk.Quote subtotal.Value)
let total = createMemo (fun _ -> subtotal.Value + shipping.Value)
createEffect (fun () -> printfn $"total {total.Value}")

controls [
    button "Add tea" (fun () -> lines.Value <- lines.Value @ [ "tea", 4, 1 ])
    button "Settle quote" (fun () -> desk.Settle 5)
]
```

Under `policy=queue`, flights apply in start order — answering the newest quote waits until the older two settle:

```fsharp map replay policy=queue
let desk = Desk<int>(queued = true)
let qty = createSignal 1
let subtotal = createMemo (fun _ -> 4 * qty.Value)
let shipping = createAsync (fun _ _ -> desk.Quote subtotal.Value)
createEffect (fun () -> printfn $"shipping {shipping.Value}")

controls [
    sliderSignal "Qty" (1, 10) qty [ 2; 3 ]
    button "Answer the newest" (fun () -> desk.SettleNewest 12)
    button "Answer the older two" (fun () ->
        desk.Settle 4
        desk.Settle 8)
]
```

## Writing a map

A `fsharp map` fence opens `Ranvier`{fsharp}, `Ranvier.CE`{fsharp}, and `Ranvier.Docs.Maps`{fsharp} automatically and ends with `controls [ ... ]`{fsharp}. Top-level bindings created with `signal`{fsharp}, `memo`{fsharp}, `memoTable`{fsharp}, `asyncMemo`{fsharp}, `stream`{fsharp}, `boundary`{fsharp}, `editable`{fsharp}, `draft`{fsharp}, `effect`{fsharp} / `bridge`{fsharp} (with `node`{fsharp}), `create*`{fsharp}, `debounce*`{fsharp} / `throttle*`{fsharp}, and `Projection.*`{fsharp} aggregates automatically receive their binding's name; use `Trace.named "name" (fun () -> ...)`{fsharp} inside callbacks.

:::details Map fence options

| Flag | Effect |
| --- | --- |
| `timeline` / `replay` | Adds Play/Step/scrub bar; `replay` pre-records every control in order. |
| `speed=` | Initial playback multiplier from `0.25` to `4` (default `1`). |
| `policy=` | Graph `FlightPolicy`{fsharp}: `cancel-previous` (default), `keep-latest`, `queue`, `finish-current`, `drop`, `drop-while-pending`. |
| `groups=` | Collection display: `expand` (default box with key rows) or `collapse` (single node). |
| `code=`, `code-max-height=` | Initial disclosure state (`open` or `collapsed`) and max CSS height (e.g. `24rem`). |
| `id=`, `show=` | Explicit host id, and whether to display `both` (default), `output`, `inline`, or `code`. |

:::

### Controls

- `controls [ ... ]`{fsharp}: ordered list of interactive widgets and replay steps.
- `button label action`{fsharp}: runs `action`{fsharp} on click and once in a replay.
- `sliderSignal label (min, max) sig replay`{fsharp}, `numberSignal label sig replay`{fsharp}, `textSignal label sig replay`{fsharp}, `toggleSignal label sig replay`{fsharp}: bind directly to a `Signal<_>`{fsharp} via `Peek`{fsharp} (adding no graph observer edges; numbers and text commit on Enter or blur).
- `slider`{fsharp}, `number`{fsharp}, `text`{fsharp}, `toggle`{fsharp}: callback variants `(label ... start replay set)`{fsharp} for computed writes such as collection edits.
- `Desk<'T>(?queued)`{fsharp}: mock async service (`Quote`{fsharp}, `Settle`{fsharp}, `Fail`{fsharp}, `SettleNewest`{fsharp}, `FailNewest`{fsharp}, `Pending`{fsharp}).
- `Feed<'T>()`{fsharp}: mock stream source (`Source`{fsharp}, `Push`{fsharp}, `Burst`{fsharp}, `Complete`{fsharp}, `Fail`{fsharp}; see [Streams](streams-and-threading.md#streams)).
- `MapClock()`{fsharp}: deterministic manual `TimedClock`{fsharp} (`clock.Advance ms`{fsharp}).
- `peerGraph "name"`{fsharp} and `OffThread()`{fsharp}: `peerGraph`{fsharp} registers a secondary traced `Graph`{fsharp} whose nodes carry `name ·` captions and merge into the timeline (for cross-graph `bridge`{fsharp} / `SignalPort`{fsharp} maps); `OffThread().Run(fun () -> ...)`{fsharp} simulates off-thread producers and pumps queued inbox drains.

### Bound inputs

Change the fields, then press **Load another order** — batched external writes update all four bound widgets while preserving unfinished edits when a signal is unchanged:

```fsharp map timeline code=collapsed
let qty = createSignal 1
let price = createSignal 4.5
let name = createSignal "Tea"
let gift = createSignal false
let total = createMemo (fun _ -> float qty.Value * price.Value + (if gift.Value then 2.0 else 0.0))
createEffect (fun () -> printfn "%s: total %.2f" name.Value total.Value)

let quantityInput = sliderSignal "Qty" (1, 10) qty [ 3 ]
let priceInput = numberSignal "Price" price [ 6.5 ]
let nameInput = textSignal "Name" name [ "Coffee" ]
let giftInput = toggleSignal "Gift wrap" gift [ true ]

controls [
    quantityInput
    priceInput
    nameInput
    giftInput
    button "Load another order" (fun () ->
        batch (fun () ->
            qty.Value <- 2
            price.Value <- 8.0
            name.Value <- "Jam"
            gift.Value <- false))
    |> expect "the fields follow the loaded order" (fun () ->
        quantityInput.Binding.Value () = InputValue.Integer 2 &&
        priceInput.Binding.Value () = InputValue.Number 8.0 &&
        nameInput.Binding.Value () = InputValue.Text "Jam" &&
        giftInput.Binding.Value () = InputValue.Toggle false &&
        total.Peek = 16.0)
]
```

### Explain and check a replay

Pipe a control into `describe "caption"`{fsharp} to display step captions during playback, and `expect "message" (fun () -> ...)`{fsharp} (using `Peek`{fsharp} so lazy memos stay unforced) to verify invariants under Node.js during the docs build:

```fsharp map replay speed=0.5 code=collapsed
let count = createSignal 1
let doubled = createMemo (fun _ -> count.Value * 2)
createEffect (fun () -> doubled.Value |> ignore)

controls [
    button "Write 5" (fun () -> count.Value <- 5)
    |> describe "The write refreshes doubled from 2 to 10."
    |> expect "doubled settles at 10" (fun () -> doubled.Peek = 10)
]
```

## Collections

Projections, lookups, and memo tables render as a container box with the host node on top and one row per key below:

```fsharp map timeline
let lines = createSignal [ "tea", 1; "jam", 2 ]
let rows = createProjection fst (fun (_, qty) -> 4 * qty) (fun () -> lines.Value)
let total = createMemo (fun _ -> rows.Keys |> Array.sumBy rows.Get)
createEffect (fun () -> printfn $"total {total.Value}")

controls [
    slider "Tea" (1, 5) 1 [ 3 ] (fun qty ->
        lines.Value <- lines.Value |> List.map (fun (sku, q) -> sku, (if sku = "tea" then qty else q)))
    toggle "Egg" false [ true ] (fun on ->
        lines.Value <-
            if on then lines.Value @ [ "egg", 1 ]
            else lines.Value |> List.filter (fun (sku, _) -> sku <> "egg"))
]
```

Nodes allocated inside a `createProjectionWith`{fsharp} per-key factory sit beside their key's row:

```fsharp map timeline
let desk = Desk<int>(queued = true)
let lines = createSignal [ "tea"; "jam" ]
let prices =
    createProjectionWith id (fun sku ->
        let quote = Trace.named "quote" (fun () -> createAsync (fun _ _ -> desk.Quote (sku ())))
        fun () -> quote.Value) (fun () -> lines.Value)
createEffect (fun () -> printfn "tea %d" (prices.Get "tea"))
createEffect (fun () -> printfn "jam %d" (prices.Get "jam"))

controls [
    button "Settle the oldest" (fun () -> desk.Settle 4)
    button "Fail the oldest" (fun () -> desk.Fail "no stock")
]
```

Pointwise `Lookup`{fsharp} and `createSelector`{fsharp} rows mark only the keys affected by a transition:

```fsharp map timeline
let selected = createSignal 1
let isSelected = createSelector (fun () -> selected.Value)
let first = createMemo (fun _ -> isSelected.Get 1)
let second = createMemo (fun _ -> isSelected.Get 2)
let third = createMemo (fun _ -> isSelected.Get 3)
createEffect (fun () -> printfn $"{first.Value} {second.Value} {third.Value}")

controls [
    sliderSignal "Selected" (1, 3) selected [ 2; 3 ]
]
```

Pass `groups=collapse` to fold a collection's rows and per-key nodes into one summary node:

```fsharp map timeline groups=collapse
let lines = createSignal [ "tea", 1; "jam", 2 ]
let rows = createProjection fst (fun (_, qty) -> 4 * qty) (fun () -> lines.Value)
let total = createMemo (fun _ -> rows.Keys |> Array.sumBy rows.Get)
createEffect (fun () -> printfn $"total {total.Value}")

controls [
    slider "Tea" (1, 5) 1 [ 3 ] (fun qty ->
        lines.Value <- lines.Value |> List.map (fun (sku, q) -> sku, (if sku = "tea" then qty else q)))
]
```

## A bespoke map

:::details Build a SignalMap component directly

`SignalMap`{fsharp} (and `SignalMapWithSpeed speed`{fsharp}) returns a `Ranvier.View` `Component<unit>`{fsharp} rendered on the server and hydrated in the browser via `fsharp ranvier render=...`:

```fsharp ranvier render=Thermo.Thermometer
module Thermo =
    open Ranvier
    open Ranvier.Docs.Maps

    let scenario (graph: Graph) =
        use _ = graph.Activate ()
        let celsius = Trace.named "celsius" (fun () -> createSignal 20.0)
        let fahrenheit = Trace.named "fahrenheit" (fun () -> createMemo (fun _ -> celsius.Value * 9.0 / 5.0 + 32.0))
        let warm = Trace.named "warm" (fun () -> createMemo (fun _ -> celsius.Value >= 25.0))
        createEffect (fun () -> printfn $"{fahrenheit.Value}°F, warm: {warm.Value}")

        controls [
            button "Warmer" (fun () -> celsius.Value <- celsius.Value + 5.0)
            button "Cooler" (fun () -> celsius.Value <- celsius.Value - 5.0)
        ]

    let Thermometer = SignalMap (Live scenario) FlightPolicy.CancelPrevious [||] false Grouping.Expand
```

:::

## Edit a map

Edit the code below and press **Run** to compile in the browser and mount a fresh interactive graph (try experimenting with patterns from the [home page's cart](../index.md#watch-the-graph-think)):

```fsharp live
open Ranvier
open Ranvier.Docs.Maps

let scenario (graph: Graph) =
    use _ = graph.Activate ()
    let price = Trace.named "price" (fun () -> createAsyncSource<int> ())
    let total = Trace.named "total" (fun () -> createMemo (fun _ -> price.Value * 3))

    let view =
        Trace.named "view" (fun () ->
            createBoundary
                (fun _ -> "Loading…")
                (fun ex _ -> "Unavailable: " + ex.Message)
                (fun () -> sprintf "Total %d" total.Value))

    createEffect (fun () -> printfn "%s" view.Value)

    let offline = exn "feed offline"

    controls [
        button "Settle 4" (fun () -> price.Settle 4)
        button "Fail" (fun () -> price.Fail offline)
        button "Settle 5" (fun () -> price.Settle 5)
    ]

let map = SignalMap (Live scenario) FlightPolicy.CancelPrevious [||] true Grouping.Expand

// The mount and its graph live as long as the editor's output.
let mounted = MapMount.body map
```

## Limits and next steps

Keep scenarios compact (~10 nodes): layout uses longest-path layering without edge-crossing minimisation, initial signal values appear on first write, values truncate at 16 characters (full text on hover), and Fable reference equality applies to `decimal`{fsharp}, `DateTime`{fsharp}, and structs (see [Fable](../fable/index.md)). Continue with [Tracing and journal](tracing-and-journal.md) and [Async and boundaries](async-and-boundaries.md).
