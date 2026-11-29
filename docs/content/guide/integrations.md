---
title: Integrations
order: 25
description: Companion packages for Elmish MVU, shared DOM contracts, cross-target JSON wire codecs, and MCP inspection.
---

Four companion packages connect a Ranvier `Graph` to MVU loops, browser/native DOM hosts, cross-runtime JSON transports, and Model Context Protocol (MCP) agents.

## Elmish

`Ranvier.Elmish` (`dotnet add package Ranvier.Elmish`; [API reference](/reference/ranvier-elmish/index.md)) hosts an existing `init` and `update` inside a `Signal<'Model>` with zero dependency on the `Elmish` NuGet package. Views migrate one at a time by reading `Memo<'Field>` selectors instead of re-rendering on every model change.

```fsharp
open Ranvier
open Ranvier.CE
open Ranvier.Elmish

type Address = { City: string; Zip: string }
type Model = { Count: int; Name: string; Address: Address }
type Msg = Increment | Rename of string | Move of string

let init = { Count = 0; Name = "Ada"; Address = { City = "Bergen"; Zip = "5003" } }

let update msg model =
    match msg with
    | Increment -> { model with Count = model.Count + 1 }
    | Rename name -> { model with Name = name }
    | Move city -> { model with Address = { model.Address with City = city } }

use graph = new Graph ()

graph {
    let app = Mvu.create init update
    let count = app.Select _.Count
    let address = app.Select _.Address
    let city = memo { let! a = address in return a.City }

    effect {
        let! c = count
        printfn "count = %d" c
    }

    app.Dispatch Increment        // prints: count = 1
    app.Dispatch (Rename "Grace") // count selector cuts off -> effect stays quiet
}
```

```fsharp map replay code=collapsed
let model = signal { return {| Count = 0; Name = "Ada" |} }
let count = memo { let! m = model in return m.Count }
let mutable effectRuns = 0
effect {
    let! c = count
    effectRuns <- effectRuns + 1
    printfn "count = %d" c
}

controls [
    button "Increment" (fun () -> model.Value <- {| model.Value with Count = model.Value.Count + 1 |})
    |> describe "The count selector publishes 1 and runs its effect."
    |> expect "The count selector publishes 1 and runs its effect." (fun () -> count.Peek = 1 && effectRuns = 2)
    button "Rename Grace" (fun () -> model.Value <- {| model.Value with Name = "Grace" |})
    |> describe "The model changes, but count remains 1 and its effect stays quiet."
    |> expect "The model changes, but count remains 1 and its effect stays quiet." (fun () -> count.Peek = 1 && effectRuns = 2)
]
```

- **Commands (`Mvu.withCmd`):** accepts `('Model * (('Msg -> unit) -> unit) list)` matching `Cmd<'Msg>`. Commands run in list order after the model write ([`mvu_apply_writes_before_commands`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Extensions.html#mvu_apply_writes_before_commands), [`mvu_apply_spec`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Heap.Extensions.html#mvu_apply_spec)).
- **Threads & lifetimes:** off-thread `app.Dispatch` marshals automatically via `Graph.Dispatch` ([Streams and threading](streams-and-threading.md); under `Serialised`, external calls queue for the next drain). `Mvu` attaches to the enclosing `Owner`; once disposed, late command dispatches are silently dropped ([`mvu_disposed_drops_dispatch`](https://ranvier-org.github.io/Ranvier/proofs/Ranvier.Pure.Extensions.html#mvu_disposed_drops_dispatch)).
- **Journaling:** pipe `|> Mvu.journal "cart" cartMsgCodec` to record external and async-command messages on the graph's [input journal](tracing-and-journal.md#deterministic-journal-and-replay).
- **Selector granularity:** every model write re-evaluates observed top-level `app.Select` memos (`O(observed selectors)` — ~48k instructions at 64 fields vs ~607 instructions for a per-field `Signal`; see [Instruction counts](../benchmarks/counters.md)). Nest selectors over sub-records (`address` → `city`) so unchanged subtrees cut off early, or use per-field signals / `editable` handles for high-frequency forms ([Editable values and forms](editable-and-forms.md)).

## Reactive DOM

Use `Ranvier.Dom` on native .NET hosts and `Fable.Ranvier.Dom` in Fable browser projects ([API reference](/reference/ranvier-dom/index.md)) to program against one WebKit-derived DOM and host-service surface (`Document`, `Element`, `EventTarget`, `KeyboardEvent`, `SVGElement`, `CSSStyleDeclaration`).

Bridge host observation services into a `Graph` by seeding a `signal`, dispatching updates, and releasing subscriptions via `cleanup`:

```fsharp
open Ranvier
open Ranvier.CE
open Ranvier.Dom

let observeInput (graph: Graph) (input: InputStateService) =
    graph {
        let state = signal { return input.Current () }
        let sub =
            input.Subscribe (fun _ ->
                let snap = input.Current ()
                graph.Dispatch (fun () -> state.Value <- snap))
        cleanup { sub.Dispose () }
        return state
    }

let observeReducedMotion (media: MediaQueryService) (changed: bool -> unit) =
    let query = media.Match "(prefers-reduced-motion: reduce)"
    cleanup { query.Dispose () }
    changed query.Matches
    let sub = query.Subscribe changed
    cleanup { sub.Dispose () }
```

- **Input, pointer & viewport:** `InputState.create window document maxTouchPoints` tracks focus, trusted modality, and pointer capture; `PointerInput.contacts` / `PointerInput.lock` cover touch lists and gesture-initiated pointer lock; `Viewport.create` and `VisualViewports.create` expose CSS dimensions, DPR, visibility, and scroll (`ViewportScrollService`).
- **Cancellation domains:** `Cancellation.create host` binds `AbortSignal` controllers (`CreateController`, `Timeout`, `Any`, `Abort`) to DOM `Listen` lifetimes and `.NET` tokens (`ToCancellationToken` / `FromCancellationToken`).
- **Capability discovery:** `Capabilities.create ()` registers optional host providers (`KnownKeys`, `Observe`) across shared service families:
  - *Styles & geometry:* `CssQueryService`, `ComputedStyleService`, `StyleSheetService`, `CustomPropertyService`, `StyleValueService`, `StyleMapService`, `GeometryService`, `TransformValueService`, `Coordinates.create`, `SvgPaths`.
  - *Observers & diagnostics:* `ResizeObservation`, `IntersectionObservation`, `MutationObservation`, `DiagnosticsService` (`MatchedRules`, `Cascade`, `BoxModel`, `RenderTree`).
  - *Events, resources & pixels:* `EventService`, `FormDataService`, `FormSubmissionService`, `ResourceService`, `FontSet`, `BinaryValueService`, `BlobUrlService`, `CanvasContextService`, `ImageDataService`, `CanvasExportService`, `SnapshotService`.
  - *Scheduling, motion & platform:* `FrameScheduler` (`ManualFrameScheduler`), `IdleScheduler`, `TimingService`, `AnimationService`, `TimelineService`, `ViewTransitionService`, `ScreenService`, `MediaCapabilitiesService`, `LocaleService`, `TextSegmenter`, `HighlightService`, `UrlService`, `CryptoService`, `WakeLockService`, `NotificationService`, `AppBadgeService`.

## Wire transport

`Ranvier.Wire` (`dotnet add package Ranvier.Wire`; [API reference](/reference/ranvier-wire/index.md)) shares deterministic JSON codecs across .NET (`System.Text.Json`) and Fable (`JavaScript`) using vendored `Ranvier.Wire.Thoth.Json.Core` combinators wrapped in `WireCodec<'T>`:

```fsharp
open Ranvier.Wire
open Ranvier.Wire.Thoth.Json.Core

type Price = { Currency: string; Amount: decimal }

let priceCodec: Codec<Price> =
    objectCodec {
        let! currency = Codec.field "currency" _.Currency Codec.string
        and! amount = Codec.field "amount" _.Amount Codecs.decimal
        return { Currency = currency; Amount = amount }
    }

let wire = WireCodec.ofCodecWith { WireLimits.Default with MaxDepth = 32 } priceCodec
let json = wire.Encode { Currency = "AUD"; Amount = 1.10m } // amount encoded as "1.10"
let decoded: Result<Price, WireError> = wire.Decode json
```

- **Cross-runtime scalar fidelity:** `Codecs.decimal` (scale-preserving string), `Codecs.bigint` (signed integer string bounded by `MaxBigIntDigits`), `Codec.int64` / `Codec.uint64` (decimal string surviving JS `Number`), `Codecs.dateTimeOffset` (millisecond precision + offset), and `Codec.string` / `Codec.char` (rejecting lone UTF-16 surrogates).
- **Shapes & bounds:** compose unions (`variantCodec` + `Codec.case`, `variantCodecWithTag`, `variantCodecTuple`), collections (`Codec.list`, `array`, `dict`, `lossyOption`, `losslessOption`), and recursive types (`Codec.lazily`, `Codec.fix`). `WireLimits` (`MaxDepth`, `MaxItems`, `MaxBigIntDigits`) bounds untrusted payloads before full decoding, classifying failures as `WireError.Syntax`, `Limit`, or `Shape`. Adapt any `WireCodec<'T>` to a [journal codec](tracing-and-journal.md#deterministic-journal-and-replay) via `{ Name = ...; Version = 1; Encode = wire.Encode; Decode = wire.Decode >> Result.mapError string }`.

## Model Context Protocol

:::info Experimental tooling (`Ranvier.Mcp`)
`Ranvier.Mcp` is a source/tooling spike ([API reference](/reference/ranvier-mcp/index.md), runnable cart at [`examples/Ranvier.Mcp.Sample`](https://github.com/ranvier-org/Ranvier/tree/master/examples/Ranvier.Mcp.Sample)); its tool names and schemas may evolve.
:::

`Ranvier.Mcp` exposes named snapshots, authorised MVU messages, and traced provenance queries from a running process to MCP clients without arbitrary code execution. `GraphHost.Start setup` runs a dedicated `Guarded` graph thread whose inbox drains automatically on `host.Invoke` or `Exposure` calls:

```fsharp
type Msg = Add of int
type App = { Mvu: Mvu<int, Msg>; Exposure: Exposure; Adapter: McpAdapter }

let decoders: (string * MessageDecoder<Msg>) list =
    [ "add", fun args -> Result.Ok (Add (args.GetProperty("amount").GetInt32 ())) ]

use host =
    GraphHost.Start (fun _ ->
        let mvu = Mvu.create 0 (fun (Add n) count -> count + n)
        let count = mvu.Select id
        let exposure = Exposure ()
        exposure |> Expose.value "count" (fun (n: int) -> JsonValue.Create n :> JsonNode) (fun () -> count.Value)
        exposure |> Expose.messages mvu decoders
        exposure |> Expose.node "count" count
        exposure.Start ()
        { Mvu = mvu; Exposure = exposure; Adapter = new McpAdapter (exposure) })
```

- **Registrations & snapshots:** register `Expose.value`, `Expose.messages`, `Expose.messageShapes`, and `Expose.node` before `exposure.Start ()`. One effect publishes a monotonic `Snapshot { Version; Values }` whenever any exposed JSON encoding changes. In-process callers and tests can also call thread-safe `exposure.Dispatch(name, args)` and `exposure.WaitVersion(version, timeout)`.
- **MCP resources & tools (protocol `2025-11-25`):**
  - *Resources:* `ranvier://state` and `ranvier://state/{name}` (supporting `resources/subscribe` change notifications).
  - *Core tools:* `snapshot`, `dispatch` (`{message, args}` or batch `messages` returning step diffs), and `wait_version` (`version`, `timeoutMs`).
  - *Traced tools (`RANVIER_TRACE`):* `explain` (`{node, messages}` — runs steps then prints the node's value, creation source line, `why` chain, `whyNot`, `stale:`, `unread:`, and `cutoff:`/`comparer:` hints), `graph` (node counts, exposed nodes, last-moved nodes), and `node` (`around` 0–2 hops, `brief`/`full`). Configure `McpAdapterOptions` (`RawTraceTools`, `SourceRoot`, `AlwaysLoad`).
- **Dev workflows:** avoid file locks across rebuilds with `dotnet fsi --quiet --exec tools/mcp-supervise.fsx <app.dll>` (reloads newer assemblies and replays accepted `dispatch` history), or run stateless single-command checks from shell/CI via `dotnet fsi --quiet --exec tools/mcp-call.fsx <app.dll> explain '{"node":"total","messages":[...]}'`.
