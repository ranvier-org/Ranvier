namespace Ranvier.Internal

open System
open System.Collections.Generic
open System.ComponentModel
open System.Runtime.CompilerServices
open System.Threading
open System.Threading.Tasks
open Ranvier

/// <summary>Phantom phase marker indicating a computation-expression step whose body has not executed yet.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ColdPhase = struct end

/// <summary>Phantom phase marker indicating a computation-expression step rooted in a reactive bind.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type BoundPhase = struct end

/// <summary>Phantom leaf marker indicating an <c>effect</c> step eligible for static <c>EffectOn</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type IsLeaf = struct end

/// <summary>Phantom key marker indicating a step rooted in a single or <c>and!</c>-merged static Phase-1 key.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type StaticKey = struct end

/// <summary>Phantom key marker indicating a step requiring dynamic dependency tracking.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type DynamicKey = struct end

/// <summary>Phantom leaf marker indicating a step past Phase-2 leaf status, parameterized by static vs dynamic key.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NotLeaf<'Key> = struct end

/// <summary>Phantom scope mode marker for pure memo computation expressions.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type PureMode = struct end

/// <summary>Phantom scope mode marker for owning memo computation expressions.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type OwningMode = struct end

/// <summary>Phantom mode marker for option-deduplicating memo computation expressions.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type OptionMode = struct end

/// <summary>Phantom marker indicating that no <c>previous</c> context token was bound.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoPrev = struct end

/// <summary>Phantom marker indicating that a <c>previous</c> or <c>previousOr</c> token was bound.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type WithPrev = struct end

/// <summary>Phantom marker indicating an <c>effect</c> expression returning <c>unit</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type UnitOut = struct end

/// <summary>Phantom marker indicating an <c>effect</c> expression returning <c>INode</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NodeOut = struct end

/// <summary>Phantom marker indicating no <c>comparer</c> header operation was supplied.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoCmp = struct end

/// <summary>Phantom marker carrying an explicit output <c>IEqualityComparer</c> from a <c>comparer</c> header operation.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type WithCmp<'U> =
    val Comparer: IEqualityComparer<'U>
    new(comparer: IEqualityComparer<'U>) = { Comparer = comparer }

/// <summary>Phantom marker indicating no <c>pending</c> header operation on <c>boundary</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoPending = struct end

/// <summary>Phantom marker carrying the <c>pending</c> fallback handler on <c>boundary</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type WithPending<'U> =
    val OnPending: 'U voption -> 'U
    new(onPending: 'U voption -> 'U) = { OnPending = onPending }

/// <summary>Phantom marker indicating no <c>failed</c> header operation on <c>boundary</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoFailed = struct end

/// <summary>Phantom marker carrying the <c>failed</c> recovery handler on <c>boundary</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type WithFailed<'U> =
    val OnFailed: exn -> 'U voption -> 'U
    new(onFailed: exn -> 'U voption -> 'U) = { OnFailed = onFailed }

/// <summary>Context token bound inside <c>memo</c> to read the previous value as <c>'U voption</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MemoPreviousToken = struct end

/// <summary>Context token bound inside <c>memo</c> to read the previous value with fallback seed.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MemoPreviousOrToken<'U> =
    val Seed: 'U
    new(seed: 'U) = { Seed = seed }

/// <summary>Context token bound inside <c>editable</c> to read the seed's previous value as <c>'U voption</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type EditablePreviousToken = struct end

/// <summary>Context token bound inside <c>editable</c> to read the seed's previous value with fallback seed.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type EditablePreviousOrToken<'U> =
    val Seed: 'U
    new(seed: 'U) = { Seed = seed }

/// <summary>Context token bound inside <c>draft</c> to read the seed's previous value as <c>'U voption</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type DraftPreviousToken = struct end

/// <summary>Context token bound inside <c>draft</c> to read the seed's previous value with fallback seed.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type DraftPreviousOrToken<'U> =
    val Seed: 'U
    new(seed: 'U) = { Seed = seed }

/// <summary>Phantom marker indicating no explicit <c>FlightPolicy</c> header operation on <c>asyncMemo</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type DefaultPolicy = struct end

/// <summary>Phantom marker carrying an explicit <c>FlightPolicy</c> header operation on <c>asyncMemo</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ExplicitPolicy =
    val Policy: FlightPolicy
    new(policy: FlightPolicy) = { Policy = policy }

/// <summary>Composite phantom/value carrier pairing <c>FlightPolicy</c> and output <c>comparer</c> inside <c>AsyncHeader</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type AsyncOpts<'Pol, 'Cmp> =
    val Pol: 'Pol
    val Cmp: 'Cmp
    new(pol: 'Pol, cmp: 'Cmp) = { Pol = pol; Cmp = cmp }

/// <summary>Context token bound inside <c>asyncMemo</c> to obtain <c>Previous&lt;'U&gt;</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type AsyncPreviousToken = struct end

/// <summary>Context token bound inside <c>asyncMemo</c> to obtain the flight <c>CancellationToken</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type AsyncCancellationToken = struct end

/// <summary>Phantom mode marker indicating latest-item mode on <c>stream</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type LatestMode = struct end

/// <summary>Phantom mode marker carrying seed and folder from <c>fold</c> on <c>stream</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type FoldMode<'S, 'T> =
    val Seed: 'S
    val Folder: 'S -> 'T -> 'S
    new(seed: 'S, folder: 'S -> 'T -> 'S) = { Seed = seed; Folder = folder }

/// <summary>Context token bound inside <c>stream</c> to obtain the stream <c>CancellationToken</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type StreamCancellationToken = struct end

/// <summary>Phantom marker indicating no timing header operation (<c>debounce</c>/<c>throttle*</c>) was supplied.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoTiming = struct end

/// <summary>Phantom marker indicating no explicit <c>clock</c> header operation was supplied after a timing header.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoClock = struct end

/// <summary>Phantom marker indicating an explicit <c>clock</c> header operation was supplied after a timing header.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type HasClock = struct end

/// <summary>Runtime configuration value for an internal Phase-1 <c>Timed&lt;'K&gt;</c> gate.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type TimedConfig =
    val Mode: int
    val Duration: TimeSpan
    val Clock: TimedClock

    new(mode: int, duration: TimeSpan, clock: TimedClock) =
        {
            Mode = mode
            Duration = duration
            Clock = clock
        }

/// <summary>Phantom-tagged timing header descriptor carrying mode, duration, and clock.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type TimedSpec<'Clk> =
    val Config: TimedConfig

    new(mode: int, duration: TimeSpan, clock: TimedClock) =
        {
            Config = TimedConfig (mode, duration, clock)
        }

/// <summary>Context token bound inside <c>root</c> via <c>let! o = root.owner</c> to obtain the created <c>Owner</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type RootOwnerToken = struct end

/// <summary>Unit body marker for <c>root</c> returning the created <c>Owner</c> directly.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type RootFire = struct end

/// <summary>Explicit return carrier for <c>root</c> returning <c>'T</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type RootResult<'T> =
    val Value: 'T
    new(value: 'T) = { Value = value }

/// <summary>Explicit return carrier for <c>signal</c> returning <c>'T</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type SignalResult<'T> =
    val Value: 'T
    new(value: 'T) = { Value = value }

/// <summary>Header descriptor configured via <c>comparer</c> inside <c>signal</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type SignalHeader<'Cmp> =
    val Cmp: 'Cmp
    new(cmp: 'Cmp) = { Cmp = cmp }

/// <summary>Configured <c>signal</c> body preserving explicit comparer selection.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ConfiguredSignal<'Cmp, 'T> =
    val Header: SignalHeader<'Cmp>
    val Body: unit -> SignalResult<'T>
    new(header: SignalHeader<'Cmp>, body: unit -> SignalResult<'T>) = { Header = header; Body = body }

/// <summary>Delayed body wrapper for implicit <c>Graph</c> computation expressions.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type GraphDelayed<'T> =
    val InvokeFn: unit -> 'T
    new(invokeFn: unit -> 'T) = { InvokeFn = invokeFn }

    member inline this.Invoke() : 'T =
        this.InvokeFn ()

/// <summary>Delayed body wrapper for implicit <c>Owner</c> computation expressions.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type OwnerDelayed<'T> =
    val InvokeFn: unit -> 'T
    new(invokeFn: unit -> 'T) = { InvokeFn = invokeFn }

    member inline this.Invoke() : 'T =
        this.InvokeFn ()

/// <summary>Fire-and-forget <c>unit</c> body marker for <c>dispatch</c> routing to <c>Graph.Dispatch</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type DispatchFire = struct end

/// <summary>Explicit return carrier for <c>dispatch</c> routing to <c>Graph.DispatchAsync</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type DispatchResult<'T> =
    val Value: 'T
    new(value: 'T) = { Value = value }

/// <summary>Phantom marker indicating no <c>cancellation</c> header operation on <c>dispatch</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoCancel = struct end

/// <summary>Phantom marker carrying a <c>CancellationToken</c> from <c>cancellation</c> on <c>dispatch</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type WithCancel =
    val Token: CancellationToken
    new(token: CancellationToken) = { Token = token }

/// <summary>Header descriptor configured via <c>cancellation</c> inside <c>dispatch</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type DispatchHeader<'Tok> =
    val Tok: 'Tok
    new(tok: 'Tok) = { Tok = tok }

/// <summary>Configured <c>dispatch</c> step preserving cancellation header and body step flavor.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ConfiguredDispatch<'Tok, 'Step> =
    val Header: DispatchHeader<'Tok>
    val Body: unit -> 'Step
    new(header: DispatchHeader<'Tok>, body: unit -> 'Step) = { Header = header; Body = body }

/// <summary>Context token bound inside <c>memoTable</c> via <c>let! k = memoTable.key</c> to obtain the active slot key.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MemoTableKeyToken = struct end

/// <summary>Phantom marker indicating no budget header operation on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoTableBudget = struct end

/// <summary>Phantom marker indicating <c>maxEntries</c> or <c>maxWeight</c> was configured on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type HasTableBudget = struct end

/// <summary>Phantom marker indicating default value cutoff on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoTableCutoff = struct end

/// <summary>Phantom marker indicating explicit value <c>comparer</c> cutoff on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type HasTableValueCmp = struct end

/// <summary>Phantom marker indicating default stamp equality on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoStampCmp = struct end

/// <summary>Phantom marker indicating explicit <c>stampComparer</c> on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type HasStampCmp = struct end

/// <summary>Stamp cutoff descriptor configured via <c>stamp</c> and optional <c>stampComparer</c> on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type TableStampSpec<'V, 'Stamp, 'StampCmp> =
    val StampOf: 'V -> 'Stamp
    val StampComparer: IEqualityComparer<'Stamp> voption

    new(stampOf: 'V -> 'Stamp, stampComparer: IEqualityComparer<'Stamp> voption) =
        {
            StampOf = stampOf
            StampComparer = stampComparer
        }

/// <summary>Phantom marker indicating default key equality on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoTableKeyCmp = struct end

/// <summary>Phantom marker indicating explicit <c>keyComparer</c> on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type HasTableKeyCmp = struct end

/// <summary>Phantom marker indicating default dormant-slot limit on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoTableDormant = struct end

/// <summary>Phantom marker indicating explicit <c>maxDormant</c> limit on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type HasTableDormant = struct end

/// <summary>Phantom marker indicating cycle-throw policy on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoTableCycle = struct end

/// <summary>Phantom marker indicating explicit <c>onCycle</c> recovery handler on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type HasTableCycle = struct end

/// <summary>Phantom marker indicating implicit graph resolution on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type NoTableGraph = struct end

/// <summary>Phantom marker indicating explicit <c>graph</c> selection on <c>memoTable</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type HasTableGraph = struct end

/// <summary>Header configuration carrier for <c>MemoTableBuilder</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MemoTableHeader<'Budget, 'Cutoff, 'KeyCmp, 'Dormant, 'Cycle, 'GraphCfg, 'K, 'V> =
    val MaxWeight: int64
    val Weigh: ('V -> int64) voption
    val ValueComparer: IEqualityComparer<'V> voption
    val Cutoff: 'Cutoff
    val KeyComparer: IEqualityComparer<'K> voption
    val MaxDormantNodes: int
    val OnCycle: ('K -> 'V) voption
    val ExplicitGraph: Graph

    new
        (
            maxWeight: int64,
            weigh: ('V -> int64) voption,
            valueComparer: IEqualityComparer<'V> voption,
            cutoff: 'Cutoff,
            keyComparer: IEqualityComparer<'K> voption,
            maxDormantNodes: int,
            onCycle: ('K -> 'V) voption,
            explicitGraph: Graph
        ) =
        {
            MaxWeight = maxWeight
            Weigh = weigh
            ValueComparer = valueComparer
            Cutoff = cutoff
            KeyComparer = keyComparer
            MaxDormantNodes = maxDormantNodes
            OnCycle = onCycle
            ExplicitGraph = explicitGraph
        }

/// <summary>Zero-allocation merged input contract for <c>MemoTableBuilder.MergeSources</c>.</summary>
[<EditorBrowsable(EditorBrowsableState.Never)>]
type ITableInput<'K, 'A> =
    abstract Graph: Graph
    abstract ReadTable: unit -> 'A

/// <summary>Step carrier for <c>MemoTableBuilder</c> executing inside a slot's <c>MemoNode</c> without extra nodes.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type TableStep<'Phase, 'K, 'V> =
    | TableReadyVal of tableVal: 'V
    | TableThunk of tableGraph: Graph * tableEval: (unit -> 'V)

    member inline this.TryGraph =
        match this with
        | TableReadyVal _ -> Unchecked.defaultof<Graph>
        | TableThunk (g, _) -> g

    member this.EvalValue() =
        match this with
        | TableReadyVal v -> v
        | TableThunk (_, f) -> f ()

/// <summary>Configured <c>memoTable</c> step pairing header configuration with the per-key body.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ConfiguredMemoTable<'Budget, 'Cutoff, 'KeyCmp, 'Dormant, 'Cycle, 'GraphCfg, 'Phase, 'K, 'V> =
    val Header: MemoTableHeader<'Budget, 'Cutoff, 'KeyCmp, 'Dormant, 'Cycle, 'GraphCfg, 'K, 'V>
    val Body: unit -> TableStep<'Phase, 'K, 'V>

    new(header: MemoTableHeader<'Budget, 'Cutoff, 'KeyCmp, 'Dormant, 'Cycle, 'GraphCfg, 'K, 'V>, body: unit -> TableStep<'Phase, 'K, 'V>) =
        { Header = header; Body = body }

#if FABLE_COMPILER
module private CeEvalSlot =
    let mutable evalDepth = 0
    let mutable hasPrev = false
    let mutable prevValue: obj = null
    let mutable effectGraph: Graph = Unchecked.defaultof<Graph>
    let mutable effectObserver: obj = null
    let mutable phase1Pending: exn = null
    let mutable hasReactiveBind = false
    let mutable isOwning = false
    let mutable optionDedup: obj = null
    let mutable isProbing = false
    let mutable rootOwner: Owner = Unchecked.defaultof<Owner>
    let mutable hasTableKey = false
    let mutable tableKey: obj = null
#endif

#if !FABLE_COMPILER
[<Sealed>]
type internal CeThreadState() =
    [<Microsoft.FSharp.Core.DefaultValue>]
    val mutable HasPrev: bool

    [<Microsoft.FSharp.Core.DefaultValue>]
    val mutable PrevValue: obj

    [<Microsoft.FSharp.Core.DefaultValue>]
    val mutable EffectGraph: Graph

    [<Microsoft.FSharp.Core.DefaultValue>]
    val mutable EffectObserver: obj

    [<Microsoft.FSharp.Core.DefaultValue>]
    val mutable Phase1Pending: exn

    [<Microsoft.FSharp.Core.DefaultValue>]
    val mutable HasReactiveBind: bool

    [<Microsoft.FSharp.Core.DefaultValue>]
    val mutable IsOwning: bool

    [<Microsoft.FSharp.Core.DefaultValue>]
    val mutable OptionDedup: obj

    [<Microsoft.FSharp.Core.DefaultValue>]
    val mutable IsProbing: bool

    [<Microsoft.FSharp.Core.DefaultValue>]
    val mutable RootOwner: Owner

    [<Microsoft.FSharp.Core.DefaultValue>]
    val mutable HasTableKey: bool

[<AbstractClass; Sealed>]
type internal CeTableKeySlot<'K> =
    [<ThreadStatic; Microsoft.FSharp.Core.DefaultValue>]
    static val mutable private value: 'K

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member internal Get() : 'K =
        CeTableKeySlot<'K>.value

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member internal Set(v: 'K) : unit =
        CeTableKeySlot<'K>.value <- v
#endif

/// <summary>Tracks reentrant reactive computation-expression evaluation state on the current thread.</summary>
[<AbstractClass; Sealed; EditorBrowsable(EditorBrowsableState.Never)>]
type InternalCeState =
#if FABLE_COMPILER
    /// <summary>True when executing inside an active dynamic computation-expression evaluation.</summary>
    static member IsEvaluating: bool = CeEvalSlot.evalDepth > 0

    /// <summary>Enters one dynamic computation-expression evaluation level and returns the previous depth.</summary>
    static member EnterEval() : int =
        let prev = CeEvalSlot.evalDepth
        CeEvalSlot.evalDepth <- prev + 1
        prev

    /// <summary>Restores the evaluation depth saved by <c>EnterEval</c> or <c>SuspendForNestedRun</c>.</summary>
    static member ExitEval(prev: int) : unit =
        CeEvalSlot.evalDepth <- prev

    /// <summary>Resets evaluation depth to 0 while constructing a nested node and returns the saved depth.</summary>
    static member SuspendForNestedRun() : int =
        let prev = CeEvalSlot.evalDepth
        CeEvalSlot.evalDepth <- 0
        prev

    static member SwapPrevious<'U>(prev: 'U voption) : struct (bool * obj) =
        let saved = struct (CeEvalSlot.hasPrev, CeEvalSlot.prevValue)

        match prev with
        | ValueSome v ->
            CeEvalSlot.hasPrev <- true
            CeEvalSlot.prevValue <- box v
        | ValueNone ->
            CeEvalSlot.hasPrev <- false
            CeEvalSlot.prevValue <- null

        saved

    static member SuspendPrevious() : struct (bool * obj) =
        let saved = struct (CeEvalSlot.hasPrev, CeEvalSlot.prevValue)
        CeEvalSlot.hasPrev <- false
        CeEvalSlot.prevValue <- null
        saved

    static member RestorePrevious(saved: struct (bool * obj)) : unit =
        let struct (hp, pv) = saved
        CeEvalSlot.hasPrev <- hp
        CeEvalSlot.prevValue <- pv

    static member ReadPrevious<'U>() : 'U voption =
        if CeEvalSlot.hasPrev then
            ValueSome (unbox<'U> CeEvalSlot.prevValue)
        else
            ValueNone

    static member ReadPreviousOr<'U>(seed: 'U) : 'U =
        if CeEvalSlot.hasPrev then
            unbox<'U> CeEvalSlot.prevValue
        else
            seed

    static member CurrentEffectGraph: Graph = CeEvalSlot.effectGraph

    static member CurrentEffectObserver: obj = CeEvalSlot.effectObserver

    static member SwapEffectObserver(g: Graph, obs: obj) : struct (Graph * obj) =
        let prev = struct (CeEvalSlot.effectGraph, CeEvalSlot.effectObserver)
        CeEvalSlot.effectGraph <- g
        CeEvalSlot.effectObserver <- obs
        prev

    static member RestoreEffectObserver(saved: struct (Graph * obj)) : unit =
        let struct (g, obs) = saved
        CeEvalSlot.effectGraph <- g
        CeEvalSlot.effectObserver <- obs

    static member CurrentPhase1Pending: exn = CeEvalSlot.phase1Pending

    static member SetPhase1Pending(ex: exn) : unit =
        CeEvalSlot.phase1Pending <- ex

    static member SwapPhase1Pending(ex: exn) : exn =
        let prev = CeEvalSlot.phase1Pending
        CeEvalSlot.phase1Pending <- ex
        prev

    static member HasReactiveBind: bool = CeEvalSlot.hasReactiveBind

    static member SwapReactiveBind(value: bool) : bool =
        let prev = CeEvalSlot.hasReactiveBind
        CeEvalSlot.hasReactiveBind <- value
        prev

    static member IsOwning: bool = CeEvalSlot.isOwning

    static member SwapOwning(value: bool) : bool =
        let prev = CeEvalSlot.isOwning
        CeEvalSlot.isOwning <- value
        prev

    static member CurrentOptionDedup: obj = CeEvalSlot.optionDedup

    static member SwapOptionDedup(dedup: obj) : obj =
        let prev = CeEvalSlot.optionDedup
        CeEvalSlot.optionDedup <- dedup
        prev

    static member IsProbing: bool = CeEvalSlot.isProbing

    static member SwapProbing(value: bool) : bool =
        let prev = CeEvalSlot.isProbing
        CeEvalSlot.isProbing <- value
        prev

    static member CurrentRootOwner: Owner = CeEvalSlot.rootOwner

    static member SwapRootOwner(owner: Owner) : Owner =
        let prev = CeEvalSlot.rootOwner
        CeEvalSlot.rootOwner <- owner
        prev

    static member SwapTableKey<'K>(key: 'K) : struct (bool * obj) =
        let saved = struct (CeEvalSlot.hasTableKey, CeEvalSlot.tableKey)
        CeEvalSlot.hasTableKey <- true
        CeEvalSlot.tableKey <- box key
        saved

    static member RestoreTableKey(saved: struct (bool * obj)) : unit =
        let struct (hk, tk) = saved
        CeEvalSlot.hasTableKey <- hk
        CeEvalSlot.tableKey <- tk

    static member ReadTableKey<'K>() : 'K =
        if not CeEvalSlot.hasTableKey then
            invalidOp "memoTable.key cannot be evaluated outside an active memoTable computation."

        unbox<'K> CeEvalSlot.tableKey
#else
    [<ThreadStatic; Microsoft.FSharp.Core.DefaultValue>]
    static val mutable private evalDepth: int

    [<ThreadStatic; Microsoft.FSharp.Core.DefaultValue>]
    static val mutable private state: CeThreadState

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    static member private InitState() : CeThreadState =
        let s = CeThreadState ()
        InternalCeState.state <- s
        s

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member private EnsureState() : CeThreadState =
        let s = InternalCeState.state

        if obj.ReferenceEquals (s, null) then
            InternalCeState.InitState ()
        else
            s

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member private GetIsEvaluating() : bool =
        InternalCeState.evalDepth > 0

    /// <summary>True when executing inside an active dynamic computation-expression evaluation.</summary>
    static member IsEvaluating: bool = InternalCeState.GetIsEvaluating ()

    /// <summary>Enters one dynamic computation-expression evaluation level and returns the previous depth.</summary>
    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member EnterEval() : int =
        let prev = InternalCeState.evalDepth
        InternalCeState.evalDepth <- prev + 1
        prev

    /// <summary>Restores the evaluation depth saved by <c>EnterEval</c> or <c>SuspendForNestedRun</c>.</summary>
    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member ExitEval(prev: int) : unit =
        InternalCeState.evalDepth <- prev

    /// <summary>Resets evaluation depth to 0 while constructing a nested node and returns the saved depth.</summary>
    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member SuspendForNestedRun() : int =
        let prev = InternalCeState.evalDepth
        InternalCeState.evalDepth <- 0
        prev

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member SwapPrevious<'U>(prev: 'U voption) : struct (bool * obj) =
        let s = InternalCeState.EnsureState ()
        let saved = struct (s.HasPrev, s.PrevValue)

        match prev with
        | ValueSome v ->
            s.HasPrev <- true
            s.PrevValue <- box v
        | ValueNone ->
            s.HasPrev <- false
            s.PrevValue <- null

        saved

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member SuspendPrevious() : struct (bool * obj) =
        let s = InternalCeState.state

        if obj.ReferenceEquals (s, null) then
            struct (false, null)
        else
            let saved = struct (s.HasPrev, s.PrevValue)
            s.HasPrev <- false
            s.PrevValue <- null
            saved

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member RestorePrevious(saved: struct (bool * obj)) : unit =
        let struct (hp, pv) = saved
        let s = InternalCeState.state

        if not (obj.ReferenceEquals (s, null)) then
            s.HasPrev <- hp
            s.PrevValue <- pv
        elif hp || not (obj.ReferenceEquals (pv, null)) then
            let s2 = InternalCeState.InitState ()
            s2.HasPrev <- hp
            s2.PrevValue <- pv

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member ReadPrevious<'U>() : 'U voption =
        let s = InternalCeState.state

        if not (obj.ReferenceEquals (s, null)) && s.HasPrev then
            ValueSome (unbox<'U> s.PrevValue)
        else
            ValueNone

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member ReadPreviousOr<'U>(seed: 'U) : 'U =
        let s = InternalCeState.state

        if not (obj.ReferenceEquals (s, null)) && s.HasPrev then
            unbox<'U> s.PrevValue
        else
            seed

    static member CurrentEffectGraph: Graph =
        let s = InternalCeState.state

        if obj.ReferenceEquals (s, null) then
            Unchecked.defaultof<Graph>
        else
            s.EffectGraph

    static member CurrentEffectObserver: obj =
        let s = InternalCeState.state

        if obj.ReferenceEquals (s, null) then
            null
        else
            s.EffectObserver

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member SwapEffectObserver(g: Graph, obs: obj) : struct (Graph * obj) =
        let s = InternalCeState.EnsureState ()
        let prev = struct (s.EffectGraph, s.EffectObserver)
        s.EffectGraph <- g
        s.EffectObserver <- obs
        prev

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member RestoreEffectObserver(saved: struct (Graph * obj)) : unit =
        let struct (g, obs) = saved
        let s = InternalCeState.EnsureState ()
        s.EffectGraph <- g
        s.EffectObserver <- obs

    static member CurrentPhase1Pending: exn =
        let s = InternalCeState.state

        if obj.ReferenceEquals (s, null) then
            null
        else
            s.Phase1Pending

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member SetPhase1Pending(ex: exn) : unit =
        (InternalCeState.EnsureState ()).Phase1Pending <- ex

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member SwapPhase1Pending(ex: exn) : exn =
        let s = InternalCeState.state

        if
            obj.ReferenceEquals (s, null)
            && obj.ReferenceEquals (ex, null)
        then
            null
        else
            let s2 =
                if obj.ReferenceEquals (s, null) then
                    InternalCeState.InitState ()
                else
                    s

            let prev = s2.Phase1Pending
            s2.Phase1Pending <- ex
            prev

    static member HasReactiveBind: bool =
        let s = InternalCeState.state

        not (obj.ReferenceEquals (s, null))
        && s.HasReactiveBind

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member SwapReactiveBind(value: bool) : bool =
        let s = InternalCeState.state

        if obj.ReferenceEquals (s, null) && not value then
            false
        else
            let s2 =
                if obj.ReferenceEquals (s, null) then
                    InternalCeState.InitState ()
                else
                    s

            let prev = s2.HasReactiveBind
            s2.HasReactiveBind <- value
            prev

    static member IsOwning: bool =
        let s = InternalCeState.state
        not (obj.ReferenceEquals (s, null)) && s.IsOwning

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member SwapOwning(value: bool) : bool =
        let s = InternalCeState.state

        if obj.ReferenceEquals (s, null) && not value then
            false
        else
            let s2 =
                if obj.ReferenceEquals (s, null) then
                    InternalCeState.InitState ()
                else
                    s

            let prev = s2.IsOwning
            s2.IsOwning <- value
            prev

    static member CurrentOptionDedup: obj =
        let s = InternalCeState.state

        if obj.ReferenceEquals (s, null) then
            null
        else
            s.OptionDedup

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member SwapOptionDedup(dedup: obj) : obj =
        let s = InternalCeState.state

        if
            obj.ReferenceEquals (s, null)
            && obj.ReferenceEquals (dedup, null)
        then
            null
        else
            let s2 =
                if obj.ReferenceEquals (s, null) then
                    InternalCeState.InitState ()
                else
                    s

            let prev = s2.OptionDedup
            s2.OptionDedup <- dedup
            prev

    static member IsProbing: bool =
        let s = InternalCeState.state
        not (obj.ReferenceEquals (s, null)) && s.IsProbing

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member SwapProbing(value: bool) : bool =
        let s = InternalCeState.state

        if obj.ReferenceEquals (s, null) && not value then
            false
        else
            let s2 =
                if obj.ReferenceEquals (s, null) then
                    InternalCeState.InitState ()
                else
                    s

            let prev = s2.IsProbing
            s2.IsProbing <- value
            prev

    static member CurrentRootOwner: Owner =
        let s = InternalCeState.state

        if obj.ReferenceEquals (s, null) then
            Unchecked.defaultof<Owner>
        else
            s.RootOwner

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member SwapRootOwner(owner: Owner) : Owner =
        let s = InternalCeState.EnsureState ()
        let prev = s.RootOwner
        s.RootOwner <- owner
        prev

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member SwapTableKey<'K>(key: 'K) : struct (bool * 'K) =
        let s = InternalCeState.EnsureState ()
        let saved = struct (s.HasTableKey, CeTableKeySlot<'K>.Get())
        s.HasTableKey <- true
        CeTableKeySlot<'K>.Set key
        saved

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member RestoreTableKey<'K>(saved: struct (bool * 'K)) : unit =
        let struct (hk, tk) = saved
        let s = InternalCeState.EnsureState ()
        s.HasTableKey <- hk
        CeTableKeySlot<'K>.Set tk

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member ReadTableKey<'K>() : 'K =
        let s = InternalCeState.state

        if obj.ReferenceEquals (s, null) || not s.HasTableKey then
            invalidOp "memoTable.key cannot be evaluated outside an active memoTable computation."

        CeTableKeySlot<'K>.Get()
#endif

#if FABLE_COMPILER
/// <summary>Non-generic base class exposing custom Phase-1 key comparers without Fable interface/generic type tests.</summary>
[<AbstractClass; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type CustomKeyReactiveBase() =
    abstract CustomKeyComparerObj: obj
    abstract BuildComponentComparerObj: unit -> obj
#else
/// <summary>Non-generic bridge exposing custom Phase-1 key comparers without Fable generic type tests.</summary>
type internal ICustomKeyReactive =
    abstract CustomKeyComparerObj: obj
    abstract BuildComponentComparerObj: unit -> obj
#endif

/// <summary>Composite Phase-1 key comparer for <c>and!</c>-merged struct tuples where at least one arm carries <c>withComparer</c>.</summary>
[<Sealed; NoEquality; NoComparison>]
type internal PairKeyComparer<'A, 'B>(eqA: IEqualityComparer<'A>, eqB: IEqualityComparer<'B>) =
    static member inline internal HashEncoded<'X>(eq: IEqualityComparer<'X>, x: 'X) : int =
#if FABLE_COMPILER
        if Platform.isNull (box eq) then
            LanguagePrimitives.PhysicalHash (box x)
        elif Platform.isNull (box x) then
            0
        else
            eq.GetHashCode x
#else
        if typeof<'X>.IsValueType then
            if obj.ReferenceEquals (eq, null) then
                EqualityComparer<'X>.Default.GetHashCode x
            else
                eq.GetHashCode x
        elif obj.ReferenceEquals (eq, null) then
            LanguagePrimitives.PhysicalHash (box x)
        elif obj.ReferenceEquals (box x, null) then
            0
        else
            eq.GetHashCode x
#endif

    interface IEqualityComparer<struct ('A * 'B)> with
        member _.Equals(struct (a1, b1), struct (a2, b2)) =
            ComparerSentinel.equals eqA a1 a2
            && ComparerSentinel.equals eqB b1 b2

        member _.GetHashCode(struct (a, b)) =
            let ha = PairKeyComparer<'A, 'B>.HashEncoded(eqA, a)
            let hb = PairKeyComparer<'A, 'B>.HashEncoded(eqB, b)
            (ha * 397) ^^^ hb

module private CustomKeyMerge =
    let private tryCustomObj (source: obj) : obj =
#if FABLE_COMPILER
        match source with
        | :? CustomKeyReactiveBase as custom -> custom.CustomKeyComparerObj
        | _ -> null
#else
        match source with
        | :? ICustomKeyReactive as custom -> custom.CustomKeyComparerObj
        | _ -> null
#endif

    let tryCustomComparer<'K> (source: IReactive<'K>) : IEqualityComparer<'K> voption =
        let cmpObj = tryCustomObj (box source)

        if Platform.isNull cmpObj then
            ValueNone
        else
            ValueSome (unbox<IEqualityComparer<'K>> cmpObj)

    let private encodeComponent<'T> (graph: Graph) (source: IReactive<'T>) (customObj: obj) : IEqualityComparer<'T> =
        if not (Platform.isNull customObj) then
            ComparerSentinel.encode (unbox<IEqualityComparer<'T>> customObj)
        else
#if FABLE_COMPILER
            match box source with
            | :? CustomKeyReactiveBase as custom ->
                let compObj = custom.BuildComponentComparerObj ()

                if not (Platform.isNull compObj) then
                    ComparerSentinel.encode (unbox<IEqualityComparer<'T>> compObj)
                else
                    graph.EncodedComparer<'T>()
            | _ -> graph.EncodedComparer<'T>()
#else
            match box source with
            | :? ICustomKeyReactive as custom ->
                let compObj = custom.BuildComponentComparerObj ()

                if not (Platform.isNull compObj) then
                    ComparerSentinel.encode (unbox<IEqualityComparer<'T>> compObj)
                else
                    graph.EncodedComparer<'T>()
            | _ -> graph.EncodedComparer<'T>()
#endif

    let tryMergePair<'A, 'B> (source1: IReactive<'A>) (source2: IReactive<'B>) : IEqualityComparer<struct ('A * 'B)> =
        let customA = tryCustomObj (box source1)
        let customB = tryCustomObj (box source2)

        if Platform.isNull customA && Platform.isNull customB then
            Unchecked.defaultof<IEqualityComparer<struct ('A * 'B)>>
        else
            let g = source1.Graph
            PairKeyComparer<'A, 'B>(encodeComponent g source1 customA, encodeComponent g source2 customB) :> IEqualityComparer<struct ('A * 'B)>

    let buildPair<'A, 'B> (source1: IReactive<'A>) (source2: IReactive<'B>) : IEqualityComparer<struct ('A * 'B)> =
        let g = source1.Graph
        let eqA = encodeComponent g source1 (tryCustomObj (box source1))
        let eqB = encodeComponent g source2 (tryCustomObj (box source2))
        PairKeyComparer<'A, 'B>(eqA, eqB) :> IEqualityComparer<struct ('A * 'B)>

/// <summary>Pairs a reactive source with an explicit Phase-1 key equality comparer.</summary>
#if FABLE_COMPILER
[<Sealed; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ComparedReactive<'K>(source: IReactive<'K>, comparer: IEqualityComparer<'K>) =
    inherit CustomKeyReactiveBase()

    do
        if isNull (box source) then
            nullArg (nameof source)

        if isNull (box comparer) then
            nullArg (nameof comparer)

    /// <summary>The wrapped reactive source.</summary>
    member _.Source = source
    /// <summary>The custom Phase-1 key comparer.</summary>
    member _.Comparer = comparer

    override _.CustomKeyComparerObj = box comparer

    override _.BuildComponentComparerObj() =
        box comparer

    interface IReactive<'K> with
        member _.Graph = source.Graph

        member _.ReadTracked() =
            source.ReadTracked ()
#else
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ComparedReactive<'K> =
    val private source: IReactive<'K>
    val private comparer: IEqualityComparer<'K>

    /// <summary>Creates a compared wrapper validating non-null <c>source</c> and <c>comparer</c>.</summary>
    new(source: IReactive<'K>, comparer: IEqualityComparer<'K>) =
        if isNull (box source) then
            nullArg (nameof source)

        if isNull (box comparer) then
            nullArg (nameof comparer)

        { source = source; comparer = comparer }

    /// <summary>The wrapped reactive source.</summary>
    member this.Source = this.source
    /// <summary>The custom Phase-1 key comparer.</summary>
    member this.Comparer = this.comparer

    interface ICustomKeyReactive with
        member this.CustomKeyComparerObj = box this.comparer

        member this.BuildComponentComparerObj() =
            box this.comparer

    interface IReactive<'K> with
        member this.Graph = this.source.Graph

        member this.ReadTracked() =
            this.source.ReadTracked ()
#endif

/// <summary>Pairs two same-graph signals for static <c>Signal.map2</c> dispatch.</summary>
#if FABLE_COMPILER
[<Sealed; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MergedSignals<'A, 'B>(source1: Signal<'A>, source2: Signal<'B>) =
    inherit CustomKeyReactiveBase()

    do
        if isNull (box source1) then
            nullArg (nameof source1)

        if isNull (box source2) then
            nullArg (nameof source2)

        if not (obj.ReferenceEquals (source1.Graph, source2.Graph)) then
            raise (InvalidOperationException UntrackedPhase.crossGraphNodes)

    /// <summary>The left signal.</summary>
    member _.Source1 = source1
    /// <summary>The right signal.</summary>
    member _.Source2 = source2

    override _.CustomKeyComparerObj = null

    override _.BuildComponentComparerObj() =
        let g = source1.Graph

        box (PairKeyComparer<'A, 'B>(g.EncodedComparer<'A>(), g.EncodedComparer<'B>()) :> IEqualityComparer<struct ('A * 'B)>)

    interface IReactive<struct ('A * 'B)> with
        member _.Graph = source1.Graph

        member _.ReadTracked() =
            let a = source1.Value
            let b = source2.Value
            struct (a, b)
#else
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MergedSignals<'A, 'B> =
    val private source1: Signal<'A>
    val private source2: Signal<'B>

    /// <summary>Creates a paired signal descriptor belonging to one graph.</summary>
    new(source1: Signal<'A>, source2: Signal<'B>) =
        if isNull (box source1) then
            nullArg (nameof source1)

        if isNull (box source2) then
            nullArg (nameof source2)

        if not (obj.ReferenceEquals (source1.Graph, source2.Graph)) then
            raise (InvalidOperationException UntrackedPhase.crossGraphNodes)

        { source1 = source1; source2 = source2 }

    /// <summary>The left signal.</summary>
    member this.Source1 = this.source1
    /// <summary>The right signal.</summary>
    member this.Source2 = this.source2

    interface ICustomKeyReactive with
        member _.CustomKeyComparerObj = null

        member this.BuildComponentComparerObj() =
            let g = this.source1.Graph

            box (PairKeyComparer<'A, 'B>(g.EncodedComparer<'A>(), g.EncodedComparer<'B>()) :> IEqualityComparer<struct ('A * 'B)>)

    interface IReactive<struct ('A * 'B)> with
        member this.Graph = this.source1.Graph

        member this.ReadTracked() =
            let a = this.source1.Value
            let b = this.source2.Value
            struct (a, b)
#endif

/// <summary>Pairs two same-graph memos for static <c>Memo.map2</c> dispatch.</summary>
#if FABLE_COMPILER
[<Sealed; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MergedMemos<'A, 'B>(source1: Memo<'A>, source2: Memo<'B>) =
    inherit CustomKeyReactiveBase()

    do
        if isNull (box source1) then
            nullArg (nameof source1)

        if isNull (box source2) then
            nullArg (nameof source2)

        if not (obj.ReferenceEquals (source1.Graph, source2.Graph)) then
            raise (InvalidOperationException UntrackedPhase.crossGraphNodes)

    /// <summary>The left memo.</summary>
    member _.Source1 = source1
    /// <summary>The right memo.</summary>
    member _.Source2 = source2

    override _.CustomKeyComparerObj = null

    override _.BuildComponentComparerObj() =
        let g = source1.Graph

        box (PairKeyComparer<'A, 'B>(g.EncodedComparer<'A>(), g.EncodedComparer<'B>()) :> IEqualityComparer<struct ('A * 'B)>)

    interface IReactive<struct ('A * 'B)> with
        member _.Graph = source1.Graph

        member _.ReadTracked() =
            let a = source1.Value
            let b = source2.Value
            struct (a, b)
#else
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MergedMemos<'A, 'B> =
    val private source1: Memo<'A>
    val private source2: Memo<'B>

    /// <summary>Creates a paired memo descriptor belonging to one graph.</summary>
    new(source1: Memo<'A>, source2: Memo<'B>) =
        if isNull (box source1) then
            nullArg (nameof source1)

        if isNull (box source2) then
            nullArg (nameof source2)

        if not (obj.ReferenceEquals (source1.Graph, source2.Graph)) then
            raise (InvalidOperationException UntrackedPhase.crossGraphNodes)

        { source1 = source1; source2 = source2 }

    /// <summary>The left memo.</summary>
    member this.Source1 = this.source1
    /// <summary>The right memo.</summary>
    member this.Source2 = this.source2

    interface ICustomKeyReactive with
        member _.CustomKeyComparerObj = null

        member this.BuildComponentComparerObj() =
            let g = this.source1.Graph

            box (PairKeyComparer<'A, 'B>(g.EncodedComparer<'A>(), g.EncodedComparer<'B>()) :> IEqualityComparer<struct ('A * 'B)>)

    interface IReactive<struct ('A * 'B)> with
        member this.Graph = this.source1.Graph

        member this.ReadTracked() =
            let a = this.source1.Value
            let b = this.source2.Value
            struct (a, b)
#endif

/// <summary>Pairs any two same-graph <c>IReactive</c> sources while preserving left-to-right read precedence.</summary>
#if FABLE_COMPILER
[<Sealed; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MergedReactive<'A, 'B>(source1: IReactive<'A>, source2: IReactive<'B>) =
    inherit CustomKeyReactiveBase()

    do
        if isNull (box source1) then
            nullArg (nameof source1)

        if isNull (box source2) then
            nullArg (nameof source2)

        if not (obj.ReferenceEquals (source1.Graph, source2.Graph)) then
            raise (InvalidOperationException UntrackedPhase.crossGraphNodes)

    let mutable keyCmpInit = false

    let mutable keyComparer: IEqualityComparer<struct ('A * 'B)> =
        Unchecked.defaultof<_>

    member private _.GetCustomComparer() =
        if not keyCmpInit then
            keyComparer <- CustomKeyMerge.tryMergePair source1 source2
            keyCmpInit <- true

        keyComparer

    /// <summary>The left reactive source.</summary>
    member _.Source1 = source1
    /// <summary>The right reactive source.</summary>
    member _.Source2 = source2

    override this.CustomKeyComparerObj = box (this.GetCustomComparer ())

    override this.BuildComponentComparerObj() =
        let kc = this.GetCustomComparer ()

        if not (Platform.isNull (box kc)) then
            box kc
        else
            box (CustomKeyMerge.buildPair source1 source2)

    interface IReactive<struct ('A * 'B)> with
        member _.Graph = source1.Graph

        member _.ReadTracked() =
            let a = source1.ReadTracked ()
            let b = source2.ReadTracked ()
            struct (a, b)
#else
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MergedReactive<'A, 'B> =
    val private source1: IReactive<'A>
    val private source2: IReactive<'B>

    /// <summary>Creates a paired reactive descriptor belonging to one graph.</summary>
    new(source1: IReactive<'A>, source2: IReactive<'B>) =
        if isNull (box source1) then
            nullArg (nameof source1)

        if isNull (box source2) then
            nullArg (nameof source2)

        if not (obj.ReferenceEquals (source1.Graph, source2.Graph)) then
            raise (InvalidOperationException UntrackedPhase.crossGraphNodes)

        { source1 = source1; source2 = source2 }

    /// <summary>The left reactive source.</summary>
    member this.Source1 = this.source1
    /// <summary>The right reactive source.</summary>
    member this.Source2 = this.source2

    interface ICustomKeyReactive with
        member this.CustomKeyComparerObj =
            box (CustomKeyMerge.tryMergePair this.source1 this.source2)

        member this.BuildComponentComparerObj() =
            let kc = CustomKeyMerge.tryMergePair this.source1 this.source2

            if not (Platform.isNull (box kc)) then
                box kc
            else
                box (CustomKeyMerge.buildPair this.source1 this.source2)

    interface IReactive<struct ('A * 'B)> with
        member this.Graph = this.source1.Graph

        member this.ReadTracked() =
            let a = this.source1.ReadTracked ()
            let b = this.source2.ReadTracked ()
            struct (a, b)
#endif

/// <summary>Unboxed paired reactive descriptor preserving concrete struct source types across <c>and!</c>.</summary>
#if FABLE_COMPILER
[<Sealed; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MergedPair<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>(source1: 'S1, source2: 'S2) =
    inherit CustomKeyReactiveBase()

    do
        if isNull (box source1) then
            nullArg (nameof source1)

        if isNull (box source2) then
            nullArg (nameof source2)

        if not (obj.ReferenceEquals (source1.Graph, source2.Graph)) then
            raise (InvalidOperationException UntrackedPhase.crossGraphNodes)

    /// <summary>The left reactive source.</summary>
    member _.Source1 = source1
    /// <summary>The right reactive source.</summary>
    member _.Source2 = source2

    override _.CustomKeyComparerObj =
        box (CustomKeyMerge.tryMergePair (source1 :> IReactive<'A>) (source2 :> IReactive<'B>))

    override _.BuildComponentComparerObj() =
        let s1 = source1 :> IReactive<'A>
        let s2 = source2 :> IReactive<'B>
        let kc = CustomKeyMerge.tryMergePair s1 s2

        if not (Platform.isNull (box kc)) then
            box kc
        else
            box (CustomKeyMerge.buildPair s1 s2)

    interface IReactive<struct ('A * 'B)> with
        member _.Graph = source1.Graph

        member _.ReadTracked() =
            let a = source1.ReadTracked ()
            let b = source2.ReadTracked ()
            struct (a, b)
#else
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MergedPair<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>> =
    val private source1: 'S1
    val private source2: 'S2

    /// <summary>Creates an unboxed paired reactive descriptor belonging to one graph.</summary>
    new(source1: 'S1, source2: 'S2) =
        if
            not typeof<'S1>.IsValueType
            && obj.ReferenceEquals (box source1, null)
        then
            nullArg (nameof source1)

        if
            not typeof<'S2>.IsValueType
            && obj.ReferenceEquals (box source2, null)
        then
            nullArg (nameof source2)

        if not (obj.ReferenceEquals (source1.Graph, source2.Graph)) then
            raise (InvalidOperationException UntrackedPhase.crossGraphNodes)

        { source1 = source1; source2 = source2 }

    /// <summary>The left reactive source.</summary>
    member this.Source1 = this.source1
    /// <summary>The right reactive source.</summary>
    member this.Source2 = this.source2

    interface ICustomKeyReactive with
        member this.CustomKeyComparerObj =
            box (CustomKeyMerge.tryMergePair (this.source1 :> IReactive<'A>) (this.source2 :> IReactive<'B>))

        member this.BuildComponentComparerObj() =
            let s1 = this.source1 :> IReactive<'A>
            let s2 = this.source2 :> IReactive<'B>
            let kc = CustomKeyMerge.tryMergePair s1 s2

            if not (Platform.isNull (box kc)) then
                box kc
            else
                box (CustomKeyMerge.buildPair s1 s2)

    interface IReactive<struct ('A * 'B)> with
        member this.Graph = this.source1.Graph

        member this.ReadTracked() =
            let a = this.source1.ReadTracked ()
            let b = this.source2.ReadTracked ()
            struct (a, b)
#endif

/// <summary>Phase-1 key comparer for <c>Reading&lt;'T&gt;</c> comparing <c>Ready</c> payloads under the graph's encoded comparer.</summary>
[<Sealed; NoEquality; NoComparison>]
type internal ReadingKeyComparer<'T>(innerEq: IEqualityComparer<'T>) =
    interface IEqualityComparer<Reading<'T>> with
        member _.Equals(r1, r2) =
            match r1, r2 with
            | Ready a, Ready b -> ComparerSentinel.equals innerEq a b
            | Pending, Pending -> true
            | Failed e1, Failed e2 -> obj.ReferenceEquals (box e1, box e2)
            | _ -> false

        member _.GetHashCode(r) =
            match r with
            | Pending -> 1
            | Failed ex ->
                if Platform.isNull (box ex) then
                    2
                else
                    LanguagePrimitives.PhysicalHash (box ex)
            | Ready v ->
                (PairKeyComparer<'T, int>.HashEncoded(innerEq, v)
                 * 397)
                ^^^ 3

/// <summary>Non-throwing Phase-1 reactive descriptor over <c>ITryReactive&lt;'T&gt;.ReadTryTracked</c> without boxing struct sources.</summary>
#if FABLE_COMPILER
[<Sealed; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ReadingReactive<'S, 'T when 'S :> ITryReactive<'T>>(source: 'S) =
    inherit CustomKeyReactiveBase()

    do
        if isNull (box source) then
            nullArg (nameof source)

    let mutable keyCmpObj: obj = null

    member private _.GetOrCreateComparerObj() =
        if Platform.isNull keyCmpObj then
            keyCmpObj <- box (ReadingKeyComparer<'T>(source.Graph.EncodedComparer<'T>()) :> IEqualityComparer<Reading<'T>>)

        keyCmpObj

    override this.CustomKeyComparerObj = this.GetOrCreateComparerObj ()

    override this.BuildComponentComparerObj() =
        this.GetOrCreateComparerObj ()

    interface IReactive<Reading<'T>> with
        member _.Graph = source.Graph

        member _.ReadTracked() =
            source.ReadTryTracked ()
#else
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ReadingReactive<'S, 'T when 'S :> ITryReactive<'T>> =
    val private source: 'S

    /// <summary>Creates a non-throwing <c>Reading&lt;'T&gt;</c> descriptor validating non-null <c>source</c>.</summary>
    new(source: 'S) =
        if
            not typeof<'S>.IsValueType
            && obj.ReferenceEquals (box source, null)
        then
            nullArg (nameof source)

        { source = source }

    interface ICustomKeyReactive with
        member this.CustomKeyComparerObj =
            box (ReadingKeyComparer<'T>(this.source.Graph.EncodedComparer<'T>()) :> IEqualityComparer<Reading<'T>>)

        member this.BuildComponentComparerObj() =
            box (ReadingKeyComparer<'T>(this.source.Graph.EncodedComparer<'T>()) :> IEqualityComparer<Reading<'T>>)

    interface IReactive<Reading<'T>> with
        member this.Graph = this.source.Graph

        member this.ReadTracked() =
            this.source.ReadTryTracked ()
#endif

/// <summary>Zero-allocation merged row input contract used exclusively by <c>RowBuilder.MergeSources</c>.</summary>
[<EditorBrowsable(EditorBrowsableState.Never)>]
type IRowInput<'T> =
    abstract Graph: Graph
    abstract ReadRow: unit -> 'T

/// <summary>Row input adapter over <c>unit -&gt; 'A</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type RowFn<'A> =
    val private fn: unit -> 'A
    new(fn: unit -> 'A) = { fn = fn }

    interface IRowInput<'A> with
        member _.Graph = Unchecked.defaultof<Graph>

        member this.ReadRow() =
            this.fn ()

/// <summary>Row input adapter over an unboxed <c>IReactive&lt;'A&gt;</c> source.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type RowReactive<'S, 'A when 'S :> IReactive<'A>> =
    val private source: 'S
    val private graph: Graph
    new(source: 'S, graph: Graph) = { source = source; graph = graph }

    interface IRowInput<'A> with
        member this.Graph = this.graph

        member this.ReadRow() =
            this.source.ReadTracked ()

/// <summary>Unboxed nested pair of two <c>IRowInput</c> carriers.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type RowPair<'I1, 'I2, 'A, 'B when 'I1 :> IRowInput<'A> and 'I2 :> IRowInput<'B>> =
    val private input1: 'I1
    val private input2: 'I2
    val private graph: Graph

    new(input1: 'I1, input2: 'I2, graph: Graph) =
        {
            input1 = input1
            input2 = input2
            graph = graph
        }

    /// <summary>Resolved reactive graph when any leaf is reactive, or null otherwise.</summary>
    member this.Graph = this.graph

    interface IRowInput<struct ('A * 'B)> with
        member this.Graph = this.graph

        member this.ReadRow() =
            let a = this.input1.ReadRow ()
            let b = this.input2.ReadRow ()
            struct (a, b)

/// <summary>Zero-size <c>ITableInput</c> leaf reading <c>memoTable.key</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type TableKeyLeaf<'K> =
    interface ITableInput<'K, 'K> with
        member _.Graph = Unchecked.defaultof<Graph>

        member _.ReadTable() =
            InternalCeState.ReadTableKey<'K>()

/// <summary>Unboxed <c>ITableInput</c> leaf reading a reactive source.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type TableReactiveLeaf<'S, 'K, 'A when 'S :> IReactive<'A>> =
    val private source: 'S
    val private graph: Graph
    new(source: 'S, graph: Graph) = { source = source; graph = graph }

    interface ITableInput<'K, 'A> with
        member this.Graph = this.graph

        member this.ReadTable() =
            this.source.ReadTracked ()

/// <summary>Unboxed nested pair of two <c>ITableInput</c> carriers.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type TablePair<'I1, 'I2, 'K, 'A, 'B when 'I1 :> ITableInput<'K, 'A> and 'I2 :> ITableInput<'K, 'B>> =
    val private input1: 'I1
    val private input2: 'I2
    val private graph: Graph

    new(input1: 'I1, input2: 'I2, graph: Graph) =
        {
            input1 = input1
            input2 = input2
            graph = graph
        }

    /// <summary>Resolved reactive graph when any leaf is reactive, or null otherwise.</summary>
    member this.Graph = this.graph

    interface ITableInput<'K, struct ('A * 'B)> with
        member this.Graph = this.graph

        member this.ReadTable() =
            let a = this.input1.ReadTable ()
            let b = this.input2.ReadTable ()
            struct (a, b)

/// <summary>Pure <c>IScopeHost</c> raising the supplied violation message if an owned node is created.</summary>
[<Sealed; NoEquality; NoComparison>]
type internal PureCeScopeHost(message: string) =
    static member val MemoInstance: IScopeHost = PureCeScopeHost ScopeMessages.memo :> IScopeHost
    static member val RowInstance: IScopeHost = PureCeScopeHost ScopeMessages.factoryRow :> IScopeHost
    static member val AsyncInstance: IScopeHost = PureCeScopeHost ScopeMessages.asyncMemo :> IScopeHost

    interface IScopeHost with
        member _.CanOwn = false
        member _.Scope = raise (InvalidOperationException message)

/// <summary>Deduplicates <c>Some</c> wrapper identity on <c>memo { option ... }</c>.</summary>
[<EditorBrowsable(EditorBrowsableState.Never)>]
type IOptionDeduplicator<'U> =
    abstract WrapStatic: graph: Graph * mapping: ('K -> 'U) -> ('K -> 'U)

/// <summary>Typed <c>IOptionDeduplicator</c> retaining previous <c>Some</c> reference equality for <c>'A option</c>.</summary>
[<Sealed; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type OptionDeduplicator<'A>() =
    interface IOptionDeduplicator<'A option> with
        member _.WrapStatic<'K>(graph: Graph, mapping: 'K -> 'A option) : 'K -> 'A option =
            let innerEq = graph.EncodedComparer<'A>()
            let mutable hasLast = false
            let mutable lastSome: 'A option = None

            fun k ->
                let next = mapping k

                match next with
                | Some cur ->
                    if hasLast then
                        match lastSome with
                        | Some prev when
                            Identity.same prev cur
                            || ComparerSentinel.equals innerEq prev cur
                            ->
                            lastSome
                        | _ ->
                            lastSome <- next
                            next
                    else
                        hasLast <- true
                        lastSome <- next
                        next
                | None ->
                    hasLast <- false
                    lastSome <- None
                    None

    static member Create<'A>(graph: Graph, compute: unit -> 'A option) : Memo<'A option> =
        let innerEq = graph.EncodedComparer<'A>()

        let wrapped (last: 'A option voption) =
            let next = compute ()

            match last, next with
            | ValueSome (Some previous as kept), Some current when
                Identity.same previous current
                || ComparerSentinel.equals innerEq previous current
                ->
                kept
            | _ -> next

        graph.Entered ("Creating a node", fun () -> Memo<'A option>.Create(graph, wrapped, ScopeMode.Pure))

/// <summary>Shared runtime helpers invoked by computation-expression builders.</summary>
[<AbstractClass; Sealed; EditorBrowsable(EditorBrowsableState.Never)>]
type CeRuntime =
#if FABLE_COMPILER
    [<Fable.Core.Emit("$0.then(undefined, function (e) { throw $1(e); })")>]
    static member private RejectMap<'U>(t: Task<'U>, mapErr: exn -> exn) : Task<'U> =
        Fable.Core.Util.jsNative
#endif

    static member internal PickPureHost(pureKind: int, g: Graph) : IScopeHost =
        let fallbackHost =
            if pureKind = 1 then PureCeScopeHost.RowInstance
            elif pureKind = 2 then PureCeScopeHost.AsyncInstance
            else PureCeScopeHost.MemoInstance

        let candidate =
            let obs = g.CurrentObserver

            if not (Platform.isNull (box obs)) then
                box obs
            elif obj.ReferenceEquals (g, InternalCeState.CurrentEffectGraph) then
                InternalCeState.CurrentEffectObserver
            else
                null

#if FABLE_COMPILER
        if
            not (Platform.isNull candidate)
            && Platform.hasMember candidate "CanOwn"
        then
            let sh = candidate :?> IScopeHost
            if not sh.CanOwn then sh else fallbackHost
        else
            fallbackHost
#else
        if not (Platform.isNull candidate) then
            match candidate with
            | :? IScopeHost as sh when not sh.CanOwn -> sh
            | _ -> fallbackHost
        else
            fallbackHost
#endif

    static member TryGetAmbientGraph() : Graph =
#if FABLE_COMPILER
        match Graph.TryCurrent with
        | ValueSome g -> g
        | ValueNone -> Unchecked.defaultof<Graph>
#else
        let mutable g = Unchecked.defaultof<Graph>

        if Graph.TryGetCurrent &g then
            g
        else
            Unchecked.defaultof<Graph>
#endif

    static member ProbeBound<'T>(probe: unit -> 'T) : 'T =
        let saved = InternalCeState.SwapProbing true

        try
            probe ()
        finally
            InternalCeState.SwapProbing saved |> ignore

    static member DisposeResource<'D when 'D :> IDisposable>(resource: 'D) : unit =
        if not (Platform.isNull (box resource)) then
            resource.Dispose ()

    static member inline RunUsing<'D, 'T when 'D :> IDisposable>(resource: 'D, [<InlineIfLambda>] eval: unit -> 'T) : 'T =
        try
            eval ()
        finally
            CeRuntime.DisposeResource resource

    static member ProbeDisposed<'T>() : 'T =
        invalidOp "Probe-only step evaluated."

    static member RunTryWithHandler<'T>(caughtEx: exn, handle: unit -> 'T) : 'T =
        let savedPending = InternalCeState.SwapPhase1Pending null

        try
            handle ()
        with ex2 ->
            if obj.ReferenceEquals (ex2, caughtEx) then
                InternalCeState.SetPhase1Pending savedPending

            reraise ()

    static member private RunUntrackedPureBody<'A, 'T>(pureKind: int, g: Graph, f: 'A -> 'T, arg: 'A) : 'T =
        g.Entered (
            "An untracked read",
            fun () ->
                let host = CeRuntime.PickPureHost (pureKind, g)

#if FABLE_COMPILER
                g.RunUntrackedPureArg (host, f, arg)
#else
                let hasJournal = not (Platform.isNull g.Journal)

                if hasJournal then
                    g.Journal.EnterDerived ()

                let saved = g.EnterUntrackedPure host

                try
                    f arg
                finally
                    g.LeaveUntrackedPure saved

                    if hasJournal then
                        g.Journal.LeaveDerived ()
#endif
        )

    static member private RunUntrackedPureCore<'A, 'T>(pureKind: int, pendingMessage: string, g: Graph, f: 'A -> 'T, arg: 'A) : 'T =
        try
            CeRuntime.RunUntrackedPureBody (pureKind, g, f, arg)
        with NotReadyException _ as ex ->
            raise (UntrackedPhase.wrapPending pendingMessage ex)

    static member RunUntrackedPureArg<'A, 'T>(isRow: bool, g: Graph, f: 'A -> 'T, arg: 'A) : 'T =
        CeRuntime.RunUntrackedPureCore ((if isRow then 1 else 0), UntrackedPhase.mapPending, g, f, arg)

    static member RunUntrackedBoundaryArg<'A, 'T>(g: Graph, f: 'A -> 'T, arg: 'A) : 'T =
        try
            g.RunUntrackedWith (f, arg)
        with NotReadyException _ as ex ->
            raise (UntrackedPhase.wrapPending UntrackedPhase.mapPending ex)

    static member RunUntrackedRowArg<'A, 'T>(explicitGraph: Graph, f: 'A -> 'T, arg: 'A) : 'T =
        let ambient = CeRuntime.TryGetAmbientGraph ()

        if not (Platform.isNull (box ambient)) then
            CeRuntime.RunUntrackedPureArg (true, ambient, f, arg)
        elif not (Platform.isNull (box explicitGraph)) then
            use _ = explicitGraph.Activate ()
            CeRuntime.RunUntrackedPureArg (true, explicitGraph, f, arg)
        else
            f arg

    static member RunUntrackedMemoBind<'A, 'U>(owning: bool, g: Graph, f: 'A -> 'U, arg: 'A) : 'U =
        if owning then
            CeRuntime.RunUntrackedBoundaryArg (g, f, arg)
        else
            CeRuntime.RunUntrackedPureArg (false, g, f, arg)

    static member RunAsyncUntrackedArg<'A, 'U>(owning: bool, g: Graph, f: 'A -> 'U, arg: 'A) : 'U =
        if owning then
            try
                g.RunUntrackedWith (f, arg)
            with NotReadyException _ as ex ->
                raise (UntrackedPhase.wrapPending UntrackedPhase.asyncOnPending ex)
        else
            CeRuntime.RunUntrackedPureCore (2, UntrackedPhase.asyncOnPending, g, f, arg)

    static member RunStreamUntrackedArg<'A, 'T>(g: Graph, f: 'A -> 'T, arg: 'A) : 'T =
        CeRuntime.RunUntrackedPureCore (0, UntrackedPhase.streamOnPending, g, f, arg)

    static member RunAsyncUntracked<'A, 'T>(f: 'A -> 'T, arg: 'A) : 'T =
        let g = CeRuntime.TryGetAmbientGraph ()

        try
            if not (Platform.isNull (box g)) then
                g.RunUntrackedWith (f, arg)
            else
                f arg
        with NotReadyException _ as ex ->
            raise (UntrackedPhase.wrapPending UntrackedPhase.asyncOnPending ex)

    static member WrapAsyncPending<'U>(t: Task<'U>) : Task<'U> =
#if FABLE_COMPILER
        if Platform.isNull t then
            t
        else
            CeRuntime.RejectMap (
                t,
                fun (ex: exn) ->
                    match ex with
                    | :? NotReadyException -> UntrackedPhase.wrapPending UntrackedPhase.asyncOnPending ex
                    | _ -> ex
            )
#else
        if
            Platform.isNull t
            || t.IsCompletedSuccessfully
            || t.IsCanceled
        then
            t
        elif t.IsFaulted then
            let baseEx = t.Exception.GetBaseException ()

            match baseEx with
            | :? NotReadyException -> Task.FromException<'U>(UntrackedPhase.wrapPending UntrackedPhase.asyncOnPending baseEx)
            | _ -> t
        else
            task {
                try
                    return! t
                with NotReadyException _ as ex ->
                    return raise (UntrackedPhase.wrapPending UntrackedPhase.asyncOnPending ex)
            }
#endif

    static member RequireStreamFolder<'S, 'T>(folder: 'S -> 'T -> 'S) : unit =
        if UntrackedPhase.isNullFn2 folder then
            nullArg (nameof folder)

    static member ReadTrackedOn<'T>(g: Graph, readFn: unit -> 'T) : 'T =
        let savedObs = InternalCeState.CurrentEffectObserver
        let activeObs = g.CurrentObserver

        try
            if not (Platform.isNull (box activeObs)) then
                readFn ()
            elif
                not (Platform.isNull savedObs)
                && obj.ReferenceEquals (g, InternalCeState.CurrentEffectGraph)
            then
                g.ResumeTracked (unbox<IComputation> savedObs, readFn)
            else
                g.Entered ("A reactive read", readFn)
        with NotReadyException _ as ex ->
            InternalCeState.SetPhase1Pending ex
            reraise ()

    static member ReadCeTracked<'S, 'K when 'S :> IReactive<'K>>(source: 'S) : 'K =
        let g = source.Graph
        let savedObs = InternalCeState.CurrentEffectObserver
        let activeObs = g.CurrentObserver

        try
            if not (Platform.isNull (box activeObs)) then
                source.ReadTracked ()
            elif
                not (Platform.isNull savedObs)
                && obj.ReferenceEquals (g, InternalCeState.CurrentEffectGraph)
            then
                let saved = g.EnterResumeTracked (unbox<IComputation> savedObs)

                try
                    source.ReadTracked ()
                finally
                    g.ExitResumeTracked saved
            else
                g.Entered ("A reactive read", fun () -> source.ReadTracked ())
        with NotReadyException _ as ex ->
            InternalCeState.SetPhase1Pending ex
            reraise ()

    static member ReadRowFnTracked<'T>(readFn: unit -> 'T) : 'T =
        let g = CeRuntime.TryGetAmbientGraph ()

        if not (Platform.isNull (box g)) then
            CeRuntime.ReadTrackedOn (g, readFn)
        else
            readFn ()

    static member private ReadRowInputOn<'I, 'T when 'I :> IRowInput<'T>>(g: Graph, input: 'I) : 'T =
        let savedObs = InternalCeState.CurrentEffectObserver
        let activeObs = g.CurrentObserver

        try
            if not (Platform.isNull (box activeObs)) then
                input.ReadRow ()
            elif
                not (Platform.isNull savedObs)
                && obj.ReferenceEquals (g, InternalCeState.CurrentEffectGraph)
            then
                let saved = g.EnterResumeTracked (unbox<IComputation> savedObs)

                try
                    input.ReadRow ()
                finally
                    g.ExitResumeTracked saved
            else
                g.Entered ("A reactive read", fun () -> input.ReadRow ())
        with NotReadyException _ as ex ->
            InternalCeState.SetPhase1Pending ex
            reraise ()

    static member ReadRowInputTracked<'I, 'T when 'I :> IRowInput<'T>>(explicitGraph: Graph, input: 'I) : 'T =
        let g = CeRuntime.TryGetAmbientGraph ()

        if not (Platform.isNull (box g)) then
            CeRuntime.ReadRowInputOn<'I, 'T>(g, input)
        elif not (Platform.isNull (box explicitGraph)) then
            CeRuntime.ReadRowInputOn<'I, 'T>(explicitGraph, input)
        else
            input.ReadRow ()

    static member RequireSameGraph(g1: Graph, g2: Graph) : unit =
        if not (obj.ReferenceEquals (g1, g2)) then
            raise (InvalidOperationException UntrackedPhase.crossGraphNodes)

    static member CombineGraphs(g1: Graph, g2: Graph) : Graph =
        if Platform.isNull (box g1) then
            g2
        elif Platform.isNull (box g2) then
            g1
        elif obj.ReferenceEquals (g1, g2) then
            g1
        else
            raise (InvalidOperationException UntrackedPhase.crossGraphNodes)

    static member RowSourceGraph<'S, 'T when 'S :> IReactive<'T>>(source: 'S) : Graph =
#if FABLE_COMPILER
        if Platform.isNull (box source) then
            nullArg (nameof source)
#else
        if
            not typeof<'S>.IsValueType
            && obj.ReferenceEquals (box source, null)
        then
            nullArg (nameof source)
#endif

        source.Graph

    static member RowSameReactiveGraph<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>(source1: 'S1, source2: 'S2) : Graph =
#if FABLE_COMPILER
        if Platform.isNull (box source1) then
            nullArg (nameof source1)

        if Platform.isNull (box source2) then
            nullArg (nameof source2)
#else
        if
            not typeof<'S1>.IsValueType
            && obj.ReferenceEquals (box source1, null)
        then
            nullArg (nameof source1)

        if
            not typeof<'S2>.IsValueType
            && obj.ReferenceEquals (box source2, null)
        then
            nullArg (nameof source2)
#endif

        let g1 = source1.Graph
        CeRuntime.RequireSameGraph (g1, source2.Graph)
        g1

    static member TryCustomKeyComparer<'K>(source: IReactive<'K>) : IEqualityComparer<'K> voption =
        CustomKeyMerge.tryCustomComparer source

    static member inline internal RunUntrackedEvalCore<'T>
        (pureKind: int, owning: bool, pendingMessage: string, g: Graph, [<InlineIfLambda>] eval: unit -> 'T)
        : 'T =
        let struct (obsGraph, obs) =
            let active = g.CurrentObserver

            if not (Platform.isNull (box active)) then
                struct (g, box active)
            else
                struct (InternalCeState.CurrentEffectGraph, InternalCeState.CurrentEffectObserver)

        let prevObs = InternalCeState.SwapEffectObserver (obsGraph, obs)

        try
            try
                if owning then
#if FABLE_COMPILER
                    g.RunUntracked eval
#else
                    g.Entered (
                        "An untracked read",
                        fun () ->
                            let saved = g.EnterUntrackedOwning ()

                            try
                                eval ()
                            finally
                                g.LeaveUntrackedOwning saved
                    )
#endif
                else
                    g.Entered (
                        "An untracked read",
                        fun () ->
                            let host = CeRuntime.PickPureHost (pureKind, g)
#if FABLE_COMPILER
                            g.RunUntrackedPureArg (host, (fun () -> eval ()), ())
#else
                            let hasJournal = not (Platform.isNull g.Journal)

                            if hasJournal then
                                g.Journal.EnterDerived ()

                            let saved = g.EnterUntrackedPure host

                            try
                                eval ()
                            finally
                                g.LeaveUntrackedPure saved

                                if hasJournal then
                                    g.Journal.LeaveDerived ()
#endif
                    )
            with NotReadyException _ as ex ->
                if obj.ReferenceEquals (ex, InternalCeState.CurrentPhase1Pending) then
                    reraise ()
                else
                    raise (UntrackedPhase.wrapPending pendingMessage ex)
        finally
            InternalCeState.RestoreEffectObserver prevObs

    static member inline internal RunUntrackedEval<'T>(isRow: bool, owning: bool, g: Graph, [<InlineIfLambda>] eval: unit -> 'T) : 'T =
        CeRuntime.RunUntrackedEvalCore ((if isRow then 1 else 0), owning, UntrackedPhase.mapPending, g, eval)

    static member private RunUntrackedContinuationCore<'K, 'T>
        (pureKind: int, owning: bool, pendingMessage: string, g: Graph, key: 'K, cont: 'K -> 'T)
        : 'T =
        CeRuntime.RunUntrackedEvalCore (pureKind, owning, pendingMessage, g, fun () -> cont key)

    static member RunUntrackedContinuation<'K, 'T>(isRow: bool, owning: bool, g: Graph, key: 'K, cont: 'K -> 'T) : 'T =
        CeRuntime.RunUntrackedContinuationCore ((if isRow then 1 else 0), owning, UntrackedPhase.mapPending, g, key, cont)

    static member RunAsyncUntrackedContinuation<'K, 'T>(owning: bool, g: Graph, key: 'K, cont: 'K -> 'T) : 'T =
        CeRuntime.RunUntrackedContinuationCore (2, owning, UntrackedPhase.asyncOnPending, g, key, cont)

    static member RunStreamUntrackedContinuation<'K, 'T>(g: Graph, key: 'K, cont: 'K -> 'T) : 'T =
        CeRuntime.RunUntrackedContinuationCore (0, false, UntrackedPhase.streamOnPending, g, key, cont)

    static member EnterEvalRow() : struct (struct (Graph * obj) * exn * bool) =
        let g = CeRuntime.TryGetAmbientGraph ()

        let struct (obsGraph, activeObs) =
            if not (Platform.isNull (box g)) then
                struct (g, box g.CurrentObserver)
            else
                struct (Unchecked.defaultof<Graph>, null)

        let savedObs = InternalCeState.SwapEffectObserver (obsGraph, activeObs)
        let savedPending = InternalCeState.SwapPhase1Pending null
        let savedProbing = InternalCeState.SwapProbing false
        struct (savedObs, savedPending, savedProbing)

    static member ExitEvalRow(saved: struct (struct (Graph * obj) * exn * bool)) : unit =
        let struct (savedObs, savedPending, savedProbing) = saved
        InternalCeState.SwapProbing savedProbing |> ignore

        InternalCeState.SwapPhase1Pending savedPending
        |> ignore

        InternalCeState.RestoreEffectObserver savedObs

    static member inline EvalRow<'V>([<InlineIfLambda>] eval: unit -> 'V) : 'V =
        let saved = CeRuntime.EnterEvalRow ()

        try
            eval ()
        finally
            CeRuntime.ExitEvalRow saved

    static member EvalStreamBody<'V>(graph: Graph, eval: unit -> 'V) : 'V =
        let savedDepth = InternalCeState.EnterEval ()
        let savedReactive = InternalCeState.SwapReactiveBind false
        let savedOwning = InternalCeState.SwapOwning false
        let savedObs = InternalCeState.SwapEffectObserver (graph, box graph.CurrentObserver)
        let savedPending = InternalCeState.SwapPhase1Pending null
        let savedPrev = InternalCeState.SuspendPrevious ()
        let savedProbing = InternalCeState.SwapProbing false

        try
            CeRuntime.RunStreamUntrackedContinuation (graph, (), eval)
        finally
            InternalCeState.SwapProbing savedProbing |> ignore
            InternalCeState.RestorePrevious savedPrev

            InternalCeState.SwapPhase1Pending savedPending
            |> ignore

            InternalCeState.RestoreEffectObserver savedObs
            InternalCeState.SwapOwning savedOwning |> ignore

            InternalCeState.SwapReactiveBind savedReactive
            |> ignore

            InternalCeState.ExitEval savedDepth

    static member CreateDynamicStreamLatest<'T>(graph: Graph, evalStart: CancellationToken -> StreamSource<'T>) : StreamMemo<'T> =
        let start (ct: CancellationToken) =
            CeRuntime.EvalStreamBody (graph, fun () -> evalStart ct)

        graph.Entered (
            "Creating a node",
            fun () -> StreamMemo<'T>.Create<'T>(graph, Platform.zero<'T>(), (fun (_: 'T) (item: 'T) -> item), start, true)
        )

    static member CreateDynamicStreamFold<'S, 'T>
        (graph: Graph, seed: 'S, folder: 'S -> 'T -> 'S, evalStart: CancellationToken -> StreamSource<'T>)
        : StreamMemo<'S> =
        let start (ct: CancellationToken) =
            CeRuntime.EvalStreamBody (graph, fun () -> evalStart ct)

        graph.Entered ("Creating a node", fun () -> StreamMemo<'S>.Create<'T>(graph, seed, folder, start, false))

    static member CreateAsyncFromKeyRead<'K, 'U>
        (
            g: Graph,
            readKey: unit -> 'K,
            keyCmp: IEqualityComparer<'K> voption,
            build: 'K -> Previous<'U> -> CancellationToken -> Task<'U>,
            owning: bool,
            policy: FlightPolicy voption,
            cmp: IEqualityComparer<'U> voption
        ) : AsyncMemo<'U> =
        let mode = if owning then ScopeMode.Owning else ScopeMode.PureAsync

        g.Entered (
            "Creating a node",
            fun () ->
                let pol =
                    match policy with
                    | ValueSome p -> p
                    | ValueNone -> g.Options.FlightPolicy

                let kcOpt =
                    match keyCmp with
                    | ValueSome kc -> Some kc
                    | ValueNone -> None

                let vcOpt =
                    match cmp with
                    | ValueSome vc -> Some vc
                    | ValueNone -> None

                AsyncMemo<'U>.CreateOn(g, readKey, build, mode, pol, ?keyComparer = kcOpt, ?comparer = vcOpt)
        )

    static member CreateAsyncFromReactive<'K, 'U>
        (
            source: IReactive<'K>,
            build: 'K -> Previous<'U> -> CancellationToken -> Task<'U>,
            owning: bool,
            policy: FlightPolicy voption,
            cmp: IEqualityComparer<'U> voption
        ) : AsyncMemo<'U> =
        CeRuntime.CreateAsyncFromKeyRead (source.Graph, source.ReadTracked, CeRuntime.TryCustomKeyComparer source, build, owning, policy, cmp)

    static member CreateTimedSource<'K>(source: IReactive<'K>, timing: TimedConfig) : Timed<'K> =
        let g = source.Graph

        let cmpOpt =
            match CeRuntime.TryCustomKeyComparer source with
            | ValueSome kc -> Some kc
            | ValueNone -> None

        let opts: TimedOptions<'K> =
            {
                Clock = timing.Clock
                Comparer = cmpOpt
            }

        let mode = LanguagePrimitives.EnumOfValue<int, TimedMode> timing.Mode

        g.Entered (
            "Creating a node",
            fun () ->
                let node = new Timed<'K> (g, opts, timing.Duration, mode, source.ReadTracked)
                node.Start ()
                node
        )

    static member PipeTimed<'T>(options: TimedOptions<'T>, duration: TimeSpan, modeCode: int, source: IReactive<'T>) : Timed<'T> =
        if isNull (box source) then
            nullArg (nameof source)

        let effectiveOptions =
            match options.Comparer with
            | Some _ -> options
            | None ->
                match CeRuntime.TryCustomKeyComparer source with
                | ValueSome kc -> { options with Comparer = Some kc }
                | ValueNone -> options

        let g = source.Graph
        let mode = LanguagePrimitives.EnumOfValue<int, TimedMode> modeCode

        g.Entered (
            "Creating a node",
            fun () ->
                let node = new Timed<'T> (g, effectiveOptions, duration, mode, source.ReadTracked)
                node.Start ()
                node
        )

    static member CreateTimedAsync<'K, 'U>
        (
            source: IReactive<'K>,
            build: 'K -> Previous<'U> -> CancellationToken -> Task<'U>,
            owning: bool,
            policy: FlightPolicy voption,
            cmp: IEqualityComparer<'U> voption,
            timing: TimedConfig
        ) : AsyncMemo<'U> =
        let timed = CeRuntime.CreateTimedSource (source, timing)

        try
            let am =
                CeRuntime.CreateAsyncFromKeyRead (
                    source.Graph,
                    (fun () -> timed.Value),
                    CeRuntime.TryCustomKeyComparer source,
                    build,
                    owning,
                    policy,
                    cmp
                )

            am.Adopt (timed :> IDisposable)
            am
        with _ ->
            timed.Dispose ()
            reraise ()

    static member TryAsSignal<'T>(source: IReactive<'T>) : Signal<'T> voption =
        match source with
        | :? Signal<'T> as s -> ValueSome s
        | :? ReadOnlySignal<'T> as ro ->
            let s = ro.Signal
            if Platform.isNull (box s) then ValueNone else ValueSome s
        | _ -> ValueNone

    static member TryAsMemo<'T>(source: IReactive<'T>) : Memo<'T> voption =
        match source with
        | :? Memo<'T> as m -> ValueSome m
        | :? Editable<'T> as e -> ValueSome e.ValueMemo
        | _ -> ValueNone

    static member CreateStaticMemo<'K, 'U>
        (
            graph: Graph,
            readKey: unit -> 'K,
            mapping: 'K -> 'U,
            owning: bool,
            cmp: IEqualityComparer<'U> voption,
            keyCmp: IEqualityComparer<'K> voption,
            dedupObj: obj
        ) : Memo<'U> =
        let mode = if owning then ScopeMode.Owning else ScopeMode.Pure

        let mappedFn =
            if isNull dedupObj then
                mapping
            else
                (unbox<IOptionDeduplicator<'U>> dedupObj).WrapStatic(graph, mapping)

        graph.Entered (
            "Creating a node",
            fun () ->
                match keyCmp with
                | ValueSome kc -> Memo<'U>.CreateOn(graph, readKey, mappedFn, mode, cmp, ?keyComparer = Some kc)
                | ValueNone -> Memo<'U>.CreateOn(graph, readKey, mappedFn, mode, cmp)
        )

    static member CreateMemoFromReactive<'K, 'U>
        (source: IReactive<'K>, mapping: 'K -> 'U, owning: bool, cmp: IEqualityComparer<'U> voption, dedupObj: obj)
        : Memo<'U> =
        let g = source.Graph
        let keyCmp = CeRuntime.TryCustomKeyComparer source

        if
            not owning
            && cmp.IsNone
            && isNull dedupObj
            && keyCmp.IsNone
        then
            match source with
            | :? Signal<'K> as s -> CombinatorMemos.createSignalMap mapping s
            | :? ReadOnlySignal<'K> as ro -> CombinatorMemos.createSignalMap mapping ro.Signal
            | :? Memo<'K> as m -> CombinatorMemos.createMemoMap mapping m
            | :? Editable<'K> as e -> CombinatorMemos.createMemoMap mapping e.ValueMemo
            | :? AsyncMemo<'K> as am -> CombinatorMemos.createSourceMap mapping (AsyncMemoAdapter<'K> am)
            | :? AsyncSource<'K> as asrc -> CombinatorMemos.createSourceMap mapping (AsyncSourceAdapter<'K> asrc)
            | :? StreamMemo<'K> as sm -> CombinatorMemos.createSourceMap mapping (StreamMemoAdapter<'K> sm)
            | :? Boundary<'K> as bnd -> CombinatorMemos.createSourceMap mapping (BoundaryAdapter<'K> bnd)
            | :? Timed<'K> as t -> CombinatorMemos.createSourceMap mapping (TimedAdapter<'K> t)
            | _ -> g.Entered ("Creating a node", fun () -> Memo<'U>.CreateOn(g, source.ReadTracked, mapping, ScopeMode.Pure, ValueNone))
        else
            CeRuntime.CreateStaticMemo (g, source.ReadTracked, mapping, owning, cmp, keyCmp, dedupObj)

    static member CreateMemoFromMergedReactive<'A, 'B, 'U>
        (merged: MergedReactive<'A, 'B>, mapping: struct ('A * 'B) -> 'U, owning: bool, cmp: IEqualityComparer<'U> voption, dedupObj: obj)
        : Memo<'U> =
        let reactive = merged :> IReactive<struct ('A * 'B)>
        let keyCmp = CeRuntime.TryCustomKeyComparer reactive

        if
            not owning
            && cmp.IsNone
            && isNull dedupObj
            && keyCmp.IsNone
        then
            match CeRuntime.TryAsSignal merged.Source1, CeRuntime.TryAsSignal merged.Source2 with
            | ValueSome s1, ValueSome s2 -> CombinatorMemos.createSignalMap2 (fun a b -> mapping (struct (a, b))) s1 s2
            | _ ->
                match CeRuntime.TryAsMemo merged.Source1, CeRuntime.TryAsMemo merged.Source2 with
                | ValueSome m1, ValueSome m2 -> CombinatorMemos.createMemoMap2 (fun a b -> mapping (struct (a, b))) m1 m2
                | _ ->
                    let g = reactive.Graph

                    g.Entered ("Creating a node", fun () -> Memo<'U>.CreateOn(g, reactive.ReadTracked, mapping, ScopeMode.Pure, ValueNone))
        else
            let g = reactive.Graph
            CeRuntime.CreateStaticMemo (g, reactive.ReadTracked, mapping, owning, cmp, keyCmp, dedupObj)

    static member CreateMemoFromMergedPair<'S1, 'S2, 'A, 'B, 'U when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
        (merged: MergedPair<'S1, 'S2, 'A, 'B>, mapping: struct ('A * 'B) -> 'U, owning: bool, cmp: IEqualityComparer<'U> voption, dedupObj: obj)
        : Memo<'U> =
        let reactive = merged :> IReactive<struct ('A * 'B)>
        let keyCmp = CeRuntime.TryCustomKeyComparer reactive
        let src1 = merged.Source1 :> IReactive<'A>
        let src2 = merged.Source2 :> IReactive<'B>

        if
            not owning
            && cmp.IsNone
            && isNull dedupObj
            && keyCmp.IsNone
        then
            match CeRuntime.TryAsSignal src1, CeRuntime.TryAsSignal src2 with
            | ValueSome s1, ValueSome s2 -> CombinatorMemos.createSignalMap2 (fun a b -> mapping (struct (a, b))) s1 s2
            | _ ->
                match CeRuntime.TryAsMemo src1, CeRuntime.TryAsMemo src2 with
                | ValueSome m1, ValueSome m2 -> CombinatorMemos.createMemoMap2 (fun a b -> mapping (struct (a, b))) m1 m2
                | _ ->
                    let g = reactive.Graph

                    g.Entered ("Creating a node", fun () -> Memo<'U>.CreateOn(g, reactive.ReadTracked, mapping, ScopeMode.Pure, ValueNone))
        else
            let g = reactive.Graph
            CeRuntime.CreateStaticMemo (g, reactive.ReadTracked, mapping, owning, cmp, keyCmp, dedupObj)

    static member CreateDynamicMemo<'U>(graph: Graph, eval: unit -> 'U, owning: bool, cmp: IEqualityComparer<'U> voption) : Memo<'U> =
        let mode = if owning then ScopeMode.Owning else ScopeMode.Pure

        let runBody (prev: 'U voption) : 'U =
            let savedDepth = InternalCeState.EnterEval ()
            let savedReactive = InternalCeState.SwapReactiveBind false
            let savedOwning = InternalCeState.SwapOwning owning
            let savedObs = InternalCeState.SwapEffectObserver (graph, box graph.CurrentObserver)
            let savedPending = InternalCeState.SwapPhase1Pending null
            let savedPrev = InternalCeState.SwapPrevious prev
            let savedProbing = InternalCeState.SwapProbing false

            try
                eval ()
            finally
                InternalCeState.SwapProbing savedProbing |> ignore

                InternalCeState.RestorePrevious savedPrev

                InternalCeState.SwapPhase1Pending savedPending
                |> ignore

                InternalCeState.RestoreEffectObserver savedObs

                InternalCeState.SwapOwning savedOwning |> ignore

                InternalCeState.SwapReactiveBind savedReactive
                |> ignore

                InternalCeState.ExitEval savedDepth

        graph.Entered (
            "Creating a node",
            fun () ->
                match cmp with
                | ValueSome c -> Memo<'U>.CreateWithComparer(graph, runBody, mode, c)
                | ValueNone -> Memo<'U>.Create(graph, runBody, mode)
        )

    static member CreateDynamicOptionMemo<'A>(graph: Graph, eval: unit -> 'A option) : Memo<'A option> =
        let runBody () : 'A option =
            let savedDepth = InternalCeState.EnterEval ()
            let savedReactive = InternalCeState.SwapReactiveBind false
            let savedOwning = InternalCeState.SwapOwning false
            let savedObs = InternalCeState.SwapEffectObserver (graph, box graph.CurrentObserver)
            let savedPending = InternalCeState.SwapPhase1Pending null
            let savedPrev = InternalCeState.SuspendPrevious ()
            let savedProbing = InternalCeState.SwapProbing false

            try
                eval ()
            finally
                InternalCeState.SwapProbing savedProbing |> ignore

                InternalCeState.RestorePrevious savedPrev

                InternalCeState.SwapPhase1Pending savedPending
                |> ignore

                InternalCeState.RestoreEffectObserver savedObs

                InternalCeState.SwapOwning savedOwning |> ignore

                InternalCeState.SwapReactiveBind savedReactive
                |> ignore

                InternalCeState.ExitEval savedDepth

        OptionDeduplicator<'A>.Create(graph, runBody)

    static member CreateStaticTail<'K, 'U>(source: IReactive<'K>, binder: 'K -> Memo<'U>, cmp: IEqualityComparer<'U> voption) : Memo<'U> =
        let g = source.Graph
        let keyCmp = CeRuntime.TryCustomKeyComparer source

        if cmp.IsNone && keyCmp.IsNone then
            match source with
            | :? Signal<'K> as s -> CombinatorMemos.createSignalBind binder s
            | :? ReadOnlySignal<'K> as ro -> CombinatorMemos.createSignalBind binder ro.Signal
            | :? Memo<'K> as m -> CombinatorMemos.createMemoBind binder m
            | :? Editable<'K> as e -> CombinatorMemos.createMemoBind binder e.ValueMemo
            | _ -> CombinatorMemos.createReactiveBind (g, source.ReadTracked, binder, ValueNone, ValueNone)
        else
            CombinatorMemos.createReactiveBind (g, source.ReadTracked, binder, keyCmp, cmp)

    static member CreateTimedMemo<'K, 'U>
        (source: IReactive<'K>, mapping: 'K -> 'U, owning: bool, cmp: IEqualityComparer<'U> voption, dedupObj: obj, timing: TimedConfig)
        : Memo<'U> =
        let timed = CeRuntime.CreateTimedSource (source, timing)

        try
            let memo =
                CeRuntime.CreateStaticMemo (
                    source.Graph,
                    (fun () -> timed.Value),
                    mapping,
                    owning,
                    cmp,
                    CeRuntime.TryCustomKeyComparer source,
                    dedupObj
                )

            memo.Adopt (timed :> IDisposable)
            memo
        with _ ->
            timed.Dispose ()
            reraise ()

    static member CreateTimedTail<'K, 'U>
        (source: IReactive<'K>, binder: 'K -> Memo<'U>, cmp: IEqualityComparer<'U> voption, timing: TimedConfig)
        : Memo<'U> =
        let timed = CeRuntime.CreateTimedSource (source, timing)

        try
            let memo =
                CombinatorMemos.createReactiveBind (source.Graph, (fun () -> timed.Value), binder, CeRuntime.TryCustomKeyComparer source, cmp)

            memo.Adopt (timed :> IDisposable)
            memo
        with _ ->
            timed.Dispose ()
            reraise ()

    static member EvalMemoStaticContinuation<'K, 'U>(owning: bool, graph: Graph, key: 'K, cont: 'K -> 'U) : 'U =
        let savedDepth = InternalCeState.EnterEval ()
        let savedReactive = InternalCeState.SwapReactiveBind true
        let savedOwning = InternalCeState.SwapOwning owning
        let savedObs = InternalCeState.SwapEffectObserver (graph, box graph.CurrentObserver)
        let savedPending = InternalCeState.SwapPhase1Pending null
        let savedPrev = InternalCeState.SuspendPrevious ()
        let savedProbing = InternalCeState.SwapProbing false

        try
            CeRuntime.RunUntrackedMemoBind (owning, graph, cont, key)
        finally
            InternalCeState.SwapProbing savedProbing |> ignore
            InternalCeState.RestorePrevious savedPrev

            InternalCeState.SwapPhase1Pending savedPending
            |> ignore

            InternalCeState.RestoreEffectObserver savedObs
            InternalCeState.SwapOwning savedOwning |> ignore

            InternalCeState.SwapReactiveBind savedReactive
            |> ignore

            InternalCeState.ExitEval savedDepth

    static member RunRootFire(step: unit -> RootFire) : Owner =
        Graph.Current.RunRoot (fun owner ->
            let saved = InternalCeState.SwapRootOwner owner

            try
                step () |> ignore
                owner
            finally
                InternalCeState.SwapRootOwner saved |> ignore)

    static member RunRootResult<'T>(step: unit -> RootResult<'T>) : 'T =
        Graph.Current.RunRoot (fun owner ->
            let saved = InternalCeState.SwapRootOwner owner

            try
                (step ()).Value
            finally
                InternalCeState.SwapRootOwner saved |> ignore)

    static member CreateSignal<'T>(d: unit -> 'T) : Signal<'T> =
        let g = Graph.Current
        Signal<'T>(g, d ())

    static member CreateSignalWithCmp<'T>(cmp: IEqualityComparer<'T>, d: unit -> 'T) : Signal<'T> =
        let g = Graph.Current
        Signal<'T>.CreateWithComparer(g, d (), cmp)

    static member inline RunInGraph<'T>(graph: Graph, [<InlineIfLambda>] body: unit -> 'T) : 'T =
        let cur = CeRuntime.TryGetAmbientGraph ()

        if obj.ReferenceEquals (cur, graph) then
            body ()
        else
            use _ = graph.Activate ()
            body ()

    static member inline private DispatchStepAsync<'T>(graph: Graph, ct: CancellationToken, [<InlineIfLambda>] eval: unit -> 'T) : Task<'T> =
#if FABLE_COMPILER
        let finished = Platform.completion<'T>()

        if ct.IsCancellationRequested then
            finished.Reject (OperationCanceledException "The operation was canceled.")
        elif graph.IsRootDisposed then
            finished.Reject (ObjectDisposedException (nameof Graph))
        else
            let outcome =
                try
                    Result.Ok (CeRuntime.RunInGraph (graph, eval))
                with ex ->
                    Result.Error ex

            match outcome with
            | Result.Ok value -> finished.Resolve value
            | Result.Error ex -> finished.Reject ex

        finished.Task
#else
        if ct.IsCancellationRequested then
            Task.FromCanceled<'T> ct
        elif graph.IsRootDisposed then
            Task.FromException<'T>(ObjectDisposedException (nameof Graph))
        elif graph.IsOnGraphThread then
            let outcome =
                try
                    Result.Ok (CeRuntime.RunInGraph (graph, eval))
                with ex ->
                    Result.Error ex

            match outcome with
            | Result.Ok value -> Task.FromResult value
            | Result.Error ex -> Task.FromException<'T> ex
        else
            graph.EnqueueDispatchFn ((fun () -> CeRuntime.RunInGraph (graph, eval)), ct)
#endif

    // Non-inline entry points preserved as typed AST boundaries for Ranvier.Analyzers RAN013 under --optimize+.
    static member DispatchUnit(graph: Graph, step: unit -> DispatchFire) : unit =
#if FABLE_COMPILER
        graph.Post (fun () -> CeRuntime.RunInGraph (graph, fun () -> step () |> ignore))
#else
        if graph.IsOnGraphThread then
            CeRuntime.RunInGraph (graph, fun () -> step () |> ignore)
        else
            graph.PostQueued (fun () -> CeRuntime.RunInGraph (graph, fun () -> step () |> ignore))
#endif

    static member DispatchResult<'T>(graph: Graph, step: unit -> DispatchResult<'T>) : Task<'T> =
        CeRuntime.DispatchStepAsync (graph, CancellationToken.None, fun () -> (step ()).Value)

    static member DispatchUnitWithCancel(graph: Graph, ct: CancellationToken, step: unit -> DispatchFire) : Task<unit> =
        CeRuntime.DispatchStepAsync (graph, ct, fun () -> step () |> ignore)

    static member DispatchResultWithCancel<'T>(graph: Graph, ct: CancellationToken, step: unit -> DispatchResult<'T>) : Task<'T> =
        CeRuntime.DispatchStepAsync (graph, ct, fun () -> (step ()).Value)

    static member ReadEffectTracked<'S, 'K when 'S :> IReactive<'K>>(source: 'S) : 'K =
        CeRuntime.ReadCeTracked<'S, 'K> source

    static member inline internal RunEffectEval<'S, 'K when 'S :> IReactive<'K>>(source: 'S, [<InlineIfLambda>] eval: unit -> unit) : unit =
        let g = source.Graph

        let struct (obsGraph, obs) =
            let active = g.CurrentObserver

            if not (Platform.isNull (box active)) then
                struct (g, box active)
            else
                struct (InternalCeState.CurrentEffectGraph, InternalCeState.CurrentEffectObserver)

        let prevObs = InternalCeState.SwapEffectObserver (obsGraph, obs)

        try
#if FABLE_COMPILER
            g.RunUntracked eval
#else
            g.Entered (
                "An untracked read",
                fun () ->
                    let saved = g.EnterUntrackedOwning ()

                    try
                        eval ()
                    finally
                        g.LeaveUntrackedOwning saved
            )
#endif
        finally
            InternalCeState.RestoreEffectObserver prevObs

    static member CreateEffectOn<'K>(source: IReactive<'K>, act: 'K -> unit, asNode: bool) : INode =
        let g = source.Graph

        let node =
            g.Entered (
                "Creating a node",
                fun () ->
                    match CeRuntime.TryCustomKeyComparer source with
                    | ValueSome kc -> EffectOn<'K>.CreateWithComparer(g, source.ReadTracked, act, kc) :> INode
                    | ValueNone -> EffectOn<'K>.Create(g, source.ReadTracked, act) :> INode
            )

        if asNode then node else Unchecked.defaultof<INode>

    static member ValidateTimingDuration(duration: TimeSpan, paramName: string) : unit =
        if duration < TimeSpan.Zero then
            raise (ArgumentOutOfRangeException paramName)

    static member ValidateClock(clock: TimedClock) : unit =
        if Platform.isNull (box clock) then
            nullArg (nameof clock)

    static member RequireStaticTimed(timing: TimedConfig voption) : unit =
        if timing.IsSome then
            invalidOp
                "Timing operations ('debounce', 'throttle', 'throttleFirst', 'throttleLast') require an unconditional Phase-1 reactive 'let!' bind."

    static member CreateTimedEffectOn<'K>(source: IReactive<'K>, act: 'K -> unit, asNode: bool, timing: TimedConfig) : INode =
        let timed = CeRuntime.CreateTimedSource (source, timing)

        try
            let g = source.Graph

            let eff =
                g.Entered (
                    "Creating a node",
                    fun () ->
                        match CeRuntime.TryCustomKeyComparer source with
                        | ValueSome kc -> EffectOn<'K>.CreateWithComparer(g, (fun () -> timed.Value), act, kc)
                        | ValueNone -> EffectOn<'K>.Create(g, (fun () -> timed.Value), act)
                )

            eff.Adopt (timed :> IDisposable)

            if asNode then eff :> INode else Unchecked.defaultof<INode>
        with _ ->
            timed.Dispose ()
            reraise ()

    static member CreateDynamicEffect(graph: Graph, eval: unit -> unit, asNode: bool) : INode =
        let runBody () =
            let savedDepth = InternalCeState.EnterEval ()
            let savedPrev = InternalCeState.SuspendPrevious ()
            let savedObs = InternalCeState.SwapEffectObserver (graph, box graph.CurrentObserver)
            let savedPending = InternalCeState.SwapPhase1Pending null
            let savedProbing = InternalCeState.SwapProbing false

            try
                eval ()
            finally
                InternalCeState.SwapProbing savedProbing |> ignore

                InternalCeState.SwapPhase1Pending savedPending
                |> ignore

                InternalCeState.RestoreEffectObserver savedObs

                InternalCeState.RestorePrevious savedPrev
                InternalCeState.ExitEval savedDepth

        let eff =
            graph.Entered ("Creating a node", fun () -> Effect.Create (graph, runBody) :> INode)

        if asNode then eff else Unchecked.defaultof<INode>

    static member CreateEditable<'U>(graph: Graph, eval: unit -> 'U, draft: bool) : Editable<'U> =
        let seed (prev: 'U voption) : 'U =
            let savedDepth = InternalCeState.EnterEval ()
            let savedReactive = InternalCeState.SwapReactiveBind false
            let savedOwning = InternalCeState.SwapOwning false
            let savedObs = InternalCeState.SwapEffectObserver (graph, box graph.CurrentObserver)
            let savedPending = InternalCeState.SwapPhase1Pending null
            let savedPrev = InternalCeState.SwapPrevious prev
            let savedProbing = InternalCeState.SwapProbing false

            try
                eval ()
            finally
                InternalCeState.SwapProbing savedProbing |> ignore

                InternalCeState.RestorePrevious savedPrev

                InternalCeState.SwapPhase1Pending savedPending
                |> ignore

                InternalCeState.RestoreEffectObserver savedObs

                InternalCeState.SwapOwning savedOwning |> ignore

                InternalCeState.SwapReactiveBind savedReactive
                |> ignore

                InternalCeState.ExitEval savedDepth

        graph.Entered ("Creating a node", fun () -> Editable<'U>(graph, seed, draft))

    static member CreateBoundary<'U>
        (
            outerGraph: Graph,
            eval: unit -> 'U,
            onPending: ('U voption -> 'U) voption,
            onError: (exn -> 'U voption -> 'U) voption,
            comparer: IEqualityComparer<'U> voption
        ) : Boundary<'U> =
        let g =
            match Graph.TryCurrent with
            | ValueSome ambient -> ambient
            | ValueNone ->
                if not (Platform.isNull (box outerGraph)) then
                    outerGraph
                else
                    Graph.Current

        let body () =
            let savedDepth = InternalCeState.EnterEval ()
            let savedOwning = InternalCeState.SwapOwning true
            let savedObs = InternalCeState.SwapEffectObserver (g, box g.CurrentObserver)
            let savedPending = InternalCeState.SwapPhase1Pending null
            let savedPrev = InternalCeState.SuspendPrevious ()
            let savedProbing = InternalCeState.SwapProbing false

            try
                eval ()
            finally
                InternalCeState.SwapProbing savedProbing |> ignore

                InternalCeState.RestorePrevious savedPrev

                InternalCeState.SwapPhase1Pending savedPending
                |> ignore

                InternalCeState.RestoreEffectObserver savedObs

                InternalCeState.SwapOwning savedOwning |> ignore
                InternalCeState.ExitEval savedDepth

        g.Entered (
            "Creating a node",
            fun () ->
                match comparer with
                | ValueSome cmp -> Boundary<'U>.CreateWithComparer(g, body, onPending, onError, cmp)
                | ValueNone -> Boundary<'U>.Create(g, body, onPending, onError)
        )

    static member inline SuspendNested<'T>([<InlineIfLambda>] build: unit -> 'T) : 'T =
        let savedDepth = InternalCeState.SuspendForNestedRun ()
        let savedPrev = InternalCeState.SuspendPrevious ()
        let savedReactive = InternalCeState.SwapReactiveBind false
        let savedOwning = InternalCeState.SwapOwning false
        let savedObs = InternalCeState.SwapEffectObserver (Unchecked.defaultof<Graph>, null)
        let savedPending = InternalCeState.SwapPhase1Pending null
        let savedDedup = InternalCeState.SwapOptionDedup null
        let savedProbing = InternalCeState.SwapProbing false

        try
            build ()
        finally
            InternalCeState.SwapProbing savedProbing |> ignore

            InternalCeState.SwapOptionDedup savedDedup
            |> ignore

            InternalCeState.SwapPhase1Pending savedPending
            |> ignore

            InternalCeState.RestoreEffectObserver savedObs

            InternalCeState.SwapOwning savedOwning |> ignore

            InternalCeState.SwapReactiveBind savedReactive
            |> ignore

            InternalCeState.RestorePrevious savedPrev
            InternalCeState.ExitEval savedDepth

/// <summary>Factory delegate carrier for <c>MemoBuilder</c> static/dynamic dispatch.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MemoStep<'Leaf, 'Phase, 'Prev, 'U> =
    | MemoInline of inlineVal: 'U
    | MemoDynamic of dynGraph: Graph * dynEval: (unit -> 'U)
    | MemoStatic of staticGraph: Graph * staticFactory: (bool -> IEqualityComparer<'U> voption -> obj -> TimedConfig voption -> Memo<'U>)

    member inline this.TryGraph =
        match this with
        | MemoInline _ -> Unchecked.defaultof<Graph>
        | MemoDynamic (g, _) -> g
        | MemoStatic (g, _) -> g

    member this.EvalValue() =
        match this with
        | MemoInline v -> v
        | MemoDynamic (_, f) -> f ()
        | MemoStatic (_, _) -> invalidOp "Static MemoStep evaluated outside dynamic context."

/// <summary>Return-from tail carrier compiling pure dynamic child binds onto <c>SplitBind</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MemoTail<'Leaf, 'Phase, 'U> =
    | TailReady of readyMemo: Memo<'U>
    | TailDynamic of tailGraph: Graph * tailEval: (unit -> Memo<'U>)
    | TailStatic of tailGraph: Graph * tailFactory: (IEqualityComparer<'U> voption -> TimedConfig voption -> Memo<'U>)

    member this.EvalMemo() =
        match this with
        | TailReady m -> m
        | TailDynamic (_, f) -> f ()
        | TailStatic (_, f) -> f ValueNone ValueNone

/// <summary>Header descriptor configured via <c>owning</c>, <c>comparer</c>, <c>option</c>, and timing operations inside <c>memo</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type MemoHeader<'Mode, 'Cmp, 'Timing> =
    val Cmp: 'Cmp
    val Timing: 'Timing
    new(cmp: 'Cmp, timing: 'Timing) = { Cmp = cmp; Timing = timing }

/// <summary>Configured <c>memo</c> step preserving static header capabilities, leaf state, and phase.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ConfiguredMemo<'Mode, 'Cmp, 'Timing, 'Leaf, 'Phase, 'Prev, 'U> =
    val Header: MemoHeader<'Mode, 'Cmp, 'Timing>
    val Body: unit -> MemoStep<'Leaf, 'Phase, 'Prev, 'U>
    new(header: MemoHeader<'Mode, 'Cmp, 'Timing>, body: unit -> MemoStep<'Leaf, 'Phase, 'Prev, 'U>) = { Header = header; Body = body }

/// <summary>Configured <c>memo</c> <c>return!</c> tail preserving header capabilities, leaf state, and phase.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ConfiguredMemoTail<'Mode, 'Cmp, 'Timing, 'Leaf, 'Phase, 'U> =
    val Header: MemoHeader<'Mode, 'Cmp, 'Timing>
    val Body: unit -> MemoTail<'Leaf, 'Phase, 'U>
    new(header: MemoHeader<'Mode, 'Cmp, 'Timing>, body: unit -> MemoTail<'Leaf, 'Phase, 'U>) = { Header = header; Body = body }

/// <summary>Static builder support for <c>MemoBuilder</c> <c>BoundPhase</c> execution.</summary>
[<AbstractClass; Sealed; EditorBrowsable(EditorBrowsableState.Never)>]
type MemoRunner =
    static member EvalBound<'Leaf, 'Prev, 'U>
        (d: unit -> MemoStep<'Leaf, BoundPhase, 'Prev, 'U>, owning: bool, cmp: IEqualityComparer<'U> voption, timing: TimedConfig voption)
        : Memo<'U> =
        CeRuntime.SuspendNested (fun () ->
            match CeRuntime.ProbeBound d with
            | MemoStatic (_, factory) -> factory owning cmp null timing
            | MemoDynamic (g, _) ->
                CeRuntime.RequireStaticTimed timing
                let graph = if Platform.isNull (box g) then Graph.Current else g
                CeRuntime.CreateDynamicMemo (graph, (fun () -> (d ()).EvalValue()), owning, cmp)
            | MemoInline _ ->
                CeRuntime.RequireStaticTimed timing
                let graph = Graph.Current
                CeRuntime.CreateDynamicMemo (graph, (fun () -> (d ()).EvalValue()), owning, cmp))

    static member EvalCold<'Leaf, 'Prev, 'U>
        (d: unit -> MemoStep<'Leaf, ColdPhase, 'Prev, 'U>, owning: bool, cmp: IEqualityComparer<'U> voption)
        : Memo<'U> =
        CeRuntime.CreateDynamicMemo (Graph.Current, (fun () -> (d ()).EvalValue()), owning, cmp)

    static member EvalBoundOption<'Leaf, 'A>
        (d: unit -> MemoStep<'Leaf, BoundPhase, NoPrev, 'A option>, timing: TimedConfig voption)
        : Memo<'A option> =
        CeRuntime.SuspendNested (fun () ->
            let dedup = OptionDeduplicator<'A>() :> IOptionDeduplicator<'A option>

            InternalCeState.SwapOptionDedup (box dedup)
            |> ignore

            match CeRuntime.ProbeBound d with
            | MemoStatic (_, factory) -> factory false ValueNone (box dedup) timing
            | MemoDynamic (g, _) ->
                CeRuntime.RequireStaticTimed timing
                let graph = if Platform.isNull (box g) then Graph.Current else g
                CeRuntime.CreateDynamicOptionMemo (graph, fun () -> (d ()).EvalValue())
            | MemoInline _ ->
                CeRuntime.RequireStaticTimed timing
                CeRuntime.CreateDynamicOptionMemo (Graph.Current, fun () -> (d ()).EvalValue()))

    static member EvalColdOption<'Leaf, 'A>(d: unit -> MemoStep<'Leaf, ColdPhase, NoPrev, 'A option>) : Memo<'A option> =
        CeRuntime.CreateDynamicOptionMemo (Graph.Current, fun () -> (d ()).EvalValue())

    static member EvalBoundTail<'Leaf, 'U>
        (d: unit -> MemoTail<'Leaf, BoundPhase, 'U>, cmp: IEqualityComparer<'U> voption, timing: TimedConfig voption)
        : Memo<'U> =
        CeRuntime.SuspendNested (fun () ->
            match CeRuntime.ProbeBound d with
            | TailStatic (_, factory) -> factory cmp timing
            | TailDynamic (g, _) ->
                CeRuntime.RequireStaticTimed timing
                let graph = if Platform.isNull (box g) then Graph.Current else g

                match cmp with
                | ValueSome c -> Memo<'U>.CreateWithComparer(graph, (fun _ -> (d ()).EvalMemo().Value), ScopeMode.Owning, c)
                | ValueNone -> Memo<'U>.CreateUnit(graph, (fun () -> (d ()).EvalMemo().Value), ScopeMode.Owning)
            | TailReady m ->
                CeRuntime.RequireStaticTimed timing
                m)

    static member EvalColdTail<'Leaf, 'U>(d: unit -> MemoTail<'Leaf, ColdPhase, 'U>, cmp: IEqualityComparer<'U> voption) : Memo<'U> =
        let graph = Graph.Current

        match cmp with
        | ValueSome c ->
            graph.Entered ("Creating a node", fun () -> Memo<'U>.CreateWithComparer(graph, (fun _ -> (d ()).EvalMemo().Value), ScopeMode.Owning, c))
        | ValueNone -> graph.Entered ("Creating a node", fun () -> Memo<'U>.CreateUnit(graph, (fun () -> (d ()).EvalMemo().Value), ScopeMode.Owning))

    static member UsingStep<'D, 'InLeaf, 'P, 'OutLeaf, 'POut, 'Prev, 'U when 'D :> IDisposable>
        (resource: 'D, body: 'D -> MemoStep<'InLeaf, 'P, 'Prev, 'U>)
        : MemoStep<'OutLeaf, 'POut, 'Prev, 'U> =
        if InternalCeState.IsProbing then
            CeRuntime.DisposeResource resource
            MemoDynamic (Unchecked.defaultof<Graph>, fun () -> CeRuntime.ProbeDisposed ())
        else
            MemoDynamic (Unchecked.defaultof<Graph>, fun () -> CeRuntime.RunUsing (resource, fun () -> (body resource).EvalValue()))

    static member BindSource<'S, 'K, 'Key, 'Prev, 'U when 'S :> IReactive<'K>>
        (source: 'S, f: 'K -> 'U)
        : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            MemoInline (CeRuntime.RunUntrackedMemoBind (InternalCeState.IsOwning, source.Graph, f, key))
        else
            let g = source.Graph

            MemoStatic (
                g,
                fun owning cmp dedup timing ->
                    let boxed = source :> IReactive<'K>

                    match timing with
                    | ValueSome cfg -> CeRuntime.CreateTimedMemo (boxed, f, owning, cmp, dedup, cfg)
                    | ValueNone -> CeRuntime.CreateMemoFromReactive (boxed, f, owning, cmp, dedup)
            )

    static member BindSignal<'K, 'Key, 'Prev, 'U>(source: Signal<'K>, f: 'K -> 'U) : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<Signal<'K>, 'K> source
            MemoInline (CeRuntime.RunUntrackedMemoBind (InternalCeState.IsOwning, source.Graph, f, key))
        else
            let g = source.Graph

            MemoStatic (
                g,
                fun owning cmp dedup timing ->
                    match timing with
                    | ValueSome cfg -> CeRuntime.CreateTimedMemo (source :> IReactive<'K>, f, owning, cmp, dedup, cfg)
                    | ValueNone ->
                        if not owning && cmp.IsNone && isNull dedup then
                            CombinatorMemos.createSignalMap f source
                        else
                            CeRuntime.CreateStaticMemo (g, (fun () -> source.Value), f, owning, cmp, ValueNone, dedup)
            )

    static member BindMemo<'K, 'Key, 'Prev, 'U>(source: Memo<'K>, f: 'K -> 'U) : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<Memo<'K>, 'K> source
            MemoInline (CeRuntime.RunUntrackedMemoBind (InternalCeState.IsOwning, source.Graph, f, key))
        else
            let g = source.Graph

            MemoStatic (
                g,
                fun owning cmp dedup timing ->
                    match timing with
                    | ValueSome cfg -> CeRuntime.CreateTimedMemo (source :> IReactive<'K>, f, owning, cmp, dedup, cfg)
                    | ValueNone ->
                        if not owning && cmp.IsNone && isNull dedup then
                            CombinatorMemos.createMemoMap f source
                        else
                            CeRuntime.CreateStaticMemo (g, (fun () -> source.Value), f, owning, cmp, ValueNone, dedup)
            )

    static member BindMergedSignals<'A, 'B, 'Key, 'Prev, 'U>
        (source: MergedSignals<'A, 'B>, f: struct ('A * 'B) -> 'U)
        : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        let g = (source :> IReactive<struct ('A * 'B)>).Graph

        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked source
            MemoInline (CeRuntime.RunUntrackedMemoBind (InternalCeState.IsOwning, g, f, key))
        else
            MemoStatic (
                g,
                fun owning cmp dedup timing ->
                    match timing with
                    | ValueSome cfg -> CeRuntime.CreateTimedMemo (source :> IReactive<struct ('A * 'B)>, f, owning, cmp, dedup, cfg)
                    | ValueNone ->
                        if not owning && cmp.IsNone && isNull dedup then
                            CombinatorMemos.createSignalMap2 (fun a b -> f (struct (a, b))) source.Source1 source.Source2
                        else
                            CeRuntime.CreateStaticMemo (g, (source :> IReactive<struct ('A * 'B)>).ReadTracked, f, owning, cmp, ValueNone, dedup)
            )

    static member BindMergedMemos<'A, 'B, 'Key, 'Prev, 'U>
        (source: MergedMemos<'A, 'B>, f: struct ('A * 'B) -> 'U)
        : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        let g = (source :> IReactive<struct ('A * 'B)>).Graph

        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked source
            MemoInline (CeRuntime.RunUntrackedMemoBind (InternalCeState.IsOwning, g, f, key))
        else
            MemoStatic (
                g,
                fun owning cmp dedup timing ->
                    match timing with
                    | ValueSome cfg -> CeRuntime.CreateTimedMemo (source :> IReactive<struct ('A * 'B)>, f, owning, cmp, dedup, cfg)
                    | ValueNone ->
                        if not owning && cmp.IsNone && isNull dedup then
                            CombinatorMemos.createMemoMap2 (fun a b -> f (struct (a, b))) source.Source1 source.Source2
                        else
                            CeRuntime.CreateStaticMemo (g, (source :> IReactive<struct ('A * 'B)>).ReadTracked, f, owning, cmp, ValueNone, dedup)
            )

    static member BindMergedReactive<'A, 'B, 'Key, 'Prev, 'U>
        (source: MergedReactive<'A, 'B>, f: struct ('A * 'B) -> 'U)
        : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        let g = (source :> IReactive<struct ('A * 'B)>).Graph

        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked source
            MemoInline (CeRuntime.RunUntrackedMemoBind (InternalCeState.IsOwning, g, f, key))
        else
            MemoStatic (
                g,
                fun owning cmp dedup timing ->
                    match timing with
                    | ValueSome cfg -> CeRuntime.CreateTimedMemo (source :> IReactive<struct ('A * 'B)>, f, owning, cmp, dedup, cfg)
                    | ValueNone -> CeRuntime.CreateMemoFromMergedReactive (source, f, owning, cmp, dedup)
            )

    static member BindMergedPair<'S1, 'S2, 'A, 'B, 'Key, 'Prev, 'U when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
        (source: MergedPair<'S1, 'S2, 'A, 'B>, f: struct ('A * 'B) -> 'U)
        : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        if InternalCeState.IsEvaluating then
            let key =
                CeRuntime.ReadCeTracked<MergedPair<'S1, 'S2, 'A, 'B>, struct ('A * 'B)> source

            MemoInline (CeRuntime.RunUntrackedMemoBind (InternalCeState.IsOwning, source.Source1.Graph, f, key))
        else
            let g = source.Source1.Graph

            MemoStatic (
                g,
                fun owning cmp dedup timing ->
                    match timing with
                    | ValueSome cfg -> CeRuntime.CreateTimedMemo (source :> IReactive<struct ('A * 'B)>, f, owning, cmp, dedup, cfg)
                    | ValueNone -> CeRuntime.CreateMemoFromMergedPair (source, f, owning, cmp, dedup)
            )

    static member BindReactiveStatic<'S, 'K, 'Key, 'U when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> MemoStep<IsLeaf, ColdPhase, NoPrev, 'U>)
        : MemoStep<NotLeaf<'Key>, BoundPhase, NoPrev, 'U> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            let saved = InternalCeState.SwapReactiveBind true

            try
                MemoInline (CeRuntime.RunUntrackedEval (false, InternalCeState.IsOwning, source.Graph, fun () -> (continuation key).EvalValue()))
            finally
                InternalCeState.SwapReactiveBind saved |> ignore
        else
            let g = source.Graph

            let evalStatic (k: 'K) : 'U =
                CeRuntime.SuspendNested (fun () -> (continuation k).EvalValue())

            MemoStatic (
                g,
                fun owning cmp dedup timing ->
                    let boxed = source :> IReactive<'K>

                    match timing with
                    | ValueSome cfg -> CeRuntime.CreateTimedMemo (boxed, evalStatic, owning, cmp, dedup, cfg)
                    | ValueNone -> CeRuntime.CreateMemoFromReactive (boxed, evalStatic, owning, cmp, dedup)
            )

    static member BindReactive<'S, 'K, 'AnyLeaf, 'Phase, 'Prev, 'U when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> MemoStep<'AnyLeaf, 'Phase, 'Prev, 'U>)
        : MemoStep<NotLeaf<DynamicKey>, BoundPhase, 'Prev, 'U> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            let saved = InternalCeState.SwapReactiveBind true

            try
                MemoInline (CeRuntime.RunUntrackedEval (false, InternalCeState.IsOwning, source.Graph, fun () -> (continuation key).EvalValue()))
            finally
                InternalCeState.SwapReactiveBind saved |> ignore
        else
            let run () =
                let key = CeRuntime.ReadCeTracked<'S, 'K> source
                let saved = InternalCeState.SwapReactiveBind true

                try
                    CeRuntime.RunUntrackedEval (false, InternalCeState.IsOwning, source.Graph, fun () -> (continuation key).EvalValue())
                finally
                    InternalCeState.SwapReactiveBind saved |> ignore

            MemoDynamic (source.Graph, run)

    static member BindPrevVal<'T, 'InLeaf, 'Phase, 'InnerPrev, 'U>
        (probeValue: 'T, readPrev: unit -> 'T, continuation: 'T -> MemoStep<'InLeaf, 'Phase, 'InnerPrev, 'U>)
        : MemoStep<NotLeaf<DynamicKey>, 'Phase, WithPrev, 'U> =
        if InternalCeState.IsEvaluating then
            MemoInline ((continuation (readPrev ())).EvalValue())
        else
            let ambient = CeRuntime.TryGetAmbientGraph ()

            let g =
                if not (Platform.isNull (box ambient)) then
                    ambient
                else
                    (continuation probeValue).TryGraph

            MemoDynamic (g, fun () -> (continuation (readPrev ())).EvalValue())

    static member BindReturnPrevVal<'T, 'Leaf, 'Phase, 'U>(prev: 'T, f: 'T -> 'U) : MemoStep<'Leaf, 'Phase, WithPrev, 'U> =
        if InternalCeState.HasReactiveBind then
            MemoInline (CeRuntime.RunUntrackedMemoBind (InternalCeState.IsOwning, Graph.Current, f, prev))
        else
            MemoInline (f prev)

/// <summary>Effect step carrier supporting 1-bind <c>EffectOn</c> vs multi-bind dynamic <c>Effect</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type EffectStep<'Leaf, 'Phase> =
    | EffectUnit
    | EffectDynamicFn of effGraph: Graph * effEval: (unit -> unit)
    | EffectStatic of effOnGraph: Graph * effFactory: (bool -> TimedConfig voption -> INode) * effDynEval: (unit -> unit)

    member this.EvalUnit() =
        match this with
        | EffectUnit -> ()
        | EffectDynamicFn (_, f) -> f ()
        | EffectStatic (_, _, f) -> f ()

/// <summary>Header descriptor configured via <c>node</c> and timing operations inside <c>effect</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type EffectHeader<'Out, 'Timing> =
    val Timing: 'Timing
    new(timing: 'Timing) = { Timing = timing }

/// <summary>Configured <c>effect</c> step preserving output handle flavor, timing config, leaf state, and phase.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ConfiguredEffect<'Out, 'Timing, 'Leaf, 'Phase> =
    val Header: EffectHeader<'Out, 'Timing>
    val Body: unit -> EffectStep<'Leaf, 'Phase>
    new(header: EffectHeader<'Out, 'Timing>, body: unit -> EffectStep<'Leaf, 'Phase>) = { Header = header; Body = body }

/// <summary>Static runtime helpers for <c>EffectBuilder</c>.</summary>
[<AbstractClass; Sealed; EditorBrowsable(EditorBrowsableState.Never)>]
type EffectRunner =
    static member EvalBound<'Leaf>(d: unit -> EffectStep<'Leaf, BoundPhase>, asNode: bool, timing: TimedConfig voption) : INode =
        CeRuntime.SuspendNested (fun () ->
            match CeRuntime.ProbeBound d with
            | EffectStatic (_, factory, _) -> factory asNode timing
            | EffectDynamicFn (g, _) ->
                CeRuntime.RequireStaticTimed timing
                let graph = if Platform.isNull (box g) then Graph.Current else g
                CeRuntime.CreateDynamicEffect (graph, (fun () -> (d ()).EvalUnit()), asNode)
            | EffectUnit ->
                CeRuntime.RequireStaticTimed timing
                CeRuntime.CreateDynamicEffect (Graph.Current, (fun () -> (d ()).EvalUnit()), asNode))

    static member EvalCold<'Leaf>(d: unit -> EffectStep<'Leaf, ColdPhase>, asNode: bool) : INode =
        CeRuntime.SuspendNested (fun () -> CeRuntime.CreateDynamicEffect (Graph.Current, (fun () -> (d ()).EvalUnit()), asNode))

    static member UsingStep<'D, 'InLeaf, 'InPhase, 'OutLeaf, 'OutPhase when 'D :> IDisposable>
        (resource: 'D, body: 'D -> EffectStep<'InLeaf, 'InPhase>)
        : EffectStep<'OutLeaf, 'OutPhase> =
        if InternalCeState.IsProbing then
            CeRuntime.DisposeResource resource
            EffectDynamicFn (Unchecked.defaultof<Graph>, fun () -> CeRuntime.ProbeDisposed ())
        else
            EffectDynamicFn (Unchecked.defaultof<Graph>, fun () -> CeRuntime.RunUsing (resource, fun () -> (body resource).EvalUnit()))

    static member RunStepCont<'S, 'K, 'L, 'P when 'S :> IReactive<'K>>(source: 'S, key: 'K, continuation: 'K -> EffectStep<'L, 'P>) : unit =
        CeRuntime.RunEffectEval (source, fun () -> (continuation key).EvalUnit())

/// <summary>Step carrier for <c>BridgeBuilder&lt;'T&gt;</c> supporting static 1-bind/<c>and!</c> and dynamic multi-bind bridges.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type BridgeStep<'Leaf, 'Phase, 'T> =
    | BridgeInline of bridgeVal: 'T
    | BridgeDynamic of bridgeGraph: Graph * bridgeEval: (unit -> 'T)
    | BridgeStatic of
        bridgeStaticGraph: Graph *
        bridgeFactory: (SignalPort<'T> -> bool -> IEqualityComparer<'T> voption -> TimedConfig voption -> INode) *
        bridgeDynEval: (unit -> 'T)

    member inline this.TryGraph =
        match this with
        | BridgeInline _ -> Unchecked.defaultof<Graph>
        | BridgeDynamic (g, _) -> g
        | BridgeStatic (g, _, _) -> g

    member this.EvalValue() =
        match this with
        | BridgeInline v -> v
        | BridgeDynamic (_, f) -> f ()
        | BridgeStatic (_, _, f) -> f ()

/// <summary>Header descriptor configured via <c>node</c>, <c>comparer</c>, and timing operations inside <c>bridge</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type BridgeHeader<'Out, 'Cmp, 'Timing> =
    val Cmp: 'Cmp
    val Timing: 'Timing
    new(cmp: 'Cmp, timing: 'Timing) = { Cmp = cmp; Timing = timing }

/// <summary>Configured <c>bridge</c> step preserving output handle flavor, output comparer, timing config, leaf state, and phase.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ConfiguredBridge<'Out, 'Cmp, 'Timing, 'Leaf, 'Phase, 'T> =
    val Header: BridgeHeader<'Out, 'Cmp, 'Timing>
    val Body: unit -> BridgeStep<'Leaf, 'Phase, 'T>
    new(header: BridgeHeader<'Out, 'Cmp, 'Timing>, body: unit -> BridgeStep<'Leaf, 'Phase, 'T>) = { Header = header; Body = body }

/// <summary>Static runtime helpers for <c>BridgeBuilder&lt;'T&gt;</c>.</summary>
[<AbstractClass; Sealed; EditorBrowsable(EditorBrowsableState.Never)>]
type BridgeRunner =
    static member CreateStatic<'K, 'T>
        (
            source: IReactive<'K>,
            mapping: 'K -> 'T,
            port: SignalPort<'T>,
            asNode: bool,
            outCmp: IEqualityComparer<'T> voption,
            timing: TimedConfig voption
        ) : INode =
        let g = source.Graph

        let outEq =
            match outCmp with
            | ValueSome c -> ComparerSentinel.encode c
            | ValueNone -> g.EncodedComparer<'T>()

        let mutable hasOut = false
        let mutable lastOut = Unchecked.defaultof<'T>
#if RANVIER_TRACE
        let targetId = (port.Signal :> INode).Id

        let crossUid =
            if obj.ReferenceEquals (g, port.Graph) then
                0
            else
                port.Graph.TraceGraphUid

        let mutable bridgeId = 0
#endif

        let act (k: 'K) : unit =
            let out = CeRuntime.RunUntrackedPureArg (false, g, mapping, k)

            if
                not hasOut
                || not (ComparerSentinel.equals outEq lastOut out)
            then
                hasOut <- true
                lastOut <- out
#if RANVIER_TRACE
                Tracer.BridgePosted (g, bridgeId, targetId, crossUid, box out)
#endif
                port.Post out
#if RANVIER_TRACE
            else
                Tracer.BridgeSuppressed (g, bridgeId, targetId, crossUid, box out)
#endif

#if RANVIER_TRACE
        // Reserve node id via Tracer.BridgeLink right before first flush runs `act`, or record link after creation.
        let effNode =
            match timing with
            | ValueSome cfg -> CeRuntime.CreateTimedEffectOn (source, act, true, cfg)
            | ValueNone -> CeRuntime.CreateEffectOn (source, act, true)

        bridgeId <- effNode.Id
        Tracer.BridgeLink (g, bridgeId, targetId, crossUid)

        if asNode then effNode else Unchecked.defaultof<INode>
#else
        match timing with
        | ValueSome cfg -> CeRuntime.CreateTimedEffectOn (source, act, asNode, cfg)
        | ValueNone -> CeRuntime.CreateEffectOn (source, act, asNode)
#endif

    static member CreateDynamic<'T>
        (graph: Graph, eval: unit -> 'T, port: SignalPort<'T>, asNode: bool, outCmp: IEqualityComparer<'T> voption)
        : INode =
#if RANVIER_TRACE
        let targetId = (port.Signal :> INode).Id

        let crossUid =
            if obj.ReferenceEquals (graph, port.Graph) then
                0
            else
                port.Graph.TraceGraphUid

        let outEq =
            match outCmp with
            | ValueSome c -> ComparerSentinel.encode c
            | ValueNone -> graph.EncodedComparer<'T>()

        let mutable hasOut = false
        let mutable lastOut = Unchecked.defaultof<'T>
        let mutable bridgeId = 0
#endif

        let runCompute () : 'T =
            let savedDepth = InternalCeState.EnterEval ()
            let savedReactive = InternalCeState.SwapReactiveBind false
            let savedOwning = InternalCeState.SwapOwning false
            let savedObs = InternalCeState.SwapEffectObserver (graph, box graph.CurrentObserver)
            let savedPending = InternalCeState.SwapPhase1Pending null
            let savedPrev = InternalCeState.SuspendPrevious ()
            let savedProbing = InternalCeState.SwapProbing false

            let out =
                try
                    eval ()
                finally
                    InternalCeState.SwapProbing savedProbing |> ignore
                    InternalCeState.RestorePrevious savedPrev

                    InternalCeState.SwapPhase1Pending savedPending
                    |> ignore

                    InternalCeState.RestoreEffectObserver savedObs
                    InternalCeState.SwapOwning savedOwning |> ignore

                    InternalCeState.SwapReactiveBind savedReactive
                    |> ignore

                    InternalCeState.ExitEval savedDepth

#if RANVIER_TRACE
            if
                hasOut
                && ComparerSentinel.equals outEq lastOut out
            then
                Tracer.BridgeSuppressed (graph, bridgeId, targetId, crossUid, box out)
            else
                hasOut <- true
                lastOut <- out
#endif
            out

        let act (out: 'T) : unit =
#if RANVIER_TRACE
            Tracer.BridgePosted (graph, bridgeId, targetId, crossUid, box out)
#endif
            port.Post out

        let node =
            graph.Entered (
                "Creating a node",
                fun () ->
                    match outCmp with
                    | ValueSome c -> EffectOn<'T>.CreateWithComparer(graph, runCompute, act, c) :> INode
                    | ValueNone -> EffectOn<'T>.Create(graph, runCompute, act) :> INode
            )

#if RANVIER_TRACE
        bridgeId <- node.Id
        Tracer.BridgeLink (graph, bridgeId, targetId, crossUid)
#endif

        if asNode then node else Unchecked.defaultof<INode>

    static member EvalBound<'Leaf, 'T>
        (
            port: SignalPort<'T>,
            d: unit -> BridgeStep<'Leaf, BoundPhase, 'T>,
            asNode: bool,
            outCmp: IEqualityComparer<'T> voption,
            timing: TimedConfig voption
        ) : INode =
        CeRuntime.SuspendNested (fun () ->
            match CeRuntime.ProbeBound d with
            | BridgeStatic (_, factory, _) -> factory port asNode outCmp timing
            | BridgeDynamic (g, _) ->
                CeRuntime.RequireStaticTimed timing
                let graph = if Platform.isNull (box g) then Graph.Current else g
                BridgeRunner.CreateDynamic (graph, (fun () -> (d ()).EvalValue()), port, asNode, outCmp)
            | BridgeInline _ ->
                CeRuntime.RequireStaticTimed timing
                BridgeRunner.CreateDynamic (Graph.Current, (fun () -> (d ()).EvalValue()), port, asNode, outCmp))

    static member EvalCold<'Leaf, 'T>
        (port: SignalPort<'T>, d: unit -> BridgeStep<'Leaf, ColdPhase, 'T>, asNode: bool, outCmp: IEqualityComparer<'T> voption)
        : INode =
        CeRuntime.SuspendNested (fun () -> BridgeRunner.CreateDynamic (Graph.Current, (fun () -> (d ()).EvalValue()), port, asNode, outCmp))

    static member UsingStep<'D, 'InLeaf, 'InPhase, 'OutLeaf, 'OutPhase, 'T when 'D :> IDisposable>
        (resource: 'D, body: 'D -> BridgeStep<'InLeaf, 'InPhase, 'T>)
        : BridgeStep<'OutLeaf, 'OutPhase, 'T> =
        if InternalCeState.IsProbing then
            CeRuntime.DisposeResource resource
            BridgeDynamic (Unchecked.defaultof<Graph>, fun () -> CeRuntime.ProbeDisposed ())
        else
            BridgeDynamic (Unchecked.defaultof<Graph>, fun () -> CeRuntime.RunUsing (resource, fun () -> (body resource).EvalValue()))

    static member BindReturnReactive<'S, 'K, 'Key, 'T when 'S :> IReactive<'K>>(source: 'S, f: 'K -> 'T) : BridgeStep<NotLeaf<'Key>, BoundPhase, 'T> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            BridgeInline (CeRuntime.RunUntrackedPureArg (false, source.Graph, f, key))
        else
            let g = source.Graph

            let evalDyn () =
                let key = CeRuntime.ReadCeTracked<'S, 'K> source
                CeRuntime.RunUntrackedPureArg (false, g, f, key)

            BridgeStatic (
                g,
                (fun port asNode outCmp timing -> BridgeRunner.CreateStatic (source :> IReactive<'K>, f, port, asNode, outCmp, timing)),
                evalDyn
            )

    static member BindReactiveStatic<'S, 'K, 'Key, 'T when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> BridgeStep<IsLeaf, ColdPhase, 'T>)
        : BridgeStep<NotLeaf<'Key>, BoundPhase, 'T> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            let saved = InternalCeState.SwapReactiveBind true

            try
                BridgeInline (CeRuntime.RunUntrackedEval (false, false, source.Graph, fun () -> (continuation key).EvalValue()))
            finally
                InternalCeState.SwapReactiveBind saved |> ignore
        else
            let g = source.Graph

            let evalDyn () =
                let key = CeRuntime.ReadCeTracked<'S, 'K> source
                let saved = InternalCeState.SwapReactiveBind true

                try
                    CeRuntime.RunUntrackedEval (false, false, g, fun () -> (continuation key).EvalValue())
                finally
                    InternalCeState.SwapReactiveBind saved |> ignore

            let evalStatic (k: 'K) : 'T =
                CeRuntime.SuspendNested (fun () -> (continuation k).EvalValue())

            BridgeStatic (
                g,
                (fun port asNode outCmp timing ->
                    let outEq =
                        match outCmp with
                        | ValueSome c -> ComparerSentinel.encode c
                        | ValueNone -> g.EncodedComparer<'T>()

                    let mutable hasOut = false
                    let mutable lastOut = Unchecked.defaultof<'T>

                    let act (k: 'K) : unit =
                        let out = CeRuntime.RunUntrackedEval (false, false, g, fun () -> evalStatic k)

                        if
                            not hasOut
                            || not (ComparerSentinel.equals outEq lastOut out)
                        then
                            hasOut <- true
                            lastOut <- out
                            port.Post out

                    let boxed = source :> IReactive<'K>

                    match timing with
                    | ValueSome cfg -> CeRuntime.CreateTimedEffectOn (boxed, act, asNode, cfg)
                    | ValueNone -> CeRuntime.CreateEffectOn (boxed, act, asNode)),
                evalDyn
            )

    static member BindReactiveDynamic<'S, 'K, 'AnyLeaf, 'Phase, 'T when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> BridgeStep<'AnyLeaf, 'Phase, 'T>)
        : BridgeStep<NotLeaf<DynamicKey>, BoundPhase, 'T> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            let saved = InternalCeState.SwapReactiveBind true

            try
                BridgeInline (CeRuntime.RunUntrackedEval (false, false, source.Graph, fun () -> (continuation key).EvalValue()))
            finally
                InternalCeState.SwapReactiveBind saved |> ignore
        else
            let run () =
                let key = CeRuntime.ReadCeTracked<'S, 'K> source
                let saved = InternalCeState.SwapReactiveBind true

                try
                    CeRuntime.RunUntrackedEval (false, false, source.Graph, fun () -> (continuation key).EvalValue())
                finally
                    InternalCeState.SwapReactiveBind saved |> ignore

            BridgeDynamic (source.Graph, run)

/// <summary>Step carrier shared by <c>EditableBuilder</c> and <c>DraftBuilder</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type EditableStep<'Phase, 'Prev, 'U> =
    | EditInline of editVal: 'U
    | EditDynamic of editGraph: Graph * editEval: (unit -> 'U)

    member inline this.TryGraph =
        match this with
        | EditInline _ -> Unchecked.defaultof<Graph>
        | EditDynamic (g, _) -> g

    member this.EvalValue() =
        match this with
        | EditInline v -> v
        | EditDynamic (_, f) -> f ()

/// <summary>Static runtime helpers for <c>EditableBuilder</c> and <c>DraftBuilder</c>.</summary>
[<AbstractClass; Sealed; EditorBrowsable(EditorBrowsableState.Never)>]
type EditableRunner =
    static member EvalBound<'Prev, 'U>(d: unit -> EditableStep<BoundPhase, 'Prev, 'U>, draft: bool) : Editable<'U> =
        CeRuntime.SuspendNested (fun () ->
            match CeRuntime.ProbeBound d with
            | EditDynamic (g, _) ->
                let graph = if Platform.isNull (box g) then Graph.Current else g
                CeRuntime.CreateEditable (graph, (fun () -> (d ()).EvalValue()), draft)
            | EditInline _ -> CeRuntime.CreateEditable (Graph.Current, (fun () -> (d ()).EvalValue()), draft))

    static member EvalCold<'Prev, 'U>(d: unit -> EditableStep<ColdPhase, 'Prev, 'U>, draft: bool) : Editable<'U> =
        CeRuntime.CreateEditable (Graph.Current, (fun () -> (d ()).EvalValue()), draft)

    static member BindReturnReactive<'S, 'K, 'Prev, 'U when 'S :> IReactive<'K>>(source: 'S, f: 'K -> 'U) : EditableStep<BoundPhase, 'Prev, 'U> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            EditInline (CeRuntime.RunUntrackedPureArg (false, source.Graph, f, key))
        else
            let run () =
                let key = CeRuntime.ReadCeTracked<'S, 'K> source
                CeRuntime.RunUntrackedPureArg (false, source.Graph, f, key)

            EditDynamic (source.Graph, run)

    static member BindReturnPrevVal<'T, 'Phase, 'U>(prev: 'T, f: 'T -> 'U) : EditableStep<'Phase, WithPrev, 'U> =
        if InternalCeState.HasReactiveBind then
            EditInline (CeRuntime.RunUntrackedPureArg (false, Graph.Current, f, prev))
        else
            EditInline (f prev)

    static member BindReactive<'S, 'K, 'Phase, 'Prev, 'U when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> EditableStep<'Phase, 'Prev, 'U>)
        : EditableStep<BoundPhase, 'Prev, 'U> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            let saved = InternalCeState.SwapReactiveBind true

            try
                EditInline (CeRuntime.RunUntrackedEval (false, false, source.Graph, fun () -> (continuation key).EvalValue()))
            finally
                InternalCeState.SwapReactiveBind saved |> ignore
        else
            let run () =
                let key = CeRuntime.ReadCeTracked<'S, 'K> source
                let saved = InternalCeState.SwapReactiveBind true

                try
                    CeRuntime.RunUntrackedEval (false, false, source.Graph, fun () -> (continuation key).EvalValue())
                finally
                    InternalCeState.SwapReactiveBind saved |> ignore

            EditDynamic (source.Graph, run)

    static member BindPrevVal<'T, 'Phase, 'InnerPrev, 'U>
        (probeValue: 'T, readPrev: unit -> 'T, continuation: 'T -> EditableStep<'Phase, 'InnerPrev, 'U>)
        : EditableStep<'Phase, WithPrev, 'U> =
        if InternalCeState.IsEvaluating then
            EditInline ((continuation (readPrev ())).EvalValue())
        else
            let ambient = CeRuntime.TryGetAmbientGraph ()

            let g =
                if not (Platform.isNull (box ambient)) then
                    ambient
                else
                    (continuation probeValue).TryGraph

            EditDynamic (g, fun () -> (continuation (readPrev ())).EvalValue())

    static member CombineSteps<'P1, 'P2, 'POut, 'Prev, 'U>
        (first: EditableStep<'P1, 'Prev, unit>, second: unit -> EditableStep<'P2, 'Prev, 'U>)
        : EditableStep<'POut, 'Prev, 'U> =
        EditDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                first.EvalValue ()
                (second ()).EvalValue()
        )

    static member WhileStep<'P, 'POut, 'Prev>(guard: unit -> bool, body: unit -> EditableStep<'P, 'Prev, unit>) : EditableStep<'POut, 'Prev, unit> =
        EditDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                while guard () do
                    (body ()).EvalValue()
        )

    static member TryWithStep<'P1, 'P2, 'POut, 'Prev, 'U>
        (body: unit -> EditableStep<'P1, 'Prev, 'U>, handler: exn -> EditableStep<'P2, 'Prev, 'U>)
        : EditableStep<'POut, 'Prev, 'U> =
        EditDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                try
                    (body ()).EvalValue()
                with ex ->
                    CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalValue())
        )

    static member TryFinallyStep<'P, 'POut, 'Prev, 'U>
        (body: unit -> EditableStep<'P, 'Prev, 'U>, compensation: unit -> unit)
        : EditableStep<'POut, 'Prev, 'U> =
        EditDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                try
                    (body ()).EvalValue()
                finally
                    compensation ()
        )

    static member UsingStep<'D, 'P, 'POut, 'Prev, 'U when 'D :> IDisposable>
        (resource: 'D, body: 'D -> EditableStep<'P, 'Prev, 'U>)
        : EditableStep<'POut, 'Prev, 'U> =
        if InternalCeState.IsProbing then
            CeRuntime.DisposeResource resource
            EditDynamic (Unchecked.defaultof<Graph>, fun () -> CeRuntime.ProbeDisposed ())
        else
            EditDynamic (Unchecked.defaultof<Graph>, fun () -> CeRuntime.RunUsing (resource, fun () -> (body resource).EvalValue()))

    static member ForSeqStep<'T, 'P, 'POut, 'Prev>(sequence: seq<'T>, body: 'T -> EditableStep<'P, 'Prev, unit>) : EditableStep<'POut, 'Prev, unit> =
        EditDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                for item in sequence do
                    (body item).EvalValue()
        )

/// <summary>Step carrier for <c>BoundaryBuilder</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type BoundaryStep<'Phase, 'U> =
    | BoundaryInline of bndVal: 'U
    | BoundaryDynamic of bndGraph: Graph * bndEval: (unit -> 'U)

    member this.EvalValue() =
        match this with
        | BoundaryInline v -> v
        | BoundaryDynamic (_, f) -> f ()

/// <summary>Header descriptor configured via <c>pending</c>, <c>failed</c>, and <c>comparer</c> inside <c>boundary</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type BoundaryHeader<'Pend, 'Fail, 'Cmp> =
    val Pend: 'Pend
    val Fail: 'Fail
    val Cmp: 'Cmp
    new(pend: 'Pend, fail: 'Fail, cmp: 'Cmp) = { Pend = pend; Fail = fail; Cmp = cmp }

/// <summary>Configured <c>boundary</c> step preserving header handlers and phase.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ConfiguredBoundary<'Pend, 'Fail, 'Cmp, 'Phase, 'U> =
    val Header: BoundaryHeader<'Pend, 'Fail, 'Cmp>
    val Body: unit -> BoundaryStep<'Phase, 'U>
    new(header: BoundaryHeader<'Pend, 'Fail, 'Cmp>, body: unit -> BoundaryStep<'Phase, 'U>) = { Header = header; Body = body }

/// <summary>Static runtime helpers for <c>BoundaryBuilder</c>.</summary>
[<AbstractClass; Sealed; EditorBrowsable(EditorBrowsableState.Never)>]
type BoundaryRunner =
    static member EvalBound<'U>
        (
            d: unit -> BoundaryStep<BoundPhase, 'U>,
            onPending: ('U voption -> 'U) voption,
            onError: (exn -> 'U voption -> 'U) voption,
            comparer: IEqualityComparer<'U> voption
        ) : Boundary<'U> =
        CeRuntime.SuspendNested (fun () ->
            match CeRuntime.ProbeBound d with
            | BoundaryDynamic (g, _) -> CeRuntime.CreateBoundary (g, (fun () -> (d ()).EvalValue()), onPending, onError, comparer)
            | BoundaryInline _ -> CeRuntime.CreateBoundary (Unchecked.defaultof<Graph>, (fun () -> (d ()).EvalValue()), onPending, onError, comparer))

    static member EvalCold<'U>
        (
            d: unit -> BoundaryStep<ColdPhase, 'U>,
            onPending: ('U voption -> 'U) voption,
            onError: (exn -> 'U voption -> 'U) voption,
            comparer: IEqualityComparer<'U> voption
        ) : Boundary<'U> =
        CeRuntime.CreateBoundary (Unchecked.defaultof<Graph>, (fun () -> (d ()).EvalValue()), onPending, onError, comparer)

    static member UsingStep<'D, 'P, 'POut, 'U when 'D :> IDisposable>(resource: 'D, body: 'D -> BoundaryStep<'P, 'U>) : BoundaryStep<'POut, 'U> =
        if InternalCeState.IsProbing then
            CeRuntime.DisposeResource resource
            BoundaryDynamic (Unchecked.defaultof<Graph>, fun () -> CeRuntime.ProbeDisposed ())
        else
            BoundaryDynamic (Unchecked.defaultof<Graph>, fun () -> CeRuntime.RunUsing (resource, fun () -> (body resource).EvalValue()))

    static member BindReturnReactive<'S, 'K, 'U when 'S :> IReactive<'K>>(source: 'S, f: 'K -> 'U) : BoundaryStep<BoundPhase, 'U> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            BoundaryInline (CeRuntime.RunUntrackedBoundaryArg (source.Graph, f, key))
        else
            let run () =
                let key = CeRuntime.ReadCeTracked<'S, 'K> source
                CeRuntime.RunUntrackedBoundaryArg (source.Graph, f, key)

            BoundaryDynamic (source.Graph, run)

    static member BindReactive<'S, 'K, 'Phase, 'U when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> BoundaryStep<'Phase, 'U>)
        : BoundaryStep<BoundPhase, 'U> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            BoundaryInline (CeRuntime.RunUntrackedEval (false, true, source.Graph, fun () -> (continuation key).EvalValue()))
        else
            let run () =
                let key = CeRuntime.ReadCeTracked<'S, 'K> source
                CeRuntime.RunUntrackedEval (false, true, source.Graph, fun () -> (continuation key).EvalValue())

            BoundaryDynamic (source.Graph, run)

/// <summary>Step carrier for <c>RowBuilder</c> returning <c>unit -&gt; 'V</c> without extra nodes.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type RowStep<'Phase, 'V> =
    | RowReadyVal of rowVal: 'V
    | RowThunk of rowEval: (unit -> 'V)

    member this.EvalValue() =
        match this with
        | RowReadyVal v -> v
        | RowThunk f -> f ()

    static member RunCont<'K>(explicitGraph: Graph, key: 'K, cont: 'K -> RowStep<'Phase, 'V>) : 'V =
        let ambient = CeRuntime.TryGetAmbientGraph ()

        if not (Platform.isNull (box ambient)) then
            CeRuntime.RunUntrackedEval (true, false, ambient, fun () -> (cont key).EvalValue())
        elif not (Platform.isNull (box explicitGraph)) then
            use _ = explicitGraph.Activate ()
            CeRuntime.RunUntrackedEval (true, false, explicitGraph, fun () -> (cont key).EvalValue())
        else
            (cont key).EvalValue()

/// <summary>Static builder support for <c>MemoTableBuilder</c> per-key slot execution and table construction.</summary>
[<AbstractClass; Sealed; EditorBrowsable(EditorBrowsableState.Never)>]
type TableRunner =
    static member private ActiveGraph(explicitGraph: Graph) : Graph =
        let effGraph = InternalCeState.CurrentEffectGraph

        if not (Platform.isNull (box effGraph)) then
            effGraph
        elif not (Platform.isNull (box explicitGraph)) then
            explicitGraph
        else
            CeRuntime.TryGetAmbientGraph ()

    static member RunClosed<'A, 'V>(explicitGraph: Graph, arg: 'A, f: 'A -> 'V) : 'V =
        let g = TableRunner.ActiveGraph explicitGraph

        if not (Platform.isNull (box g)) then
            CeRuntime.RunUntrackedEval (true, false, g, fun () -> f arg)
        else
            f arg

    static member RunClosedStep<'A, 'P, 'K, 'V>(explicitGraph: Graph, arg: 'A, cont: 'A -> TableStep<'P, 'K, 'V>) : 'V =
        let g = TableRunner.ActiveGraph explicitGraph

        if not (Platform.isNull (box g)) then
            CeRuntime.RunUntrackedEval (true, false, g, fun () -> (cont arg).EvalValue())
        else
            (cont arg).EvalValue()

    static member private ReadTableInputOn<'I, 'K, 'A when 'I :> ITableInput<'K, 'A>>(g: Graph, input: 'I) : 'A =
        let savedObs = InternalCeState.CurrentEffectObserver
        let activeObs = g.CurrentObserver

        try
            if not (Platform.isNull (box activeObs)) then
                input.ReadTable ()
            elif
                not (Platform.isNull savedObs)
                && obj.ReferenceEquals (g, InternalCeState.CurrentEffectGraph)
            then
                let saved = g.EnterResumeTracked (unbox<IComputation> savedObs)

                try
                    input.ReadTable ()
                finally
                    g.ExitResumeTracked saved
            else
                g.Entered ("A reactive read", fun () -> input.ReadTable ())
        with NotReadyException _ as ex ->
            InternalCeState.SetPhase1Pending ex
            reraise ()

    static member ReadInputTracked<'I, 'K, 'A when 'I :> ITableInput<'K, 'A>>(explicitGraph: Graph, input: 'I) : 'A =
        let g = TableRunner.ActiveGraph explicitGraph

        if not (Platform.isNull (box g)) then
            TableRunner.ReadTableInputOn<'I, 'K, 'A>(g, input)
        else
            input.ReadTable ()

    static member UsingStep<'D, 'P, 'OutPhase, 'K, 'V when 'D :> IDisposable>
        (resource: 'D, body: 'D -> TableStep<'P, 'K, 'V>)
        : TableStep<'OutPhase, 'K, 'V> =
        if InternalCeState.IsProbing then
            CeRuntime.DisposeResource resource
            TableThunk (Unchecked.defaultof<Graph>, fun () -> CeRuntime.ProbeDisposed ())
        else
            TableThunk (Unchecked.defaultof<Graph>, fun () -> CeRuntime.RunUsing (resource, fun () -> (body resource).EvalValue()))

    static member BindReturnKey<'K, 'V>(f: 'K -> 'V) : TableStep<BoundPhase, 'K, 'V> =
        if InternalCeState.IsEvaluating then
            let k = InternalCeState.ReadTableKey<'K>()
            TableReadyVal (TableRunner.RunClosed (Unchecked.defaultof<Graph>, k, f))
        else
            let run () =
                let k = InternalCeState.ReadTableKey<'K>()
                TableRunner.RunClosed (Unchecked.defaultof<Graph>, k, f)

            TableThunk (Unchecked.defaultof<Graph>, run)

    static member BindKey<'P, 'K, 'V>(continuation: 'K -> TableStep<'P, 'K, 'V>) : TableStep<BoundPhase, 'K, 'V> =
        if InternalCeState.IsEvaluating then
            let k = InternalCeState.ReadTableKey<'K>()
            TableReadyVal ((continuation k).EvalValue())
        else
            let run () =
                let k = InternalCeState.ReadTableKey<'K>()
                (continuation k).EvalValue()

            TableThunk (Unchecked.defaultof<Graph>, run)

    static member BindReturnReactive<'S, 'A, 'K, 'V when 'S :> IReactive<'A>>(source: 'S, f: 'A -> 'V) : TableStep<BoundPhase, 'K, 'V> =
        let g = CeRuntime.RowSourceGraph<'S, 'A> source

        if InternalCeState.IsEvaluating then
            let a = CeRuntime.ReadCeTracked<'S, 'A> source
            TableReadyVal (TableRunner.RunClosed (g, a, f))
        else
            let run () =
                let a = CeRuntime.ReadCeTracked<'S, 'A> source
                TableRunner.RunClosed (g, a, f)

            TableThunk (g, run)

    static member BindReactive<'S, 'A, 'P, 'K, 'V when 'S :> IReactive<'A>>
        (source: 'S, continuation: 'A -> TableStep<'P, 'K, 'V>)
        : TableStep<BoundPhase, 'K, 'V> =
        let g = CeRuntime.RowSourceGraph<'S, 'A> source

        if InternalCeState.IsEvaluating then
            let a = CeRuntime.ReadCeTracked<'S, 'A> source
            TableReadyVal (TableRunner.RunClosedStep (g, a, continuation))
        else
            let run () =
                let a = CeRuntime.ReadCeTracked<'S, 'A> source
                TableRunner.RunClosedStep (g, a, continuation)

            TableThunk (g, run)

    static member BindReturnInput<'I, 'A, 'K, 'V when 'I :> ITableInput<'K, 'A>>(input: 'I, f: 'A -> 'V) : TableStep<BoundPhase, 'K, 'V> =
        let g = input.Graph

        if InternalCeState.IsEvaluating then
            let a = TableRunner.ReadInputTracked<'I, 'K, 'A>(g, input)
            TableReadyVal (TableRunner.RunClosed (g, a, f))
        else
            let run () =
                let a = TableRunner.ReadInputTracked<'I, 'K, 'A>(g, input)
                TableRunner.RunClosed (g, a, f)

            TableThunk (g, run)

    static member BindInput<'I, 'A, 'P, 'K, 'V when 'I :> ITableInput<'K, 'A>>
        (input: 'I, continuation: 'A -> TableStep<'P, 'K, 'V>)
        : TableStep<BoundPhase, 'K, 'V> =
        let g = input.Graph

        if InternalCeState.IsEvaluating then
            let a = TableRunner.ReadInputTracked<'I, 'K, 'A>(g, input)
            TableReadyVal (TableRunner.RunClosedStep (g, a, continuation))
        else
            let run () =
                let a = TableRunner.ReadInputTracked<'I, 'K, 'A>(g, input)
                TableRunner.RunClosedStep (g, a, continuation)

            TableThunk (g, run)

    static member private ResolveGraph<'Phase, 'K, 'V>(explicitGraph: Graph, body: unit -> TableStep<'Phase, 'K, 'V>) : Graph =
        let probed = CeRuntime.SuspendNested (fun () -> CeRuntime.ProbeBound body)

        let bodyGraph = probed.TryGraph

        if not (Platform.isNull (box explicitGraph)) then
            if not (Platform.isNull (box bodyGraph)) then
                CeRuntime.RequireSameGraph (explicitGraph, bodyGraph)

            explicitGraph
        elif not (Platform.isNull (box bodyGraph)) then
            bodyGraph
        else
            Graph.Current

    static member private EvalSlot<'Phase, 'K, 'V>(graph: Graph, body: unit -> TableStep<'Phase, 'K, 'V>, key: 'K) : 'V =
        let savedDepth = InternalCeState.EnterEval ()
        let savedKey = InternalCeState.SwapTableKey key
        let savedObs = InternalCeState.SwapEffectObserver (graph, box graph.CurrentObserver)
        let savedPending = InternalCeState.SwapPhase1Pending null
        let savedProbing = InternalCeState.SwapProbing false

        try
            (body ()).EvalValue()
        finally
            InternalCeState.SwapProbing savedProbing |> ignore

            InternalCeState.SwapPhase1Pending savedPending
            |> ignore

            InternalCeState.RestoreEffectObserver savedObs
            InternalCeState.RestoreTableKey savedKey
            InternalCeState.ExitEval savedDepth

    static member CreateValue<'Cutoff, 'KC, 'DM, 'CY, 'GR, 'Ph, 'K, 'V when 'K: equality>
        (cfg: ConfiguredMemoTable<HasTableBudget, 'Cutoff, 'KC, 'DM, 'CY, 'GR, 'Ph, 'K, 'V>)
        : MemoTable<'K, 'V> =
        let hdr = cfg.Header
        let body = cfg.Body
        let g = TableRunner.ResolveGraph (hdr.ExplicitGraph, body)

        let valEq =
            match hdr.ValueComparer with
            | ValueSome cmp -> ComparerSentinel.encode cmp
            | ValueNone -> g.EncodedComparer<'V>()

        let compute (key: 'K) : 'V =
            TableRunner.EvalSlot (g, body, key)

        g.Entered (
            "Creating a node",
            fun () ->
                let tbl =
                    new ValueMemoTable<'K, 'V> (g, compute, valEq, hdr.Weigh, hdr.MaxWeight, hdr.MaxDormantNodes, hdr.KeyComparer, hdr.OnCycle)

                tbl.AttachToEnclosingOwner ()
                tbl :> MemoTable<'K, 'V>
        )

    static member CreateStamp<'Stamp, 'SC, 'KC, 'DM, 'CY, 'GR, 'Ph, 'K, 'V when 'K: equality>
        (cfg: ConfiguredMemoTable<HasTableBudget, TableStampSpec<'V, 'Stamp, 'SC>, 'KC, 'DM, 'CY, 'GR, 'Ph, 'K, 'V>)
        : MemoTable<'K, 'V> =
        let hdr = cfg.Header
        let body = cfg.Body
        let spec = hdr.Cutoff
        let g = TableRunner.ResolveGraph (hdr.ExplicitGraph, body)

        let stEq =
            match spec.StampComparer with
            | ValueSome cmp -> ComparerSentinel.encode cmp
            | ValueNone -> g.EncodedComparer<'Stamp>()

        let compute (key: 'K) : 'V =
            TableRunner.EvalSlot (g, body, key)

        g.Entered (
            "Creating a node",
            fun () ->
                let tbl =
                    new StampMemoTable<'K, 'V, 'Stamp> (
                        g,
                        compute,
                        spec.StampOf,
                        stEq,
                        hdr.Weigh,
                        hdr.MaxWeight,
                        hdr.MaxDormantNodes,
                        hdr.KeyComparer,
                        hdr.OnCycle
                    )

                tbl.AttachToEnclosingOwner ()
                tbl :> MemoTable<'K, 'V>
        )

/// <summary>Result of evaluating one step in <c>AsyncMemoBuilder</c> before forcing a <c>Task</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type AsyncEval<'U> =
    | AsyncEvalSync of syncVal: 'U
    | AsyncEvalTask of asyncTask: Task<'U>

/// <summary>
/// Static factory bridge allowing <c>AsyncStatic</c> to wrap context tokens while preserving <c>CreateOn</c> and
/// <c>keyComparer</c>.
/// </summary>
[<EditorBrowsable(EditorBrowsableState.Never)>]
type IAsyncStaticFactory<'U> =
    abstract Graph: Graph
    abstract Create: owning: bool * policy: FlightPolicy voption * cmp: IEqualityComparer<'U> voption * timing: TimedConfig voption -> AsyncMemo<'U>
    abstract WithContext: extract: (Previous<'U> -> CancellationToken -> IAsyncStaticFactory<'U>) -> IAsyncStaticFactory<'U>

/// <summary>Static factory implementation dispatching single or merged reactive <c>asyncMemo</c> blocks to <c>AsyncMemo.CreateOn</c>.</summary>
[<Sealed; EditorBrowsable(EditorBrowsableState.Never)>]
type AsyncOnFactory<'K, 'U>(source: IReactive<'K>, buildWithKey: 'K -> Previous<'U> -> CancellationToken -> Task<'U>) =
    member _.InvokeKey(k: 'K, prev: Previous<'U>, ct: CancellationToken) : Task<'U> =
        buildWithKey k prev ct

    interface IAsyncStaticFactory<'U> with
        member _.Graph = source.Graph

        member _.Create(owning, policy, cmp, timing) =
            match timing with
            | ValueSome cfg -> CeRuntime.CreateTimedAsync (source, buildWithKey, owning, policy, cmp, cfg)
            | ValueNone -> CeRuntime.CreateAsyncFromReactive (source, buildWithKey, owning, policy, cmp)

        member _.WithContext(extract) =
            AsyncOnFactory<'K, 'U>(
                source,
                fun k prev ct ->
                    let nextFactory =
                        CeRuntime.SuspendNested (fun () -> CeRuntime.ProbeBound (fun () -> extract prev ct))

                    (unbox<AsyncOnFactory<'K, 'U>>(box nextFactory)).InvokeKey(k, prev, ct)
            )
            :> IAsyncStaticFactory<'U>

/// <summary>Two-phase step carrier for <c>AsyncMemoBuilder</c> enforcing compile-time await ordering.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type AsyncStep<'Leaf, 'Phase, 'U> =
    | AsyncInline of inlineVal: 'U
    | AsyncDynamic of dynGraph: Graph * dynEval: (Previous<'U> -> CancellationToken -> AsyncEval<'U>)
    | AsyncStatic of staticFactory: IAsyncStaticFactory<'U> * staticEval: (Previous<'U> -> CancellationToken -> AsyncEval<'U>)

    member inline this.TryGraph =
        match this with
        | AsyncInline _ -> Unchecked.defaultof<Graph>
        | AsyncDynamic (g, _) -> g
        | AsyncStatic (f, _) -> f.Graph

    member this.EvalAsync(prev: Previous<'U>, ct: CancellationToken) : AsyncEval<'U> =
        match this with
        | AsyncInline v -> AsyncEvalSync v
        | AsyncDynamic (_, f) -> f prev ct
        | AsyncStatic (_, f) -> f prev ct

/// <summary>Header descriptor configured via <c>owning</c>, <c>policy</c>, and timing operations inside <c>asyncMemo</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type AsyncHeader<'Mode, 'Pol, 'Timing> =
    val Pol: 'Pol
    val Timing: 'Timing
    new(pol: 'Pol, timing: 'Timing) = { Pol = pol; Timing = timing }

/// <summary>Configured <c>asyncMemo</c> step preserving header mode, flight policy, timing config, leaf state, and phase.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ConfiguredAsync<'Mode, 'Pol, 'Timing, 'Leaf, 'Phase, 'U> =
    val Header: AsyncHeader<'Mode, 'Pol, 'Timing>
    val Body: unit -> AsyncStep<'Leaf, 'Phase, 'U>
    new(header: AsyncHeader<'Mode, 'Pol, 'Timing>, body: unit -> AsyncStep<'Leaf, 'Phase, 'U>) = { Header = header; Body = body }

/// <summary>Static builder support for <c>AsyncMemoBuilder</c> two-phase execution.</summary>
[<AbstractClass; Sealed; EditorBrowsable(EditorBrowsableState.Never)>]
type AsyncRunner =
    static member private DummyPrevious<'U>() : Previous<'U> =
        Previous<'U>(Unchecked.defaultof<IPreviousSource<'U>>, 0)

#if FABLE_COMPILER
    // InlineTask in Fable test delivery implements `.then(onResolved, onRejected)` without `.finally(...)`,
    // so run compensation after `Platform.outcomeOf` instead of lowering through `TaskBuilder.TryFinally`.
    static member private RunAfterTask<'U>(t: Task<'U>, compensation: unit -> unit) : Task<'U> =
        task {
            let! outcome = Platform.outcomeOf t
            compensation ()

            match outcome with
            | Platform.FlightOutcome.Completed v -> return v
            | Platform.FlightOutcome.Faulted ex
            | Platform.FlightOutcome.Canceled ex -> return raise ex
        }
#endif

    static member EvalTask<'U>(run: unit -> AsyncEval<'U>) : Task<'U> =
        match run () with
        | AsyncEvalSync v -> Task.FromResult v
        | AsyncEvalTask t -> t

    static member CreateDynamicAsync<'U>
        (
            graph: Graph,
            eval: Previous<'U> -> CancellationToken -> AsyncEval<'U>,
            owning: bool,
            policy: FlightPolicy voption,
            cmp: IEqualityComparer<'U> voption
        ) : AsyncMemo<'U> =
        let mode = if owning then ScopeMode.Owning else ScopeMode.PureAsync

        let compute (prev: Previous<'U>) (ct: CancellationToken) : Task<'U> =
            let savedDepth = InternalCeState.EnterEval ()
            let savedReactive = InternalCeState.SwapReactiveBind false
            let savedOwning = InternalCeState.SwapOwning owning
            let savedObs = InternalCeState.SwapEffectObserver (graph, box graph.CurrentObserver)
            let savedPending = InternalCeState.SwapPhase1Pending null
            let savedPrev = InternalCeState.SuspendPrevious ()
            let savedProbing = InternalCeState.SwapProbing false

            try
                match CeRuntime.RunAsyncUntrackedContinuation (owning, graph, (), fun () -> eval prev ct) with
                | AsyncEvalSync v -> Task.FromResult v
                | AsyncEvalTask t -> CeRuntime.WrapAsyncPending t
            finally
                InternalCeState.SwapProbing savedProbing |> ignore
                InternalCeState.RestorePrevious savedPrev

                InternalCeState.SwapPhase1Pending savedPending
                |> ignore

                InternalCeState.RestoreEffectObserver savedObs
                InternalCeState.SwapOwning savedOwning |> ignore

                InternalCeState.SwapReactiveBind savedReactive
                |> ignore

                InternalCeState.ExitEval savedDepth

        graph.Entered (
            "Creating a node",
            fun () ->
                let cmpOpt =
                    match cmp with
                    | ValueSome c -> Some c
                    | ValueNone -> None

                match policy with
                | ValueSome p -> AsyncMemo<'U>.Create(graph, compute, mode, p, ?comparer = cmpOpt)
                | ValueNone -> AsyncMemo<'U>.Create(graph, compute, mode, ?comparer = cmpOpt)
        )

    static member ExtractStaticFactory<'Leaf, 'Phase, 'U>(step: AsyncStep<'Leaf, 'Phase, 'U>) : IAsyncStaticFactory<'U> =
        match step with
        | AsyncStatic (factory, _) -> factory
        | _ -> invalidOp "Unexpected non-static AsyncStep during context extraction."

    static member EvalBound<'Leaf, 'U>
        (
            d: unit -> AsyncStep<'Leaf, BoundPhase, 'U>,
            owning: bool,
            policy: FlightPolicy voption,
            cmp: IEqualityComparer<'U> voption,
            timing: TimedConfig voption
        ) : AsyncMemo<'U> =
        CeRuntime.SuspendNested (fun () ->
            match CeRuntime.ProbeBound d with
            | AsyncStatic (factory, _) -> factory.Create (owning, policy, cmp, timing)
            | AsyncDynamic (g, _) ->
                CeRuntime.RequireStaticTimed timing
                let graph = if Platform.isNull (box g) then Graph.Current else g
                AsyncRunner.CreateDynamicAsync (graph, (fun prev ct -> (d ()).EvalAsync(prev, ct)), owning, policy, cmp)
            | AsyncInline _ ->
                CeRuntime.RequireStaticTimed timing
                let graph = Graph.Current
                AsyncRunner.CreateDynamicAsync (graph, (fun prev ct -> (d ()).EvalAsync(prev, ct)), owning, policy, cmp))

    static member EvalCold<'Leaf, 'U>
        (d: unit -> AsyncStep<'Leaf, ColdPhase, 'U>, owning: bool, policy: FlightPolicy voption, cmp: IEqualityComparer<'U> voption)
        : AsyncMemo<'U> =
        AsyncRunner.CreateDynamicAsync (Graph.Current, (fun prev ct -> (d ()).EvalAsync(prev, ct)), owning, policy, cmp)

    static member ReturnTask<'Leaf, 'Phase, 'U>(t: Task<'U>) : AsyncStep<'Leaf, 'Phase, 'U> =
        AsyncDynamic (Unchecked.defaultof<Graph>, fun _ _ -> AsyncEvalTask t)

    static member ReturnUnitTask(t: Task) : AsyncStep<'Leaf, 'Phase, unit> =
#if !FABLE_COMPILER
        if t.IsCompletedSuccessfully then
            AsyncInline ()
        else
            AsyncDynamic (
                Unchecked.defaultof<Graph>,
                fun _ _ ->
                    AsyncEvalTask (
                        task {
                            do! t
                            return ()
                        }
                    )
            )
#else
        AsyncDynamic (
            Unchecked.defaultof<Graph>,
            fun _ _ ->
                AsyncEvalTask (
                    task {
                        do! t
                        return ()
                    }
                )
        )
#endif

#if !FABLE_COMPILER
    static member ReturnValueTask<'Leaf, 'Phase, 'U>(vt: ValueTask<'U>) : AsyncStep<'Leaf, 'Phase, 'U> =
        AsyncDynamic (
            Unchecked.defaultof<Graph>,
            fun _ _ ->
                if vt.IsCompletedSuccessfully then
                    AsyncEvalSync vt.Result
                else
                    AsyncEvalTask (vt.AsTask ())
        )

    static member ReturnUnitValueTask(vt: ValueTask) : AsyncStep<'Leaf, 'Phase, unit> =
        AsyncDynamic (
            Unchecked.defaultof<Graph>,
            fun _ _ ->
                if vt.IsCompletedSuccessfully then
                    vt.GetAwaiter().GetResult()
                    AsyncEvalSync ()
                else
                    let t = vt.AsTask ()

                    AsyncEvalTask (
                        task {
                            do! t
                            return ()
                        }
                    )
        )
#endif

    static member EvalCombine<'L1, 'P1, 'L2, 'P2, 'U>
        (first: AsyncStep<'L1, 'P1, unit>, second: unit -> AsyncStep<'L2, 'P2, 'U>, prev: Previous<'U>, ct: CancellationToken)
        : AsyncEval<'U> =
        match first.EvalAsync (AsyncRunner.DummyPrevious<unit>(), ct) with
        | AsyncEvalSync () -> (second ()).EvalAsync(prev, ct)
        | AsyncEvalTask t1 ->
#if !FABLE_COMPILER
            if t1.IsCompletedSuccessfully then
                (second ()).EvalAsync(prev, ct)
            else
                AsyncEvalTask (
                    task {
                        let! () = t1
                        return! AsyncRunner.EvalTask (fun () -> (second ()).EvalAsync(prev, ct))
                    }
                )
#else
            AsyncEvalTask (
                task {
                    let! () = t1
                    return! AsyncRunner.EvalTask (fun () -> (second ()).EvalAsync(prev, ct))
                }
            )
#endif

    static member private WhileAsyncLoop<'L, 'P>
        (guard: unit -> bool, body: unit -> AsyncStep<'L, 'P, unit>, pendingFirst: Task<unit>, ct: CancellationToken)
        : Task<unit> =
        task {
            let! () = pendingFirst
            let dummyPrev = AsyncRunner.DummyPrevious<unit>()

            while guard () do
                let! () = AsyncRunner.EvalTask (fun () -> (body ()).EvalAsync(dummyPrev, ct))
                ()

            return ()
        }

    static member EvalWhile<'L, 'P>(guard: unit -> bool, body: unit -> AsyncStep<'L, 'P, unit>, ct: CancellationToken) : AsyncEval<unit> =
        let mutable pending: Task<unit> = Unchecked.defaultof<Task<unit>>
        let dummyPrev = AsyncRunner.DummyPrevious<unit>()

        while Platform.isNull pending && guard () do
            match (body ()).EvalAsync(dummyPrev, ct) with
            | AsyncEvalSync () -> ()
            | AsyncEvalTask t ->
#if !FABLE_COMPILER
                if not t.IsCompletedSuccessfully then
                    pending <- t
#else
                pending <- t
#endif

        if Platform.isNull pending then
            AsyncEvalSync ()
        else
            AsyncEvalTask (AsyncRunner.WhileAsyncLoop (guard, body, pending, ct))

    static member EvalTryWith<'L1, 'P1, 'L2, 'P2, 'U>
        (body: unit -> AsyncStep<'L1, 'P1, 'U>, handler: exn -> AsyncStep<'L2, 'P2, 'U>, prev: Previous<'U>, ct: CancellationToken)
        : AsyncEval<'U> =
        try
            match (body ()).EvalAsync(prev, ct) with
            | AsyncEvalSync _ as syncVal -> syncVal
            | AsyncEvalTask t ->
#if !FABLE_COMPILER
                if t.IsCompletedSuccessfully then
                    AsyncEvalSync t.Result
                else
                    AsyncEvalTask (
                        task {
                            try
                                return! t
                            with ex ->
                                return! AsyncRunner.EvalTask (fun () -> CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalAsync(prev, ct)))
                        }
                    )
#else
                AsyncEvalTask (
                    task {
                        try
                            return! t
                        with ex ->
                            return! AsyncRunner.EvalTask (fun () -> CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalAsync(prev, ct)))
                    }
                )
#endif
        with ex ->
            CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalAsync(prev, ct))

    static member EvalTryFinally<'L, 'P, 'U>
        (body: unit -> AsyncStep<'L, 'P, 'U>, compensation: unit -> unit, prev: Previous<'U>, ct: CancellationToken)
        : AsyncEval<'U> =
        let mutable handoff = false

        try
            let eval = (body ()).EvalAsync(prev, ct)

            match eval with
            | AsyncEvalSync _ -> eval
            | AsyncEvalTask t ->
#if !FABLE_COMPILER
                if t.IsCompletedSuccessfully then
                    AsyncEvalSync t.Result
                else
                    handoff <- true

                    AsyncEvalTask (
                        task {
                            try
                                return! t
                            finally
                                compensation ()
                        }
                    )
#else
                handoff <- true
                AsyncEvalTask (AsyncRunner.RunAfterTask (t, compensation))
#endif
        finally
            if not handoff then
                compensation ()

    static member EvalUsing<'D, 'L, 'P, 'U when 'D :> IDisposable>
        (resource: 'D, body: 'D -> AsyncStep<'L, 'P, 'U>, prev: Previous<'U>, ct: CancellationToken)
        : AsyncEval<'U> =
        let mutable handoff = false

        try
            let eval = (body resource).EvalAsync(prev, ct)

            match eval with
            | AsyncEvalSync _ -> eval
            | AsyncEvalTask t ->
#if !FABLE_COMPILER
                if t.IsCompletedSuccessfully then
                    AsyncEvalSync t.Result
                else
                    handoff <- true

                    AsyncEvalTask (
                        task {
                            try
                                return! t
                            finally
                                CeRuntime.DisposeResource resource
                        }
                    )
#else
                handoff <- true
                AsyncEvalTask (AsyncRunner.RunAfterTask (t, fun () -> CeRuntime.DisposeResource resource))
#endif
        finally
            if not handoff then
                CeRuntime.DisposeResource resource

    static member UsingStep<'D, 'InLeaf, 'InPhase, 'OutLeaf, 'OutPhase, 'U when 'D :> IDisposable>
        (resource: 'D, body: 'D -> AsyncStep<'InLeaf, 'InPhase, 'U>)
        : AsyncStep<'OutLeaf, 'OutPhase, 'U> =
        if InternalCeState.IsProbing then
            CeRuntime.DisposeResource resource
            AsyncDynamic (Unchecked.defaultof<Graph>, fun _ _ -> CeRuntime.ProbeDisposed ())
        else
            AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> AsyncRunner.EvalUsing (resource, body, prev, ct))

    static member private ForSeqAsyncLoop<'T, 'L, 'P>
        (enumerator: IEnumerator<'T>, body: 'T -> AsyncStep<'L, 'P, unit>, pendingFirst: Task<unit>, ct: CancellationToken)
        : Task<unit> =
#if FABLE_COMPILER
        let bodyTask =
            task {
                let! () = pendingFirst
                let dummyPrev = AsyncRunner.DummyPrevious<unit>()

                while enumerator.MoveNext () do
                    let! () =
                        AsyncRunner.EvalTask (fun () -> (body enumerator.Current).EvalAsync(dummyPrev, ct))

                    ()

                return ()
            }

        AsyncRunner.RunAfterTask (bodyTask, fun () -> CeRuntime.DisposeResource enumerator)
#else
        task {
            try
                let! () = pendingFirst
                let dummyPrev = AsyncRunner.DummyPrevious<unit>()

                while enumerator.MoveNext () do
                    let! () =
                        AsyncRunner.EvalTask (fun () -> (body enumerator.Current).EvalAsync(dummyPrev, ct))

                    ()

                return ()
            finally
                CeRuntime.DisposeResource enumerator
        }
#endif

    static member EvalForSeq<'T, 'L, 'P>(sequence: seq<'T>, body: 'T -> AsyncStep<'L, 'P, unit>, ct: CancellationToken) : AsyncEval<unit> =
        let enumerator = sequence.GetEnumerator ()
        let mutable handoff = false

        try
            let mutable pending: Task<unit> = Unchecked.defaultof<Task<unit>>
            let dummyPrev = AsyncRunner.DummyPrevious<unit>()

            while Platform.isNull pending && enumerator.MoveNext () do
                match (body enumerator.Current).EvalAsync(dummyPrev, ct) with
                | AsyncEvalSync () -> ()
                | AsyncEvalTask t ->
#if !FABLE_COMPILER
                    if not t.IsCompletedSuccessfully then
                        pending <- t
#else
                    pending <- t
#endif

            if Platform.isNull pending then
                AsyncEvalSync ()
            else
                handoff <- true
                AsyncEvalTask (AsyncRunner.ForSeqAsyncLoop (enumerator, body, pending, ct))
        finally
            if not handoff then
                CeRuntime.DisposeResource enumerator

    static member BindReturnReactive<'S, 'K, 'Key, 'U when 'S :> IReactive<'K>>(source: 'S, f: 'K -> 'U) : AsyncStep<NotLeaf<'Key>, BoundPhase, 'U> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            AsyncInline (CeRuntime.RunAsyncUntrackedArg (InternalCeState.IsOwning, source.Graph, f, key))
        else
            let build (k: 'K) (_prev: Previous<'U>) (_ct: CancellationToken) : Task<'U> =
                Task.FromResult (CeRuntime.SuspendNested (fun () -> f k))

            let evalDyn (_prev: Previous<'U>) (_ct: CancellationToken) : AsyncEval<'U> =
                let key = CeRuntime.ReadCeTracked<'S, 'K> source
                AsyncEvalSync (CeRuntime.RunAsyncUntrackedArg (InternalCeState.IsOwning, source.Graph, f, key))

            AsyncStatic (AsyncOnFactory<'K, 'U>(source :> IReactive<'K>, build) :> IAsyncStaticFactory<'U>, evalDyn)

    static member BindReactiveStatic<'S, 'K, 'Key, 'U when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> AsyncStep<IsLeaf, ColdPhase, 'U>)
        : AsyncStep<NotLeaf<'Key>, BoundPhase, 'U> =
        let evalDyn (prev: Previous<'U>) (ct: CancellationToken) : AsyncEval<'U> =
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            CeRuntime.RunAsyncUntrackedContinuation (InternalCeState.IsOwning, source.Graph, key, fun k -> (continuation k).EvalAsync(prev, ct))

        if InternalCeState.IsEvaluating then
            AsyncDynamic (source.Graph, evalDyn)
        else
            let build (k: 'K) (prev: Previous<'U>) (ct: CancellationToken) : Task<'U> =
                CeRuntime.SuspendNested (fun () -> AsyncRunner.EvalTask (fun () -> (continuation k).EvalAsync(prev, ct)))

            AsyncStatic (AsyncOnFactory<'K, 'U>(source :> IReactive<'K>, build) :> IAsyncStaticFactory<'U>, evalDyn)

    static member BindReactiveDynamic<'S, 'K, 'AnyLeaf, 'ContPhase, 'U when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> AsyncStep<'AnyLeaf, 'ContPhase, 'U>)
        : AsyncStep<NotLeaf<DynamicKey>, BoundPhase, 'U> =
        let evalDyn (prev: Previous<'U>) (ct: CancellationToken) : AsyncEval<'U> =
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            let saved = InternalCeState.SwapReactiveBind true

            try
                CeRuntime.RunAsyncUntrackedContinuation (InternalCeState.IsOwning, source.Graph, key, fun k -> (continuation k).EvalAsync(prev, ct))
            finally
                InternalCeState.SwapReactiveBind saved |> ignore

        AsyncDynamic (source.Graph, evalDyn)

    static member BindPrevious<'Leaf, 'Phase, 'U>(continuation: Previous<'U> -> AsyncStep<'Leaf, 'Phase, 'U>) : AsyncStep<'Leaf, 'Phase, 'U> =
        if InternalCeState.IsProbing then
            let probed = continuation (AsyncRunner.DummyPrevious<'U>())

            match probed with
            | AsyncStatic (factory, _) ->
                AsyncStatic (
                    factory.WithContext (fun prev _ -> AsyncRunner.ExtractStaticFactory (continuation prev)),
                    fun prev ct -> (continuation prev).EvalAsync(prev, ct)
                )
            | _ ->
                let probedGraph = probed.TryGraph

                let resolvedGraph =
                    if not (Platform.isNull (box probedGraph)) then
                        probedGraph
                    else
                        CeRuntime.TryGetAmbientGraph ()

                AsyncDynamic (resolvedGraph, fun prev ct -> (continuation prev).EvalAsync(prev, ct))
        else
            AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> (continuation prev).EvalAsync(prev, ct))

    static member BindCancellationToken<'Leaf, 'Phase, 'U>
        (continuation: CancellationToken -> AsyncStep<'Leaf, 'Phase, 'U>)
        : AsyncStep<'Leaf, 'Phase, 'U> =
        if InternalCeState.IsProbing then
            let probed = continuation CancellationToken.None

            match probed with
            | AsyncStatic (factory, _) ->
                AsyncStatic (
                    factory.WithContext (fun _ ct -> AsyncRunner.ExtractStaticFactory (continuation ct)),
                    fun prev ct -> (continuation ct).EvalAsync(prev, ct)
                )
            | _ ->
                let probedGraph = probed.TryGraph

                let resolvedGraph =
                    if not (Platform.isNull (box probedGraph)) then
                        probedGraph
                    else
                        CeRuntime.TryGetAmbientGraph ()

                AsyncDynamic (resolvedGraph, fun prev ct -> (continuation ct).EvalAsync(prev, ct))
        else
            AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> (continuation ct).EvalAsync(prev, ct))

    static member EvalBindTaskReturn<'A, 'U>(source: Task<'A>, f: 'A -> 'U) : AsyncEval<'U> =
#if !FABLE_COMPILER
        if source.IsCompletedSuccessfully then
            AsyncEvalSync (CeRuntime.RunAsyncUntracked (f, source.Result))
        else
            AsyncEvalTask (
                task {
                    let! result = source
                    return CeRuntime.RunAsyncUntracked (f, result)
                }
            )
#else
        AsyncEvalTask (
            task {
                let! result = source
                return CeRuntime.RunAsyncUntracked (f, result)
            }
        )
#endif

    static member EvalBindTask<'A, 'Leaf, 'U>
        (source: Task<'A>, continuation: 'A -> AsyncStep<'Leaf, ColdPhase, 'U>, prev: Previous<'U>, ct: CancellationToken)
        : AsyncEval<'U> =
#if !FABLE_COMPILER
        if source.IsCompletedSuccessfully then
            CeRuntime.RunAsyncUntracked ((fun x -> (continuation x).EvalAsync(prev, ct)), source.Result)
        else
            AsyncEvalTask (
                task {
                    let! result = source
                    return! AsyncRunner.EvalTask (fun () -> CeRuntime.RunAsyncUntracked ((fun x -> (continuation x).EvalAsync(prev, ct)), result))
                }
            )
#else
        AsyncEvalTask (
            task {
                let! result = source
                return! AsyncRunner.EvalTask (fun () -> CeRuntime.RunAsyncUntracked ((fun x -> (continuation x).EvalAsync(prev, ct)), result))
            }
        )
#endif

    static member EvalBindUnitTaskReturn<'U>(source: Task, f: unit -> 'U) : AsyncEval<'U> =
#if !FABLE_COMPILER
        if source.IsCompletedSuccessfully then
            AsyncEvalSync (CeRuntime.RunAsyncUntracked (f, ()))
        else
            AsyncEvalTask (
                task {
                    do! source
                    return CeRuntime.RunAsyncUntracked (f, ())
                }
            )
#else
        AsyncEvalTask (
            task {
                do! source
                return CeRuntime.RunAsyncUntracked (f, ())
            }
        )
#endif

    static member EvalBindUnitTask<'Leaf, 'U>
        (source: Task, continuation: unit -> AsyncStep<'Leaf, ColdPhase, 'U>, prev: Previous<'U>, ct: CancellationToken)
        : AsyncEval<'U> =
#if !FABLE_COMPILER
        if source.IsCompletedSuccessfully then
            CeRuntime.RunAsyncUntracked ((fun () -> (continuation ()).EvalAsync(prev, ct)), ())
        else
            AsyncEvalTask (
                task {
                    do! source
                    return! AsyncRunner.EvalTask (fun () -> CeRuntime.RunAsyncUntracked ((fun () -> (continuation ()).EvalAsync(prev, ct)), ()))
                }
            )
#else
        AsyncEvalTask (
            task {
                do! source
                return! AsyncRunner.EvalTask (fun () -> CeRuntime.RunAsyncUntracked ((fun () -> (continuation ()).EvalAsync(prev, ct)), ()))
            }
        )
#endif

#if !FABLE_COMPILER
    static member EvalBindValueTaskReturn<'A, 'U>(source: ValueTask<'A>, f: 'A -> 'U) : AsyncEval<'U> =
        if source.IsCompletedSuccessfully then
            AsyncEvalSync (CeRuntime.RunAsyncUntracked (f, source.Result))
        else
            let t = source.AsTask ()

            AsyncEvalTask (
                task {
                    let! result = t
                    return CeRuntime.RunAsyncUntracked (f, result)
                }
            )

    static member EvalBindValueTask<'A, 'Leaf, 'U>
        (source: ValueTask<'A>, continuation: 'A -> AsyncStep<'Leaf, ColdPhase, 'U>, prev: Previous<'U>, ct: CancellationToken)
        : AsyncEval<'U> =
        if source.IsCompletedSuccessfully then
            CeRuntime.RunAsyncUntracked ((fun x -> (continuation x).EvalAsync(prev, ct)), source.Result)
        else
            let t = source.AsTask ()

            AsyncEvalTask (
                task {
                    let! result = t
                    return! AsyncRunner.EvalTask (fun () -> CeRuntime.RunAsyncUntracked ((fun x -> (continuation x).EvalAsync(prev, ct)), result))
                }
            )

    static member EvalBindUnitValueTaskReturn<'U>(source: ValueTask, f: unit -> 'U) : AsyncEval<'U> =
        if source.IsCompletedSuccessfully then
            source.GetAwaiter().GetResult()
            AsyncEvalSync (CeRuntime.RunAsyncUntracked (f, ()))
        else
            let t = source.AsTask ()

            AsyncEvalTask (
                task {
                    do! t
                    return CeRuntime.RunAsyncUntracked (f, ())
                }
            )

    static member EvalBindUnitValueTask<'Leaf, 'U>
        (source: ValueTask, continuation: unit -> AsyncStep<'Leaf, ColdPhase, 'U>, prev: Previous<'U>, ct: CancellationToken)
        : AsyncEval<'U> =
        if source.IsCompletedSuccessfully then
            source.GetAwaiter().GetResult()
            CeRuntime.RunAsyncUntracked ((fun () -> (continuation ()).EvalAsync(prev, ct)), ())
        else
            let t = source.AsTask ()

            AsyncEvalTask (
                task {
                    do! t
                    return! AsyncRunner.EvalTask (fun () -> CeRuntime.RunAsyncUntracked ((fun () -> (continuation ()).EvalAsync(prev, ct)), ()))
                }
            )
#endif

/// <summary>Result of evaluating one step in <c>StreamBuilder</c>, distinguishing <c>unit</c> statements from <c>StreamSource</c> values.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type StreamEval<'T> =
    | StreamEvalUnit
    | StreamEvalSource of streamSource: StreamSource<'T>

/// <summary>Static factory bridge allowing <c>StreamStatic</c> to construct either latest-item or folded <c>StreamMemo</c> nodes.</summary>
[<EditorBrowsable(EditorBrowsableState.Never)>]
type IStreamStaticFactory<'T> =
    abstract Graph: Graph
    abstract CreateLatest: timing: TimedConfig voption -> StreamMemo<'T>
    abstract CreateFold: seed: 'S * folder: ('S -> 'T -> 'S) * timing: TimedConfig voption -> StreamMemo<'S>
    abstract WithContext: extract: (CancellationToken -> IStreamStaticFactory<'T>) -> IStreamStaticFactory<'T>

/// <summary>
/// Static factory implementation dispatching single or merged reactive <c>stream</c> blocks to <c>CreateOn</c> or
/// <c>CreateFoldOn</c>.
/// </summary>
[<Sealed; EditorBrowsable(EditorBrowsableState.Never)>]
type StreamOnFactory<'K, 'T>(source: IReactive<'K>, build: 'K -> CancellationToken -> StreamSource<'T>) =
    member _.InvokeKey(k: 'K, ct: CancellationToken) : StreamSource<'T> =
        build k ct

    interface IStreamStaticFactory<'T> with
        member _.Graph = source.Graph

        member _.CreateLatest(timing) =
            let g = source.Graph

            match timing with
            | ValueSome cfg ->
                let timed = CeRuntime.CreateTimedSource (source, cfg)

                try
                    let sm =
                        g.Entered (
                            "Creating a node",
                            fun () ->
                                match CeRuntime.TryCustomKeyComparer source with
                                | ValueSome kc -> StreamMemo<'T>.CreateOn(g, (fun () -> timed.Value), build, keyComparer = kc)
                                | ValueNone -> StreamMemo<'T>.CreateOn(g, (fun () -> timed.Value), build)
                        )

                    sm.Adopt (timed :> IDisposable)
                    sm
                with _ ->
                    timed.Dispose ()
                    reraise ()
            | ValueNone ->
                g.Entered (
                    "Creating a node",
                    fun () ->
                        match CeRuntime.TryCustomKeyComparer source with
                        | ValueSome kc -> StreamMemo<'T>.CreateOn(g, source.ReadTracked, build, keyComparer = kc)
                        | ValueNone -> StreamMemo<'T>.CreateOn(g, source.ReadTracked, build)
                )

        member _.CreateFold<'S>(seed: 'S, folder: 'S -> 'T -> 'S, timing) =
            let g = source.Graph

            match timing with
            | ValueSome cfg ->
                let timed = CeRuntime.CreateTimedSource (source, cfg)

                try
                    let sm =
                        g.Entered (
                            "Creating a node",
                            fun () ->
                                match CeRuntime.TryCustomKeyComparer source with
                                | ValueSome kc -> StreamMemo<'S>.CreateFoldOn(g, seed, folder, (fun () -> timed.Value), build, keyComparer = kc)
                                | ValueNone -> StreamMemo<'S>.CreateFoldOn(g, seed, folder, (fun () -> timed.Value), build)
                        )

                    sm.Adopt (timed :> IDisposable)
                    sm
                with _ ->
                    timed.Dispose ()
                    reraise ()
            | ValueNone ->
                g.Entered (
                    "Creating a node",
                    fun () ->
                        match CeRuntime.TryCustomKeyComparer source with
                        | ValueSome kc -> StreamMemo<'S>.CreateFoldOn(g, seed, folder, source.ReadTracked, build, keyComparer = kc)
                        | ValueNone -> StreamMemo<'S>.CreateFoldOn(g, seed, folder, source.ReadTracked, build)
                )

        member _.WithContext(extract) =
            StreamOnFactory<'K, 'T>(
                source,
                fun k ct ->
                    let nextFactory =
                        CeRuntime.SuspendNested (fun () -> CeRuntime.ProbeBound (fun () -> extract ct))

                    (unbox<StreamOnFactory<'K, 'T>>(box nextFactory)).InvokeKey(k, ct)
            )
            :> IStreamStaticFactory<'T>

/// <summary>Two-phase step carrier for <c>StreamBuilder</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type StreamStep<'Leaf, 'Phase, 'T> =
    | StreamUnit
    | StreamReady of readySource: StreamSource<'T>
    | StreamDynamic of streamGraph: Graph * streamEval: (CancellationToken -> StreamEval<'T>)
    | StreamStatic of streamFactory: IStreamStaticFactory<'T> * streamDynEval: (CancellationToken -> StreamEval<'T>)

    member inline this.TryGraph =
        match this with
        | StreamUnit -> Unchecked.defaultof<Graph>
        | StreamReady _ -> Unchecked.defaultof<Graph>
        | StreamDynamic (g, _) -> g
        | StreamStatic (f, _) -> f.Graph

    member this.EvalResult(ct: CancellationToken) : StreamEval<'T> =
        match this with
        | StreamUnit -> StreamEvalUnit
        | StreamReady src -> StreamEvalSource src
        | StreamDynamic (_, f) -> f ct
        | StreamStatic (_, f) -> f ct

    member this.EvalUnit(ct: CancellationToken) : unit =
        this.EvalResult ct |> ignore

    member this.EvalSource(ct: CancellationToken) : StreamSource<'T> =
        match this.EvalResult ct with
        | StreamEvalSource src -> src
        | StreamEvalUnit -> invalidOp "Stream computation expression did not return a StreamSource."

/// <summary>Header descriptor configured via <c>fold</c> and timing operations inside <c>stream</c>.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type StreamHeader<'Mode, 'Timing> =
    val Mode: 'Mode
    val Timing: 'Timing
    new(mode: 'Mode, timing: 'Timing) = { Mode = mode; Timing = timing }

/// <summary>Configured <c>stream</c> step preserving latest vs fold mode, timing config, leaf state, and phase.</summary>
[<Struct; NoEquality; NoComparison; EditorBrowsable(EditorBrowsableState.Never)>]
type ConfiguredStream<'Mode, 'Timing, 'Leaf, 'Phase, 'T> =
    val Header: StreamHeader<'Mode, 'Timing>
    val Body: unit -> StreamStep<'Leaf, 'Phase, 'T>
    new(header: StreamHeader<'Mode, 'Timing>, body: unit -> StreamStep<'Leaf, 'Phase, 'T>) = { Header = header; Body = body }

/// <summary>Static builder support for <c>StreamBuilder</c> execution.</summary>
[<AbstractClass; Sealed; EditorBrowsable(EditorBrowsableState.Never)>]
type StreamRunner =
    static member EvalBoundLatest<'Leaf, 'T>(d: unit -> StreamStep<'Leaf, BoundPhase, 'T>, timing: TimedConfig voption) : StreamMemo<'T> =
        CeRuntime.SuspendNested (fun () ->
            match CeRuntime.ProbeBound d with
            | StreamStatic (factory, _) -> factory.CreateLatest timing
            | StreamDynamic (g, _) ->
                CeRuntime.RequireStaticTimed timing
                let graph = if Platform.isNull (box g) then Graph.Current else g
                CeRuntime.CreateDynamicStreamLatest (graph, fun ct -> (d ()).EvalSource(ct))
            | StreamReady _
            | StreamUnit ->
                CeRuntime.RequireStaticTimed timing
                CeRuntime.CreateDynamicStreamLatest (Graph.Current, fun ct -> (d ()).EvalSource(ct)))

    static member EvalBoundFold<'S, 'Leaf, 'T>
        (d: unit -> StreamStep<'Leaf, BoundPhase, 'T>, seed: 'S, folder: 'S -> 'T -> 'S, timing: TimedConfig voption)
        : StreamMemo<'S> =
        CeRuntime.SuspendNested (fun () ->
            match CeRuntime.ProbeBound d with
            | StreamStatic (factory, _) -> factory.CreateFold<'S>(seed, folder, timing)
            | StreamDynamic (g, _) ->
                CeRuntime.RequireStaticTimed timing
                let graph = if Platform.isNull (box g) then Graph.Current else g
                CeRuntime.CreateDynamicStreamFold (graph, seed, folder, fun ct -> (d ()).EvalSource(ct))
            | StreamReady _
            | StreamUnit ->
                CeRuntime.RequireStaticTimed timing
                CeRuntime.CreateDynamicStreamFold (Graph.Current, seed, folder, fun ct -> (d ()).EvalSource(ct)))

    static member EvalColdLatest<'Leaf, 'T>(d: unit -> StreamStep<'Leaf, ColdPhase, 'T>) : StreamMemo<'T> =
        CeRuntime.CreateDynamicStreamLatest (Graph.Current, fun ct -> (d ()).EvalSource(ct))

    static member EvalColdFold<'S, 'Leaf, 'T>(d: unit -> StreamStep<'Leaf, ColdPhase, 'T>, seed: 'S, folder: 'S -> 'T -> 'S) : StreamMemo<'S> =
        CeRuntime.CreateDynamicStreamFold (Graph.Current, seed, folder, fun ct -> (d ()).EvalSource(ct))

    static member UsingStep<'D, 'InLeaf, 'InPhase, 'OutLeaf, 'OutPhase, 'T when 'D :> IDisposable>
        (resource: 'D, body: 'D -> StreamStep<'InLeaf, 'InPhase, 'T>)
        : StreamStep<'OutLeaf, 'OutPhase, 'T> =
        if InternalCeState.IsProbing then
            CeRuntime.DisposeResource resource
            StreamDynamic (Unchecked.defaultof<Graph>, fun _ -> CeRuntime.ProbeDisposed ())
        else
            StreamDynamic (Unchecked.defaultof<Graph>, fun ct -> CeRuntime.RunUsing (resource, fun () -> (body resource).EvalResult(ct)))

    static member BindReturnReactive<'S, 'K, 'Key, 'T when 'S :> IReactive<'K>>
        (source: 'S, f: 'K -> StreamSource<'T>)
        : StreamStep<NotLeaf<'Key>, BoundPhase, 'T> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            StreamReady (CeRuntime.RunStreamUntrackedArg (source.Graph, f, key))
        else
            let build (k: 'K) (_ct: CancellationToken) : StreamSource<'T> =
                CeRuntime.SuspendNested (fun () -> f k)

            let evalDyn (_ct: CancellationToken) : StreamEval<'T> =
                let key = CeRuntime.ReadCeTracked<'S, 'K> source
                StreamEvalSource (CeRuntime.RunStreamUntrackedArg (source.Graph, f, key))

            StreamStatic (StreamOnFactory<'K, 'T>(source :> IReactive<'K>, build) :> IStreamStaticFactory<'T>, evalDyn)

    static member BindReactiveStatic<'S, 'K, 'Key, 'T when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> StreamStep<IsLeaf, ColdPhase, 'T>)
        : StreamStep<NotLeaf<'Key>, BoundPhase, 'T> =
        let evalDyn (ct: CancellationToken) : StreamEval<'T> =
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            CeRuntime.RunStreamUntrackedContinuation (source.Graph, key, fun k -> (continuation k).EvalResult(ct))

        if InternalCeState.IsEvaluating then
            StreamDynamic (source.Graph, evalDyn)
        else
            let build (k: 'K) (ct: CancellationToken) : StreamSource<'T> =
                CeRuntime.SuspendNested (fun () -> (continuation k).EvalSource(ct))

            StreamStatic (StreamOnFactory<'K, 'T>(source :> IReactive<'K>, build) :> IStreamStaticFactory<'T>, evalDyn)

    static member BindReactiveDynamic<'S, 'K, 'AnyLeaf, 'ContPhase, 'T when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> StreamStep<'AnyLeaf, 'ContPhase, 'T>)
        : StreamStep<NotLeaf<DynamicKey>, BoundPhase, 'T> =
        let evalDyn (ct: CancellationToken) : StreamEval<'T> =
            let key = CeRuntime.ReadCeTracked<'S, 'K> source
            let saved = InternalCeState.SwapReactiveBind true

            try
                CeRuntime.RunStreamUntrackedContinuation (source.Graph, key, fun k -> (continuation k).EvalResult(ct))
            finally
                InternalCeState.SwapReactiveBind saved |> ignore

        StreamDynamic (source.Graph, evalDyn)

    static member ExtractStaticFactory<'Leaf, 'Phase, 'T>(step: StreamStep<'Leaf, 'Phase, 'T>) : IStreamStaticFactory<'T> =
        match step with
        | StreamStatic (factory, _) -> factory
        | _ -> invalidOp "Unexpected non-static StreamStep during context extraction."

    static member BindCancellationToken<'Leaf, 'Phase, 'T>
        (continuation: CancellationToken -> StreamStep<'Leaf, 'Phase, 'T>)
        : StreamStep<'Leaf, 'Phase, 'T> =
        if InternalCeState.IsProbing then
            let probed = continuation CancellationToken.None

            match probed with
            | StreamStatic (factory, _) ->
                StreamStatic (
                    factory.WithContext (fun ct -> StreamRunner.ExtractStaticFactory (continuation ct)),
                    fun ct -> (continuation ct).EvalResult(ct)
                )
            | _ ->
                let probedGraph = probed.TryGraph

                let resolvedGraph =
                    if not (Platform.isNull (box probedGraph)) then
                        probedGraph
                    else
                        CeRuntime.TryGetAmbientGraph ()

                StreamDynamic (resolvedGraph, fun ct -> (continuation ct).EvalResult(ct))
        else
            StreamDynamic (Unchecked.defaultof<Graph>, fun ct -> (continuation ct).EvalResult(ct))

namespace Ranvier.CE

open System
open System.Collections.Generic
open System.ComponentModel
open System.Threading
open System.Threading.Tasks
open Ranvier
open Ranvier.Internal

/// <summary>Computation expression builder producing <c>Memo&lt;'U&gt;</c> nodes with compile-time static combinator selection.</summary>
/// <remarks>
/// Phase-1 <c>let! ... and! ...</c> binds compile to fused static <c>SignalMap</c>/<c>CreateOn</c>/<c>SplitBind</c> nodes in
/// <c>O(1)</c> without <c>graph.Activate ()</c>, running Phase 2 untracked (falling back to dynamic tracking on nested
/// <c>let!</c>). Supports <c>owning</c>, <c>option</c>, <c>comparer</c>, and <c>debounce</c>/<c>throttle*</c> headers.
/// </remarks>
[<Sealed>]
type MemoBuilder() =
    /// <summary>Context token bound via <c>let! prev = memo.previous</c> for <c>'U voption</c>.</summary>
    member inline _.previous: MemoPreviousToken = MemoPreviousToken ()

    /// <summary>Context token bound via <c>let! prev = memo.previousOr seed</c> with an initial fallback value.</summary>
    member inline _.previousOr(seed: 'U) : MemoPreviousOrToken<'U> =
        MemoPreviousOrToken<'U> seed

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Yield(_: unit) : MemoHeader<PureMode, NoCmp, NoTiming> =
        MemoHeader<PureMode, NoCmp, NoTiming>(NoCmp (), NoTiming ())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : MemoStep<'Leaf, 'Phase, 'Prev, unit> =
        MemoInline ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'U) : MemoStep<'Leaf, 'Phase, 'Prev, 'U> =
        MemoInline value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.ReturnFrom(memo: Memo<'U>) : MemoTail<'Leaf, 'Phase, 'U> =
        TailReady memo

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'T) : unit -> 'T = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine
        (first: MemoStep<IsLeaf, ColdPhase, 'Prev, unit>, [<InlineIfLambda>] second: unit -> MemoStep<IsLeaf, ColdPhase, 'Prev, 'U>)
        : MemoStep<'OutLeaf, 'Phase, 'Prev, 'U> =
        MemoDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                first.EvalValue ()
                (second ()).EvalValue()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While
        ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> MemoStep<IsLeaf, ColdPhase, 'Prev, unit>)
        : MemoStep<'OutLeaf, 'Phase, 'Prev, unit> =
        MemoDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                while guard () do
                    (body ()).EvalValue()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith
        (
            [<InlineIfLambda>] body: unit -> MemoStep<IsLeaf, ColdPhase, 'Prev, 'U>,
            [<InlineIfLambda>] handler: exn -> MemoStep<IsLeaf, ColdPhase, 'Prev, 'U>
        ) : MemoStep<'OutLeaf, 'Phase, 'Prev, 'U> =
        MemoDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                try
                    (body ()).EvalValue()
                with ex ->
                    CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalValue())
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally
        ([<InlineIfLambda>] body: unit -> MemoStep<IsLeaf, ColdPhase, 'Prev, 'U>, [<InlineIfLambda>] compensation: unit -> unit)
        : MemoStep<'OutLeaf, 'Phase, 'Prev, 'U> =
        MemoDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                try
                    (body ()).EvalValue()
                finally
                    compensation ()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using
        (resource: 'D, [<InlineIfLambda>] body: 'D -> MemoStep<IsLeaf, ColdPhase, 'Prev, 'U>)
        : MemoStep<'OutLeaf, 'Phase, 'Prev, 'U> when 'D :> IDisposable =
        MemoRunner.UsingStep (resource, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For
        (header: MemoHeader<'Mode, 'Cmp, 'Timing>, [<InlineIfLambda>] body: unit -> MemoStep<'Leaf, 'Phase, 'Prev, 'U>)
        : ConfiguredMemo<'Mode, 'Cmp, 'Timing, 'Leaf, 'Phase, 'Prev, 'U> =
        ConfiguredMemo<'Mode, 'Cmp, 'Timing, 'Leaf, 'Phase, 'Prev, 'U>(header, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For
        (header: MemoHeader<'Mode, 'Cmp, 'Timing>, [<InlineIfLambda>] body: unit -> MemoTail<'Leaf, 'Phase, 'U>)
        : ConfiguredMemoTail<'Mode, 'Cmp, 'Timing, 'Leaf, 'Phase, 'U> =
        ConfiguredMemoTail<'Mode, 'Cmp, 'Timing, 'Leaf, 'Phase, 'U>(header, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For
        (sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> MemoStep<IsLeaf, ColdPhase, 'Prev, unit>)
        : MemoStep<'OutLeaf, 'Phase, 'Prev, unit> =
        MemoDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                for item in sequence do
                    (body item).EvalValue()
        )

    /// <summary>Gives the memo its own Phase-2 scope (disposing created nodes and cleanups on re-run and disposal).</summary>
    [<CustomOperation("owning")>]
    member inline _.Owning(header: MemoHeader<PureMode, 'Cmp, 'Timing>) : MemoHeader<OwningMode, 'Cmp, 'Timing> =
        MemoHeader<OwningMode, 'Cmp, 'Timing>(header.Cmp, header.Timing)

    /// <summary>Overrides the output cutoff equality comparer on the resulting memo.</summary>
    [<CustomOperation("comparer")>]
    member inline _.Comparer
        (header: MemoHeader<PureMode, NoCmp, 'Timing>, comparer: IEqualityComparer<'U>)
        : MemoHeader<PureMode, WithCmp<'U>, 'Timing> =
        if isNull (box comparer) then
            nullArg (nameof comparer)

        MemoHeader<PureMode, WithCmp<'U>, 'Timing>(WithCmp<'U> comparer, header.Timing)

    /// <summary>Overrides the output cutoff equality comparer on the owning memo.</summary>
    [<CustomOperation("comparer")>]
    member inline _.Comparer
        (header: MemoHeader<OwningMode, NoCmp, 'Timing>, comparer: IEqualityComparer<'U>)
        : MemoHeader<OwningMode, WithCmp<'U>, 'Timing> =
        if isNull (box comparer) then
            nullArg (nameof comparer)

        MemoHeader<OwningMode, WithCmp<'U>, 'Timing>(WithCmp<'U> comparer, header.Timing)

    /// <summary>Deduplicates <c>Some</c> wrapper identity while inner values stay equal under the graph policy.</summary>
    [<CustomOperation("option")>]
    member inline _.Option(header: MemoHeader<PureMode, NoCmp, 'Timing>) : MemoHeader<OptionMode, NoCmp, 'Timing> =
        MemoHeader<OptionMode, NoCmp, 'Timing>(NoCmp (), header.Timing)

    /// <summary>Debounces the Phase-1 reactive key by <c>delay</c> before running Phase 2.</summary>
    [<CustomOperation("debounce")>]
    member inline _.Debounce(header: MemoHeader<'Mode, 'Cmp, NoTiming>, delay: TimeSpan) : MemoHeader<'Mode, 'Cmp, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (delay, nameof delay)
        MemoHeader<'Mode, 'Cmp, TimedSpec<NoClock>>(header.Cmp, TimedSpec<NoClock>(0, delay, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (leading + trailing) before running Phase 2.</summary>
    [<CustomOperation("throttle")>]
    member inline _.Throttle(header: MemoHeader<'Mode, 'Cmp, NoTiming>, interval: TimeSpan) : MemoHeader<'Mode, 'Cmp, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        MemoHeader<'Mode, 'Cmp, TimedSpec<NoClock>>(header.Cmp, TimedSpec<NoClock>(3, interval, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (leading edge only) before running Phase 2.</summary>
    [<CustomOperation("throttleFirst")>]
    member inline _.ThrottleFirst(header: MemoHeader<'Mode, 'Cmp, NoTiming>, interval: TimeSpan) : MemoHeader<'Mode, 'Cmp, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        MemoHeader<'Mode, 'Cmp, TimedSpec<NoClock>>(header.Cmp, TimedSpec<NoClock>(1, interval, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (trailing edge only) before running Phase 2.</summary>
    [<CustomOperation("throttleLast")>]
    member inline _.ThrottleLast(header: MemoHeader<'Mode, 'Cmp, NoTiming>, interval: TimeSpan) : MemoHeader<'Mode, 'Cmp, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        MemoHeader<'Mode, 'Cmp, TimedSpec<NoClock>>(header.Cmp, TimedSpec<NoClock>(2, interval, TimedClock.system))

    /// <summary>Overrides the <c>TimedClock</c> used by the Phase-1 timing gate.</summary>
    [<CustomOperation("clock")>]
    member inline _.Clock(header: MemoHeader<'Mode, 'Cmp, TimedSpec<NoClock>>, clock: TimedClock) : MemoHeader<'Mode, 'Cmp, TimedSpec<HasClock>> =
        CeRuntime.ValidateClock clock
        let cfg = header.Timing.Config
        MemoHeader<'Mode, 'Cmp, TimedSpec<HasClock>>(header.Cmp, TimedSpec<HasClock>(cfg.Mode, cfg.Duration, clock))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Signal<'A>, source2: Signal<'B>) : MergedSignals<'A, 'B> =
        MergedSignals<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Memo<'A>, source2: Memo<'B>) : MergedMemos<'A, 'B> =
        MergedMemos<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(source: Signal<'K>, f: 'K -> 'U) : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        MemoRunner.BindSignal (source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(source: Memo<'K>, f: 'K -> 'U) : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        MemoRunner.BindMemo (source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(source: MergedSignals<'A, 'B>, f: struct ('A * 'B) -> 'U) : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        MemoRunner.BindMergedSignals (source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(source: MergedMemos<'A, 'B>, f: struct ('A * 'B) -> 'U) : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        MemoRunner.BindMergedMemos (source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(source: MergedReactive<'A, 'B>, f: struct ('A * 'B) -> 'U) : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        MemoRunner.BindMergedReactive (source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn<'S1, 'S2, 'A, 'B, 'Key, 'Prev, 'U when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
        (source: MergedPair<'S1, 'S2, 'A, 'B>, f: struct ('A * 'B) -> 'U)
        : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
        MemoRunner.BindMergedPair<'S1, 'S2, 'A, 'B, 'Key, 'Prev, 'U>(source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(_token: MemoPreviousToken, f: 'U voption -> 'U) : MemoStep<'Leaf, 'Phase, WithPrev, 'U> =
        MemoRunner.BindReturnPrevVal (InternalCeState.ReadPrevious<'U>(), f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(token: MemoPreviousOrToken<'U>, f: 'U -> 'U) : MemoStep<'Leaf, 'Phase, WithPrev, 'U> =
        MemoRunner.BindReturnPrevVal (InternalCeState.ReadPreviousOr token.Seed, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'S, 'K, 'Key, 'U when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> MemoStep<IsLeaf, ColdPhase, NoPrev, 'U>)
        : MemoStep<NotLeaf<'Key>, BoundPhase, NoPrev, 'U> =
        MemoRunner.BindReactiveStatic<'S, 'K, 'Key, 'U>(source, continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind
        (_token: MemoPreviousToken, continuation: 'U voption -> MemoStep<'Leaf, 'Phase, 'InnerPrev, 'U>)
        : MemoStep<NotLeaf<DynamicKey>, 'Phase, WithPrev, 'U> =
        MemoRunner.BindPrevVal (ValueNone, InternalCeState.ReadPrevious<'U>, continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind
        (token: MemoPreviousOrToken<'U>, continuation: 'U -> MemoStep<'Leaf, 'Phase, 'InnerPrev, 'U>)
        : MemoStep<NotLeaf<DynamicKey>, 'Phase, WithPrev, 'U> =
        let seed = token.Seed
        MemoRunner.BindPrevVal (seed, (fun () -> InternalCeState.ReadPreviousOr seed), continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'S, 'K, 'Key, 'U when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> MemoTail<IsLeaf, ColdPhase, 'U>)
        : MemoTail<NotLeaf<'Key>, BoundPhase, 'U> =
        let g = source.Graph

        let binder (k: 'K) =
            (continuation k).EvalMemo()

        TailStatic (
            g,
            fun cmp timing ->
                let boxed = source :> IReactive<'K>

                match timing with
                | ValueSome cfg -> CeRuntime.CreateTimedTail (boxed, binder, cmp, cfg)
                | ValueNone -> CeRuntime.CreateStaticTail (boxed, binder, cmp)
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> MemoStep<'Leaf, ColdPhase, 'Prev, 'U>) : Memo<'U> =
        MemoRunner.EvalCold (d, false, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> MemoTail<'Leaf, ColdPhase, 'U>) : Memo<'U> =
        MemoRunner.EvalColdTail (d, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredMemo<PureMode, NoCmp, NoTiming, 'Leaf, ColdPhase, 'Prev, 'U>) : Memo<'U> =
        MemoRunner.EvalCold ((fun () -> (d ()).Body()), false, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredMemo<OwningMode, NoCmp, NoTiming, 'Leaf, ColdPhase, 'Prev, 'U>) : Memo<'U> =
        MemoRunner.EvalCold ((fun () -> (d ()).Body()), true, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredMemo<PureMode, WithCmp<'U>, NoTiming, 'Leaf, ColdPhase, 'Prev, 'U>) : Memo<'U> =
        let cfg = d ()
        MemoRunner.EvalCold (cfg.Body, false, ValueSome cfg.Header.Cmp.Comparer)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredMemo<OwningMode, WithCmp<'U>, NoTiming, 'Leaf, ColdPhase, 'Prev, 'U>) : Memo<'U> =
        let cfg = d ()
        MemoRunner.EvalCold (cfg.Body, true, ValueSome cfg.Header.Cmp.Comparer)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredMemo<OptionMode, NoCmp, NoTiming, 'Leaf, ColdPhase, NoPrev, 'A option>) : Memo<'A option> =
        MemoRunner.EvalColdOption (fun () -> (d ()).Body())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredMemoTail<OwningMode, NoCmp, NoTiming, 'Leaf, ColdPhase, 'U>) : Memo<'U> =
        MemoRunner.EvalColdTail ((fun () -> (d ()).Body()), ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredMemoTail<PureMode, WithCmp<'U>, NoTiming, 'Leaf, ColdPhase, 'U>) : Memo<'U> =
        let cfg = d ()
        MemoRunner.EvalColdTail (cfg.Body, ValueSome cfg.Header.Cmp.Comparer)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredMemoTail<OwningMode, WithCmp<'U>, NoTiming, 'Leaf, ColdPhase, 'U>) : Memo<'U> =
        let cfg = d ()
        MemoRunner.EvalColdTail (cfg.Body, ValueSome cfg.Header.Cmp.Comparer)

    [<CompilerMessage("Timing operations ('debounce', 'throttle', 'throttleFirst', 'throttleLast') require a reactive Phase-1 'let!' bind.",
                      10401,
                      IsError = true);
      EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(_d: unit -> ConfiguredMemo<'Mode, 'Cmp, TimedSpec<'Clk>, 'Leaf, ColdPhase, 'Prev, 'U>) : Memo<'U> =
        invalidOp "Timing operations require a reactive Phase-1 'let!' bind."

    [<CompilerMessage("Timing operations ('debounce', 'throttle', 'throttleFirst', 'throttleLast') require a reactive Phase-1 'let!' bind.",
                      10401,
                      IsError = true);
      EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(_d: unit -> ConfiguredMemoTail<'Mode, 'Cmp, TimedSpec<'Clk>, 'Leaf, ColdPhase, 'U>) : Memo<'U> =
        invalidOp "Timing operations require a reactive Phase-1 'let!' bind."

/// <summary>Computation expression builder producing <c>Effect</c> / <c>EffectOn</c> nodes with closed action bodies.</summary>
/// <remarks>
/// Phase-1 <c>let! ... and! ...</c> binds compile to static <c>EffectOn</c> nodes in <c>O(1)</c> without
/// <c>graph.Activate ()</c>, running Phase 2 untracked in an owning scope (falling back to dynamic tracking on nested
/// <c>let!</c>). Supports <c>node</c> and <c>debounce</c>/<c>throttle*</c> headers.
/// </remarks>
[<Sealed>]
type EffectBuilder() =
    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Yield(_: unit) : EffectHeader<UnitOut, NoTiming> =
        EffectHeader<UnitOut, NoTiming>(NoTiming ())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : EffectStep<'Leaf, 'Phase> =
        EffectUnit

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'T) : unit -> 'T = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine
        (first: EffectStep<IsLeaf, 'P1>, [<InlineIfLambda>] second: unit -> EffectStep<IsLeaf, 'P2>)
        : EffectStep<'OutLeaf, 'OutPhase> =
        EffectDynamicFn (
            Unchecked.defaultof<Graph>,
            fun () ->
                first.EvalUnit ()
                (second ()).EvalUnit()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While
        ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> EffectStep<IsLeaf, 'P>)
        : EffectStep<'OutLeaf, 'OutPhase> =
        EffectDynamicFn (
            Unchecked.defaultof<Graph>,
            fun () ->
                while guard () do
                    (body ()).EvalUnit()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith
        ([<InlineIfLambda>] body: unit -> EffectStep<IsLeaf, 'P1>, [<InlineIfLambda>] handler: exn -> EffectStep<IsLeaf, 'P2>)
        : EffectStep<'OutLeaf, 'OutPhase> =
        EffectDynamicFn (
            Unchecked.defaultof<Graph>,
            fun () ->
                try
                    (body ()).EvalUnit()
                with ex ->
                    CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalUnit())
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally
        ([<InlineIfLambda>] body: unit -> EffectStep<IsLeaf, 'P>, [<InlineIfLambda>] compensation: unit -> unit)
        : EffectStep<'OutLeaf, 'OutPhase> =
        EffectDynamicFn (
            Unchecked.defaultof<Graph>,
            fun () ->
                try
                    (body ()).EvalUnit()
                finally
                    compensation ()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using
        (resource: 'D, [<InlineIfLambda>] body: 'D -> EffectStep<IsLeaf, 'P>)
        : EffectStep<'OutLeaf, 'OutPhase> when 'D :> IDisposable =
        EffectRunner.UsingStep (resource, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For
        (header: EffectHeader<'Out, 'Timing>, [<InlineIfLambda>] body: unit -> EffectStep<'Leaf, 'Phase>)
        : ConfiguredEffect<'Out, 'Timing, 'Leaf, 'Phase> =
        ConfiguredEffect<'Out, 'Timing, 'Leaf, 'Phase>(header, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> EffectStep<IsLeaf, 'P>) : EffectStep<'OutLeaf, 'OutPhase> =
        EffectDynamicFn (
            Unchecked.defaultof<Graph>,
            fun () ->
                for item in sequence do
                    (body item).EvalUnit()
        )

    /// <summary>Returns the created effect's <c>INode</c> handle instead of <c>unit</c>.</summary>
    [<CustomOperation("node")>]
    member inline _.Node(header: EffectHeader<UnitOut, 'Timing>) : EffectHeader<NodeOut, 'Timing> =
        EffectHeader<NodeOut, 'Timing>(header.Timing)

    /// <summary>Debounces the Phase-1 reactive key by <c>delay</c> before running the effect action.</summary>
    [<CustomOperation("debounce")>]
    member inline _.Debounce(_header: EffectHeader<'Out, NoTiming>, delay: TimeSpan) : EffectHeader<'Out, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (delay, nameof delay)
        EffectHeader<'Out, TimedSpec<NoClock>>(TimedSpec<NoClock>(0, delay, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (leading + trailing) before running the effect action.</summary>
    [<CustomOperation("throttle")>]
    member inline _.Throttle(_header: EffectHeader<'Out, NoTiming>, interval: TimeSpan) : EffectHeader<'Out, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        EffectHeader<'Out, TimedSpec<NoClock>>(TimedSpec<NoClock>(3, interval, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (leading edge only) before running the effect action.</summary>
    [<CustomOperation("throttleFirst")>]
    member inline _.ThrottleFirst(_header: EffectHeader<'Out, NoTiming>, interval: TimeSpan) : EffectHeader<'Out, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        EffectHeader<'Out, TimedSpec<NoClock>>(TimedSpec<NoClock>(1, interval, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (trailing edge only) before running the effect action.</summary>
    [<CustomOperation("throttleLast")>]
    member inline _.ThrottleLast(_header: EffectHeader<'Out, NoTiming>, interval: TimeSpan) : EffectHeader<'Out, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        EffectHeader<'Out, TimedSpec<NoClock>>(TimedSpec<NoClock>(2, interval, TimedClock.system))

    /// <summary>Overrides the <c>TimedClock</c> used by the Phase-1 timing gate.</summary>
    [<CustomOperation("clock")>]
    member inline _.Clock(header: EffectHeader<'Out, TimedSpec<NoClock>>, clock: TimedClock) : EffectHeader<'Out, TimedSpec<HasClock>> =
        CeRuntime.ValidateClock clock
        let cfg = header.Timing.Config
        EffectHeader<'Out, TimedSpec<HasClock>>(TimedSpec<HasClock>(cfg.Mode, cfg.Duration, clock))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Signal<'A>, source2: Signal<'B>) : MergedSignals<'A, 'B> =
        MergedSignals<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Memo<'A>, source2: Memo<'B>) : MergedMemos<'A, 'B> =
        MergedMemos<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'S, 'K, 'ContPhase, 'Key when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> EffectStep<IsLeaf, 'ContPhase>)
        : EffectStep<NotLeaf<'Key>, BoundPhase> =
        if InternalCeState.IsEvaluating then
            let key = CeRuntime.ReadEffectTracked<'S, 'K> source
            EffectRunner.RunStepCont<'S, 'K, IsLeaf, 'ContPhase>(source, key, continuation)
            EffectUnit
        else
            let g = source.Graph

            let act (k: 'K) =
                (continuation k).EvalUnit()

            let evalDyn () =
                let key = CeRuntime.ReadEffectTracked<'S, 'K> source
                EffectRunner.RunStepCont<'S, 'K, IsLeaf, 'ContPhase>(source, key, continuation)

            EffectStatic (
                g,
                (fun asNode timing ->
                    let boxed = source :> IReactive<'K>

                    match timing with
                    | ValueSome cfg -> CeRuntime.CreateTimedEffectOn (boxed, act, asNode, cfg)
                    | ValueNone -> CeRuntime.CreateEffectOn (boxed, act, asNode)),
                evalDyn
            )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> EffectStep<'Leaf, ColdPhase>) : unit =
        EffectRunner.EvalCold (d, false) |> ignore

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredEffect<UnitOut, NoTiming, 'Leaf, ColdPhase>) : unit =
        EffectRunner.EvalCold ((fun () -> (d ()).Body()), false)
        |> ignore

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredEffect<NodeOut, NoTiming, 'Leaf, ColdPhase>) : INode =
        EffectRunner.EvalCold ((fun () -> (d ()).Body()), true)

    [<CompilerMessage("Timing operations ('debounce', 'throttle', 'throttleFirst', 'throttleLast') require a reactive Phase-1 'let!' bind.",
                      10401,
                      IsError = true);
      EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(_d: unit -> ConfiguredEffect<'Out, TimedSpec<'Clk>, 'Leaf, ColdPhase>) : unit =
        invalidOp "Timing operations require a reactive Phase-1 'let!' bind."

/// <summary>Computation expression builder producing <c>Editable&lt;'U&gt;</c> handles.</summary>
/// <remarks>
/// Seeds a locally writable <c>Editable&lt;'U&gt;</c> (1 signal + 2 memos, <c>O(1)</c>) whose Phase-2 body runs untracked and
/// drops local overrides whenever the upstream seed publishes an unequal value. Contrast with <c>draft</c>, which retains
/// edits across upstream reloads until <c>Reset ()</c>.
/// </remarks>
[<Sealed>]
type EditableBuilder() =
    /// <summary>Context token bound via <c>let! prev = editable.previous</c> for the seed's previous value.</summary>
    member inline _.previous: EditablePreviousToken = EditablePreviousToken ()

    /// <summary>Context token bound via <c>let! prev = editable.previousOr seed</c> with fallback seed.</summary>
    member inline _.previousOr(seed: 'U) : EditablePreviousOrToken<'U> =
        EditablePreviousOrToken<'U> seed

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : EditableStep<'Phase, 'Prev, unit> =
        EditInline ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'U) : EditableStep<'Phase, 'Prev, 'U> =
        EditInline value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'T) : unit -> 'T = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine
        (first: EditableStep<ColdPhase, 'Prev, unit>, [<InlineIfLambda>] second: unit -> EditableStep<ColdPhase, 'Prev, 'U>)
        : EditableStep<'Phase, 'Prev, 'U> =
        EditableRunner.CombineSteps (first, second)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While
        ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> EditableStep<ColdPhase, 'Prev, unit>)
        : EditableStep<'Phase, 'Prev, unit> =
        EditableRunner.WhileStep (guard, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith
        ([<InlineIfLambda>] body: unit -> EditableStep<ColdPhase, 'Prev, 'U>, [<InlineIfLambda>] handler: exn -> EditableStep<ColdPhase, 'Prev, 'U>)
        : EditableStep<'Phase, 'Prev, 'U> =
        EditableRunner.TryWithStep (body, handler)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally
        ([<InlineIfLambda>] body: unit -> EditableStep<ColdPhase, 'Prev, 'U>, [<InlineIfLambda>] compensation: unit -> unit)
        : EditableStep<'Phase, 'Prev, 'U> =
        EditableRunner.TryFinallyStep (body, compensation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using
        (resource: 'D, [<InlineIfLambda>] body: 'D -> EditableStep<ColdPhase, 'Prev, 'U>)
        : EditableStep<'Phase, 'Prev, 'U> when 'D :> IDisposable =
        EditableRunner.UsingStep (resource, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> EditableStep<ColdPhase, 'Prev, unit>) : EditableStep<'Phase, 'Prev, unit> =
        EditableRunner.ForSeqStep (sequence, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Signal<'A>, source2: Signal<'B>) : MergedSignals<'A, 'B> =
        MergedSignals<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Memo<'A>, source2: Memo<'B>) : MergedMemos<'A, 'B> =
        MergedMemos<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn<'S, 'K, 'Prev, 'U when 'S :> IReactive<'K>>(source: 'S, f: 'K -> 'U) : EditableStep<BoundPhase, 'Prev, 'U> =
        EditableRunner.BindReturnReactive<'S, 'K, 'Prev, 'U>(source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(_token: EditablePreviousToken, f: 'U voption -> 'U) : EditableStep<'Phase, WithPrev, 'U> =
        EditableRunner.BindReturnPrevVal (InternalCeState.ReadPrevious<'U>(), f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(token: EditablePreviousOrToken<'U>, f: 'U -> 'U) : EditableStep<'Phase, WithPrev, 'U> =
        EditableRunner.BindReturnPrevVal (InternalCeState.ReadPreviousOr token.Seed, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'S, 'K, 'Phase, 'Prev, 'U when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> EditableStep<'Phase, 'Prev, 'U>)
        : EditableStep<BoundPhase, 'Prev, 'U> =
        EditableRunner.BindReactive<'S, 'K, 'Phase, 'Prev, 'U>(source, continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind
        (_token: EditablePreviousToken, continuation: 'U voption -> EditableStep<'Phase, 'InnerPrev, 'U>)
        : EditableStep<'Phase, WithPrev, 'U> =
        EditableRunner.BindPrevVal (ValueNone, InternalCeState.ReadPrevious<'U>, continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind
        (token: EditablePreviousOrToken<'U>, continuation: 'U -> EditableStep<'Phase, 'InnerPrev, 'U>)
        : EditableStep<'Phase, WithPrev, 'U> =
        let seed = token.Seed
        EditableRunner.BindPrevVal (seed, (fun () -> InternalCeState.ReadPreviousOr seed), continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> EditableStep<ColdPhase, 'Prev, 'U>) : Editable<'U> =
        EditableRunner.EvalCold (d, false)

/// <summary>Computation expression builder producing draft <c>Editable&lt;'U&gt;</c> handles that keep edits until <c>Reset</c>.</summary>
/// <remarks>
/// Seeds a locally writable draft <c>Editable&lt;'U&gt;</c> (1 signal + 2 memos, <c>O(1)</c>) whose Phase-2 body runs
/// untracked and retains form edits across upstream reloads until <c>Reset ()</c>. Contrast with <c>editable</c>, which drops
/// edits on unequal upstream seeds.
/// </remarks>
[<Sealed>]
type DraftBuilder() =
    /// <summary>Context token bound via <c>let! prev = draft.previous</c> for the seed's previous value.</summary>
    member inline _.previous: DraftPreviousToken = DraftPreviousToken ()

    /// <summary>Context token bound via <c>let! prev = draft.previousOr seed</c> with fallback seed.</summary>
    member inline _.previousOr(seed: 'U) : DraftPreviousOrToken<'U> =
        DraftPreviousOrToken<'U> seed

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : EditableStep<'Phase, 'Prev, unit> =
        EditInline ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'U) : EditableStep<'Phase, 'Prev, 'U> =
        EditInline value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'T) : unit -> 'T = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine
        (first: EditableStep<ColdPhase, 'Prev, unit>, [<InlineIfLambda>] second: unit -> EditableStep<ColdPhase, 'Prev, 'U>)
        : EditableStep<'Phase, 'Prev, 'U> =
        EditableRunner.CombineSteps (first, second)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While
        ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> EditableStep<ColdPhase, 'Prev, unit>)
        : EditableStep<'Phase, 'Prev, unit> =
        EditableRunner.WhileStep (guard, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith
        ([<InlineIfLambda>] body: unit -> EditableStep<ColdPhase, 'Prev, 'U>, [<InlineIfLambda>] handler: exn -> EditableStep<ColdPhase, 'Prev, 'U>)
        : EditableStep<'Phase, 'Prev, 'U> =
        EditableRunner.TryWithStep (body, handler)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally
        ([<InlineIfLambda>] body: unit -> EditableStep<ColdPhase, 'Prev, 'U>, [<InlineIfLambda>] compensation: unit -> unit)
        : EditableStep<'Phase, 'Prev, 'U> =
        EditableRunner.TryFinallyStep (body, compensation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using
        (resource: 'D, [<InlineIfLambda>] body: 'D -> EditableStep<ColdPhase, 'Prev, 'U>)
        : EditableStep<'Phase, 'Prev, 'U> when 'D :> IDisposable =
        EditableRunner.UsingStep (resource, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> EditableStep<ColdPhase, 'Prev, unit>) : EditableStep<'Phase, 'Prev, unit> =
        EditableRunner.ForSeqStep (sequence, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Signal<'A>, source2: Signal<'B>) : MergedSignals<'A, 'B> =
        MergedSignals<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Memo<'A>, source2: Memo<'B>) : MergedMemos<'A, 'B> =
        MergedMemos<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn<'S, 'K, 'Prev, 'U when 'S :> IReactive<'K>>(source: 'S, f: 'K -> 'U) : EditableStep<BoundPhase, 'Prev, 'U> =
        EditableRunner.BindReturnReactive<'S, 'K, 'Prev, 'U>(source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(_token: DraftPreviousToken, f: 'U voption -> 'U) : EditableStep<'Phase, WithPrev, 'U> =
        EditableRunner.BindReturnPrevVal (InternalCeState.ReadPrevious<'U>(), f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(token: DraftPreviousOrToken<'U>, f: 'U -> 'U) : EditableStep<'Phase, WithPrev, 'U> =
        EditableRunner.BindReturnPrevVal (InternalCeState.ReadPreviousOr token.Seed, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'S, 'K, 'Phase, 'Prev, 'U when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> EditableStep<'Phase, 'Prev, 'U>)
        : EditableStep<BoundPhase, 'Prev, 'U> =
        EditableRunner.BindReactive<'S, 'K, 'Phase, 'Prev, 'U>(source, continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind
        (_token: DraftPreviousToken, continuation: 'U voption -> EditableStep<'Phase, 'InnerPrev, 'U>)
        : EditableStep<'Phase, WithPrev, 'U> =
        EditableRunner.BindPrevVal (ValueNone, InternalCeState.ReadPrevious<'U>, continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind
        (token: DraftPreviousOrToken<'U>, continuation: 'U -> EditableStep<'Phase, 'InnerPrev, 'U>)
        : EditableStep<'Phase, WithPrev, 'U> =
        let seed = token.Seed
        EditableRunner.BindPrevVal (seed, (fun () -> InternalCeState.ReadPreviousOr seed), continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> EditableStep<ColdPhase, 'Prev, 'U>) : Editable<'U> =
        EditableRunner.EvalCold (d, true)

/// <summary>Computation expression builder producing <c>Boundary&lt;'U&gt;</c> suspense/error boundaries.</summary>
/// <remarks>
/// Catches <c>NotReadyException</c> (<c>pending</c>) and/or exceptions (<c>failed</c>) from tracked Phase-1
/// <c>let! ... and! ...</c> reads in <c>O(1)</c>, running Phase 2 untracked inside an owning scope (optional <c>comparer</c>).
/// </remarks>
[<Sealed>]
type BoundaryBuilder() =
    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Yield(_: unit) : BoundaryHeader<NoPending, NoFailed, NoCmp> =
        BoundaryHeader<NoPending, NoFailed, NoCmp>(NoPending (), NoFailed (), NoCmp ())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : BoundaryStep<'Phase, unit> =
        BoundaryInline ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'U) : BoundaryStep<'Phase, 'U> =
        BoundaryInline value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'T) : unit -> 'T = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine
        (first: BoundaryStep<ColdPhase, unit>, [<InlineIfLambda>] second: unit -> BoundaryStep<ColdPhase, 'U>)
        : BoundaryStep<'Phase, 'U> =
        BoundaryDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                first.EvalValue ()
                (second ()).EvalValue()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While
        ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> BoundaryStep<ColdPhase, unit>)
        : BoundaryStep<'Phase, unit> =
        BoundaryDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                while guard () do
                    (body ()).EvalValue()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith
        ([<InlineIfLambda>] body: unit -> BoundaryStep<ColdPhase, 'U>, [<InlineIfLambda>] handler: exn -> BoundaryStep<ColdPhase, 'U>)
        : BoundaryStep<'Phase, 'U> =
        BoundaryDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                try
                    (body ()).EvalValue()
                with ex ->
                    CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalValue())
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally
        ([<InlineIfLambda>] body: unit -> BoundaryStep<ColdPhase, 'U>, [<InlineIfLambda>] compensation: unit -> unit)
        : BoundaryStep<'Phase, 'U> =
        BoundaryDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                try
                    (body ()).EvalValue()
                finally
                    compensation ()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using
        (resource: 'D, [<InlineIfLambda>] body: 'D -> BoundaryStep<ColdPhase, 'U>)
        : BoundaryStep<'Phase, 'U> when 'D :> IDisposable =
        BoundaryRunner.UsingStep (resource, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For
        (header: BoundaryHeader<'Pend, 'Fail, 'Cmp>, [<InlineIfLambda>] body: unit -> BoundaryStep<'Phase, 'U>)
        : ConfiguredBoundary<'Pend, 'Fail, 'Cmp, 'Phase, 'U> =
        ConfiguredBoundary<'Pend, 'Fail, 'Cmp, 'Phase, 'U>(header, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> BoundaryStep<ColdPhase, unit>) : BoundaryStep<'Phase, unit> =
        BoundaryDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                for item in sequence do
                    (body item).EvalValue()
        )

    /// <summary>Catches <c>NotReadyException</c> inside the boundary body using <c>fallback</c>.</summary>
    [<CustomOperation("pending")>]
    member inline _.Pending
        (header: BoundaryHeader<NoPending, 'Fail, 'Cmp>, fallback: 'U voption -> 'U)
        : BoundaryHeader<WithPending<'U>, 'Fail, 'Cmp> =
        if isNull (box fallback) then
            nullArg (nameof fallback)

        BoundaryHeader<WithPending<'U>, 'Fail, 'Cmp>(WithPending<'U> fallback, header.Fail, header.Cmp)

    /// <summary>Catches exceptions raised by the boundary body using <c>recover</c>.</summary>
    [<CustomOperation("failed")>]
    member inline _.Failed
        (header: BoundaryHeader<'Pend, NoFailed, 'Cmp>, recover: exn -> 'U voption -> 'U)
        : BoundaryHeader<'Pend, WithFailed<'U>, 'Cmp> =
        if isNull (box recover) then
            nullArg (nameof recover)

        BoundaryHeader<'Pend, WithFailed<'U>, 'Cmp>(header.Pend, WithFailed<'U> recover, header.Cmp)

    /// <summary>Overrides the output cutoff equality comparer on the resulting boundary.</summary>
    [<CustomOperation("comparer")>]
    member inline _.Comparer
        (header: BoundaryHeader<'Pend, 'Fail, NoCmp>, comparer: IEqualityComparer<'U>)
        : BoundaryHeader<'Pend, 'Fail, WithCmp<'U>> =
        if isNull (box comparer) then
            nullArg (nameof comparer)

        BoundaryHeader<'Pend, 'Fail, WithCmp<'U>>(header.Pend, header.Fail, WithCmp<'U> comparer)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Signal<'A>, source2: Signal<'B>) : MergedSignals<'A, 'B> =
        MergedSignals<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Memo<'A>, source2: Memo<'B>) : MergedMemos<'A, 'B> =
        MergedMemos<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn<'S, 'K, 'U when 'S :> IReactive<'K>>(source: 'S, f: 'K -> 'U) : BoundaryStep<BoundPhase, 'U> =
        BoundaryRunner.BindReturnReactive<'S, 'K, 'U>(source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'S, 'K, 'Phase, 'U when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> BoundaryStep<'Phase, 'U>)
        : BoundaryStep<BoundPhase, 'U> =
        BoundaryRunner.BindReactive<'S, 'K, 'Phase, 'U>(source, continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredBoundary<WithPending<'U>, NoFailed, NoCmp, ColdPhase, 'U>) : Boundary<'U> =
        let cfg = d ()
        BoundaryRunner.EvalCold (cfg.Body, ValueSome cfg.Header.Pend.OnPending, ValueNone, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredBoundary<NoPending, WithFailed<'U>, NoCmp, ColdPhase, 'U>) : Boundary<'U> =
        let cfg = d ()
        BoundaryRunner.EvalCold (cfg.Body, ValueNone, ValueSome cfg.Header.Fail.OnFailed, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredBoundary<WithPending<'U>, WithFailed<'U>, NoCmp, ColdPhase, 'U>) : Boundary<'U> =
        let cfg = d ()
        BoundaryRunner.EvalCold (cfg.Body, ValueSome cfg.Header.Pend.OnPending, ValueSome cfg.Header.Fail.OnFailed, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredBoundary<WithPending<'U>, NoFailed, WithCmp<'U>, ColdPhase, 'U>) : Boundary<'U> =
        let cfg = d ()
        BoundaryRunner.EvalCold (cfg.Body, ValueSome cfg.Header.Pend.OnPending, ValueNone, ValueSome cfg.Header.Cmp.Comparer)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredBoundary<NoPending, WithFailed<'U>, WithCmp<'U>, ColdPhase, 'U>) : Boundary<'U> =
        let cfg = d ()
        BoundaryRunner.EvalCold (cfg.Body, ValueNone, ValueSome cfg.Header.Fail.OnFailed, ValueSome cfg.Header.Cmp.Comparer)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredBoundary<WithPending<'U>, WithFailed<'U>, WithCmp<'U>, ColdPhase, 'U>) : Boundary<'U> =
        let cfg = d ()
        BoundaryRunner.EvalCold (cfg.Body, ValueSome cfg.Header.Pend.OnPending, ValueSome cfg.Header.Fail.OnFailed, ValueSome cfg.Header.Cmp.Comparer)

/// <summary>
/// Computation expression builder producing per-key projection readers <c>unit -&gt; 'V</c> without extra node allocations.
/// </summary>
/// <remarks>
/// Compiles per-key <c>let! ... and! ...</c> reads of row item thunks (<c>unit -&gt; 'A</c>) and <c>IReactive&lt;'A&gt;</c>
/// sources into a <c>0</c>-node <c>unit -&gt; 'V</c> reader for <c>createProjectionWith</c> and <c>Projection.mapWith</c>,
/// running Phase 2 untracked (<c>O(1)</c> per demanded row).
/// </remarks>
[<Sealed>]
type RowBuilder() =
    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : RowStep<'Phase, unit> =
        RowReadyVal ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'V) : RowStep<'Phase, 'V> =
        RowReadyVal value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'T) : unit -> 'T = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine(first: RowStep<ColdPhase, unit>, [<InlineIfLambda>] second: unit -> RowStep<ColdPhase, 'V>) : RowStep<'Phase, 'V> =
        RowThunk (fun () ->
            first.EvalValue ()
            (second ()).EvalValue())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> RowStep<ColdPhase, unit>) : RowStep<'Phase, unit> =
        RowThunk (fun () ->
            while guard () do
                (body ()).EvalValue())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith
        ([<InlineIfLambda>] body: unit -> RowStep<ColdPhase, 'V>, [<InlineIfLambda>] handler: exn -> RowStep<ColdPhase, 'V>)
        : RowStep<'Phase, 'V> =
        RowThunk (fun () ->
            try
                (body ()).EvalValue()
            with ex ->
                CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalValue()))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally
        ([<InlineIfLambda>] body: unit -> RowStep<ColdPhase, 'V>, [<InlineIfLambda>] compensation: unit -> unit)
        : RowStep<'Phase, 'V> =
        RowThunk (fun () ->
            try
                (body ()).EvalValue()
            finally
                compensation ())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using(resource: 'D, [<InlineIfLambda>] body: 'D -> RowStep<ColdPhase, 'V>) : RowStep<'Phase, 'V> when 'D :> IDisposable =
        RowThunk (fun () -> CeRuntime.RunUsing (resource, fun () -> (body resource).EvalValue()))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> RowStep<ColdPhase, unit>) : RowStep<'Phase, unit> =
        RowThunk (fun () ->
            for item in sequence do
                (body item).EvalValue())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: unit -> 'A, source2: unit -> 'B) : RowPair<RowFn<'A>, RowFn<'B>, 'A, 'B> =
        RowPair<RowFn<'A>, RowFn<'B>, 'A, 'B>(RowFn<'A> source1, RowFn<'B> source2, Unchecked.defaultof<Graph>)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'A, 'S2, 'B when 'S2 :> IReactive<'B>>
        (source1: unit -> 'A, source2: 'S2)
        : RowPair<RowFn<'A>, RowReactive<'S2, 'B>, 'A, 'B> =
        let g = CeRuntime.RowSourceGraph<'S2, 'B> source2
        RowPair<RowFn<'A>, RowReactive<'S2, 'B>, 'A, 'B>(RowFn<'A> source1, RowReactive<'S2, 'B>(source2, g), g)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'S1, 'A, 'B when 'S1 :> IReactive<'A>>
        (source1: 'S1, source2: unit -> 'B)
        : RowPair<RowReactive<'S1, 'A>, RowFn<'B>, 'A, 'B> =
        let g = CeRuntime.RowSourceGraph<'S1, 'A> source1
        RowPair<RowReactive<'S1, 'A>, RowFn<'B>, 'A, 'B>(RowReactive<'S1, 'A>(source1, g), RowFn<'B> source2, g)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
        (source1: 'S1, source2: 'S2)
        : RowPair<RowReactive<'S1, 'A>, RowReactive<'S2, 'B>, 'A, 'B> =
        let g = CeRuntime.RowSameReactiveGraph<'S1, 'S2, 'A, 'B>(source1, source2)
        RowPair<RowReactive<'S1, 'A>, RowReactive<'S2, 'B>, 'A, 'B>(RowReactive<'S1, 'A>(source1, g), RowReactive<'S2, 'B>(source2, g), g)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'A, 'I1, 'I2, 'B1, 'B2 when 'I1 :> IRowInput<'B1> and 'I2 :> IRowInput<'B2>>
        (source1: unit -> 'A, source2: RowPair<'I1, 'I2, 'B1, 'B2>)
        : RowPair<RowFn<'A>, RowPair<'I1, 'I2, 'B1, 'B2>, 'A, struct ('B1 * 'B2)> =
        RowPair<RowFn<'A>, RowPair<'I1, 'I2, 'B1, 'B2>, 'A, struct ('B1 * 'B2)>(RowFn<'A> source1, source2, source2.Graph)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'S1, 'A, 'I1, 'I2, 'B1, 'B2 when 'S1 :> IReactive<'A> and 'I1 :> IRowInput<'B1> and 'I2 :> IRowInput<'B2>>
        (source1: 'S1, source2: RowPair<'I1, 'I2, 'B1, 'B2>)
        : RowPair<RowReactive<'S1, 'A>, RowPair<'I1, 'I2, 'B1, 'B2>, 'A, struct ('B1 * 'B2)> =
        let g1 = CeRuntime.RowSourceGraph<'S1, 'A> source1
        let g = CeRuntime.CombineGraphs (g1, source2.Graph)
        RowPair<RowReactive<'S1, 'A>, RowPair<'I1, 'I2, 'B1, 'B2>, 'A, struct ('B1 * 'B2)>(RowReactive<'S1, 'A>(source1, g1), source2, g)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'I1, 'I2, 'A1, 'A2, 'B when 'I1 :> IRowInput<'A1> and 'I2 :> IRowInput<'A2>>
        (source1: RowPair<'I1, 'I2, 'A1, 'A2>, source2: unit -> 'B)
        : RowPair<RowPair<'I1, 'I2, 'A1, 'A2>, RowFn<'B>, struct ('A1 * 'A2), 'B> =
        RowPair<RowPair<'I1, 'I2, 'A1, 'A2>, RowFn<'B>, struct ('A1 * 'A2), 'B>(source1, RowFn<'B> source2, source1.Graph)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'I1, 'I2, 'A1, 'A2, 'S2, 'B when 'I1 :> IRowInput<'A1> and 'I2 :> IRowInput<'A2> and 'S2 :> IReactive<'B>>
        (source1: RowPair<'I1, 'I2, 'A1, 'A2>, source2: 'S2)
        : RowPair<RowPair<'I1, 'I2, 'A1, 'A2>, RowReactive<'S2, 'B>, struct ('A1 * 'A2), 'B> =
        let g2 = CeRuntime.RowSourceGraph<'S2, 'B> source2
        let g = CeRuntime.CombineGraphs (source1.Graph, g2)
        RowPair<RowPair<'I1, 'I2, 'A1, 'A2>, RowReactive<'S2, 'B>, struct ('A1 * 'A2), 'B>(source1, RowReactive<'S2, 'B>(source2, g2), g)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'I1, 'I2, 'A1, 'A2, 'J1, 'J2, 'B1, 'B2
        when 'I1 :> IRowInput<'A1> and 'I2 :> IRowInput<'A2> and 'J1 :> IRowInput<'B1> and 'J2 :> IRowInput<'B2>>
        (source1: RowPair<'I1, 'I2, 'A1, 'A2>, source2: RowPair<'J1, 'J2, 'B1, 'B2>)
        : RowPair<RowPair<'I1, 'I2, 'A1, 'A2>, RowPair<'J1, 'J2, 'B1, 'B2>, struct ('A1 * 'A2), struct ('B1 * 'B2)> =
        let g = CeRuntime.CombineGraphs (source1.Graph, source2.Graph)
        RowPair<RowPair<'I1, 'I2, 'A1, 'A2>, RowPair<'J1, 'J2, 'B1, 'B2>, struct ('A1 * 'A2), struct ('B1 * 'B2)>(source1, source2, g)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(source: unit -> 'A, f: 'A -> 'V) : RowStep<BoundPhase, 'V> =
        let v = CeRuntime.ReadRowFnTracked source
        RowReadyVal (CeRuntime.RunUntrackedRowArg (Unchecked.defaultof<Graph>, f, v))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn<'S, 'A, 'V when 'S :> IReactive<'A>>(source: 'S, f: 'A -> 'V) : RowStep<BoundPhase, 'V> =
        let v = CeRuntime.ReadCeTracked<'S, 'A> source
        RowReadyVal (CeRuntime.RunUntrackedRowArg (source.Graph, f, v))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn<'I1, 'I2, 'A, 'B, 'V when 'I1 :> IRowInput<'A> and 'I2 :> IRowInput<'B>>
        (source: RowPair<'I1, 'I2, 'A, 'B>, f: struct ('A * 'B) -> 'V)
        : RowStep<BoundPhase, 'V> =
        let g = source.Graph

        let v =
            CeRuntime.ReadRowInputTracked<RowPair<'I1, 'I2, 'A, 'B>, struct ('A * 'B)>(g, source)

        RowReadyVal (CeRuntime.RunUntrackedRowArg (g, f, v))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind(source: unit -> 'A, continuation: 'A -> RowStep<'Phase, 'V>) : RowStep<BoundPhase, 'V> =
        let v = CeRuntime.ReadRowFnTracked source
        RowReadyVal (RowStep<'Phase, 'V>.RunCont(Unchecked.defaultof<Graph>, v, continuation))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'S, 'A, 'Phase, 'V when 'S :> IReactive<'A>>(source: 'S, continuation: 'A -> RowStep<'Phase, 'V>) : RowStep<BoundPhase, 'V> =
        let v = CeRuntime.ReadCeTracked<'S, 'A> source
        RowReadyVal (RowStep<'Phase, 'V>.RunCont(source.Graph, v, continuation))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'I1, 'I2, 'A, 'B, 'Phase, 'V when 'I1 :> IRowInput<'A> and 'I2 :> IRowInput<'B>>
        (source: RowPair<'I1, 'I2, 'A, 'B>, continuation: struct ('A * 'B) -> RowStep<'Phase, 'V>)
        : RowStep<BoundPhase, 'V> =
        let g = source.Graph

        let v =
            CeRuntime.ReadRowInputTracked<RowPair<'I1, 'I2, 'A, 'B>, struct ('A * 'B)>(g, source)

        RowReadyVal (RowStep<'Phase, 'V>.RunCont(g, v, continuation))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> RowStep<ColdPhase, 'V>) : unit -> 'V =
        fun () -> CeRuntime.EvalRow (fun () -> (d ()).EvalValue())

/// <summary>
/// Two-phase computation expression builder producing <c>AsyncMemo&lt;'U&gt;</c> nodes with compile-time static/dynamic
/// dispatch.
/// </summary>
/// <remarks>
/// Phase-1 <c>let! ... and! ...</c> reactive binds compile to static <c>AsyncMemo.CreateOn</c> in <c>O(1)</c> without
/// <c>graph.Activate ()</c>, launching Phase-2 <c>Task</c>/<c>ValueTask</c> flights untracked. Supports <c>owning</c>,
/// <c>policy</c>, <c>comparer</c>, and <c>debounce</c>/<c>throttle*</c> headers.
/// </remarks>
[<Sealed>]
type AsyncMemoBuilder() =
    /// <summary>Context token bound via <c>let! prev = asyncMemo.previous</c> for <c>Previous&lt;'U&gt;</c>.</summary>
    member inline _.previous: AsyncPreviousToken = AsyncPreviousToken ()

    /// <summary>Context token bound via <c>let! ct = asyncMemo.cancellationToken</c> for the flight <c>CancellationToken</c>.</summary>
    member inline _.cancellationToken: AsyncCancellationToken = AsyncCancellationToken ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Yield(_: unit) : AsyncHeader<PureMode, AsyncOpts<DefaultPolicy, NoCmp>, NoTiming> =
        AsyncHeader<PureMode, AsyncOpts<DefaultPolicy, NoCmp>, NoTiming>(AsyncOpts<DefaultPolicy, NoCmp>(DefaultPolicy (), NoCmp ()), NoTiming ())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : AsyncStep<'Leaf, 'Phase, unit> =
        AsyncInline ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'U) : AsyncStep<'Leaf, 'Phase, 'U> =
        AsyncInline value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.ReturnFrom(value: Task<'U>) : AsyncStep<'Leaf, 'Phase, 'U> =
        AsyncRunner.ReturnTask value

#if !FABLE_COMPILER
    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.ReturnFrom(value: ValueTask<'U>) : AsyncStep<'Leaf, 'Phase, 'U> =
        AsyncRunner.ReturnValueTask value
#endif

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'T) : unit -> 'T = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine
        (first: AsyncStep<IsLeaf, 'P1, unit>, [<InlineIfLambda>] second: unit -> AsyncStep<IsLeaf, 'P2, 'U>)
        : AsyncStep<'OutLeaf, 'OutPhase, 'U> =
        AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> AsyncRunner.EvalCombine (first, second, prev, ct))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While
        ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> AsyncStep<IsLeaf, 'P, unit>)
        : AsyncStep<'OutLeaf, 'OutPhase, unit> =
        AsyncDynamic (Unchecked.defaultof<Graph>, fun _ ct -> AsyncRunner.EvalWhile (guard, body, ct))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith
        ([<InlineIfLambda>] body: unit -> AsyncStep<IsLeaf, 'P1, 'U>, [<InlineIfLambda>] handler: exn -> AsyncStep<IsLeaf, 'P2, 'U>)
        : AsyncStep<'OutLeaf, 'OutPhase, 'U> =
        AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> AsyncRunner.EvalTryWith (body, handler, prev, ct))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally
        ([<InlineIfLambda>] body: unit -> AsyncStep<IsLeaf, 'P, 'U>, [<InlineIfLambda>] compensation: unit -> unit)
        : AsyncStep<'OutLeaf, 'OutPhase, 'U> =
        AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> AsyncRunner.EvalTryFinally (body, compensation, prev, ct))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using
        (resource: 'D, [<InlineIfLambda>] body: 'D -> AsyncStep<IsLeaf, 'P, 'U>)
        : AsyncStep<'OutLeaf, 'OutPhase, 'U> when 'D :> IDisposable =
        AsyncRunner.UsingStep (resource, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For
        (header: AsyncHeader<'Mode, 'Pol, 'Timing>, [<InlineIfLambda>] body: unit -> AsyncStep<'Leaf, 'Phase, 'U>)
        : ConfiguredAsync<'Mode, 'Pol, 'Timing, 'Leaf, 'Phase, 'U> =
        ConfiguredAsync<'Mode, 'Pol, 'Timing, 'Leaf, 'Phase, 'U>(header, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> AsyncStep<IsLeaf, 'P, unit>) : AsyncStep<'OutLeaf, 'OutPhase, unit> =
        AsyncDynamic (Unchecked.defaultof<Graph>, fun _ ct -> AsyncRunner.EvalForSeq (sequence, body, ct))

    /// <summary>Allows the Phase-2 computation up to its first await to own child reactive nodes and cleanups.</summary>
    [<CustomOperation("owning")>]
    member inline _.Owning(header: AsyncHeader<PureMode, 'Pol, 'Timing>) : AsyncHeader<OwningMode, 'Pol, 'Timing> =
        AsyncHeader<OwningMode, 'Pol, 'Timing>(header.Pol, header.Timing)

    /// <summary>Configures the concurrency policy applied when Phase 1 changes while a flight is active.</summary>
    [<CustomOperation("policy")>]
    member inline _.Policy
        (header: AsyncHeader<'Mode, AsyncOpts<DefaultPolicy, 'Cmp>, 'Timing>, policy: FlightPolicy)
        : AsyncHeader<'Mode, AsyncOpts<ExplicitPolicy, 'Cmp>, 'Timing> =
        AsyncHeader<'Mode, AsyncOpts<ExplicitPolicy, 'Cmp>, 'Timing>(
            AsyncOpts<ExplicitPolicy, 'Cmp>(ExplicitPolicy policy, header.Pol.Cmp),
            header.Timing
        )

    /// <summary>Overrides the settled-value cutoff equality comparer on the resulting async memo.</summary>
    [<CustomOperation("comparer")>]
    member inline _.Comparer
        (header: AsyncHeader<'Mode, AsyncOpts<'Pol, NoCmp>, 'Timing>, comparer: IEqualityComparer<'U>)
        : AsyncHeader<'Mode, AsyncOpts<'Pol, WithCmp<'U>>, 'Timing> =
        if isNull (box comparer) then
            nullArg (nameof comparer)

        AsyncHeader<'Mode, AsyncOpts<'Pol, WithCmp<'U>>, 'Timing>(AsyncOpts<'Pol, WithCmp<'U>>(header.Pol.Pol, WithCmp<'U> comparer), header.Timing)

    /// <summary>Debounces the Phase-1 reactive key by <c>delay</c> before launching flights.</summary>
    [<CustomOperation("debounce")>]
    member inline _.Debounce(header: AsyncHeader<'Mode, 'Pol, NoTiming>, delay: TimeSpan) : AsyncHeader<'Mode, 'Pol, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (delay, nameof delay)
        AsyncHeader<'Mode, 'Pol, TimedSpec<NoClock>>(header.Pol, TimedSpec<NoClock>(0, delay, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (leading + trailing) before launching flights.</summary>
    [<CustomOperation("throttle")>]
    member inline _.Throttle(header: AsyncHeader<'Mode, 'Pol, NoTiming>, interval: TimeSpan) : AsyncHeader<'Mode, 'Pol, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        AsyncHeader<'Mode, 'Pol, TimedSpec<NoClock>>(header.Pol, TimedSpec<NoClock>(3, interval, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (leading edge only) before launching flights.</summary>
    [<CustomOperation("throttleFirst")>]
    member inline _.ThrottleFirst(header: AsyncHeader<'Mode, 'Pol, NoTiming>, interval: TimeSpan) : AsyncHeader<'Mode, 'Pol, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        AsyncHeader<'Mode, 'Pol, TimedSpec<NoClock>>(header.Pol, TimedSpec<NoClock>(1, interval, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (trailing edge only) before launching flights.</summary>
    [<CustomOperation("throttleLast")>]
    member inline _.ThrottleLast(header: AsyncHeader<'Mode, 'Pol, NoTiming>, interval: TimeSpan) : AsyncHeader<'Mode, 'Pol, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        AsyncHeader<'Mode, 'Pol, TimedSpec<NoClock>>(header.Pol, TimedSpec<NoClock>(2, interval, TimedClock.system))

    /// <summary>Overrides the <c>TimedClock</c> used by the Phase-1 timing gate.</summary>
    [<CustomOperation("clock")>]
    member inline _.Clock(header: AsyncHeader<'Mode, 'Pol, TimedSpec<NoClock>>, clock: TimedClock) : AsyncHeader<'Mode, 'Pol, TimedSpec<HasClock>> =
        CeRuntime.ValidateClock clock
        let cfg = header.Timing.Config
        AsyncHeader<'Mode, 'Pol, TimedSpec<HasClock>>(header.Pol, TimedSpec<HasClock>(cfg.Mode, cfg.Duration, clock))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Signal<'A>, source2: Signal<'B>) : MergedSignals<'A, 'B> =
        MergedSignals<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Memo<'A>, source2: Memo<'B>) : MergedMemos<'A, 'B> =
        MergedMemos<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn<'S, 'K, 'Key, 'U when 'S :> IReactive<'K>>(source: 'S, f: 'K -> 'U) : AsyncStep<NotLeaf<'Key>, BoundPhase, 'U> =
        AsyncRunner.BindReturnReactive<'S, 'K, 'Key, 'U>(source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(_token: AsyncPreviousToken, f: Previous<'U> -> 'U) : AsyncStep<'Leaf, 'Phase, 'U> =
        AsyncDynamic (Unchecked.defaultof<Graph>, fun prev _ -> AsyncEvalSync (f prev))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(_token: AsyncCancellationToken, f: CancellationToken -> 'U) : AsyncStep<'Leaf, 'Phase, 'U> =
        AsyncDynamic (Unchecked.defaultof<Graph>, fun _ ct -> AsyncEvalSync (f ct))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(source: Task<'A>, f: 'A -> 'U) : AsyncStep<'OutLeaf, 'OutPhase, 'U> =
        AsyncDynamic (Unchecked.defaultof<Graph>, fun _ _ -> AsyncRunner.EvalBindTaskReturn (source, f))

#if !FABLE_COMPILER
    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(source: ValueTask<'A>, f: 'A -> 'U) : AsyncStep<'OutLeaf, 'OutPhase, 'U> =
        AsyncDynamic (Unchecked.defaultof<Graph>, fun _ _ -> AsyncRunner.EvalBindValueTaskReturn (source, f))
#endif

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'S, 'K, 'Key, 'U when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> AsyncStep<IsLeaf, ColdPhase, 'U>)
        : AsyncStep<NotLeaf<'Key>, BoundPhase, 'U> =
        AsyncRunner.BindReactiveStatic<'S, 'K, 'Key, 'U>(source, continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind(_token: AsyncPreviousToken, continuation: Previous<'U> -> AsyncStep<'Leaf, 'Phase, 'U>) : AsyncStep<'Leaf, 'Phase, 'U> =
        AsyncRunner.BindPrevious continuation

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind
        (_token: AsyncCancellationToken, continuation: CancellationToken -> AsyncStep<'Leaf, 'Phase, 'U>)
        : AsyncStep<'Leaf, 'Phase, 'U> =
        AsyncRunner.BindCancellationToken continuation

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind(source: Task<'A>, continuation: 'A -> AsyncStep<IsLeaf, ColdPhase, 'U>) : AsyncStep<'OutLeaf, 'OutPhase, 'U> =
        AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> AsyncRunner.EvalBindTask (source, continuation, prev, ct))

#if !FABLE_COMPILER
    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind(source: ValueTask<'A>, continuation: 'A -> AsyncStep<IsLeaf, ColdPhase, 'U>) : AsyncStep<'OutLeaf, 'OutPhase, 'U> =
        AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> AsyncRunner.EvalBindValueTask (source, continuation, prev, ct))
#endif

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> AsyncStep<'Leaf, ColdPhase, 'U>) : AsyncMemo<'U> =
        AsyncRunner.EvalCold (d, false, ValueNone, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredAsync<PureMode, AsyncOpts<DefaultPolicy, NoCmp>, NoTiming, 'Leaf, ColdPhase, 'U>) : AsyncMemo<'U> =
        AsyncRunner.EvalCold ((fun () -> (d ()).Body()), false, ValueNone, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredAsync<OwningMode, AsyncOpts<DefaultPolicy, NoCmp>, NoTiming, 'Leaf, ColdPhase, 'U>) : AsyncMemo<'U> =
        AsyncRunner.EvalCold ((fun () -> (d ()).Body()), true, ValueNone, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredAsync<PureMode, AsyncOpts<ExplicitPolicy, NoCmp>, NoTiming, 'Leaf, ColdPhase, 'U>) : AsyncMemo<'U> =
        let cfg = d ()
        AsyncRunner.EvalCold (cfg.Body, false, ValueSome cfg.Header.Pol.Pol.Policy, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredAsync<OwningMode, AsyncOpts<ExplicitPolicy, NoCmp>, NoTiming, 'Leaf, ColdPhase, 'U>) : AsyncMemo<'U> =
        let cfg = d ()
        AsyncRunner.EvalCold (cfg.Body, true, ValueSome cfg.Header.Pol.Pol.Policy, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredAsync<PureMode, AsyncOpts<DefaultPolicy, WithCmp<'U>>, NoTiming, 'Leaf, ColdPhase, 'U>) : AsyncMemo<'U> =
        let cfg = d ()
        AsyncRunner.EvalCold (cfg.Body, false, ValueNone, ValueSome cfg.Header.Pol.Cmp.Comparer)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run
        (d: unit -> ConfiguredAsync<OwningMode, AsyncOpts<DefaultPolicy, WithCmp<'U>>, NoTiming, 'Leaf, ColdPhase, 'U>)
        : AsyncMemo<'U> =
        let cfg = d ()
        AsyncRunner.EvalCold (cfg.Body, true, ValueNone, ValueSome cfg.Header.Pol.Cmp.Comparer)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run
        (d: unit -> ConfiguredAsync<PureMode, AsyncOpts<ExplicitPolicy, WithCmp<'U>>, NoTiming, 'Leaf, ColdPhase, 'U>)
        : AsyncMemo<'U> =
        let cfg = d ()
        AsyncRunner.EvalCold (cfg.Body, false, ValueSome cfg.Header.Pol.Pol.Policy, ValueSome cfg.Header.Pol.Cmp.Comparer)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run
        (d: unit -> ConfiguredAsync<OwningMode, AsyncOpts<ExplicitPolicy, WithCmp<'U>>, NoTiming, 'Leaf, ColdPhase, 'U>)
        : AsyncMemo<'U> =
        let cfg = d ()
        AsyncRunner.EvalCold (cfg.Body, true, ValueSome cfg.Header.Pol.Pol.Policy, ValueSome cfg.Header.Pol.Cmp.Comparer)

    [<CompilerMessage("Timing operations ('debounce', 'throttle', 'throttleFirst', 'throttleLast') require a reactive Phase-1 'let!' bind.",
                      10401,
                      IsError = true);
      EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(_d: unit -> ConfiguredAsync<'Mode, 'Pol, TimedSpec<'Clk>, 'Leaf, ColdPhase, 'U>) : AsyncMemo<'U> =
        invalidOp "Timing operations require a reactive Phase-1 'let!' bind."

/// <summary>Two-phase computation expression builder producing <c>StreamMemo&lt;'U&gt;</c> nodes.</summary>
/// <remarks>
/// Phase-1 <c>let! ... and! ...</c> reactive binds compile to static <c>StreamMemo.CreateOn</c>/<c>CreateFoldOn</c> in
/// <c>O(1)</c> without <c>graph.Activate ()</c>, running Phase-2 stream setup untracked. Supports <c>fold</c> and
/// <c>debounce</c>/<c>throttle*</c> headers.
/// </remarks>
[<Sealed>]
type StreamBuilder() =
    /// <summary>Context token bound via <c>let! ct = stream.cancellationToken</c> for the stream run <c>CancellationToken</c>.</summary>
    member inline _.cancellationToken: StreamCancellationToken = StreamCancellationToken ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Yield(_: unit) : StreamHeader<LatestMode, NoTiming> =
        StreamHeader<LatestMode, NoTiming>(LatestMode (), NoTiming ())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : StreamStep<'Leaf, 'Phase, unit> =
        StreamUnit

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(source: StreamSource<'T>) : StreamStep<'Leaf, 'Phase, 'T> =
        StreamReady source

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.ReturnFrom(source: StreamSource<'T>) : StreamStep<'Leaf, 'Phase, 'T> =
        StreamReady source

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'T) : unit -> 'T = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine
        (first: StreamStep<IsLeaf, 'P1, unit>, [<InlineIfLambda>] second: unit -> StreamStep<IsLeaf, 'P2, 'T>)
        : StreamStep<'OutLeaf, 'OutPhase, 'T> =
        StreamDynamic (
            Unchecked.defaultof<Graph>,
            fun ct ->
                first.EvalUnit ct
                (second ()).EvalResult(ct)
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While
        ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> StreamStep<IsLeaf, 'P, unit>)
        : StreamStep<'OutLeaf, 'OutPhase, unit> =
        StreamDynamic (
            Unchecked.defaultof<Graph>,
            fun ct ->
                while guard () do
                    (body ()).EvalUnit(ct)

                StreamEvalUnit
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith
        ([<InlineIfLambda>] body: unit -> StreamStep<IsLeaf, 'P1, 'T>, [<InlineIfLambda>] handler: exn -> StreamStep<IsLeaf, 'P2, 'T>)
        : StreamStep<'OutLeaf, 'OutPhase, 'T> =
        StreamDynamic (
            Unchecked.defaultof<Graph>,
            fun ct ->
                try
                    (body ()).EvalResult(ct)
                with ex ->
                    CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalResult(ct))
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally
        ([<InlineIfLambda>] body: unit -> StreamStep<IsLeaf, 'P, 'T>, [<InlineIfLambda>] compensation: unit -> unit)
        : StreamStep<'OutLeaf, 'OutPhase, 'T> =
        StreamDynamic (
            Unchecked.defaultof<Graph>,
            fun ct ->
                try
                    (body ()).EvalResult(ct)
                finally
                    compensation ()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using
        (resource: 'D, [<InlineIfLambda>] body: 'D -> StreamStep<IsLeaf, 'P, 'T>)
        : StreamStep<'OutLeaf, 'OutPhase, 'T> when 'D :> IDisposable =
        StreamRunner.UsingStep (resource, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For
        (header: StreamHeader<'Mode, 'Timing>, [<InlineIfLambda>] body: unit -> StreamStep<'Leaf, 'Phase, 'T>)
        : ConfiguredStream<'Mode, 'Timing, 'Leaf, 'Phase, 'T> =
        ConfiguredStream<'Mode, 'Timing, 'Leaf, 'Phase, 'T>(header, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For
        (sequence: seq<'TItem>, [<InlineIfLambda>] body: 'TItem -> StreamStep<IsLeaf, 'P, unit>)
        : StreamStep<'OutLeaf, 'OutPhase, unit> =
        StreamDynamic (
            Unchecked.defaultof<Graph>,
            fun ct ->
                for item in sequence do
                    (body item).EvalUnit(ct)

                StreamEvalUnit
        )

    /// <summary>Accumulates incoming stream items onto <c>seed</c> using <c>folder</c>, starting from <c>seed</c> on each stream restart.</summary>
    [<CustomOperation("fold")>]
    member inline _.Fold(header: StreamHeader<LatestMode, 'Timing>, seed: 'S, folder: 'S -> 'T -> 'S) : StreamHeader<FoldMode<'S, 'T>, 'Timing> =
        CeRuntime.RequireStreamFolder folder
        StreamHeader<FoldMode<'S, 'T>, 'Timing>(FoldMode<'S, 'T>(seed, folder), header.Timing)

    /// <summary>Debounces the Phase-1 reactive key by <c>delay</c> before starting stream subscriptions.</summary>
    [<CustomOperation("debounce")>]
    member inline _.Debounce(header: StreamHeader<'Mode, NoTiming>, delay: TimeSpan) : StreamHeader<'Mode, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (delay, nameof delay)
        StreamHeader<'Mode, TimedSpec<NoClock>>(header.Mode, TimedSpec<NoClock>(0, delay, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (leading + trailing) before starting stream subscriptions.</summary>
    [<CustomOperation("throttle")>]
    member inline _.Throttle(header: StreamHeader<'Mode, NoTiming>, interval: TimeSpan) : StreamHeader<'Mode, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        StreamHeader<'Mode, TimedSpec<NoClock>>(header.Mode, TimedSpec<NoClock>(3, interval, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (leading edge only) before starting stream subscriptions.</summary>
    [<CustomOperation("throttleFirst")>]
    member inline _.ThrottleFirst(header: StreamHeader<'Mode, NoTiming>, interval: TimeSpan) : StreamHeader<'Mode, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        StreamHeader<'Mode, TimedSpec<NoClock>>(header.Mode, TimedSpec<NoClock>(1, interval, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (trailing edge only) before starting stream subscriptions.</summary>
    [<CustomOperation("throttleLast")>]
    member inline _.ThrottleLast(header: StreamHeader<'Mode, NoTiming>, interval: TimeSpan) : StreamHeader<'Mode, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        StreamHeader<'Mode, TimedSpec<NoClock>>(header.Mode, TimedSpec<NoClock>(2, interval, TimedClock.system))

    /// <summary>Overrides the <c>TimedClock</c> used by the Phase-1 timing gate.</summary>
    [<CustomOperation("clock")>]
    member inline _.Clock(header: StreamHeader<'Mode, TimedSpec<NoClock>>, clock: TimedClock) : StreamHeader<'Mode, TimedSpec<HasClock>> =
        CeRuntime.ValidateClock clock
        let cfg = header.Timing.Config
        StreamHeader<'Mode, TimedSpec<HasClock>>(header.Mode, TimedSpec<HasClock>(cfg.Mode, cfg.Duration, clock))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Signal<'A>, source2: Signal<'B>) : MergedSignals<'A, 'B> =
        MergedSignals<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Memo<'A>, source2: Memo<'B>) : MergedMemos<'A, 'B> =
        MergedMemos<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn<'S, 'K, 'Key, 'T when 'S :> IReactive<'K>>
        (source: 'S, f: 'K -> StreamSource<'T>)
        : StreamStep<NotLeaf<'Key>, BoundPhase, 'T> =
        StreamRunner.BindReturnReactive<'S, 'K, 'Key, 'T>(source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(_token: StreamCancellationToken, f: CancellationToken -> StreamSource<'T>) : StreamStep<'Leaf, 'Phase, 'T> =
        StreamDynamic (Unchecked.defaultof<Graph>, fun ct -> StreamEvalSource (f ct))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'S, 'K, 'Key, 'T when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> StreamStep<IsLeaf, ColdPhase, 'T>)
        : StreamStep<NotLeaf<'Key>, BoundPhase, 'T> =
        StreamRunner.BindReactiveStatic<'S, 'K, 'Key, 'T>(source, continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind
        (_token: StreamCancellationToken, continuation: CancellationToken -> StreamStep<'Leaf, 'Phase, 'T>)
        : StreamStep<'Leaf, 'Phase, 'T> =
        StreamRunner.BindCancellationToken continuation

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> StreamStep<'Leaf, ColdPhase, 'T>) : StreamMemo<'T> =
        StreamRunner.EvalColdLatest d

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredStream<LatestMode, NoTiming, 'Leaf, ColdPhase, 'T>) : StreamMemo<'T> =
        StreamRunner.EvalColdLatest (fun () -> (d ()).Body())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredStream<FoldMode<'S, 'T>, NoTiming, 'Leaf, ColdPhase, 'T>) : StreamMemo<'S> =
        let cfg = d ()
        StreamRunner.EvalColdFold (cfg.Body, cfg.Header.Mode.Seed, cfg.Header.Mode.Folder)

    [<CompilerMessage("Timing operations ('debounce', 'throttle', 'throttleFirst', 'throttleLast') require a reactive Phase-1 'let!' bind.",
                      10401,
                      IsError = true);
      EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(_d: unit -> ConfiguredStream<'Mode, TimedSpec<'Clk>, 'Leaf, ColdPhase, 'T>) : StreamMemo<'T> =
        invalidOp "Timing operations require a reactive Phase-1 'let!' bind."

/// <summary>Computation expression builder producing <c>Signal&lt;'T&gt;</c> sources on the active <c>Graph</c>.</summary>
/// <remarks>
/// Resolves <c>Graph.Current</c> in <c>O(1)</c> (<c>O(1)</c> reads, <c>O(observers)</c> writes; optional <c>comparer</c>
/// header overrides write cutoff).
/// </remarks>
[<Sealed>]
type SignalBuilder() =
    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Yield(_: unit) : SignalHeader<NoCmp> =
        SignalHeader<NoCmp>(NoCmp ())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : unit = ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'T) : SignalResult<'T> =
        SignalResult<'T> value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.ReturnFrom(value: 'T) : SignalResult<'T> =
        SignalResult<'T> value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'Step) : unit -> 'Step = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine(first: unit, [<InlineIfLambda>] second: unit -> 'Step) : 'Step =
        first
        second ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> unit) : unit =
        while guard () do
            body ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith([<InlineIfLambda>] body: unit -> 'Step, [<InlineIfLambda>] handler: exn -> 'Step) : 'Step =
        try
            body ()
        with ex ->
            handler ex

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally([<InlineIfLambda>] body: unit -> 'Step, [<InlineIfLambda>] compensation: unit -> unit) : 'Step =
        try
            body ()
        finally
            compensation ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using<'D, 'Step when 'D :> IDisposable>(resource: 'D, [<InlineIfLambda>] body: 'D -> 'Step) : 'Step =
        CeRuntime.RunUsing (resource, fun () -> body resource)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(header: SignalHeader<'Cmp>, [<InlineIfLambda>] body: unit -> SignalResult<'T>) : ConfiguredSignal<'Cmp, 'T> =
        ConfiguredSignal<'Cmp, 'T>(header, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'Item>, [<InlineIfLambda>] body: 'Item -> unit) : unit =
        for item in sequence do
            body item

    /// <summary>Overrides the write cutoff equality comparer on the resulting signal.</summary>
    [<CustomOperation("comparer")>]
    member inline _.Comparer(_header: SignalHeader<NoCmp>, comparer: IEqualityComparer<'T>) : SignalHeader<WithCmp<'T>> =
        if isNull (box comparer) then
            nullArg (nameof comparer)

        SignalHeader<WithCmp<'T>>(WithCmp<'T> comparer)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> SignalResult<'T>) : Signal<'T> =
        CeRuntime.CreateSignal (fun () -> (d ()).Value)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredSignal<WithCmp<'T>, 'T>) : Signal<'T> =
        let cfg = d ()
        CeRuntime.CreateSignalWithCmp (cfg.Header.Cmp.Comparer, fun () -> (cfg.Body ()).Value)

/// <summary>Computation expression builder registering a <c>unit</c> cleanup action on the innermost enclosing scope.</summary>
/// <remarks>Registers a LIFO cleanup in <c>O(1)</c> (<c>onCleanup</c>), running untracked before re-run and at disposal.</remarks>
[<Sealed>]
type CleanupBuilder() =
    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : unit = ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> unit) : unit -> unit = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine(first: unit, [<InlineIfLambda>] second: unit -> unit) : unit =
        first
        second ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> unit) : unit =
        while guard () do
            body ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith([<InlineIfLambda>] body: unit -> unit, [<InlineIfLambda>] handler: exn -> unit) : unit =
        try
            body ()
        with ex ->
            handler ex

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally([<InlineIfLambda>] body: unit -> unit, [<InlineIfLambda>] compensation: unit -> unit) : unit =
        try
            body ()
        finally
            compensation ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using<'D when 'D :> IDisposable>(resource: 'D, [<InlineIfLambda>] body: 'D -> unit) : unit =
        CeRuntime.RunUsing (resource, fun () -> body resource)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'Item>, [<InlineIfLambda>] body: 'Item -> unit) : unit =
        for item in sequence do
            body item

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> unit) : unit =
        Api.onCleanup d

/// <summary>Computation expression builder deferring effect execution across grouped signal writes (<c>batch</c>).</summary>
/// <remarks>Enter overhead is <c>O(1)</c>; deferred passes and effects flush once when the outermost batch exits.</remarks>
[<Sealed>]
type BatchedBuilder() =
    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : unit = ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'T) : 'T = value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.ReturnFrom(value: 'T) : 'T = value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'T) : unit -> 'T = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine(first: unit, [<InlineIfLambda>] second: unit -> 'T) : 'T =
        first
        second ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> unit) : unit =
        while guard () do
            body ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith([<InlineIfLambda>] body: unit -> 'T, [<InlineIfLambda>] handler: exn -> 'T) : 'T =
        try
            body ()
        with ex ->
            handler ex

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally([<InlineIfLambda>] body: unit -> 'T, [<InlineIfLambda>] compensation: unit -> unit) : 'T =
        try
            body ()
        finally
            compensation ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using<'D, 'T when 'D :> IDisposable>(resource: 'D, [<InlineIfLambda>] body: 'D -> 'T) : 'T =
        CeRuntime.RunUsing (resource, fun () -> body resource)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'Item>, [<InlineIfLambda>] body: 'Item -> unit) : unit =
        for item in sequence do
            body item

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> 'T) : 'T =
        Api.batch d

/// <summary>Computation expression builder executing reads without recording reactive dependencies (<c>untrack</c>).</summary>
/// <remarks>Enter and restore run in <c>O(1)</c> without allocating a scope.</remarks>
[<Sealed>]
type UntrackedBuilder() =
    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : unit = ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'T) : 'T = value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.ReturnFrom(value: 'T) : 'T = value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'T) : unit -> 'T = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine(first: unit, [<InlineIfLambda>] second: unit -> 'T) : 'T =
        first
        second ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> unit) : unit =
        while guard () do
            body ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith([<InlineIfLambda>] body: unit -> 'T, [<InlineIfLambda>] handler: exn -> 'T) : 'T =
        try
            body ()
        with ex ->
            handler ex

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally([<InlineIfLambda>] body: unit -> 'T, [<InlineIfLambda>] compensation: unit -> unit) : 'T =
        try
            body ()
        finally
            compensation ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using<'D, 'T when 'D :> IDisposable>(resource: 'D, [<InlineIfLambda>] body: 'D -> 'T) : 'T =
        CeRuntime.RunUsing (resource, fun () -> body resource)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'Item>, [<InlineIfLambda>] body: 'Item -> unit) : unit =
        for item in sequence do
            body item

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> 'T) : 'T =
        Api.untrack d

/// <summary>Computation expression builder creating a nested disposable <c>Owner</c> scope (<c>createRoot</c>).</summary>
/// <remarks>
/// Allocates an <c>Owner</c> scope in <c>O(1)</c>, returning the <c>Owner</c> directly for <c>unit</c> bodies or <c>'T</c>
/// when <c>let! o = root.owner</c> and <c>return</c> are used.
/// </remarks>
[<Sealed>]
type RootBuilder() =
    /// <summary>Context token bound via <c>let! o = root.owner</c> to obtain the created <c>Owner</c>.</summary>
    member inline _.owner: RootOwnerToken = RootOwnerToken ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : RootFire =
        RootFire ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'T) : RootResult<'T> =
        RootResult<'T> value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'Step) : unit -> 'Step = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine(_first: RootFire, [<InlineIfLambda>] second: unit -> 'Step) : 'Step = second ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> RootFire) : RootFire =
        while guard () do
            body () |> ignore

        RootFire ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith([<InlineIfLambda>] body: unit -> 'Step, [<InlineIfLambda>] handler: exn -> 'Step) : 'Step =
        try
            body ()
        with ex ->
            handler ex

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally([<InlineIfLambda>] body: unit -> 'Step, [<InlineIfLambda>] compensation: unit -> unit) : 'Step =
        try
            body ()
        finally
            compensation ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using<'D, 'Step when 'D :> IDisposable>(resource: 'D, [<InlineIfLambda>] body: 'D -> 'Step) : 'Step =
        CeRuntime.RunUsing (resource, fun () -> body resource)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'Item>, [<InlineIfLambda>] body: 'Item -> RootFire) : RootFire =
        for item in sequence do
            body item |> ignore

        RootFire ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind(_token: RootOwnerToken, [<InlineIfLambda>] continuation: Owner -> 'Step) : 'Step =
        continuation InternalCeState.CurrentRootOwner

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(_token: RootOwnerToken, [<InlineIfLambda>] f: Owner -> 'T) : RootResult<'T> =
        RootResult<'T>(f InternalCeState.CurrentRootOwner)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> RootFire) : Owner =
        CeRuntime.RunRootFire d

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> RootResult<'T>) : 'T =
        CeRuntime.RunRootResult d

/// <summary>
/// Computation expression builder marshaling work into <c>graph</c>'s consistency domain, routing <c>unit</c> blocks to
/// <c>Graph.Dispatch</c> and <c>return</c> / <c>cancellation</c> blocks to <c>Graph.DispatchAsync</c>.
/// </summary>
/// <remarks>
/// Preserves FIFO command and multi-signal transaction ordering across threads (<c>O(queued calls)</c> space, optional
/// <c>Task&lt;'T&gt;</c> result). Prefer <c>bridge</c> or <c>SignalPort</c> for <c>O(1)</c> / <c>0 B</c> coalesced latest-state
/// propagation.
/// </remarks>
[<Struct; NoEquality; NoComparison>]
type DispatchBuilder =
    val private graph: Graph

    /// <summary>Creates a <see cref="T:Ranvier.CE.DispatchBuilder"/> targeting <c>graph</c>.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>graph</c> is null.</exception>
    new(graph: Graph) =
        if isNull (box graph) then
            nullArg (nameof graph)

        { graph = graph }

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member this.Graph = this.graph

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Yield(_: unit) : DispatchHeader<NoCancel> =
        DispatchHeader<NoCancel>(NoCancel ())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : DispatchFire =
        DispatchFire ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'T) : DispatchResult<'T> =
        DispatchResult<'T> value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'Step) : unit -> 'Step = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine(_first: DispatchFire, [<InlineIfLambda>] second: unit -> 'Step) : 'Step = second ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> DispatchFire) : DispatchFire =
        while guard () do
            body () |> ignore

        DispatchFire ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith([<InlineIfLambda>] body: unit -> 'Step, [<InlineIfLambda>] handler: exn -> 'Step) : 'Step =
        try
            body ()
        with ex ->
            handler ex

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally([<InlineIfLambda>] body: unit -> 'Step, [<InlineIfLambda>] compensation: unit -> unit) : 'Step =
        try
            body ()
        finally
            compensation ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using<'D, 'Step when 'D :> IDisposable>(resource: 'D, [<InlineIfLambda>] body: 'D -> 'Step) : 'Step =
        CeRuntime.RunUsing (resource, fun () -> body resource)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(header: DispatchHeader<'Tok>, [<InlineIfLambda>] body: unit -> 'Step) : ConfiguredDispatch<'Tok, 'Step> =
        ConfiguredDispatch<'Tok, 'Step>(header, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'Item>, [<InlineIfLambda>] body: 'Item -> DispatchFire) : DispatchFire =
        for item in sequence do
            body item |> ignore

        DispatchFire ()

    /// <summary>Supplies a <c>CancellationToken</c> for queued <c>DispatchAsync</c> execution.</summary>
    [<CustomOperation("cancellation")>]
    member inline _.Cancellation(_header: DispatchHeader<NoCancel>, cancellationToken: CancellationToken) : DispatchHeader<WithCancel> =
        DispatchHeader<WithCancel>(WithCancel cancellationToken)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline this.Run(d: unit -> DispatchFire) : unit =
        CeRuntime.DispatchUnit (this.Graph, d)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline this.Run(d: unit -> DispatchResult<'T>) : Task<'T> =
        CeRuntime.DispatchResult (this.Graph, d)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline this.Run(d: unit -> ConfiguredDispatch<WithCancel, DispatchFire>) : Task<unit> =
        let cfg = d ()
        CeRuntime.DispatchUnitWithCancel (this.Graph, cfg.Header.Tok.Token, cfg.Body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline this.Run(d: unit -> ConfiguredDispatch<WithCancel, DispatchResult<'T>>) : Task<'T> =
        let cfg = d ()
        CeRuntime.DispatchResultWithCancel (this.Graph, cfg.Header.Tok.Token, cfg.Body)

/// <summary>Implicit computation expression extensions for <see cref="T:Ranvier.Graph"/> and <see cref="T:Ranvier.Owner"/>.</summary>
[<AutoOpen>]
module GraphCeExtensions =
    type Graph with
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Zero() : unit = ()

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Return(value: 'T) : 'T = value

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.ReturnFrom(value: 'T) : 'T = value

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Delay([<InlineIfLambda>] f: unit -> 'T) : GraphDelayed<'T> =
            GraphDelayed<'T> f

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Combine(first: unit, second: GraphDelayed<'T>) : 'T =
            first
            second.Invoke ()

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.While([<InlineIfLambda>] guard: unit -> bool, body: GraphDelayed<unit>) : unit =
            while guard () do
                body.Invoke ()

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryWith(body: GraphDelayed<'T>, [<InlineIfLambda>] handler: exn -> 'T) : 'T =
            try
                body.Invoke ()
            with ex ->
                handler ex

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryFinally(body: GraphDelayed<'T>, [<InlineIfLambda>] compensation: unit -> unit) : 'T =
            try
                body.Invoke ()
            finally
                compensation ()

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Using<'D, 'T when 'D :> IDisposable>(resource: 'D, [<InlineIfLambda>] body: 'D -> 'T) : 'T =
            CeRuntime.RunUsing (resource, fun () -> body resource)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.For(sequence: seq<'Item>, [<InlineIfLambda>] body: 'Item -> unit) : unit =
            for item in sequence do
                body item

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline this.Run(delayed: GraphDelayed<'T>) : 'T =
            if isNull (box this) then
                nullArg "graph"

            use _ = this.Activate ()
            delayed.Invoke ()

    type Owner with
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Zero() : unit = ()

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Return(value: 'T) : 'T = value

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.ReturnFrom(value: 'T) : 'T = value

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Delay([<InlineIfLambda>] f: unit -> 'T) : OwnerDelayed<'T> =
            OwnerDelayed<'T> f

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Combine(first: unit, second: OwnerDelayed<'T>) : 'T =
            first
            second.Invoke ()

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.While([<InlineIfLambda>] guard: unit -> bool, body: OwnerDelayed<unit>) : unit =
            while guard () do
                body.Invoke ()

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryWith(body: OwnerDelayed<'T>, [<InlineIfLambda>] handler: exn -> 'T) : 'T =
            try
                body.Invoke ()
            with ex ->
                handler ex

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryFinally(body: OwnerDelayed<'T>, [<InlineIfLambda>] compensation: unit -> unit) : 'T =
            try
                body.Invoke ()
            finally
                compensation ()

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Using<'D, 'T when 'D :> IDisposable>(resource: 'D, [<InlineIfLambda>] body: 'D -> 'T) : 'T =
            CeRuntime.RunUsing (resource, fun () -> body resource)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.For(sequence: seq<'Item>, [<InlineIfLambda>] body: 'Item -> unit) : unit =
            for item in sequence do
                body item

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline this.Run(delayed: OwnerDelayed<'T>) : 'T =
            Api.runWithOwner this (fun () -> delayed.Invoke ())

/// <summary>Computation expression builder producing bounded reactive <see cref="T:Ranvier.MemoTable`2"/> instances.</summary>
/// <remarks>
/// Bounded weighted-LRU pull cache (<c>O(1)</c> amortized hit, <c>maxEntries</c>/<c>maxWeight</c>, optional <c>stamp</c> for
/// eviction-invariant cutoff) over large, open, or recursive key spaces (<c>memoTable.key</c>). Contrast: <c>Lookup</c>
/// (<c>O(affected)</c> push index), <c>KeyedCollection</c> (mutable signal map), and <c>Projection</c> + <c>row</c>.
/// </remarks>
[<Sealed>]
type MemoTableBuilder() =
    /// <summary>Context token bound via <c>let! k = memoTable.key</c> for the active slot's key.</summary>
    member inline _.key: MemoTableKeyToken = MemoTableKeyToken ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Yield
        (_: unit)
        : MemoTableHeader<NoTableBudget, NoTableCutoff, NoTableKeyCmp, NoTableDormant, NoTableCycle, NoTableGraph, 'K, 'V> =
        MemoTableHeader<NoTableBudget, NoTableCutoff, NoTableKeyCmp, NoTableDormant, NoTableCycle, NoTableGraph, 'K, 'V>(
            0L,
            ValueNone,
            ValueNone,
            NoTableCutoff (),
            ValueNone,
            Int32.MaxValue,
            ValueNone,
            Unchecked.defaultof<Graph>
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : TableStep<'Phase, 'K, unit> =
        TableReadyVal ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'V) : TableStep<'Phase, 'K, 'V> =
        TableReadyVal value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'Step) : unit -> 'Step = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine
        (first: TableStep<'P1, 'K, unit>, [<InlineIfLambda>] second: unit -> TableStep<'P2, 'K, 'V>)
        : TableStep<'OutPhase, 'K, 'V> =
        TableThunk (
            first.TryGraph,
            fun () ->
                first.EvalValue ()
                (second ()).EvalValue()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While
        ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> TableStep<'P, 'K, unit>)
        : TableStep<'OutPhase, 'K, unit> =
        TableThunk (
            Unchecked.defaultof<Graph>,
            fun () ->
                while guard () do
                    (body ()).EvalValue()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith
        ([<InlineIfLambda>] body: unit -> TableStep<'P1, 'K, 'V>, [<InlineIfLambda>] handler: exn -> TableStep<'P2, 'K, 'V>)
        : TableStep<'OutPhase, 'K, 'V> =
        TableThunk (
            Unchecked.defaultof<Graph>,
            fun () ->
                try
                    (body ()).EvalValue()
                with ex ->
                    CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalValue())
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally
        ([<InlineIfLambda>] body: unit -> TableStep<'P, 'K, 'V>, [<InlineIfLambda>] compensation: unit -> unit)
        : TableStep<'OutPhase, 'K, 'V> =
        TableThunk (
            Unchecked.defaultof<Graph>,
            fun () ->
                try
                    (body ()).EvalValue()
                finally
                    compensation ()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using<'D, 'P, 'OutPhase, 'K, 'V when 'D :> IDisposable>
        (resource: 'D, [<InlineIfLambda>] body: 'D -> TableStep<'P, 'K, 'V>)
        : TableStep<'OutPhase, 'K, 'V> =
        TableRunner.UsingStep (resource, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For
        (header: MemoTableHeader<'Budget, 'Cutoff, 'KC, 'DM, 'CY, 'GR, 'K, 'V>, [<InlineIfLambda>] body: unit -> TableStep<'Phase, 'K, 'V>)
        : ConfiguredMemoTable<'Budget, 'Cutoff, 'KC, 'DM, 'CY, 'GR, 'Phase, 'K, 'V> =
        ConfiguredMemoTable<'Budget, 'Cutoff, 'KC, 'DM, 'CY, 'GR, 'Phase, 'K, 'V>(header, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For(sequence: seq<'Item>, [<InlineIfLambda>] body: 'Item -> TableStep<'P, 'K, unit>) : TableStep<'OutPhase, 'K, unit> =
        TableThunk (
            Unchecked.defaultof<Graph>,
            fun () ->
                for item in sequence do
                    (body item).EvalValue()
        )

    /// <summary>Bounds resident payloads to at most <c>maxEntries</c> entries (each weighing <c>1</c>).</summary>
    /// <exception cref="T:System.ArgumentException"><c>maxEntries</c> is negative.</exception>
    [<CustomOperation("maxEntries")>]
    member inline _.MaxEntries
        (header: MemoTableHeader<NoTableBudget, 'Cutoff, 'KC, 'DM, 'CY, 'GR, 'K, 'V>, maxEntries: int)
        : MemoTableHeader<HasTableBudget, 'Cutoff, 'KC, 'DM, 'CY, 'GR, 'K, 'V> =
        if maxEntries < 0 then
            invalidArg (nameof maxEntries) "maxEntries must be non-negative."

        MemoTableHeader<HasTableBudget, 'Cutoff, 'KC, 'DM, 'CY, 'GR, 'K, 'V>(
            int64 maxEntries,
            ValueNone,
            header.ValueComparer,
            header.Cutoff,
            header.KeyComparer,
            header.MaxDormantNodes,
            header.OnCycle,
            header.ExplicitGraph
        )

    /// <summary>Bounds resident payload weights to <c>maxWeight</c> using <c>weigh</c> (clamping negative weights to <c>0L</c>).</summary>
    /// <exception cref="T:System.ArgumentException"><c>maxWeight</c> is negative.</exception>
    /// <exception cref="T:System.ArgumentNullException"><c>weigh</c> is null.</exception>
    [<CustomOperation("maxWeight")>]
    member inline _.MaxWeight
        (header: MemoTableHeader<NoTableBudget, 'Cutoff, 'KC, 'DM, 'CY, 'GR, 'K, 'V>, maxWeight: int64, weigh: 'V -> int64)
        : MemoTableHeader<HasTableBudget, 'Cutoff, 'KC, 'DM, 'CY, 'GR, 'K, 'V> =
        if maxWeight < 0L then
            invalidArg (nameof maxWeight) "maxWeight must be non-negative."

        if isNull (box weigh) then
            nullArg (nameof weigh)

        MemoTableHeader<HasTableBudget, 'Cutoff, 'KC, 'DM, 'CY, 'GR, 'K, 'V>(
            maxWeight,
            ValueSome weigh,
            header.ValueComparer,
            header.Cutoff,
            header.KeyComparer,
            header.MaxDormantNodes,
            header.OnCycle,
            header.ExplicitGraph
        )

    /// <summary>Selects <c>comparer</c> for resident output cutoff (evicted dirty slots wake conservatively).</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c> is null.</exception>
    [<CustomOperation("comparer")>]
    member inline _.Comparer
        (header: MemoTableHeader<'Budget, NoTableCutoff, 'KC, 'DM, 'CY, 'GR, 'K, 'V>, comparer: IEqualityComparer<'V>)
        : MemoTableHeader<'Budget, HasTableValueCmp, 'KC, 'DM, 'CY, 'GR, 'K, 'V> =
        if isNull (box comparer) then
            nullArg (nameof comparer)

        MemoTableHeader<'Budget, HasTableValueCmp, 'KC, 'DM, 'CY, 'GR, 'K, 'V>(
            header.MaxWeight,
            header.Weigh,
            ValueSome comparer,
            HasTableValueCmp (),
            header.KeyComparer,
            header.MaxDormantNodes,
            header.OnCycle,
            header.ExplicitGraph
        )

    /// <summary>Retains <c>stampOf value</c> across payload eviction for eviction-invariant output cutoff.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>stampOf</c> is null.</exception>
    [<CustomOperation("stamp")>]
    member inline _.Stamp
        (header: MemoTableHeader<'Budget, NoTableCutoff, 'KC, 'DM, 'CY, 'GR, 'K, 'V>, stampOf: 'V -> 'Stamp)
        : MemoTableHeader<'Budget, TableStampSpec<'V, 'Stamp, NoStampCmp>, 'KC, 'DM, 'CY, 'GR, 'K, 'V> =
        if isNull (box stampOf) then
            nullArg (nameof stampOf)

        MemoTableHeader<'Budget, TableStampSpec<'V, 'Stamp, NoStampCmp>, 'KC, 'DM, 'CY, 'GR, 'K, 'V>(
            header.MaxWeight,
            header.Weigh,
            ValueNone,
            TableStampSpec<'V, 'Stamp, NoStampCmp>(stampOf, ValueNone),
            header.KeyComparer,
            header.MaxDormantNodes,
            header.OnCycle,
            header.ExplicitGraph
        )

    /// <summary>Overrides equality on stamps computed by <c>stamp</c>.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>stampComparer</c> is null.</exception>
    [<CustomOperation("stampComparer")>]
    member inline _.StampComparer
        (
            header: MemoTableHeader<'Budget, TableStampSpec<'V, 'Stamp, NoStampCmp>, 'KC, 'DM, 'CY, 'GR, 'K, 'V>,
            stampComparer: IEqualityComparer<'Stamp>
        ) : MemoTableHeader<'Budget, TableStampSpec<'V, 'Stamp, HasStampCmp>, 'KC, 'DM, 'CY, 'GR, 'K, 'V> =
        if isNull (box stampComparer) then
            nullArg (nameof stampComparer)

        MemoTableHeader<'Budget, TableStampSpec<'V, 'Stamp, HasStampCmp>, 'KC, 'DM, 'CY, 'GR, 'K, 'V>(
            header.MaxWeight,
            header.Weigh,
            ValueNone,
            TableStampSpec<'V, 'Stamp, HasStampCmp>(header.Cutoff.StampOf, ValueSome stampComparer),
            header.KeyComparer,
            header.MaxDormantNodes,
            header.OnCycle,
            header.ExplicitGraph
        )

    /// <summary>Overrides key lookup equality with <c>keyComparer</c> (supporting <c>null</c> keys when custom).</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>keyComparer</c> is null.</exception>
    [<CustomOperation("keyComparer")>]
    member inline _.KeyComparer
        (header: MemoTableHeader<'Budget, 'Cutoff, NoTableKeyCmp, 'DM, 'CY, 'GR, 'K, 'V>, keyComparer: IEqualityComparer<'K>)
        : MemoTableHeader<'Budget, 'Cutoff, HasTableKeyCmp, 'DM, 'CY, 'GR, 'K, 'V> =
        if isNull (box keyComparer) then
            nullArg (nameof keyComparer)

        MemoTableHeader<'Budget, 'Cutoff, HasTableKeyCmp, 'DM, 'CY, 'GR, 'K, 'V>(
            header.MaxWeight,
            header.Weigh,
            header.ValueComparer,
            header.Cutoff,
            ValueSome keyComparer,
            header.MaxDormantNodes,
            header.OnCycle,
            header.ExplicitGraph
        )

    /// <summary>Caps unobserved skeleton slots retained before passive retirement at <c>maxDormantNodes</c>.</summary>
    /// <exception cref="T:System.ArgumentException"><c>maxDormantNodes</c> is negative.</exception>
    [<CustomOperation("maxDormant")>]
    member inline _.MaxDormant
        (header: MemoTableHeader<'Budget, 'Cutoff, 'KC, NoTableDormant, 'CY, 'GR, 'K, 'V>, maxDormantNodes: int)
        : MemoTableHeader<'Budget, 'Cutoff, 'KC, HasTableDormant, 'CY, 'GR, 'K, 'V> =
        if maxDormantNodes < 0 then
            invalidArg (nameof maxDormantNodes) "maxDormantNodes must be non-negative."

        MemoTableHeader<'Budget, 'Cutoff, 'KC, HasTableDormant, 'CY, 'GR, 'K, 'V>(
            header.MaxWeight,
            header.Weigh,
            header.ValueComparer,
            header.Cutoff,
            header.KeyComparer,
            maxDormantNodes,
            header.OnCycle,
            header.ExplicitGraph
        )

    /// <summary>Supplies a pure fallback <c>recover key</c> when an active key is read reentrantly.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>recover</c> is null.</exception>
    [<CustomOperation("onCycle")>]
    member inline _.OnCycle
        (header: MemoTableHeader<'Budget, 'Cutoff, 'KC, 'DM, NoTableCycle, 'GR, 'K, 'V>, recover: 'K -> 'V)
        : MemoTableHeader<'Budget, 'Cutoff, 'KC, 'DM, HasTableCycle, 'GR, 'K, 'V> =
        if isNull (box recover) then
            nullArg (nameof recover)

        MemoTableHeader<'Budget, 'Cutoff, 'KC, 'DM, HasTableCycle, 'GR, 'K, 'V>(
            header.MaxWeight,
            header.Weigh,
            header.ValueComparer,
            header.Cutoff,
            header.KeyComparer,
            header.MaxDormantNodes,
            ValueSome recover,
            header.ExplicitGraph
        )

    /// <summary>Constructs the table on <c>graph</c> instead of resolving <c>Graph.Current</c>.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>graph</c> is null.</exception>
    [<CustomOperation("graph")>]
    member inline _.Graph
        (header: MemoTableHeader<'Budget, 'Cutoff, 'KC, 'DM, 'CY, NoTableGraph, 'K, 'V>, graph: Graph)
        : MemoTableHeader<'Budget, 'Cutoff, 'KC, 'DM, 'CY, HasTableGraph, 'K, 'V> =
        if isNull (box graph) then
            nullArg (nameof graph)

        MemoTableHeader<'Budget, 'Cutoff, 'KC, 'DM, 'CY, HasTableGraph, 'K, 'V>(
            header.MaxWeight,
            header.Weigh,
            header.ValueComparer,
            header.Cutoff,
            header.KeyComparer,
            header.MaxDormantNodes,
            header.OnCycle,
            graph
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
        (source1: 'S1, source2: 'S2)
        : MergedPair<'S1, 'S2, 'A, 'B> =
        MergedPair<'S1, 'S2, 'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'K>(_key1: MemoTableKeyToken, _key2: MemoTableKeyToken) : TablePair<TableKeyLeaf<'K>, TableKeyLeaf<'K>, 'K, 'K, 'K> =
        TablePair<TableKeyLeaf<'K>, TableKeyLeaf<'K>, 'K, 'K, 'K>(TableKeyLeaf<'K>(), TableKeyLeaf<'K>(), Unchecked.defaultof<Graph>)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'K, 'S2, 'B when 'S2 :> IReactive<'B>>
        (_key: MemoTableKeyToken, source2: 'S2)
        : TablePair<TableKeyLeaf<'K>, TableReactiveLeaf<'S2, 'K, 'B>, 'K, 'K, 'B> =
        let g = CeRuntime.RowSourceGraph<'S2, 'B> source2
        TablePair<TableKeyLeaf<'K>, TableReactiveLeaf<'S2, 'K, 'B>, 'K, 'K, 'B>(TableKeyLeaf<'K>(), TableReactiveLeaf<'S2, 'K, 'B>(source2, g), g)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'S1, 'A, 'K when 'S1 :> IReactive<'A>>
        (source1: 'S1, _key: MemoTableKeyToken)
        : TablePair<TableReactiveLeaf<'S1, 'K, 'A>, TableKeyLeaf<'K>, 'K, 'A, 'K> =
        let g = CeRuntime.RowSourceGraph<'S1, 'A> source1
        TablePair<TableReactiveLeaf<'S1, 'K, 'A>, TableKeyLeaf<'K>, 'K, 'A, 'K>(TableReactiveLeaf<'S1, 'K, 'A>(source1, g), TableKeyLeaf<'K>(), g)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'I1, 'I2, 'K, 'A1, 'A2 when 'I1 :> ITableInput<'K, 'A1> and 'I2 :> ITableInput<'K, 'A2>>
        (source1: TablePair<'I1, 'I2, 'K, 'A1, 'A2>, _key: MemoTableKeyToken)
        : TablePair<TablePair<'I1, 'I2, 'K, 'A1, 'A2>, TableKeyLeaf<'K>, 'K, struct ('A1 * 'A2), 'K> =
        TablePair<TablePair<'I1, 'I2, 'K, 'A1, 'A2>, TableKeyLeaf<'K>, 'K, struct ('A1 * 'A2), 'K>(source1, TableKeyLeaf<'K>(), source1.Graph)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'I1, 'I2, 'K, 'B1, 'B2 when 'I1 :> ITableInput<'K, 'B1> and 'I2 :> ITableInput<'K, 'B2>>
        (_key: MemoTableKeyToken, source2: TablePair<'I1, 'I2, 'K, 'B1, 'B2>)
        : TablePair<TableKeyLeaf<'K>, TablePair<'I1, 'I2, 'K, 'B1, 'B2>, 'K, 'K, struct ('B1 * 'B2)> =
        TablePair<TableKeyLeaf<'K>, TablePair<'I1, 'I2, 'K, 'B1, 'B2>, 'K, 'K, struct ('B1 * 'B2)>(TableKeyLeaf<'K>(), source2, source2.Graph)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'I1, 'I2, 'S2, 'K, 'A1, 'A2, 'B
        when 'I1 :> ITableInput<'K, 'A1> and 'I2 :> ITableInput<'K, 'A2> and 'S2 :> IReactive<'B>>
        (source1: TablePair<'I1, 'I2, 'K, 'A1, 'A2>, source2: 'S2)
        : TablePair<TablePair<'I1, 'I2, 'K, 'A1, 'A2>, TableReactiveLeaf<'S2, 'K, 'B>, 'K, struct ('A1 * 'A2), 'B> =
        let g2 = CeRuntime.RowSourceGraph<'S2, 'B> source2
        let g = CeRuntime.CombineGraphs (source1.Graph, g2)

        TablePair<TablePair<'I1, 'I2, 'K, 'A1, 'A2>, TableReactiveLeaf<'S2, 'K, 'B>, 'K, struct ('A1 * 'A2), 'B>(
            source1,
            TableReactiveLeaf<'S2, 'K, 'B>(source2, g2),
            g
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'S1, 'I1, 'I2, 'K, 'A, 'B1, 'B2
        when 'S1 :> IReactive<'A> and 'I1 :> ITableInput<'K, 'B1> and 'I2 :> ITableInput<'K, 'B2>>
        (source1: 'S1, source2: TablePair<'I1, 'I2, 'K, 'B1, 'B2>)
        : TablePair<TableReactiveLeaf<'S1, 'K, 'A>, TablePair<'I1, 'I2, 'K, 'B1, 'B2>, 'K, 'A, struct ('B1 * 'B2)> =
        let g1 = CeRuntime.RowSourceGraph<'S1, 'A> source1
        let g = CeRuntime.CombineGraphs (g1, source2.Graph)

        TablePair<TableReactiveLeaf<'S1, 'K, 'A>, TablePair<'I1, 'I2, 'K, 'B1, 'B2>, 'K, 'A, struct ('B1 * 'B2)>(
            TableReactiveLeaf<'S1, 'K, 'A>(source1, g1),
            source2,
            g
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources<'I1, 'I2, 'J1, 'J2, 'K, 'A1, 'A2, 'B1, 'B2
        when 'I1 :> ITableInput<'K, 'A1> and 'I2 :> ITableInput<'K, 'A2> and 'J1 :> ITableInput<'K, 'B1> and 'J2 :> ITableInput<'K, 'B2>>
        (source1: TablePair<'I1, 'I2, 'K, 'A1, 'A2>, source2: TablePair<'J1, 'J2, 'K, 'B1, 'B2>)
        : TablePair<TablePair<'I1, 'I2, 'K, 'A1, 'A2>, TablePair<'J1, 'J2, 'K, 'B1, 'B2>, 'K, struct ('A1 * 'A2), struct ('B1 * 'B2)> =
        let g = CeRuntime.CombineGraphs (source1.Graph, source2.Graph)

        TablePair<TablePair<'I1, 'I2, 'K, 'A1, 'A2>, TablePair<'J1, 'J2, 'K, 'B1, 'B2>, 'K, struct ('A1 * 'A2), struct ('B1 * 'B2)>(
            source1,
            source2,
            g
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn(_token: MemoTableKeyToken, f: 'K -> 'V) : TableStep<BoundPhase, 'K, 'V> =
        TableRunner.BindReturnKey f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn<'S, 'A, 'K, 'V when 'S :> IReactive<'A>>(source: 'S, f: 'A -> 'V) : TableStep<BoundPhase, 'K, 'V> =
        TableRunner.BindReturnReactive<'S, 'A, 'K, 'V>(source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn<'I1, 'I2, 'K, 'A, 'B, 'V when 'I1 :> ITableInput<'K, 'A> and 'I2 :> ITableInput<'K, 'B>>
        (source: TablePair<'I1, 'I2, 'K, 'A, 'B>, f: struct ('A * 'B) -> 'V)
        : TableStep<BoundPhase, 'K, 'V> =
        TableRunner.BindReturnInput<TablePair<'I1, 'I2, 'K, 'A, 'B>, struct ('A * 'B), 'K, 'V>(source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind(_token: MemoTableKeyToken, continuation: 'K -> TableStep<'P, 'K, 'V>) : TableStep<BoundPhase, 'K, 'V> =
        TableRunner.BindKey continuation

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'S, 'A, 'P, 'K, 'V when 'S :> IReactive<'A>>
        (source: 'S, continuation: 'A -> TableStep<'P, 'K, 'V>)
        : TableStep<BoundPhase, 'K, 'V> =
        TableRunner.BindReactive<'S, 'A, 'P, 'K, 'V>(source, continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'I1, 'I2, 'K, 'A, 'B, 'P, 'V when 'I1 :> ITableInput<'K, 'A> and 'I2 :> ITableInput<'K, 'B>>
        (source: TablePair<'I1, 'I2, 'K, 'A, 'B>, continuation: struct ('A * 'B) -> TableStep<'P, 'K, 'V>)
        : TableStep<BoundPhase, 'K, 'V> =
        TableRunner.BindInput<TablePair<'I1, 'I2, 'K, 'A, 'B>, struct ('A * 'B), 'P, 'K, 'V>(source, continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredMemoTable<HasTableBudget, NoTableCutoff, 'KC, 'DM, 'CY, 'GR, 'Ph, 'K, 'V>) : MemoTable<'K, 'V> =
        TableRunner.CreateValue (d ())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(d: unit -> ConfiguredMemoTable<HasTableBudget, HasTableValueCmp, 'KC, 'DM, 'CY, 'GR, 'Ph, 'K, 'V>) : MemoTable<'K, 'V> =
        TableRunner.CreateValue (d ())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run
        (d: unit -> ConfiguredMemoTable<HasTableBudget, TableStampSpec<'V, 'Stamp, 'SC>, 'KC, 'DM, 'CY, 'GR, 'Ph, 'K, 'V>)
        : MemoTable<'K, 'V> =
        TableRunner.CreateStamp (d ())

    [<CompilerMessage("A 'memoTable' expression requires 'maxEntries count' or 'maxWeight budget weigh' in its header.", 10402, IsError = true);
      EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(_d: unit -> ConfiguredMemoTable<NoTableBudget, 'Cutoff, 'KC, 'DM, 'CY, 'GR, 'Ph, 'K, 'V>) : MemoTable<'K, 'V> =
        invalidOp "A 'memoTable' expression requires 'maxEntries count' or 'maxWeight budget weigh' in its header."

    [<CompilerMessage("A 'memoTable' expression requires 'maxEntries count' or 'maxWeight budget weigh' in its header.", 10402, IsError = true);
      EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(_d: unit -> TableStep<'Ph, 'K, 'V>) : MemoTable<'K, 'V> =
        invalidOp "A 'memoTable' expression requires 'maxEntries count' or 'maxWeight budget weigh' in its header."

/// <summary>
/// Computation expression builder bridging derived values from a source graph into a target
/// <see cref="T:Ranvier.Signal`1"/> or <see cref="T:Ranvier.SignalPort`1"/> with two-level input/output cutoff.
/// </summary>
/// <remarks>
/// Compiles Phase-1 <c>let! ... and! ...</c> binds without <c>graph.Activate ()</c> and coalesces off-thread bursts in
/// <c>O(1)</c> time and <c>0 B</c> steady-state space. Use <c>dispatch</c> instead for FIFO ordered commands, transactions, or
/// <c>Task&lt;'T&gt;</c> results.
/// </remarks>
[<Struct; NoEquality; NoComparison>]
type BridgeBuilder<'T> =
    val private port: SignalPort<'T>

    /// <summary>Creates a <c>bridge</c> computation-expression builder targeting <c>port</c>.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>port</c> is null.</exception>
    new(port: SignalPort<'T>) =
        if isNull (box port) then
            nullArg (nameof port)

        { port = port }

    /// <summary>Creates a <c>bridge</c> computation-expression builder targeting <c>target</c>'s canonical port.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>target</c> is null.</exception>
    new(target: Signal<'T>) =
        if isNull (box target) then
            nullArg (nameof target)

        { port = target.CreatePort () }

    /// <summary>The target <see cref="T:Ranvier.SignalPort`1"/> written by this builder.</summary>
    member this.Port = this.port

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Yield(_: unit) : BridgeHeader<UnitOut, NoCmp, NoTiming> =
        BridgeHeader<UnitOut, NoCmp, NoTiming>(NoCmp (), NoTiming ())

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Zero() : BridgeStep<'Leaf, 'Phase, unit> =
        BridgeInline ()

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Return(value: 'T) : BridgeStep<'Leaf, 'Phase, 'T> =
        BridgeInline value

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Delay([<InlineIfLambda>] f: unit -> 'Step) : unit -> 'Step = f

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Combine
        (first: BridgeStep<IsLeaf, ColdPhase, unit>, [<InlineIfLambda>] second: unit -> BridgeStep<IsLeaf, ColdPhase, 'U>)
        : BridgeStep<'OutLeaf, 'Phase, 'U> =
        BridgeDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                first.EvalValue ()
                (second ()).EvalValue()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.While
        ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> BridgeStep<IsLeaf, ColdPhase, unit>)
        : BridgeStep<'OutLeaf, 'Phase, unit> =
        BridgeDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                while guard () do
                    (body ()).EvalValue()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryWith
        ([<InlineIfLambda>] body: unit -> BridgeStep<IsLeaf, ColdPhase, 'U>, [<InlineIfLambda>] handler: exn -> BridgeStep<IsLeaf, ColdPhase, 'U>)
        : BridgeStep<'OutLeaf, 'Phase, 'U> =
        BridgeDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                try
                    (body ()).EvalValue()
                with ex ->
                    CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalValue())
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.TryFinally
        ([<InlineIfLambda>] body: unit -> BridgeStep<IsLeaf, ColdPhase, 'U>, [<InlineIfLambda>] compensation: unit -> unit)
        : BridgeStep<'OutLeaf, 'Phase, 'U> =
        BridgeDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                try
                    (body ()).EvalValue()
                finally
                    compensation ()
        )

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Using<'D, 'OutLeaf, 'Phase, 'U when 'D :> IDisposable>
        (resource: 'D, [<InlineIfLambda>] body: 'D -> BridgeStep<IsLeaf, ColdPhase, 'U>)
        : BridgeStep<'OutLeaf, 'Phase, 'U> =
        BridgeRunner.UsingStep (resource, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For
        (header: BridgeHeader<'Out, 'Cmp, 'Timing>, [<InlineIfLambda>] body: unit -> BridgeStep<'Leaf, 'Phase, 'T>)
        : ConfiguredBridge<'Out, 'Cmp, 'Timing, 'Leaf, 'Phase, 'T> =
        ConfiguredBridge<'Out, 'Cmp, 'Timing, 'Leaf, 'Phase, 'T>(header, body)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.For
        (sequence: seq<'Item>, [<InlineIfLambda>] body: 'Item -> BridgeStep<IsLeaf, ColdPhase, unit>)
        : BridgeStep<'OutLeaf, 'Phase, unit> =
        BridgeDynamic (
            Unchecked.defaultof<Graph>,
            fun () ->
                for item in sequence do
                    (body item).EvalValue()
        )

    /// <summary>Returns the created bridge node as <c>INode</c> instead of <c>unit</c>.</summary>
    [<CustomOperation("node")>]
    member inline _.Node(header: BridgeHeader<UnitOut, 'Cmp, 'Timing>) : BridgeHeader<NodeOut, 'Cmp, 'Timing> =
        BridgeHeader<NodeOut, 'Cmp, 'Timing>(header.Cmp, header.Timing)

    /// <summary>Overrides the source-side output cutoff equality comparer before posting to the target port.</summary>
    [<CustomOperation("comparer")>]
    member inline _.Comparer(header: BridgeHeader<'Out, NoCmp, 'Timing>, comparer: IEqualityComparer<'T>) : BridgeHeader<'Out, WithCmp<'T>, 'Timing> =
        if isNull (box comparer) then
            nullArg (nameof comparer)

        BridgeHeader<'Out, WithCmp<'T>, 'Timing>(WithCmp<'T> comparer, header.Timing)

    /// <summary>Debounces the Phase-1 reactive key by <c>delay</c> before projecting and posting.</summary>
    [<CustomOperation("debounce")>]
    member inline _.Debounce(header: BridgeHeader<'Out, 'Cmp, NoTiming>, delay: TimeSpan) : BridgeHeader<'Out, 'Cmp, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (delay, nameof delay)
        BridgeHeader<'Out, 'Cmp, TimedSpec<NoClock>>(header.Cmp, TimedSpec<NoClock>(0, delay, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (leading + trailing).</summary>
    [<CustomOperation("throttle")>]
    member inline _.Throttle(header: BridgeHeader<'Out, 'Cmp, NoTiming>, interval: TimeSpan) : BridgeHeader<'Out, 'Cmp, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        BridgeHeader<'Out, 'Cmp, TimedSpec<NoClock>>(header.Cmp, TimedSpec<NoClock>(3, interval, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (leading edge only).</summary>
    [<CustomOperation("throttleFirst")>]
    member inline _.ThrottleFirst(header: BridgeHeader<'Out, 'Cmp, NoTiming>, interval: TimeSpan) : BridgeHeader<'Out, 'Cmp, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        BridgeHeader<'Out, 'Cmp, TimedSpec<NoClock>>(header.Cmp, TimedSpec<NoClock>(1, interval, TimedClock.system))

    /// <summary>Throttles the Phase-1 reactive key by <c>interval</c> (trailing edge only).</summary>
    [<CustomOperation("throttleLast")>]
    member inline _.ThrottleLast(header: BridgeHeader<'Out, 'Cmp, NoTiming>, interval: TimeSpan) : BridgeHeader<'Out, 'Cmp, TimedSpec<NoClock>> =
        CeRuntime.ValidateTimingDuration (interval, nameof interval)
        BridgeHeader<'Out, 'Cmp, TimedSpec<NoClock>>(header.Cmp, TimedSpec<NoClock>(2, interval, TimedClock.system))

    /// <summary>Overrides the <c>TimedClock</c> used by the Phase-1 timing gate.</summary>
    [<CustomOperation("clock")>]
    member inline _.Clock(header: BridgeHeader<'Out, 'Cmp, TimedSpec<NoClock>>, clock: TimedClock) : BridgeHeader<'Out, 'Cmp, TimedSpec<HasClock>> =
        CeRuntime.ValidateClock clock
        let cfg = header.Timing.Config
        BridgeHeader<'Out, 'Cmp, TimedSpec<HasClock>>(header.Cmp, TimedSpec<HasClock>(cfg.Mode, cfg.Duration, clock))

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Signal<'A>, source2: Signal<'B>) : MergedSignals<'A, 'B> =
        MergedSignals<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.MergeSources(source1: Memo<'A>, source2: Memo<'B>) : MergedMemos<'A, 'B> =
        MergedMemos<'A, 'B>(source1, source2)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.BindReturn<'S, 'K, 'T when 'S :> IReactive<'K>>(source: 'S, f: 'K -> 'T) : BridgeStep<NotLeaf<StaticKey>, BoundPhase, 'T> =
        BridgeRunner.BindReturnReactive<'S, 'K, StaticKey, 'T>(source, f)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Bind<'S, 'K, 'T when 'S :> IReactive<'K>>
        (source: 'S, continuation: 'K -> BridgeStep<IsLeaf, ColdPhase, 'T>)
        : BridgeStep<NotLeaf<StaticKey>, BoundPhase, 'T> =
        BridgeRunner.BindReactiveStatic<'S, 'K, StaticKey, 'T>(source, continuation)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline this.Run(d: unit -> BridgeStep<'Leaf, ColdPhase, 'T>) : unit =
        BridgeRunner.EvalCold (this.Port, d, false, ValueNone)
        |> ignore

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline this.Run(d: unit -> ConfiguredBridge<UnitOut, NoCmp, NoTiming, 'Leaf, ColdPhase, 'T>) : unit =
        BridgeRunner.EvalCold (this.Port, (fun () -> (d ()).Body()), false, ValueNone)
        |> ignore

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline this.Run(d: unit -> ConfiguredBridge<NodeOut, NoCmp, NoTiming, 'Leaf, ColdPhase, 'T>) : INode =
        BridgeRunner.EvalCold (this.Port, (fun () -> (d ()).Body()), true, ValueNone)

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline this.Run(d: unit -> ConfiguredBridge<UnitOut, WithCmp<'T>, NoTiming, 'Leaf, ColdPhase, 'T>) : unit =
        let cfg = d ()

        BridgeRunner.EvalCold (this.Port, cfg.Body, false, ValueSome cfg.Header.Cmp.Comparer)
        |> ignore

    [<EditorBrowsable(EditorBrowsableState.Never)>]
    member inline this.Run(d: unit -> ConfiguredBridge<NodeOut, WithCmp<'T>, NoTiming, 'Leaf, ColdPhase, 'T>) : INode =
        let cfg = d ()
        BridgeRunner.EvalCold (this.Port, cfg.Body, true, ValueSome cfg.Header.Cmp.Comparer)

    [<CompilerMessage("Timing operations ('debounce', 'throttle', 'throttleFirst', 'throttleLast') require a reactive Phase-1 'let!' bind.",
                      10401,
                      IsError = true);
      EditorBrowsable(EditorBrowsableState.Never)>]
    member inline _.Run(_d: unit -> ConfiguredBridge<'Out, 'Cmp, TimedSpec<'Clk>, 'Leaf, ColdPhase, 'T>) : unit =
        invalidOp "Timing operations require a reactive Phase-1 'let!' bind."

/// <summary>Computation expression builders and reactive combinators opened via <c>open Ranvier.CE</c>.</summary>
/// <remarks>
/// Reactive builders (<c>memo</c>, <c>effect</c>, <c>bridge</c>, <c>asyncMemo</c>, <c>stream</c>) compile Phase-1
/// <c>let! ... and! ...</c> binds into fused static nodes without <c>graph.Activate ()</c> and run Phase-2 bodies untracked.
/// </remarks>
[<AutoOpen>]
module Builders =
    /// <summary>Computation expression builder producing <c>Signal&lt;'T&gt;</c> sources on the active <c>Graph</c>.</summary>
    /// <remarks>
    /// Resolves <c>Graph.Current</c> in <c>O(1)</c> (<c>O(1)</c> reads, <c>O(observers)</c> writes; optional <c>comparer</c>
    /// header). Narrow to read-only via <c>Signal.readOnly</c> or write-only via <c>Signal.createPort</c>.
    /// </remarks>
    let signal = SignalBuilder ()

    /// <summary>Computation expression builder producing <c>Memo&lt;'U&gt;</c> nodes with closed Phase-2 bodies.</summary>
    /// <remarks>
    /// Phase-1 <c>let! ... and! ...</c> binds compile to fused static <c>SignalMap</c>/<c>CreateOn</c>/<c>SplitBind</c> nodes
    /// in <c>O(1)</c> without <c>graph.Activate ()</c>, running Phase 2 untracked (<c>owning</c>, <c>option</c>,
    /// <c>comparer</c>, and <c>debounce</c>/<c>throttle*</c> headers).
    /// </remarks>
    let memo = MemoBuilder ()

    /// <summary>Computation expression builder producing bounded reactive <c>MemoTable&lt;'K, 'V&gt;</c> instances.</summary>
    /// <remarks>
    /// Bounded weighted-LRU pull cache (<c>O(1)</c> amortized hit, <c>maxEntries</c>/<c>maxWeight</c>, optional <c>stamp</c>)
    /// over large, open, or recursive key spaces (<c>memoTable.key</c>). Contrast: <c>Lookup</c> (<c>O(affected)</c> push
    /// index), <c>KeyedCollection</c> (mutable signal map), and <c>Projection</c> + <c>row</c> (ordered list).
    /// </remarks>
    let memoTable = MemoTableBuilder ()

    /// <summary>Computation expression builder producing <c>Effect</c> / <c>EffectOn</c> nodes with closed action bodies.</summary>
    /// <remarks>
    /// Phase-1 <c>let! ... and! ...</c> binds compile to static <c>EffectOn</c> nodes in <c>O(1)</c> without
    /// <c>graph.Activate ()</c>, running the Phase-2 action untracked in an owning scope (<c>node</c> and
    /// <c>debounce</c>/<c>throttle*</c> headers).
    /// </remarks>
    let effect = EffectBuilder ()

    /// <summary>Computation expression builder producing <c>AsyncMemo&lt;'U&gt;</c> nodes with compile-time Phase-1/Phase-2 dispatch.</summary>
    /// <remarks>
    /// Phase-1 <c>let! ... and! ...</c> reactive binds compile to static <c>AsyncMemo.CreateOn</c> in <c>O(1)</c> without
    /// <c>graph.Activate ()</c>, launching Phase-2 <c>Task</c>/<c>ValueTask</c> flights untracked (<c>owning</c>,
    /// <c>policy</c>, <c>comparer</c>, and <c>debounce</c>/<c>throttle*</c> headers).
    /// </remarks>
    let asyncMemo = AsyncMemoBuilder ()

    /// <summary>Computation expression builder producing <c>StreamMemo&lt;'U&gt;</c> nodes with latest-item or <c>fold</c> mode.</summary>
    /// <remarks>
    /// Phase-1 <c>let! ... and! ...</c> reactive binds compile to static <c>StreamMemo.CreateOn</c>/<c>CreateFoldOn</c> in
    /// <c>O(1)</c> without <c>graph.Activate ()</c>, running Phase-2 stream setup untracked (<c>fold</c> and
    /// <c>debounce</c>/<c>throttle*</c> headers).
    /// </remarks>
    let stream = StreamBuilder ()

    /// <summary>Computation expression builder producing <c>Editable&lt;'U&gt;</c> handles.</summary>
    /// <remarks>
    /// Seeds a locally writable <c>Editable&lt;'U&gt;</c> (1 signal + 2 memos, <c>O(1)</c>) whose Phase-2 body runs untracked
    /// and drops local overrides on unequal upstream seeds; use <c>draft</c> to retain form edits until <c>Reset ()</c>.
    /// </remarks>
    let editable = EditableBuilder ()

    /// <summary>Computation expression builder producing draft <c>Editable&lt;'U&gt;</c> handles.</summary>
    /// <remarks>
    /// Seeds a locally writable draft <c>Editable&lt;'U&gt;</c> (1 signal + 2 memos, <c>O(1)</c>) whose Phase-2 body runs
    /// untracked and retains form edits across upstream reloads until <c>Reset ()</c>; use <c>editable</c> to drop on change.
    /// </remarks>
    let draft = DraftBuilder ()

    /// <summary>Computation expression builder producing <c>Boundary&lt;'U&gt;</c> suspense/error boundaries.</summary>
    /// <remarks>
    /// Catches <c>NotReadyException</c> (<c>pending</c>) and/or exceptions (<c>failed</c>) from tracked Phase-1
    /// <c>let! ... and! ...</c> reads in <c>O(1)</c>, running Phase 2 untracked inside an owning scope (<c>comparer</c>).
    /// </remarks>
    let boundary = BoundaryBuilder ()

    /// <summary>Computation expression builder producing per-key projection readers <c>unit -&gt; 'V</c>.</summary>
    /// <remarks>
    /// Compiles per-key <c>let! ... and! ...</c> reads of row item thunks and <c>IReactive&lt;'A&gt;</c> sources into a
    /// <c>0</c>-node <c>unit -&gt; 'V</c> reader for <c>createProjectionWith</c> and <c>Projection.mapWith</c>, running Phase 2
    /// untracked (<c>O(1)</c> per demanded row).
    /// </remarks>
    let row = RowBuilder ()

    /// <summary>Computation expression builder registering a <c>unit</c> cleanup action on the innermost enclosing scope.</summary>
    /// <remarks>Registers a LIFO cleanup in <c>O(1)</c> (<c>onCleanup</c>), running untracked before re-run and at disposal.</remarks>
    let cleanup = CleanupBuilder ()

    /// <summary>Computation expression builder deferring effect execution across grouped signal writes (<c>batch</c>).</summary>
    /// <remarks>Enter overhead is <c>O(1)</c>; deferred passes and effects flush once when the outermost batch exits.</remarks>
    let batched = BatchedBuilder ()

    /// <summary>Computation expression builder executing reads without recording reactive dependencies (<c>untrack</c>).</summary>
    /// <remarks>Enter and restore run in <c>O(1)</c> without allocating a scope.</remarks>
    let untracked = UntrackedBuilder ()

    /// <summary>Computation expression builder creating a nested disposable <c>Owner</c> scope (<c>createRoot</c>).</summary>
    /// <remarks>
    /// Allocates an <c>Owner</c> scope in <c>O(1)</c>, returning the <c>Owner</c> directly for <c>unit</c> bodies or <c>'T</c>
    /// when <c>let! o = root.owner</c> and <c>return</c> are used.
    /// </remarks>
    let root = RootBuilder ()

    /// <summary>
    /// Creates a computation expression builder marshaling work into <c>graph</c>'s consistency domain (<c>Graph.Dispatch</c> for
    /// <c>unit</c> blocks, <c>Graph.DispatchAsync</c> when <c>return</c> or <c>cancellation</c> is used).
    /// </summary>
    /// <remarks>
    /// Enqueues FIFO commands or multi-signal transactions (<c>O(queued calls)</c> space, optional <c>Task&lt;'T&gt;</c>
    /// result). Prefer <c>bridge</c> or <c>SignalPort</c> for <c>O(1)</c> / <c>0 B</c> coalesced latest-state propagation.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>graph</c> is null.</exception>
    let inline dispatch (graph: Graph) : DispatchBuilder =
        DispatchBuilder graph

    /// <summary>
    /// Creates a computation expression builder bridging derived values from a source graph into <c>target</c>
    /// (<see cref="T:Ranvier.Signal`1"/> or <see cref="T:Ranvier.SignalPort`1"/>) via its coalescing port.
    /// </summary>
    /// <remarks>
    /// Compiles Phase-1 <c>let! ... and! ...</c> binds without <c>graph.Activate ()</c>, with two-level input/output cutoff and
    /// <c>O(1)</c> / <c>0 B</c> off-thread coalescing. Use <c>dispatch</c> instead for FIFO ordered commands or transactions.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>target</c> is null.</exception>
    let inline bridge (target: #ISignalTarget<'T>) : BridgeBuilder<'T> =
        if isNull (box target) then
            nullArg (nameof target)

        BridgeBuilder<'T>((target :> ISignalTarget<'T>).ResolvePort())

    /// <summary>
    /// Wraps <c>source</c> so Phase-1 key comparison in <c>effect</c>, <c>memo</c>, <c>asyncMemo</c>, or <c>stream</c>
    /// compares keys under <c>comparer</c> instead of the graph's equality policy.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c> or <c>source</c> is null.</exception>
    let inline withComparer (comparer: IEqualityComparer<'K>) (source: IReactive<'K>) : ComparedReactive<'K> =
        if isNull (box comparer) then
            nullArg (nameof comparer)

        ComparedReactive<'K>(source, comparer)

    /// <summary>
    /// Wraps <c>source</c> so Phase-1 <c>let!</c> binds read <c>Reading&lt;'T&gt;</c> (<c>Ready</c>, <c>Pending</c>, or <c>Failed</c>)
    /// via <c>.TryValue</c> without suspending or faulting the enclosing computation.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>source</c> is null.</exception>
    let inline tryRead<'S, 'T when 'S :> ITryReactive<'T>> (source: 'S) : ReadingReactive<'S, 'T> =
        ReadingReactive<'S, 'T> source

    /// <summary>Creates an owned <c>Timed&lt;'T&gt;</c> node debouncing <c>source</c> by <c>delay</c> on <c>source.Graph</c>.</summary>
    /// <remarks>Time: <c>O(1)</c> per capture; space: <c>O(1)</c> single timer.</remarks>
    let debounced (delay: TimeSpan) (source: IReactive<'T>) : Timed<'T> =
        CeRuntime.PipeTimed (TimedOptions.defaults<'T>, delay, 0, source)

    /// <summary>
    /// Creates an owned <c>Timed&lt;'T&gt;</c> node debouncing <c>source</c> by <c>delay</c> with <c>options</c> on
    /// <c>source.Graph</c>.
    /// </summary>
    /// <remarks>Time: <c>O(1)</c> per capture; space: <c>O(1)</c> single timer.</remarks>
    let debouncedWith (options: TimedOptions<'T>) (delay: TimeSpan) (source: IReactive<'T>) : Timed<'T> =
        CeRuntime.PipeTimed (options, delay, 0, source)

    /// <summary>
    /// Creates an owned <c>Timed&lt;'T&gt;</c> node throttling <c>source</c> by <c>interval</c> (leading + trailing) on
    /// <c>source.Graph</c>.
    /// </summary>
    /// <remarks>Time: <c>O(1)</c> per capture; space: <c>O(1)</c> single timer.</remarks>
    let throttled (interval: TimeSpan) (source: IReactive<'T>) : Timed<'T> =
        CeRuntime.PipeTimed (TimedOptions.defaults<'T>, interval, 3, source)

    /// <summary>
    /// Creates an owned <c>Timed&lt;'T&gt;</c> node throttling <c>source</c> by <c>interval</c> (leading + trailing) with
    /// <c>options</c> on <c>source.Graph</c>.
    /// </summary>
    /// <remarks>Time: <c>O(1)</c> per capture; space: <c>O(1)</c> single timer.</remarks>
    let throttledWith (options: TimedOptions<'T>) (interval: TimeSpan) (source: IReactive<'T>) : Timed<'T> =
        CeRuntime.PipeTimed (options, interval, 3, source)

    /// <summary>
    /// Creates an owned <c>Timed&lt;'T&gt;</c> node throttling <c>source</c> by <c>interval</c> (leading edge only) on
    /// <c>source.Graph</c>.
    /// </summary>
    /// <remarks>Time: <c>O(1)</c> per capture; space: <c>O(1)</c> with zero timers.</remarks>
    let throttledFirst (interval: TimeSpan) (source: IReactive<'T>) : Timed<'T> =
        CeRuntime.PipeTimed (TimedOptions.defaults<'T>, interval, 1, source)

    /// <summary>
    /// Creates an owned <c>Timed&lt;'T&gt;</c> node throttling <c>source</c> by <c>interval</c> (leading edge only) with
    /// <c>options</c> on <c>source.Graph</c>.
    /// </summary>
    /// <remarks>Time: <c>O(1)</c> per capture; space: <c>O(1)</c> with zero timers.</remarks>
    let throttledFirstWith (options: TimedOptions<'T>) (interval: TimeSpan) (source: IReactive<'T>) : Timed<'T> =
        CeRuntime.PipeTimed (options, interval, 1, source)

    /// <summary>
    /// Creates an owned <c>Timed&lt;'T&gt;</c> node throttling <c>source</c> by <c>interval</c> (trailing edge only) on
    /// <c>source.Graph</c>.
    /// </summary>
    /// <remarks>Time: <c>O(1)</c> per capture; space: <c>O(1)</c> single timer.</remarks>
    let throttledLast (interval: TimeSpan) (source: IReactive<'T>) : Timed<'T> =
        CeRuntime.PipeTimed (TimedOptions.defaults<'T>, interval, 2, source)

    /// <summary>
    /// Creates an owned <c>Timed&lt;'T&gt;</c> node throttling <c>source</c> by <c>interval</c> (trailing edge only) with
    /// <c>options</c> on <c>source.Graph</c>.
    /// </summary>
    /// <remarks>Time: <c>O(1)</c> per capture; space: <c>O(1)</c> single timer.</remarks>
    let throttledLastWith (options: TimedOptions<'T>) (interval: TimeSpan) (source: IReactive<'T>) : Timed<'T> =
        CeRuntime.PipeTimed (options, interval, 2, source)

/// <summary>
/// Lower-priority <c>BoundPhase</c> computation-expression overloads resolving unambiguously against intrinsic
/// <c>ColdPhase</c> methods.
/// </summary>
[<AutoOpen>]
module BuilderExtensions =
    type MemoBuilder with
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.MergeSources<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
            (source1: 'S1, source2: 'S2)
            : MergedPair<'S1, 'S2, 'A, 'B> =
            MergedPair<'S1, 'S2, 'A, 'B>(source1, source2)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Combine
            (first: MemoStep<'L1, 'P1, 'Prev, unit>, [<InlineIfLambda>] second: unit -> MemoStep<'L2, 'P2, 'Prev, 'U>)
            : MemoStep<NotLeaf<DynamicKey>, 'OutPhase, 'Prev, 'U> =
            MemoDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    first.EvalValue ()
                    (second ()).EvalValue()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.While
            ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> MemoStep<'L, 'P, 'Prev, unit>)
            : MemoStep<NotLeaf<DynamicKey>, 'OutPhase, 'Prev, unit> =
            MemoDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    while guard () do
                        (body ()).EvalValue()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryWith
            ([<InlineIfLambda>] body: unit -> MemoStep<'L1, 'P1, 'Prev, 'U>, [<InlineIfLambda>] handler: exn -> MemoStep<'L2, 'P2, 'Prev, 'U>)
            : MemoStep<NotLeaf<DynamicKey>, 'OutPhase, 'Prev, 'U> =
            MemoDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    try
                        (body ()).EvalValue()
                    with ex ->
                        CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalValue())
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryFinally
            ([<InlineIfLambda>] body: unit -> MemoStep<'L, 'P, 'Prev, 'U>, [<InlineIfLambda>] compensation: unit -> unit)
            : MemoStep<NotLeaf<DynamicKey>, 'OutPhase, 'Prev, 'U> =
            MemoDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    try
                        (body ()).EvalValue()
                    finally
                        compensation ()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Using
            (resource: 'D, [<InlineIfLambda>] body: 'D -> MemoStep<'L, 'P, 'Prev, 'U>)
            : MemoStep<NotLeaf<DynamicKey>, 'OutPhase, 'Prev, 'U> when 'D :> IDisposable =
            MemoRunner.UsingStep (resource, body)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.For
            (sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> MemoStep<'L, 'P, 'Prev, unit>)
            : MemoStep<NotLeaf<DynamicKey>, 'OutPhase, 'Prev, unit> =
            MemoDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    for item in sequence do
                        (body item).EvalValue()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.BindReturn<'S, 'K, 'Key, 'Prev, 'U when 'S :> IReactive<'K>>
            (source: 'S, f: 'K -> 'U)
            : MemoStep<NotLeaf<'Key>, BoundPhase, 'Prev, 'U> =
            MemoRunner.BindSource<'S, 'K, 'Key, 'Prev, 'U>(source, f)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Bind<'S, 'K, 'AnyLeaf, 'Phase, 'Prev, 'U when 'S :> IReactive<'K>>
            (source: 'S, continuation: 'K -> MemoStep<'AnyLeaf, 'Phase, 'Prev, 'U>)
            : MemoStep<NotLeaf<DynamicKey>, BoundPhase, 'Prev, 'U> =
            MemoRunner.BindReactive<'S, 'K, 'AnyLeaf, 'Phase, 'Prev, 'U>(source, continuation)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Bind<'S, 'K, 'AnyLeaf, 'Phase, 'U when 'S :> IReactive<'K>>
            (source: 'S, continuation: 'K -> MemoTail<'AnyLeaf, 'Phase, 'U>)
            : MemoTail<NotLeaf<DynamicKey>, BoundPhase, 'U> =
            let g = source.Graph
            TailStatic (g, fun cmp _timing -> CeRuntime.CreateStaticTail (source :> IReactive<'K>, (fun k -> (continuation k).EvalMemo()), cmp))

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> MemoStep<'Leaf, BoundPhase, 'Prev, 'U>) : Memo<'U> =
            MemoRunner.EvalBound (d, false, ValueNone, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> MemoTail<'Leaf, BoundPhase, 'U>) : Memo<'U> =
            MemoRunner.EvalBoundTail (d, ValueNone, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemo<PureMode, NoCmp, NoTiming, 'Leaf, BoundPhase, 'Prev, 'U>) : Memo<'U> =
            MemoRunner.EvalBound ((fun () -> (d ()).Body()), false, ValueNone, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemo<OwningMode, NoCmp, NoTiming, 'Leaf, BoundPhase, 'Prev, 'U>) : Memo<'U> =
            MemoRunner.EvalBound ((fun () -> (d ()).Body()), true, ValueNone, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemo<PureMode, WithCmp<'U>, NoTiming, 'Leaf, BoundPhase, 'Prev, 'U>) : Memo<'U> =
            let cfg = d ()
            MemoRunner.EvalBound (cfg.Body, false, ValueSome cfg.Header.Cmp.Comparer, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemo<OwningMode, WithCmp<'U>, NoTiming, 'Leaf, BoundPhase, 'Prev, 'U>) : Memo<'U> =
            let cfg = d ()
            MemoRunner.EvalBound (cfg.Body, true, ValueSome cfg.Header.Cmp.Comparer, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemo<OptionMode, NoCmp, NoTiming, 'Leaf, BoundPhase, NoPrev, 'A option>) : Memo<'A option> =
            MemoRunner.EvalBoundOption ((fun () -> (d ()).Body()), ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemoTail<OwningMode, NoCmp, NoTiming, 'Leaf, BoundPhase, 'U>) : Memo<'U> =
            MemoRunner.EvalBoundTail ((fun () -> (d ()).Body()), ValueNone, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemoTail<PureMode, WithCmp<'U>, NoTiming, 'Leaf, BoundPhase, 'U>) : Memo<'U> =
            let cfg = d ()
            MemoRunner.EvalBoundTail (cfg.Body, ValueSome cfg.Header.Cmp.Comparer, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemoTail<OwningMode, WithCmp<'U>, NoTiming, 'Leaf, BoundPhase, 'U>) : Memo<'U> =
            let cfg = d ()
            MemoRunner.EvalBoundTail (cfg.Body, ValueSome cfg.Header.Cmp.Comparer, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemo<PureMode, NoCmp, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, NoPrev, 'U>) : Memo<'U> =
            let cfg = d ()
            MemoRunner.EvalBound (cfg.Body, false, ValueNone, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemo<OwningMode, NoCmp, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, NoPrev, 'U>) : Memo<'U> =
            let cfg = d ()
            MemoRunner.EvalBound (cfg.Body, true, ValueNone, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredMemo<PureMode, WithCmp<'U>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, NoPrev, 'U>)
            : Memo<'U> =
            let cfg = d ()
            MemoRunner.EvalBound (cfg.Body, false, ValueSome cfg.Header.Cmp.Comparer, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredMemo<OwningMode, WithCmp<'U>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, NoPrev, 'U>)
            : Memo<'U> =
            let cfg = d ()
            MemoRunner.EvalBound (cfg.Body, true, ValueSome cfg.Header.Cmp.Comparer, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredMemo<OptionMode, NoCmp, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, NoPrev, 'A option>)
            : Memo<'A option> =
            let cfg = d ()
            MemoRunner.EvalBoundOption (cfg.Body, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemoTail<PureMode, NoCmp, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'U>) : Memo<'U> =
            let cfg = d ()
            MemoRunner.EvalBoundTail (cfg.Body, ValueNone, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemoTail<OwningMode, NoCmp, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'U>) : Memo<'U> =
            let cfg = d ()
            MemoRunner.EvalBoundTail (cfg.Body, ValueNone, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemoTail<PureMode, WithCmp<'U>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'U>) : Memo<'U> =
            let cfg = d ()
            MemoRunner.EvalBoundTail (cfg.Body, ValueSome cfg.Header.Cmp.Comparer, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredMemoTail<OwningMode, WithCmp<'U>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'U>) : Memo<'U> =
            let cfg = d ()
            MemoRunner.EvalBoundTail (cfg.Body, ValueSome cfg.Header.Cmp.Comparer, ValueSome cfg.Header.Timing.Config)

    type EffectBuilder with
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.MergeSources<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
            (source1: 'S1, source2: 'S2)
            : MergedPair<'S1, 'S2, 'A, 'B> =
            MergedPair<'S1, 'S2, 'A, 'B>(source1, source2)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Combine
            (first: EffectStep<'L1, 'P1>, [<InlineIfLambda>] second: unit -> EffectStep<'L2, 'P2>)
            : EffectStep<NotLeaf<DynamicKey>, 'OutPhase> =
            EffectDynamicFn (
                Unchecked.defaultof<Graph>,
                fun () ->
                    first.EvalUnit ()
                    (second ()).EvalUnit()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.While
            ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> EffectStep<'L, 'P>)
            : EffectStep<NotLeaf<DynamicKey>, 'OutPhase> =
            EffectDynamicFn (
                Unchecked.defaultof<Graph>,
                fun () ->
                    while guard () do
                        (body ()).EvalUnit()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryWith
            ([<InlineIfLambda>] body: unit -> EffectStep<'L1, 'P1>, [<InlineIfLambda>] handler: exn -> EffectStep<'L2, 'P2>)
            : EffectStep<NotLeaf<DynamicKey>, 'OutPhase> =
            EffectDynamicFn (
                Unchecked.defaultof<Graph>,
                fun () ->
                    try
                        (body ()).EvalUnit()
                    with ex ->
                        CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalUnit())
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryFinally
            ([<InlineIfLambda>] body: unit -> EffectStep<'L, 'P>, [<InlineIfLambda>] compensation: unit -> unit)
            : EffectStep<NotLeaf<DynamicKey>, 'OutPhase> =
            EffectDynamicFn (
                Unchecked.defaultof<Graph>,
                fun () ->
                    try
                        (body ()).EvalUnit()
                    finally
                        compensation ()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Using
            (resource: 'D, [<InlineIfLambda>] body: 'D -> EffectStep<'L, 'P>)
            : EffectStep<NotLeaf<DynamicKey>, 'OutPhase> when 'D :> IDisposable =
            EffectRunner.UsingStep (resource, body)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.For(sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> EffectStep<'L, 'P>) : EffectStep<NotLeaf<DynamicKey>, 'OutPhase> =
            EffectDynamicFn (
                Unchecked.defaultof<Graph>,
                fun () ->
                    for item in sequence do
                        (body item).EvalUnit()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Bind<'S, 'K, 'AnyLeaf, 'Phase when 'S :> IReactive<'K>>
            (source: 'S, continuation: 'K -> EffectStep<'AnyLeaf, 'Phase>)
            : EffectStep<NotLeaf<DynamicKey>, BoundPhase> =
            if InternalCeState.IsEvaluating then
                let key = CeRuntime.ReadEffectTracked<'S, 'K> source
                EffectRunner.RunStepCont<'S, 'K, 'AnyLeaf, 'Phase>(source, key, continuation)
                EffectUnit
            else
                let g = source.Graph

                EffectDynamicFn (
                    g,
                    fun () ->
                        let key = CeRuntime.ReadEffectTracked<'S, 'K> source
                        EffectRunner.RunStepCont<'S, 'K, 'AnyLeaf, 'Phase>(source, key, continuation)
                )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> EffectStep<'Leaf, BoundPhase>) : unit =
            EffectRunner.EvalBound (d, false, ValueNone)
            |> ignore

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredEffect<UnitOut, NoTiming, 'Leaf, BoundPhase>) : unit =
            EffectRunner.EvalBound ((fun () -> (d ()).Body()), false, ValueNone)
            |> ignore

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredEffect<NodeOut, NoTiming, 'Leaf, BoundPhase>) : INode =
            EffectRunner.EvalBound ((fun () -> (d ()).Body()), true, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredEffect<UnitOut, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase>) : unit =
            let cfg = d ()

            EffectRunner.EvalBound (cfg.Body, false, ValueSome cfg.Header.Timing.Config)
            |> ignore

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredEffect<NodeOut, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase>) : INode =
            let cfg = d ()
            EffectRunner.EvalBound (cfg.Body, true, ValueSome cfg.Header.Timing.Config)

    type EditableBuilder with
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.MergeSources<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
            (source1: 'S1, source2: 'S2)
            : MergedPair<'S1, 'S2, 'A, 'B> =
            MergedPair<'S1, 'S2, 'A, 'B>(source1, source2)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Combine
            (first: EditableStep<'P1, 'Prev, unit>, [<InlineIfLambda>] second: unit -> EditableStep<'P2, 'Prev, 'U>)
            : EditableStep<'OutPhase, 'Prev, 'U> =
            EditableRunner.CombineSteps (first, second)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.While
            ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> EditableStep<'P, 'Prev, unit>)
            : EditableStep<'OutPhase, 'Prev, unit> =
            EditableRunner.WhileStep (guard, body)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryWith
            ([<InlineIfLambda>] body: unit -> EditableStep<'P1, 'Prev, 'U>, [<InlineIfLambda>] handler: exn -> EditableStep<'P2, 'Prev, 'U>)
            : EditableStep<'OutPhase, 'Prev, 'U> =
            EditableRunner.TryWithStep (body, handler)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryFinally
            ([<InlineIfLambda>] body: unit -> EditableStep<'P, 'Prev, 'U>, [<InlineIfLambda>] compensation: unit -> unit)
            : EditableStep<'OutPhase, 'Prev, 'U> =
            EditableRunner.TryFinallyStep (body, compensation)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Using
            (resource: 'D, [<InlineIfLambda>] body: 'D -> EditableStep<'P, 'Prev, 'U>)
            : EditableStep<'OutPhase, 'Prev, 'U> when 'D :> IDisposable =
            EditableRunner.UsingStep (resource, body)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.For(sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> EditableStep<'P, 'Prev, unit>) : EditableStep<'OutPhase, 'Prev, unit> =
            EditableRunner.ForSeqStep (sequence, body)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> EditableStep<BoundPhase, 'Prev, 'U>) : Editable<'U> =
            EditableRunner.EvalBound (d, false)

    type DraftBuilder with
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.MergeSources<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
            (source1: 'S1, source2: 'S2)
            : MergedPair<'S1, 'S2, 'A, 'B> =
            MergedPair<'S1, 'S2, 'A, 'B>(source1, source2)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Combine
            (first: EditableStep<'P1, 'Prev, unit>, [<InlineIfLambda>] second: unit -> EditableStep<'P2, 'Prev, 'U>)
            : EditableStep<'OutPhase, 'Prev, 'U> =
            EditableRunner.CombineSteps (first, second)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.While
            ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> EditableStep<'P, 'Prev, unit>)
            : EditableStep<'OutPhase, 'Prev, unit> =
            EditableRunner.WhileStep (guard, body)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryWith
            ([<InlineIfLambda>] body: unit -> EditableStep<'P1, 'Prev, 'U>, [<InlineIfLambda>] handler: exn -> EditableStep<'P2, 'Prev, 'U>)
            : EditableStep<'OutPhase, 'Prev, 'U> =
            EditableRunner.TryWithStep (body, handler)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryFinally
            ([<InlineIfLambda>] body: unit -> EditableStep<'P, 'Prev, 'U>, [<InlineIfLambda>] compensation: unit -> unit)
            : EditableStep<'OutPhase, 'Prev, 'U> =
            EditableRunner.TryFinallyStep (body, compensation)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Using
            (resource: 'D, [<InlineIfLambda>] body: 'D -> EditableStep<'P, 'Prev, 'U>)
            : EditableStep<'OutPhase, 'Prev, 'U> when 'D :> IDisposable =
            EditableRunner.UsingStep (resource, body)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.For(sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> EditableStep<'P, 'Prev, unit>) : EditableStep<'OutPhase, 'Prev, unit> =
            EditableRunner.ForSeqStep (sequence, body)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> EditableStep<BoundPhase, 'Prev, 'U>) : Editable<'U> =
            EditableRunner.EvalBound (d, true)

    type BoundaryBuilder with
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.MergeSources<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
            (source1: 'S1, source2: 'S2)
            : MergedPair<'S1, 'S2, 'A, 'B> =
            MergedPair<'S1, 'S2, 'A, 'B>(source1, source2)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Combine
            (first: BoundaryStep<'P1, unit>, [<InlineIfLambda>] second: unit -> BoundaryStep<'P2, 'U>)
            : BoundaryStep<'OutPhase, 'U> =
            BoundaryDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    first.EvalValue ()
                    (second ()).EvalValue()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.While
            ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> BoundaryStep<'P, unit>)
            : BoundaryStep<'OutPhase, unit> =
            BoundaryDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    while guard () do
                        (body ()).EvalValue()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryWith
            ([<InlineIfLambda>] body: unit -> BoundaryStep<'P1, 'U>, [<InlineIfLambda>] handler: exn -> BoundaryStep<'P2, 'U>)
            : BoundaryStep<'OutPhase, 'U> =
            BoundaryDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    try
                        (body ()).EvalValue()
                    with ex ->
                        CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalValue())
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryFinally
            ([<InlineIfLambda>] body: unit -> BoundaryStep<'P, 'U>, [<InlineIfLambda>] compensation: unit -> unit)
            : BoundaryStep<'OutPhase, 'U> =
            BoundaryDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    try
                        (body ()).EvalValue()
                    finally
                        compensation ()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Using
            (resource: 'D, [<InlineIfLambda>] body: 'D -> BoundaryStep<'P, 'U>)
            : BoundaryStep<'OutPhase, 'U> when 'D :> IDisposable =
            BoundaryRunner.UsingStep (resource, body)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.For(sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> BoundaryStep<'P, unit>) : BoundaryStep<'OutPhase, unit> =
            BoundaryDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    for item in sequence do
                        (body item).EvalValue()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredBoundary<WithPending<'U>, NoFailed, NoCmp, BoundPhase, 'U>) : Boundary<'U> =
            let cfg = d ()
            BoundaryRunner.EvalBound (cfg.Body, ValueSome cfg.Header.Pend.OnPending, ValueNone, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredBoundary<NoPending, WithFailed<'U>, NoCmp, BoundPhase, 'U>) : Boundary<'U> =
            let cfg = d ()
            BoundaryRunner.EvalBound (cfg.Body, ValueNone, ValueSome cfg.Header.Fail.OnFailed, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredBoundary<WithPending<'U>, WithFailed<'U>, NoCmp, BoundPhase, 'U>) : Boundary<'U> =
            let cfg = d ()
            BoundaryRunner.EvalBound (cfg.Body, ValueSome cfg.Header.Pend.OnPending, ValueSome cfg.Header.Fail.OnFailed, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredBoundary<WithPending<'U>, NoFailed, WithCmp<'U>, BoundPhase, 'U>) : Boundary<'U> =
            let cfg = d ()
            BoundaryRunner.EvalBound (cfg.Body, ValueSome cfg.Header.Pend.OnPending, ValueNone, ValueSome cfg.Header.Cmp.Comparer)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredBoundary<NoPending, WithFailed<'U>, WithCmp<'U>, BoundPhase, 'U>) : Boundary<'U> =
            let cfg = d ()
            BoundaryRunner.EvalBound (cfg.Body, ValueNone, ValueSome cfg.Header.Fail.OnFailed, ValueSome cfg.Header.Cmp.Comparer)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredBoundary<WithPending<'U>, WithFailed<'U>, WithCmp<'U>, BoundPhase, 'U>) : Boundary<'U> =
            let cfg = d ()

            BoundaryRunner.EvalBound (
                cfg.Body,
                ValueSome cfg.Header.Pend.OnPending,
                ValueSome cfg.Header.Fail.OnFailed,
                ValueSome cfg.Header.Cmp.Comparer
            )

    type RowBuilder with
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Combine(first: RowStep<'P1, unit>, [<InlineIfLambda>] second: unit -> RowStep<'P2, 'V>) : RowStep<'OutPhase, 'V> =
            RowThunk (fun () ->
                first.EvalValue ()
                (second ()).EvalValue())

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.While([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> RowStep<'P, unit>) : RowStep<'OutPhase, unit> =
            RowThunk (fun () ->
                while guard () do
                    (body ()).EvalValue())

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryWith
            ([<InlineIfLambda>] body: unit -> RowStep<'P1, 'V>, [<InlineIfLambda>] handler: exn -> RowStep<'P2, 'V>)
            : RowStep<'OutPhase, 'V> =
            RowThunk (fun () ->
                try
                    (body ()).EvalValue()
                with ex ->
                    CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalValue()))

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryFinally
            ([<InlineIfLambda>] body: unit -> RowStep<'P, 'V>, [<InlineIfLambda>] compensation: unit -> unit)
            : RowStep<'OutPhase, 'V> =
            RowThunk (fun () ->
                try
                    (body ()).EvalValue()
                finally
                    compensation ())

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Using(resource: 'D, [<InlineIfLambda>] body: 'D -> RowStep<'P, 'V>) : RowStep<'OutPhase, 'V> when 'D :> IDisposable =
            RowThunk (fun () -> CeRuntime.RunUsing (resource, fun () -> (body resource).EvalValue()))

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.For(sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> RowStep<'P, unit>) : RowStep<'OutPhase, unit> =
            RowThunk (fun () ->
                for item in sequence do
                    (body item).EvalValue())

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> RowStep<BoundPhase, 'V>) : unit -> 'V =
            fun () -> CeRuntime.EvalRow (fun () -> (d ()).EvalValue())

    type AsyncMemoBuilder with
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.MergeSources<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
            (source1: 'S1, source2: 'S2)
            : MergedPair<'S1, 'S2, 'A, 'B> =
            MergedPair<'S1, 'S2, 'A, 'B>(source1, source2)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.ReturnFrom(value: Task) : AsyncStep<'Leaf, 'Phase, unit> =
            AsyncRunner.ReturnUnitTask value

#if !FABLE_COMPILER
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.ReturnFrom(value: ValueTask) : AsyncStep<'Leaf, 'Phase, unit> =
            AsyncRunner.ReturnUnitValueTask value
#endif

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Combine
            (first: AsyncStep<'L1, 'P1, unit>, [<InlineIfLambda>] second: unit -> AsyncStep<'L2, 'P2, 'U>)
            : AsyncStep<NotLeaf<DynamicKey>, 'OutPhase, 'U> =
            AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> AsyncRunner.EvalCombine (first, second, prev, ct))

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.While
            ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> AsyncStep<'L, 'P, unit>)
            : AsyncStep<NotLeaf<DynamicKey>, 'OutPhase, unit> =
            AsyncDynamic (Unchecked.defaultof<Graph>, fun _ ct -> AsyncRunner.EvalWhile (guard, body, ct))

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryWith
            ([<InlineIfLambda>] body: unit -> AsyncStep<'L1, 'P1, 'U>, [<InlineIfLambda>] handler: exn -> AsyncStep<'L2, 'P2, 'U>)
            : AsyncStep<NotLeaf<DynamicKey>, 'OutPhase, 'U> =
            AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> AsyncRunner.EvalTryWith (body, handler, prev, ct))

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryFinally
            ([<InlineIfLambda>] body: unit -> AsyncStep<'L, 'P, 'U>, [<InlineIfLambda>] compensation: unit -> unit)
            : AsyncStep<NotLeaf<DynamicKey>, 'OutPhase, 'U> =
            AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> AsyncRunner.EvalTryFinally (body, compensation, prev, ct))

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Using
            (resource: 'D, [<InlineIfLambda>] body: 'D -> AsyncStep<'L, 'P, 'U>)
            : AsyncStep<NotLeaf<DynamicKey>, 'OutPhase, 'U> when 'D :> IDisposable =
            AsyncRunner.UsingStep (resource, body)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.For
            (sequence: seq<'T>, [<InlineIfLambda>] body: 'T -> AsyncStep<'L, 'P, unit>)
            : AsyncStep<NotLeaf<DynamicKey>, 'OutPhase, unit> =
            AsyncDynamic (Unchecked.defaultof<Graph>, fun _ ct -> AsyncRunner.EvalForSeq (sequence, body, ct))

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.BindReturn(source: Task, f: unit -> 'U) : AsyncStep<'OutLeaf, 'OutPhase, 'U> =
            AsyncDynamic (Unchecked.defaultof<Graph>, fun _ _ -> AsyncRunner.EvalBindUnitTaskReturn (source, f))

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Bind(source: Task, continuation: unit -> AsyncStep<IsLeaf, ColdPhase, 'U>) : AsyncStep<'OutLeaf, 'OutPhase, 'U> =
            AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> AsyncRunner.EvalBindUnitTask (source, continuation, prev, ct))

#if !FABLE_COMPILER
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.BindReturn(source: ValueTask, f: unit -> 'U) : AsyncStep<'OutLeaf, 'OutPhase, 'U> =
            AsyncDynamic (Unchecked.defaultof<Graph>, fun _ _ -> AsyncRunner.EvalBindUnitValueTaskReturn (source, f))

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Bind(source: ValueTask, continuation: unit -> AsyncStep<IsLeaf, ColdPhase, 'U>) : AsyncStep<'OutLeaf, 'OutPhase, 'U> =
            AsyncDynamic (Unchecked.defaultof<Graph>, fun prev ct -> AsyncRunner.EvalBindUnitValueTask (source, continuation, prev, ct))
#endif

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Bind<'S, 'K, 'AnyLeaf, 'ContPhase, 'U when 'S :> IReactive<'K>>
            (source: 'S, continuation: 'K -> AsyncStep<'AnyLeaf, 'ContPhase, 'U>)
            : AsyncStep<NotLeaf<DynamicKey>, BoundPhase, 'U> =
            AsyncRunner.BindReactiveDynamic<'S, 'K, 'AnyLeaf, 'ContPhase, 'U>(source, continuation)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> AsyncStep<'Leaf, BoundPhase, 'U>) : AsyncMemo<'U> =
            AsyncRunner.EvalBound (d, false, ValueNone, ValueNone, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredAsync<PureMode, AsyncOpts<DefaultPolicy, NoCmp>, NoTiming, 'Leaf, BoundPhase, 'U>) : AsyncMemo<'U> =
            AsyncRunner.EvalBound ((fun () -> (d ()).Body()), false, ValueNone, ValueNone, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<OwningMode, AsyncOpts<DefaultPolicy, NoCmp>, NoTiming, 'Leaf, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            AsyncRunner.EvalBound ((fun () -> (d ()).Body()), true, ValueNone, ValueNone, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredAsync<PureMode, AsyncOpts<ExplicitPolicy, NoCmp>, NoTiming, 'Leaf, BoundPhase, 'U>) : AsyncMemo<'U> =
            let cfg = d ()
            AsyncRunner.EvalBound (cfg.Body, false, ValueSome cfg.Header.Pol.Pol.Policy, ValueNone, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<OwningMode, AsyncOpts<ExplicitPolicy, NoCmp>, NoTiming, 'Leaf, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()
            AsyncRunner.EvalBound (cfg.Body, true, ValueSome cfg.Header.Pol.Pol.Policy, ValueNone, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<PureMode, AsyncOpts<DefaultPolicy, WithCmp<'U>>, NoTiming, 'Leaf, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()
            AsyncRunner.EvalBound (cfg.Body, false, ValueNone, ValueSome cfg.Header.Pol.Cmp.Comparer, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<OwningMode, AsyncOpts<DefaultPolicy, WithCmp<'U>>, NoTiming, 'Leaf, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()
            AsyncRunner.EvalBound (cfg.Body, true, ValueNone, ValueSome cfg.Header.Pol.Cmp.Comparer, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<PureMode, AsyncOpts<ExplicitPolicy, WithCmp<'U>>, NoTiming, 'Leaf, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()
            AsyncRunner.EvalBound (cfg.Body, false, ValueSome cfg.Header.Pol.Pol.Policy, ValueSome cfg.Header.Pol.Cmp.Comparer, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<OwningMode, AsyncOpts<ExplicitPolicy, WithCmp<'U>>, NoTiming, 'Leaf, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()
            AsyncRunner.EvalBound (cfg.Body, true, ValueSome cfg.Header.Pol.Pol.Policy, ValueSome cfg.Header.Pol.Cmp.Comparer, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<PureMode, AsyncOpts<DefaultPolicy, NoCmp>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()
            AsyncRunner.EvalBound (cfg.Body, false, ValueNone, ValueNone, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<OwningMode, AsyncOpts<DefaultPolicy, NoCmp>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()
            AsyncRunner.EvalBound (cfg.Body, true, ValueNone, ValueNone, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<PureMode, AsyncOpts<ExplicitPolicy, NoCmp>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()
            AsyncRunner.EvalBound (cfg.Body, false, ValueSome cfg.Header.Pol.Pol.Policy, ValueNone, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<OwningMode, AsyncOpts<ExplicitPolicy, NoCmp>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()
            AsyncRunner.EvalBound (cfg.Body, true, ValueSome cfg.Header.Pol.Pol.Policy, ValueNone, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<PureMode, AsyncOpts<DefaultPolicy, WithCmp<'U>>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()
            AsyncRunner.EvalBound (cfg.Body, false, ValueNone, ValueSome cfg.Header.Pol.Cmp.Comparer, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<OwningMode, AsyncOpts<DefaultPolicy, WithCmp<'U>>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()
            AsyncRunner.EvalBound (cfg.Body, true, ValueNone, ValueSome cfg.Header.Pol.Cmp.Comparer, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<PureMode, AsyncOpts<ExplicitPolicy, WithCmp<'U>>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()

            AsyncRunner.EvalBound (
                cfg.Body,
                false,
                ValueSome cfg.Header.Pol.Pol.Policy,
                ValueSome cfg.Header.Pol.Cmp.Comparer,
                ValueSome cfg.Header.Timing.Config
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run
            (d: unit -> ConfiguredAsync<OwningMode, AsyncOpts<ExplicitPolicy, WithCmp<'U>>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'U>)
            : AsyncMemo<'U> =
            let cfg = d ()

            AsyncRunner.EvalBound (
                cfg.Body,
                true,
                ValueSome cfg.Header.Pol.Pol.Policy,
                ValueSome cfg.Header.Pol.Cmp.Comparer,
                ValueSome cfg.Header.Timing.Config
            )

    type StreamBuilder with
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.MergeSources<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
            (source1: 'S1, source2: 'S2)
            : MergedPair<'S1, 'S2, 'A, 'B> =
            MergedPair<'S1, 'S2, 'A, 'B>(source1, source2)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Combine
            (first: StreamStep<'L1, 'P1, unit>, [<InlineIfLambda>] second: unit -> StreamStep<'L2, 'P2, 'T>)
            : StreamStep<NotLeaf<DynamicKey>, 'OutPhase, 'T> =
            StreamDynamic (
                Unchecked.defaultof<Graph>,
                fun ct ->
                    first.EvalUnit ct
                    (second ()).EvalResult(ct)
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.While
            ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> StreamStep<'L, 'P, unit>)
            : StreamStep<NotLeaf<DynamicKey>, 'OutPhase, unit> =
            StreamDynamic (
                Unchecked.defaultof<Graph>,
                fun ct ->
                    while guard () do
                        (body ()).EvalUnit(ct)

                    StreamEvalUnit
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryWith
            ([<InlineIfLambda>] body: unit -> StreamStep<'L1, 'P1, 'T>, [<InlineIfLambda>] handler: exn -> StreamStep<'L2, 'P2, 'T>)
            : StreamStep<NotLeaf<DynamicKey>, 'OutPhase, 'T> =
            StreamDynamic (
                Unchecked.defaultof<Graph>,
                fun ct ->
                    try
                        (body ()).EvalResult(ct)
                    with ex ->
                        CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalResult(ct))
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryFinally
            ([<InlineIfLambda>] body: unit -> StreamStep<'L, 'P, 'T>, [<InlineIfLambda>] compensation: unit -> unit)
            : StreamStep<NotLeaf<DynamicKey>, 'OutPhase, 'T> =
            StreamDynamic (
                Unchecked.defaultof<Graph>,
                fun ct ->
                    try
                        (body ()).EvalResult(ct)
                    finally
                        compensation ()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Using
            (resource: 'D, [<InlineIfLambda>] body: 'D -> StreamStep<'L, 'P, 'T>)
            : StreamStep<NotLeaf<DynamicKey>, 'OutPhase, 'T> when 'D :> IDisposable =
            StreamRunner.UsingStep (resource, body)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.For
            (sequence: seq<'TItem>, [<InlineIfLambda>] body: 'TItem -> StreamStep<'L, 'P, unit>)
            : StreamStep<NotLeaf<DynamicKey>, 'OutPhase, unit> =
            StreamDynamic (
                Unchecked.defaultof<Graph>,
                fun ct ->
                    for item in sequence do
                        (body item).EvalUnit(ct)

                    StreamEvalUnit
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Bind<'S, 'K, 'AnyLeaf, 'ContPhase, 'T when 'S :> IReactive<'K>>
            (source: 'S, continuation: 'K -> StreamStep<'AnyLeaf, 'ContPhase, 'T>)
            : StreamStep<NotLeaf<DynamicKey>, BoundPhase, 'T> =
            StreamRunner.BindReactiveDynamic<'S, 'K, 'AnyLeaf, 'ContPhase, 'T>(source, continuation)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> StreamStep<'Leaf, BoundPhase, 'T>) : StreamMemo<'T> =
            StreamRunner.EvalBoundLatest (d, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredStream<LatestMode, NoTiming, 'Leaf, BoundPhase, 'T>) : StreamMemo<'T> =
            StreamRunner.EvalBoundLatest ((fun () -> (d ()).Body()), ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredStream<FoldMode<'S, 'T>, NoTiming, 'Leaf, BoundPhase, 'T>) : StreamMemo<'S> =
            let cfg = d ()
            StreamRunner.EvalBoundFold (cfg.Body, cfg.Header.Mode.Seed, cfg.Header.Mode.Folder, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredStream<LatestMode, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'T>) : StreamMemo<'T> =
            let cfg = d ()
            StreamRunner.EvalBoundLatest (cfg.Body, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Run(d: unit -> ConfiguredStream<FoldMode<'S, 'T>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'T>) : StreamMemo<'S> =
            let cfg = d ()
            StreamRunner.EvalBoundFold (cfg.Body, cfg.Header.Mode.Seed, cfg.Header.Mode.Folder, ValueSome cfg.Header.Timing.Config)

    type BridgeBuilder<'T> with
        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.MergeSources<'S1, 'S2, 'A, 'B when 'S1 :> IReactive<'A> and 'S2 :> IReactive<'B>>
            (source1: 'S1, source2: 'S2)
            : MergedPair<'S1, 'S2, 'A, 'B> =
            MergedPair<'S1, 'S2, 'A, 'B>(source1, source2)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Combine
            (first: BridgeStep<'L1, 'P1, unit>, [<InlineIfLambda>] second: unit -> BridgeStep<'L2, 'P2, 'U>)
            : BridgeStep<NotLeaf<DynamicKey>, 'OutPhase, 'U> =
            BridgeDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    first.EvalValue ()
                    (second ()).EvalValue()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.While
            ([<InlineIfLambda>] guard: unit -> bool, [<InlineIfLambda>] body: unit -> BridgeStep<'L, 'P, unit>)
            : BridgeStep<NotLeaf<DynamicKey>, 'OutPhase, unit> =
            BridgeDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    while guard () do
                        (body ()).EvalValue()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryWith
            ([<InlineIfLambda>] body: unit -> BridgeStep<'L1, 'P1, 'U>, [<InlineIfLambda>] handler: exn -> BridgeStep<'L2, 'P2, 'U>)
            : BridgeStep<NotLeaf<DynamicKey>, 'OutPhase, 'U> =
            BridgeDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    try
                        (body ()).EvalValue()
                    with ex ->
                        CeRuntime.RunTryWithHandler (ex, fun () -> (handler ex).EvalValue())
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.TryFinally
            ([<InlineIfLambda>] body: unit -> BridgeStep<'L, 'P, 'U>, [<InlineIfLambda>] compensation: unit -> unit)
            : BridgeStep<NotLeaf<DynamicKey>, 'OutPhase, 'U> =
            BridgeDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    try
                        (body ()).EvalValue()
                    finally
                        compensation ()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Using<'D, 'L, 'P, 'OutPhase, 'U when 'D :> IDisposable>
            (resource: 'D, [<InlineIfLambda>] body: 'D -> BridgeStep<'L, 'P, 'U>)
            : BridgeStep<NotLeaf<DynamicKey>, 'OutPhase, 'U> =
            BridgeRunner.UsingStep (resource, body)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.For
            (sequence: seq<'Item>, [<InlineIfLambda>] body: 'Item -> BridgeStep<'L, 'P, unit>)
            : BridgeStep<NotLeaf<DynamicKey>, 'OutPhase, unit> =
            BridgeDynamic (
                Unchecked.defaultof<Graph>,
                fun () ->
                    for item in sequence do
                        (body item).EvalValue()
            )

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline _.Bind<'S, 'K, 'AnyLeaf, 'Phase, 'T when 'S :> IReactive<'K>>
            (source: 'S, continuation: 'K -> BridgeStep<'AnyLeaf, 'Phase, 'T>)
            : BridgeStep<NotLeaf<DynamicKey>, BoundPhase, 'T> =
            BridgeRunner.BindReactiveDynamic<'S, 'K, 'AnyLeaf, 'Phase, 'T>(source, continuation)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline this.Run(d: unit -> BridgeStep<'Leaf, BoundPhase, 'T>) : unit =
            BridgeRunner.EvalBound (this.Port, d, false, ValueNone, ValueNone)
            |> ignore

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline this.Run(d: unit -> ConfiguredBridge<UnitOut, NoCmp, NoTiming, 'Leaf, BoundPhase, 'T>) : unit =
            BridgeRunner.EvalBound (this.Port, (fun () -> (d ()).Body()), false, ValueNone, ValueNone)
            |> ignore

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline this.Run(d: unit -> ConfiguredBridge<NodeOut, NoCmp, NoTiming, 'Leaf, BoundPhase, 'T>) : INode =
            BridgeRunner.EvalBound (this.Port, (fun () -> (d ()).Body()), true, ValueNone, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline this.Run(d: unit -> ConfiguredBridge<UnitOut, WithCmp<'T>, NoTiming, 'Leaf, BoundPhase, 'T>) : unit =
            let cfg = d ()

            BridgeRunner.EvalBound (this.Port, cfg.Body, false, ValueSome cfg.Header.Cmp.Comparer, ValueNone)
            |> ignore

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline this.Run(d: unit -> ConfiguredBridge<NodeOut, WithCmp<'T>, NoTiming, 'Leaf, BoundPhase, 'T>) : INode =
            let cfg = d ()
            BridgeRunner.EvalBound (this.Port, cfg.Body, true, ValueSome cfg.Header.Cmp.Comparer, ValueNone)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline this.Run(d: unit -> ConfiguredBridge<UnitOut, NoCmp, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'T>) : unit =
            let cfg = d ()

            BridgeRunner.EvalBound (this.Port, cfg.Body, false, ValueNone, ValueSome cfg.Header.Timing.Config)
            |> ignore

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline this.Run(d: unit -> ConfiguredBridge<NodeOut, NoCmp, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'T>) : INode =
            let cfg = d ()
            BridgeRunner.EvalBound (this.Port, cfg.Body, true, ValueNone, ValueSome cfg.Header.Timing.Config)

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline this.Run(d: unit -> ConfiguredBridge<UnitOut, WithCmp<'T>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'T>) : unit =
            let cfg = d ()

            BridgeRunner.EvalBound (this.Port, cfg.Body, false, ValueSome cfg.Header.Cmp.Comparer, ValueSome cfg.Header.Timing.Config)
            |> ignore

        [<EditorBrowsable(EditorBrowsableState.Never)>]
        member inline this.Run(d: unit -> ConfiguredBridge<NodeOut, WithCmp<'T>, TimedSpec<'Clk>, NotLeaf<StaticKey>, BoundPhase, 'T>) : INode =
            let cfg = d ()
            BridgeRunner.EvalBound (this.Port, cfg.Body, true, ValueSome cfg.Header.Cmp.Comparer, ValueSome cfg.Header.Timing.Config)
