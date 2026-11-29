namespace Ranvier

open System
open System.Collections.Generic
open System.Threading
open System.Threading.Tasks

/// <summary>Identity tests on generic values.</summary>
module internal Identity =
#if FABLE_COMPILER
    /// <summary>True when <c>a</c> and <c>b</c> are <c>===</c>.</summary>
    let inline same (a: 'A) (b: 'A) : bool =
        obj.ReferenceEquals (a, b)

    /// <summary>True when <c>a</c> and <c>b</c> are <c>===</c> or equal under <c>equal</c>.</summary>
    let inline sameSeed (equal: IEqualityComparer<'A>) (a: 'A) (b: 'A) : bool =
        obj.ReferenceEquals (a, b)
        || (not (Platform.isNull (box equal))
            && equal.Equals (a, b))

    /// <summary>True when <c>a</c> and <c>b</c> are <c>===</c> or both NaN.</summary>
    [<Fable.Core.Emit("($0 === $1 || ($0 !== $0 && $1 !== $1))")>]
    let unchanged (a: 'A) (b: 'A) : bool =
        obj.ReferenceEquals (a, b)
#else
    /// <summary>
    /// True when <c>a</c> and <c>b</c> are the same object. Always false for a value type, and allocates no box for one.
    /// </summary>
    let inline same (a: 'A) (b: 'A) : bool =
        not typeof<'A>.IsValueType
        && obj.ReferenceEquals (a, b)

    /// <summary>True when <c>a</c> and <c>b</c> match by reference or under the encoded <c>equal</c> sentinel.</summary>
    let inline sameSeed (equal: IEqualityComparer<'A>) (a: 'A) (b: 'A) : bool =
        if typeof<'A>.IsValueType then
            ComparerSentinel.equals equal a b
        elif obj.ReferenceEquals (box a, box b) then
            true
        elif obj.ReferenceEquals (equal, null) then
            false
        else
            equal.Equals (a, b)

    /// <summary>
    /// True when <c>b</c> is <c>a</c>: the same object, or an equal value for a value type or a string. NaN equals NaN.
    /// </summary>
    let inline unchanged (a: 'A) (b: 'A) : bool =
        if typeof<'A>.IsValueType then
            Collections.Generic.EqualityComparer<'A>.Default.Equals(a, b)
        else
            JsComparer<'A>.Instance.Equals(a, b)
#endif

/// <summary>A seed value with the number of its publication: 1 for the first, one more for each unequal value after it.</summary>
#if FABLE_COMPILER
[<Sealed; AllowNullLiteral>]
type internal Stamp<'T>(version: int, value: 'T) =
    member _.Version = version
    member _.Value = value

/// <summary>Compares stamps by publication version alone.</summary>
[<Sealed>]
type internal StampComparer<'T> private () =
    static member val Instance: Collections.Generic.IEqualityComparer<Stamp<'T>> =
        { new Collections.Generic.IEqualityComparer<Stamp<'T>> with
            member _.Equals(a, b) =
                a.Version = b.Version

            member _.GetHashCode(stamp) =
                stamp.Version
        }
#else
[<Struct; CustomEquality; NoComparison>]
type internal Stamp<'T>(version: int, value: 'T) =
    member _.Version = version
    member _.Value = value

    interface INonThrowingEquality

    interface IEquatable<Stamp<'T>> with
        member _.Equals(other: Stamp<'T>) =
            version = other.Version

    override _.Equals(other: obj) =
        match other with
        | :? Stamp<'T> as o -> version = o.Version
        | _ -> false

    override _.GetHashCode() = version
#endif

/// <summary>A stored edit carrying the seed version it was recorded against, or <c>Version &lt; 0</c> when unedited.</summary>
#if FABLE_COMPILER
[<Sealed>]
type internal EditState<'T>(version: int, value: 'T) =
    member _.Version = version
    member _.Value = value
    static member val Unedited = EditState<'T>(-1, Unchecked.defaultof<'T>)
#else
[<Struct; NoComparison; NoEquality>]
type internal EditState<'T>(version: int, value: 'T) =
    member _.Version = version
    member _.Value = value
    static member inline Unedited = EditState<'T>(-1, Unchecked.defaultof<'T>)
#endif

/// <summary>
/// Equality of two edit states: both unedited (<c>Version &lt; 0</c>), or equal versions whose values are equal under
/// the encoded comparer sentinel <c>equal</c>.
/// </summary>
[<Sealed>]
type internal EditComparer<'T>(equal: IEqualityComparer<'T>) =
    static member val Default: IEqualityComparer<EditState<'T>> = EditComparer<'T>(Unchecked.defaultof<_>) :> IEqualityComparer<EditState<'T>>

    interface IEqualityComparer<EditState<'T>> with
        member _.Equals(a, b) =
            a.Version = b.Version
            && (a.Version < 0
                || ComparerSentinel.equals equal a.Value b.Value)

        member _.GetHashCode(edit) =
            edit.Version

/// <summary>
/// A value seeded from upstream that accepts local edits. <c>Value</c> holds the edit while one is in force and the seed's
/// value otherwise. Owned by the scope current at creation.
/// </summary>
/// <remarks>
/// <para>
/// An editable made by <c>createEditable</c> drops its edit once the seed publishes a value unequal to its previous one,
/// under the graph's equality policy. Every such publication counts, so A → B → A drops the edit when B was published.
/// Writes that end at an equal value within one seed run (a batch, or a seed nothing read in between) keep the edit.
/// A draft, made by <c>createDraft</c>, keeps its edit until <c>Reset</c>.
/// </para>
/// <para>
/// An edit made while the seed is pending belongs to the seed's last settled value. While the seed is pending an edit in
/// force stays in force; a seed failure replaces the value of an editable, and a draft's edit hides it.
/// </para>
/// </remarks>
[<Sealed>]
type Editable<'T> internal (graph: Graph, seed: 'T voption -> 'T, draft: bool) =
    let equal = graph.EncodedComparer<'T>()

    /// <summary>The version of the seed's last published value; 0 before the first.</summary>
    let mutable settled = 0

    let stamped =
        Memo.CreateWithComparer (
            graph,
            (fun (previous: Stamp<'T> voption) ->
                let next =
                    seed (
                        match previous with
                        | ValueSome stamp -> ValueSome stamp.Value
                        | ValueNone -> ValueNone
                    )

                match previous with
                | ValueSome stamp when Identity.sameSeed equal stamp.Value next -> stamp
                | _ ->
                    let version =
                        match previous with
                        | ValueSome stamp -> stamp.Version + 1
                        | ValueNone -> 1

                    settled <- version
                    Stamp (version, next)),
            ScopeMode.Pure,
#if FABLE_COMPILER
            StampComparer<'T>.Instance
#else
            EqualityComparer<Stamp<'T>>.Default
#endif
        )

    let edit =
        Signal<EditState<'T>>
            .CreateWithComparer(
                graph,
                EditState<'T>.Unedited,
                if Platform.isNull (box equal) then
                    EditComparer<'T>.Default
                else
                    EditComparer<'T>(equal) :> IEqualityComparer<EditState<'T>>
            )

    /// <summary>True when an edit made against seed version <c>version</c> is still in force. A tracked read of the seed.</summary>
    let inForce (version: int) =
#if FABLE_COMPILER
        if draft then
            true
        elif stamped.TrackIfCleanAndReady () then
            stamped.Peek.Version = version
        else
            match stamped.TryValue with
            | Ready stamp -> stamp.Version = version
            | Pending -> version = settled
            | Failed _ -> false
#else
        if draft then
            true
        else
            match stamped.TryValue with
            | Ready stamp -> stamp.Version = version
            | Pending -> version = settled
            | Failed _ -> false
#endif

    let readEditedOrSeed (version: int) (edited: 'T) =
#if FABLE_COMPILER
        if draft then
            edited
        elif stamped.TrackIfCleanAndReady () then
            let stamp = stamped.Peek

            if stamp.Version = version then edited else stamp.Value
        else
            match stamped.TryValue with
            | Ready stamp ->
                if stamp.Version = version then edited
                elif stamped.IsStaleNode then stamped.Value.Value
                else stamp.Value
            | Pending -> if version = settled then edited else stamped.Value.Value
            | Failed _ -> stamped.Value.Value
#else
        if draft then
            edited
        else
            match stamped.TryValue with
            | Ready stamp ->
                if stamp.Version = version then edited
                elif stamped.IsStaleNode then stamped.Value.Value
                else stamp.Value
            | Pending -> if version = settled then edited else stamped.Value.Value
            | Failed _ -> stamped.Value.Value
#endif

    let value =
        Memo.CreateUnit (
            graph,
            (fun () ->
                let currentEdit = edit.Value

                if currentEdit.Version >= 0 then
                    readEditedOrSeed currentEdit.Version currentEdit.Value
                else
                    stamped.Value.Value),
            ScopeMode.Pure
        )

    /// <summary>
    /// A tracked read of the edit in force, or of the seed's value. Setting it records an edit and wakes readers.
    /// </summary>
    /// <remarks>
    /// The getter raises <c>NotReadyException</c> while the seed is pending with no edit in force, and the seed's
    /// exception while it has failed. The setter brings the seed current, untracked, and records the edit against the
    /// seed's last settled value.
    /// </remarks>
    /// <exception cref="T:System.InvalidOperationException">Set off the graph's thread under a guarded graph.</exception>
    member _.Value
        with get () = value.Value
        and set (v: 'T) =
            graph.AssertOnGraphThread "An editable write"

            if stamped.IsStaleNode then
                stamped.EnsureCurrent ()

            edit.Value <- EditState (settled, v)

    /// <summary>A non-throwing, tracked read of <c>Value</c>.</summary>
    member _.TryValue: Reading<'T> = value.TryValue

    /// <summary>An untracked read of the last computed <c>Value</c>, without recomputing.</summary>
    member _.Peek = value.Peek

    /// <summary>The status of <c>Value</c> after its last computation.</summary>
    member _.Status = value.Status

    /// <summary>True while an edit is in force. A tracked read.</summary>
    member _.IsEdited =
        let currentEdit = edit.Value

        currentEdit.Version >= 0
        && inForce currentEdit.Version

    /// <summary>A tracked read of the seed's current value, whether or not an edit is in force.</summary>
    /// <remarks>Raises <c>NotReadyException</c> while the seed is pending and the seed's exception while it has failed.</remarks>
    member _.Upstream = stamped.Value.Value

    /// <summary>Drops the edit, so <c>Value</c> reads the seed.</summary>
    /// <exception cref="T:System.InvalidOperationException">Called off the graph's thread under a guarded graph.</exception>
    member _.Reset() =
        edit.Value <- EditState<'T>.Unedited

    /// <summary>Detaches both derived nodes from their sources. Idempotent; the enclosing owner calls it at disposal.</summary>
    member _.Dispose() =
        value.Dispose ()
        stamped.Dispose ()

    member internal _.Graph = graph
    member internal _.ValueMemo = value

    interface IReactive<'T> with
        member _.Graph = graph

        member this.ReadTracked() =
            this.Value

    interface ITryReactive<'T> with
        member this.ReadTryTracked() =
            this.TryValue

/// <summary>
/// Direct function-based reactive node factories, scope controls, and collection constructors resolving <c>Graph.Current</c>.
/// </summary>
/// <remarks>
/// Prefer <c>open Ranvier.CE</c> (<c>signal</c>, <c>memo</c>, <c>memoTable</c>, <c>effect</c>, <c>bridge</c>, <c>dispatch</c>,
/// <c>row</c>, <c>asyncMemo</c>, <c>stream</c>, <c>editable</c>, <c>draft</c>, <c>boundary</c>, <c>root</c>, <c>batched</c>,
/// <c>untracked</c>, <c>cleanup</c>) in F# for fused Phase-1 <c>let! ... and! ...</c> nodes and untracked Phase-2 bodies.
/// </remarks>
[<AutoOpen>]
module Api =
    /// <summary>An empty editable collection with insertion order and reactive rows.</summary>
    /// <remarks>Mutations (<c>AddOrUpdate</c>, <c>Remove</c>) and row lookups are <c>O(1)</c> amortized; space is <c>O(N)</c>.</remarks>
    let createKeyedCollection (keyOf: 'V -> 'K) : KeyedCollection<'K, 'V> =
        if Platform.isNull (box keyOf) then
            nullArg "keyOf"

        new KeyedCollection<'K, 'V> (Graph.Current, keyOf)

    let private requireComparer (comparer: IEqualityComparer<'T>) =
        if Platform.isNull comparer then
            nullArg "comparer"

    /// <summary>Creates a writable <see cref="T:Ranvier.Signal`1"/> on <c>Graph.Current</c>.</summary>
    /// <remarks>Time: <c>O(1)</c> creation and read, <c>O(observers)</c> write. See also <c>Ranvier.CE.signal</c>.</remarks>
    let createSignal (initial: 'T) =
        Signal (Graph.Current, initial)

    /// <summary>A settable source whose write cutoff uses <c>comparer</c> instead of the graph's equality policy.</summary>
    /// <remarks>Time: <c>O(1)</c> creation and read. See also <c>Ranvier.CE.signal</c> with <c>comparer</c>.</remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c> is null.</exception>
    let createSignalWithComparer (comparer: IEqualityComparer<'T>) (initial: 'T) =
        requireComparer comparer
        Signal.CreateWithComparer (Graph.Current, initial, comparer)

    /// <summary>A pure derived value, recomputed on demand once an input it read has changed.</summary>
    /// <remarks>
    /// <c>compute</c> is pure (creating owned nodes or cleanups fails with <c>InvalidOperationException</c>; use
    /// <c>createMemoWith</c> instead) and receives the last published value (<c>ValueNone</c> initially). Prefer
    /// <c>Ranvier.CE.memo</c> for static Phase-1 <c>let! ... and! ...</c> fusion and untracked Phase-2 bodies.
    /// </remarks>
    /// <example>
    /// <code lang="fsharp">
    /// let total = createMemo (fun prev -> ValueOption.defaultValue 0 prev + amount.Value)
    /// </code>
    /// </example>
    let createMemo (compute: 'T voption -> 'T) =
        Memo.Create (Graph.Current, compute, ScopeMode.Pure)

    /// <summary>A pure memo whose value cutoff uses <c>comparer</c> instead of the graph's equality policy.</summary>
    /// <remarks>Pending and failed transitions still propagate; see also <c>Ranvier.CE.memo</c> with <c>comparer</c>.</remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c> is null.</exception>
    let createMemoWithComparer (comparer: IEqualityComparer<'T>) (compute: 'T voption -> 'T) =
        requireComparer comparer
        Memo.CreateWithComparer (Graph.Current, compute, ScopeMode.Pure, comparer)

    /// <summary>
    /// A derived value that owns the nodes and cleanups <c>compute</c> creates, discharging them before the next run and at
    /// disposal.
    /// </summary>
    /// <remarks>
    /// <c>compute</c> receives the last published value (<c>ValueNone</c> initially); cleanups run untracked before re-run.
    /// Create async nodes outside <c>compute</c> so flights do not restart on settle; see also <c>Ranvier.CE.memo</c> with
    /// <c>owning</c>.
    /// </remarks>
    let createMemoWith (compute: 'T voption -> 'T) =
        Memo.Create (Graph.Current, compute, ScopeMode.Owning)

    /// <summary>An owning memo whose value cutoff uses <c>comparer</c> instead of the graph's equality policy.</summary>
    /// <remarks>Each run's nodes and cleanups are disposed before the next run and with the memo, including after an equal result.</remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c> is null.</exception>
    let createOwningMemoWithComparer (comparer: IEqualityComparer<'T>) (compute: 'T voption -> 'T) =
        requireComparer comparer
        Memo.CreateWithComparer (Graph.Current, compute, ScopeMode.Owning, comparer)

    let private requireRead (read: unit -> 'T) =
        if Platform.isNull (box read) then
            nullArg "read"

    let private requireCompute (compute: 'T -> 'U) =
        if Platform.isNull (box compute) then
            nullArg "compute"

    /// <summary>
    /// A derived value split into a tracked pure <c>read</c> and an untracked pure <c>compute</c> invoked when
    /// <c>read</c> settles on an unequal key.
    /// </summary>
    /// <remarks>
    /// Pending or failed <c>read</c> states surface while preserving the last settled key and cached <c>compute</c> outcome.
    /// <c>Ranvier.CE.memo</c> compiles Phase-1 <c>let! ... and! ...</c> binds directly to this split form.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>read</c> or <c>compute</c> is null.</exception>
    let createMemoOn (read: unit -> 'T) (compute: 'T -> 'U) : Memo<'U> =
        requireRead read
        requireCompute compute
        Memo.CreateOn (Graph.Current, read, compute, ScopeMode.Pure, ValueNone)

    /// <summary>A split pure memo whose output cutoff uses <c>comparer</c> instead of the graph's equality policy.</summary>
    /// <remarks>Input keys from <c>read</c> compare under the graph's equality policy; pending and failed transitions still propagate.</remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c>, <c>read</c>, or <c>compute</c> is null.</exception>
    let createMemoOnWithComparer (comparer: IEqualityComparer<'U>) (read: unit -> 'T) (compute: 'T -> 'U) : Memo<'U> =
        requireComparer comparer
        requireRead read
        requireCompute compute
        Memo.CreateOn (Graph.Current, read, compute, ScopeMode.Pure, ValueSome comparer)

    /// <summary>
    /// A split memo whose <c>compute</c> owns the nodes and cleanups it creates, discharged before the next
    /// <c>compute</c> on an unequal settled key and at disposal.
    /// </summary>
    /// <remarks>
    /// <c>read</c> remains pure and tracked. A pending, failed, or equal <c>read</c> keeps the active <c>compute</c>
    /// scope and outcome intact; reading a pending source inside <c>compute</c> fails the memo with
    /// <c>InvalidOperationException</c>.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>read</c> or <c>compute</c> is null.</exception>
    let createMemoWithOn (read: unit -> 'T) (compute: 'T -> 'U) : Memo<'U> =
        requireRead read
        requireCompute compute
        Memo.CreateOn (Graph.Current, read, compute, ScopeMode.Owning, ValueNone)

    /// <summary>An owning split memo whose output cutoff uses <c>comparer</c> instead of the graph's equality policy.</summary>
    /// <remarks>An unequal settled key from <c>read</c> discharges the previous <c>compute</c> scope even when outputs compare equal.</remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c>, <c>read</c>, or <c>compute</c> is null.</exception>
    let createOwningMemoOnWithComparer (comparer: IEqualityComparer<'U>) (read: unit -> 'T) (compute: 'T -> 'U) : Memo<'U> =
        requireComparer comparer
        requireRead read
        requireCompute compute
        Memo.CreateOn (Graph.Current, read, compute, ScopeMode.Owning, ValueSome comparer)

    /// <summary>
    /// A side effect, run once now and again whenever something it read changes. Disposed with the enclosing scope.
    /// </summary>
    /// <remarks>
    /// Cleanups run untracked before re-run and at disposal; create async sources outside <c>body</c> so flights do not
    /// restart on settle. Prefer <c>Ranvier.CE.effect</c> to split tracked Phase-1 reads from an untracked Phase-2 action.
    /// </remarks>
    let createEffect (body: unit -> unit) =
        Effect.Create (Graph.Current, body) |> ignore

    /// <summary>An effect, as <c>createEffect</c> makes, returned as its node so its <c>Status</c> can be read.</summary>
    /// <remarks>See also <c>Ranvier.CE.effect</c> with the <c>node</c> header operation.</remarks>
    let createEffectNode (body: unit -> unit) : INode =
        Effect.Create (Graph.Current, body) :> INode

    /// <summary>
    /// A side effect split in two: <c>compute</c> reads the dependencies and <c>act</c> performs the effect with its
    /// result. Disposed with the enclosing scope.
    /// </summary>
    /// <remarks>
    /// <c>compute</c> is pure; <c>act</c> runs untracked in an owning scope only when <c>compute</c> settles on an unequal
    /// value. <c>Ranvier.CE.effect</c> compiles Phase-1 <c>let! ... and! ...</c> binds directly to this split form.
    /// </remarks>
    let createEffectOn (compute: unit -> 'T) (act: 'T -> unit) =
        EffectOn<'T>.Create(Graph.Current, compute, act)
        |> ignore

    /// <summary>A split effect whose action cutoff uses <c>comparer</c> instead of the graph's equality policy.</summary>
    /// <remarks>Equal values keep the previous action's resources. Compute remains pure; act remains untracked and owning.</remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c> is null.</exception>
    let createEffectOnWithComparer (comparer: IEqualityComparer<'T>) (compute: unit -> 'T) (act: 'T -> unit) =
        requireComparer comparer

        EffectOn<'T>.CreateWithComparer(Graph.Current, compute, act, comparer)
        |> ignore

    /// <summary>
    /// Writes a signal's value to <c>target</c> on the next flush and after every change. Disposed with the enclosing
    /// scope.
    /// </summary>
    /// <remarks>
    /// Fixed single-edge binding (<c>O(1)</c> per flush write); <c>write</c> runs untracked and must not create nodes. For
    /// signal or port targets across graphs, see <c>bindSignalTo</c> and <c>Ranvier.CE.bridge</c>.
    /// </remarks>
    let bindSignal (source: Signal<'T>) (target: 'Target) (write: 'Target -> 'T -> unit) =
        Binding<'Target, 'T>.OfSignal(Graph.Current, source, target, write)
        |> ignore

    /// <summary>
    /// Writes a memo's value to <c>target</c> on the next flush and after every change. Disposed with the enclosing
    /// scope.
    /// </summary>
    /// <remarks>
    /// Fixed single-edge binding (<c>O(1)</c> per unequal settled flush); pending, failed, or equal recomputations leave
    /// <c>target</c> unchanged, and <c>write</c> runs untracked. See also <c>bindMemoTo</c> and <c>Ranvier.CE.bridge</c>.
    /// </remarks>
    let bindMemo (source: Memo<'T>) (target: 'Target) (write: 'Target -> 'T -> unit) =
        Binding<'Target, 'T>.OfMemo(Graph.Current, source, target, write)
        |> ignore

    /// <summary>
    /// Bridges <c>source</c> on <c>source.Graph</c> into <c>target</c> (on the same or another <c>Graph</c>) via
    /// <c>target</c>'s coalescing <see cref="T:Ranvier.SignalPort`1"/>. Disposed with <c>source.Graph</c>'s current
    /// owner.
    /// </summary>
    /// <remarks>
    /// Resolves <c>source.Graph</c> directly without <c>Activate ()</c>; off-thread bursts coalesce in <c>O(1)</c> with
    /// <c>0 B</c> steady-state allocation. For projected or multi-source bridges, prefer <c>Ranvier.CE.bridge</c>.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>source</c> or <c>target</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off <c>source.Graph</c>'s thread.</exception>
    let bindSignalTo (source: Signal<'T>) (target: Signal<'T>) : unit =
        if Platform.isNull (box source) then
            nullArg (nameof source)

        if Platform.isNull (box target) then
            nullArg (nameof target)

        if obj.ReferenceEquals (source, target) then
            invalidOp "Cannot bind a signal to itself."

        let g = source.Graph
        let port = target.CreatePort ()

        g.Entered (
            "Creating a node",
            fun () ->
                Binding<SignalPort<'T>, 'T>.OfSignal(g, source, port, fun p v -> p.Post v)
                |> ignore
        )

    /// <summary>
    /// Bridges settled values of <c>source</c> on <c>source.Graph</c> into <c>target</c> (on the same or another
    /// <c>Graph</c>) via <c>target</c>'s coalescing <see cref="T:Ranvier.SignalPort`1"/>. Disposed with
    /// <c>source.Graph</c>'s current owner.
    /// </summary>
    /// <remarks>
    /// Resolves <c>source.Graph</c> directly without <c>Activate ()</c> (<c>O(1)</c> / <c>0 B</c> off-thread coalescing);
    /// pending, failed, or equal values post nothing. See also <c>Ranvier.CE.bridge</c>.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>source</c> or <c>target</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off <c>source.Graph</c>'s thread.</exception>
    let bindMemoTo (source: Memo<'T>) (target: Signal<'T>) : unit =
        if Platform.isNull (box source) then
            nullArg (nameof source)

        if Platform.isNull (box target) then
            nullArg (nameof target)

        let g = source.Graph
        let port = target.CreatePort ()

        g.Entered (
            "Creating a node",
            fun () ->
                Binding<SignalPort<'T>, 'T>.OfMemo(g, source, port, fun p v -> p.Post v)
                |> ignore
        )

    /// <summary>
    /// A derived value computed asynchronously. Reads raise <c>NotReadyException</c> until the first result settles, and input
    /// changes start a new flight.
    /// </summary>
    /// <remarks>
    /// <c>compute</c> is pure up to its first suspending <c>await</c> (use <c>createAsyncWith</c> for owned nodes); read all
    /// reactive inputs before awaiting <c>Settled</c>. Prefer <c>Ranvier.CE.asyncMemo</c> for static Phase-1 binds.
    /// </remarks>
    let createAsync (compute: Previous<'T> -> CancellationToken -> Task<'T>) =
        AsyncMemo<'T>.Create(Graph.Current, compute, ScopeMode.PureAsync)

    /// <summary>
    /// An async value that owns the nodes <c>compute</c> creates up to its first <c>await</c> that suspends, disposed before
    /// the next flight starts and with the async value. An <c>await</c> on an already-completed task does not suspend.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A node created after that <c>await</c> by a continuation on the graph thread belongs to the graph's root; to keep it in
    /// the flight, create it inside <c>runWithOwner</c> with <c>getOwner ()</c> captured before the <c>await</c>. An async value
    /// created and read in <c>compute</c> before that <c>await</c> restarts its flight on every settle and never settles.
    /// </para>
    /// <para>
    /// <c>compute</c> receives the value last published as a <c>Previous</c>, as <c>createAsync</c>'s does: read every
    /// input, then await <c>Settled</c>.
    /// </para>
    /// </remarks>
    let createAsyncWith (compute: Previous<'T> -> CancellationToken -> Task<'T>) =
        AsyncMemo<'T>.Create(Graph.Current, compute, ScopeMode.Owning)

    /// <summary>
    /// <c>createAsync</c>, with flights under <c>policy</c> instead of the graph's <c>GraphOptions.FlightPolicy</c>.
    /// </summary>
    let createAsyncWithPolicy (policy: FlightPolicy) (compute: Previous<'T> -> CancellationToken -> Task<'T>) =
        AsyncMemo<'T>.Create(Graph.Current, compute, ScopeMode.PureAsync, policy)

    /// <summary>
    /// <c>createAsyncWith</c>, with flights under <c>policy</c> instead of the graph's <c>GraphOptions.FlightPolicy</c>.
    /// </summary>
    let createOwningAsyncWithPolicy (policy: FlightPolicy) (compute: Previous<'T> -> CancellationToken -> Task<'T>) =
        AsyncMemo<'T>.Create(Graph.Current, compute, ScopeMode.Owning, policy)

    /// <summary>
    /// <c>createAsync</c>, whose settled-value cutoff uses <c>comparer</c> instead of the graph's equality policy.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c> is null.</exception>
    let createAsyncWithComparer (comparer: IEqualityComparer<'T>) (compute: Previous<'T> -> CancellationToken -> Task<'T>) =
        requireComparer comparer
        AsyncMemo<'T>.Create(Graph.Current, compute, ScopeMode.PureAsync, comparer = comparer)

    /// <summary>
    /// <c>createAsyncWith</c>, whose settled-value cutoff uses <c>comparer</c> instead of the graph's equality policy.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c> is null.</exception>
    let createOwningAsyncWithComparer (comparer: IEqualityComparer<'T>) (compute: Previous<'T> -> CancellationToken -> Task<'T>) =
        requireComparer comparer
        AsyncMemo<'T>.Create(Graph.Current, compute, ScopeMode.Owning, comparer = comparer)

    let private requireAsyncCompute (compute: 'T -> Previous<'U> -> CancellationToken -> Task<'U>) =
        if UntrackedPhase.isNullFn3 compute then
            nullArg "compute"

    /// <summary>
    /// An async value split into a tracked pure <c>read</c> and an untracked pure <c>compute</c> launched when
    /// <c>read</c> settles on an unequal key.
    /// </summary>
    /// <remarks>
    /// A pending, failed, or equal <c>read</c> preserves any active flight and settled value for the last key;
    /// reading a pending source synchronously inside <c>compute</c> fails the run with <c>InvalidOperationException</c>.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>read</c> or <c>compute</c> is null.</exception>
    let createAsyncOn (read: unit -> 'T) (compute: 'T -> Previous<'U> -> CancellationToken -> Task<'U>) : AsyncMemo<'U> =
        requireRead read
        requireAsyncCompute compute
        let graph = Graph.Current
        AsyncMemo.CreateOn (graph, read, compute, ScopeMode.PureAsync, graph.Options.FlightPolicy)

    /// <summary>
    /// A split async value whose <c>compute</c> owns the nodes and cleanups created synchronously before its first
    /// suspending <c>await</c>, discharged before the next flight on an unequal settled key and at disposal.
    /// </summary>
    /// <remarks>
    /// <c>read</c> remains pure and tracked. A pending, failed, or equal <c>read</c> preserves the active flight,
    /// its owned scope, and its settled value.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>read</c> or <c>compute</c> is null.</exception>
    let createAsyncWithOn (read: unit -> 'T) (compute: 'T -> Previous<'U> -> CancellationToken -> Task<'U>) : AsyncMemo<'U> =
        requireRead read
        requireAsyncCompute compute
        let graph = Graph.Current
        AsyncMemo.CreateOn (graph, read, compute, ScopeMode.Owning, graph.Options.FlightPolicy)

    /// <summary>
    /// <c>createAsyncOn</c>, with flights under <c>policy</c> instead of the graph's <c>GraphOptions.FlightPolicy</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>read</c> or <c>compute</c> is null.</exception>
    let createAsyncOnWithPolicy
        (policy: FlightPolicy)
        (read: unit -> 'T)
        (compute: 'T -> Previous<'U> -> CancellationToken -> Task<'U>)
        : AsyncMemo<'U> =
        requireRead read
        requireAsyncCompute compute
        AsyncMemo.CreateOn (Graph.Current, read, compute, ScopeMode.PureAsync, policy)

    /// <summary>
    /// <c>createAsyncWithOn</c>, with flights under <c>policy</c> instead of the graph's <c>GraphOptions.FlightPolicy</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>read</c> or <c>compute</c> is null.</exception>
    let createOwningAsyncOnWithPolicy
        (policy: FlightPolicy)
        (read: unit -> 'T)
        (compute: 'T -> Previous<'U> -> CancellationToken -> Task<'U>)
        : AsyncMemo<'U> =
        requireRead read
        requireAsyncCompute compute
        AsyncMemo.CreateOn (Graph.Current, read, compute, ScopeMode.Owning, policy)

    /// <summary>
    /// <c>createAsyncOn</c>, whose settled-value cutoff uses <c>comparer</c> instead of the graph's equality policy.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c>, <c>read</c>, or <c>compute</c> is null.</exception>
    let createAsyncOnWithComparer
        (comparer: IEqualityComparer<'U>)
        (read: unit -> 'T)
        (compute: 'T -> Previous<'U> -> CancellationToken -> Task<'U>)
        : AsyncMemo<'U> =
        requireComparer comparer
        requireRead read
        requireAsyncCompute compute
        let graph = Graph.Current
        AsyncMemo.CreateOn (graph, read, compute, ScopeMode.PureAsync, graph.Options.FlightPolicy, comparer = comparer)

    /// <summary>
    /// <c>createAsyncWithOn</c>, whose settled-value cutoff uses <c>comparer</c> instead of the graph's equality policy.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c>, <c>read</c>, or <c>compute</c> is null.</exception>
    let createOwningAsyncOnWithComparer
        (comparer: IEqualityComparer<'U>)
        (read: unit -> 'T)
        (compute: 'T -> Previous<'U> -> CancellationToken -> Task<'U>)
        : AsyncMemo<'U> =
        requireComparer comparer
        requireRead read
        requireAsyncCompute compute
        let graph = Graph.Current
        AsyncMemo.CreateOn (graph, read, compute, ScopeMode.Owning, graph.Options.FlightPolicy, comparer = comparer)

    /// <summary>
    /// A source whose value arrives later, settled by hand rather than computed.
    /// </summary>
    let createAsyncSource<'T> () =
        AsyncSource<'T>(Graph.Current)

    let private requireStreamStart (start: 'K -> CancellationToken -> StreamSource<'T>) =
        if UntrackedPhase.isNullFn2 start then
            nullArg "start"

    /// <summary>
    /// The latest item of the stream <c>start</c> returns. Pending until the first item; a change to a value read by
    /// <c>start</c> cancels the stream and starts a new one.
    /// </summary>
    /// <remarks>
    /// Starts on first read; completing empty fails with <c>InvalidOperationException</c>. Off-thread items publish once per
    /// inbox drain; prefer <c>Ranvier.CE.stream</c> for static Phase-1 reactive key binds.
    /// </remarks>
    let createStream (start: CancellationToken -> StreamSource<'T>) =
        StreamMemo<'T>.Create(Graph.Current, Unchecked.defaultof<'T>, (fun _ item -> item), start, true)

    /// <summary>The fold of the stream's items into <c>seed</c>. Pending until the first item or the stream's completion.</summary>
    /// <remarks>
    /// <c>fold</c> runs on the delivering thread and must be pure; completing empty publishes <c>seed</c>, and restarts begin
    /// from <c>seed</c>. Prefer <c>Ranvier.CE.stream</c> with <c>fold</c>.
    /// </remarks>
    let createStreamFold (seed: 'S) (fold: 'S -> 'T -> 'S) (start: CancellationToken -> StreamSource<'T>) =
        StreamMemo<'S>.Create(Graph.Current, seed, fold, start, false)

    /// <summary>
    /// The latest item of a stream split into a tracked pure <c>read</c> and an untracked pure <c>start</c> invoked
    /// when <c>read</c> settles on an unequal key.
    /// </summary>
    /// <remarks>
    /// A pending, failed, or equal <c>read</c> leaves the current stream running; reading a pending source inside
    /// <c>start</c> fails the node with <c>InvalidOperationException</c>.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>read</c> or <c>start</c> is null.</exception>
    let createStreamOn (read: unit -> 'K) (start: 'K -> CancellationToken -> StreamSource<'T>) : StreamMemo<'T> =
        requireRead read
        requireStreamStart start
        StreamMemo.CreateOn (Graph.Current, read, start)

    /// <summary>
    /// The fold of a split stream's items into <c>seed</c>, restarting from <c>seed</c> when <c>read</c> settles on
    /// an unequal key.
    /// </summary>
    /// <remarks>
    /// Items arriving while <c>read</c> is pending or failed continue folding into the current key's state and
    /// surface once <c>read</c> recovers to an equal key.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>fold</c>, <c>read</c>, or <c>start</c> is null.</exception>
    let createStreamFoldOn
        (seed: 'S)
        (fold: 'S -> 'T -> 'S)
        (read: unit -> 'K)
        (start: 'K -> CancellationToken -> StreamSource<'T>)
        : StreamMemo<'S> =
        if UntrackedPhase.isNullFn2 fold then
            nullArg "fold"

        requireRead read
        requireStreamStart start
        StreamMemo.CreateFoldOn (Graph.Current, seed, fold, read, start)

    /// <summary>
    /// Substitutes <c>fallback</c> for as long as <c>body</c> is suspended, so the suspension stops here instead of
    /// propagating to everything downstream.
    /// </summary>
    /// <remarks>
    /// <c>fallback</c> receives the boundary's last value, <c>ValueNone</c> before its first; returning it keeps the
    /// last value shown while <c>body</c> reloads. Owns the nodes <c>body</c> creates and replaces them on every re-run.
    /// An async value created and read in <c>body</c> never settles: create it outside and read it in <c>body</c>.
    /// </remarks>
    let createSuspense (fallback: 'T voption -> 'T) (body: unit -> 'T) =
        Boundary<'T>.Create(Graph.Current, body, ValueSome fallback, ValueNone)

    /// <summary>A suspense boundary whose value cutoff uses <c>comparer</c> instead of the graph's equality policy.</summary>
    /// <remarks>Waiting and failure state changes still propagate; the fallback and ownership rules of <c>createSuspense</c> apply.</remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c> is null.</exception>
    let createSuspenseWithComparer (comparer: IEqualityComparer<'T>) (fallback: 'T voption -> 'T) (body: unit -> 'T) =
        requireComparer comparer
        Boundary<'T>.CreateWithComparer(Graph.Current, body, ValueSome fallback, ValueNone, comparer)

    /// <summary>Substitutes <c>recover ex last</c> when <c>body</c> throws.</summary>
    /// <remarks>
    /// <c>last</c> is the boundary's last value, <c>ValueNone</c> before its first. Owns the nodes <c>body</c> creates
    /// and replaces them on every re-run. An async value created and read in <c>body</c> never settles: create it
    /// outside and read it in <c>body</c>.
    /// </remarks>
    let createErrorBoundary (recover: exn -> 'T voption -> 'T) (body: unit -> 'T) =
        Boundary<'T>.Create(Graph.Current, body, ValueNone, ValueSome recover)

    /// <summary>An error boundary whose value cutoff uses <c>comparer</c> instead of the graph's equality policy.</summary>
    /// <remarks>A throwing comparer fails the boundary without invoking <c>recover</c>.</remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c> is null.</exception>
    let createErrorBoundaryWithComparer (comparer: IEqualityComparer<'T>) (recover: exn -> 'T voption -> 'T) (body: unit -> 'T) =
        requireComparer comparer
        Boundary<'T>.CreateWithComparer(Graph.Current, body, ValueNone, ValueSome recover, comparer)

    /// <summary>Substitutes <c>fallback last</c> while <c>body</c> is suspended and <c>recover ex last</c> when it throws.</summary>
    /// <remarks>
    /// <c>last</c> is the boundary's last value (<c>ValueNone</c> initially); owns nodes created in <c>body</c> and replaces
    /// them on re-run. Create async sources outside <c>body</c>; see also <c>Ranvier.CE.boundary</c>.
    /// </remarks>
    let createBoundary (fallback: 'T voption -> 'T) (recover: exn -> 'T voption -> 'T) (body: unit -> 'T) =
        Boundary<'T>.Create(Graph.Current, body, ValueSome fallback, ValueSome recover)

    /// <summary>A pending/error boundary whose value cutoff uses <c>comparer</c> instead of the graph's equality policy.</summary>
    /// <remarks>Waiting, caught errors and failure state changes still propagate.</remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>comparer</c> is null.</exception>
    let createBoundaryWithComparer
        (comparer: IEqualityComparer<'T>)
        (fallback: 'T voption -> 'T)
        (recover: exn -> 'T voption -> 'T)
        (body: unit -> 'T)
        =
        requireComparer comparer
        Boundary<'T>.CreateWithComparer(Graph.Current, body, ValueSome fallback, ValueSome recover, comparer)

    /// <summary>Runs <c>body</c> without recording reactive dependencies.</summary>
    /// <remarks>Enter/restore overhead is <c>O(1)</c>. See also <c>Ranvier.CE.untracked</c>.</remarks>
    let untrack (body: unit -> 'T) =
        Graph.Current.RunUntracked body

    /// <summary>Runs <c>body</c> with effects deferred until the outermost batch exits.</summary>
    /// <remarks>Enter overhead is <c>O(1)</c>. See also <c>Ranvier.CE.batched</c>.</remarks>
    let batch (body: unit -> 'T) =
        Graph.Current.RunBatch body

    /// <summary>
    /// Registers a LIFO cleanup with the innermost enclosing scope, running before re-run and at disposal (or immediately
    /// untracked on an already-disposed scope).
    /// </summary>
    /// <remarks>
    /// Registration is <c>O(1)</c>; raises <c>InvalidOperationException</c> inside pure bodies (<c>createMemo</c>,
    /// <c>createAsync</c>, row readers, <c>Lookup</c>). See also <c>Ranvier.CE.cleanup</c>.
    /// </remarks>
    let onCleanup (f: unit -> unit) =
        Graph.Current.AddCleanup f

    /// <summary>
    /// The innermost enclosing scope: the scope <c>onCleanup</c> registers with and
    /// new nodes attach to. Captured before an <c>await</c>, it is the scope
    /// <c>runWithOwner</c> needs after it.
    /// </summary>
    /// <remarks>
    /// Raises <c>InvalidOperationException</c> inside a pure body, as <c>onCleanup</c>
    /// does.
    /// </remarks>
    let getOwner () : Owner =
        Graph.Current.CurrentOwner

    /// <summary>
    /// The scope <c>getOwner</c> returns, or <c>ValueNone</c> inside a pure body. Inside a pure body the run continues
    /// unaffected, where <c>getOwner</c> raises and fails it even when the exception is caught.
    /// </summary>
    let tryGetOwner () : Owner voption =
        Graph.Current.TryCurrentOwner

    /// <summary>
    /// Runs <c>body</c> with <c>owner</c> as the scope new nodes and cleanups attach to, leaving dependency tracking
    /// unchanged.
    /// </summary>
    /// <remarks>
    /// Must run on the graph's thread; raises <c>InvalidOperationException</c> inside a pure body. See also <c>owner { ... }</c>
    /// under <c>open Ranvier.CE</c>.
    /// </remarks>
    let runWithOwner (owner: Owner) (body: unit -> 'T) : 'T =
        if Platform.isNull (box owner) then
            nullArg (nameof owner)

        let graph = Graph.Current

        graph.Entered (
            "Running with an owner",
            fun () ->
                graph.CurrentOwner |> ignore
                graph.RunOwned (owner, body)
        )

    /// <summary>Creates a nested disposable <c>Owner</c> scope and runs <c>body</c> inside it.</summary>
    /// <remarks>Scope allocation is <c>O(1)</c>. See also <c>Ranvier.CE.root</c>.</remarks>
    let createRoot (body: Owner -> 'T) =
        Graph.Current.RunRoot body

    /// <summary>Runs the effects already queued on the current graph, including inside a batch.</summary>
    /// <remarks>
    /// Off-thread inbox work waits for <see cref="M:Ranvier.Graph.Pump"/> (or marshal commands via <c>Graph.Dispatch</c> /
    /// <c>Ranvier.CE.dispatch</c>).
    /// </remarks>
    let flush () =
        Graph.Current.Flush ()

    /// <summary>
    /// A keyed collection derived from <c>source</c>: an ordered key array and one lazy reactive row per live key.
    /// </summary>
    /// <remarks>
    /// <c>keyOf</c> must be pure and duplicate-free (equal items yield equal keys). <c>factory</c> runs once per added key
    /// untracked in a per-key owning scope and returns a pure row reader (compose readers with <c>Ranvier.CE.row</c>). Passes
    /// scan <c>source</c> in <c>O(N)</c> with prefix/suffix trim and <c>O(M)</c> middle-window diffing (<c>O(N)</c> space).
    /// </remarks>
    let createProjectionWith (keyOf: 'T -> 'K) (factory: (unit -> 'T) -> (unit -> 'V)) (source: unit -> 'T seq) : Projection<'K, 'V> =
        new KeyedProjection<'T, 'K, 'V> (Graph.Current, keyOf, Unchecked.defaultof<'T -> 'V>, factory, source) :> Projection<'K, 'V>

    /// <summary>
    /// <c>createProjectionWith</c> with <c>options</c>.
    /// </summary>
    /// <remarks>
    /// With <c>ProjectionOptions.CreateFirst</c> a pass creates its added rows, then retires its removed rows, then
    /// writes survivors' items and publishes the key set. A factory that raises fails the pass: the rows the pass created
    /// are disposed, last first, and every row, item and key stays as the previous pass applied it. The next change to a
    /// source retries the pass, and until then every read raises the failure the pass held without running a factory. Without
    /// the option, each read of a failed projection retries the pass.
    /// </remarks>
    let createProjectionWithOptions
        (options: ProjectionOptions)
        (keyOf: 'T -> 'K)
        (factory: (unit -> 'T) -> (unit -> 'V))
        (source: unit -> 'T seq)
        : Projection<'K, 'V> =
        let rows =
            new KeyedProjection<'T, 'K, 'V> (Graph.Current, keyOf, Unchecked.defaultof<'T -> 'V>, factory, source)

        rows.CreateFirst <- (options &&& ProjectionOptions.CreateFirst) = ProjectionOptions.CreateFirst
        rows :> Projection<'K, 'V>

    /// <summary>
    /// A keyed projection whose row value is the factory's result, stored once per key and read without a row memo.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>factory</c> runs once per key, untracked, inside a scope that lives until the key is removed, and receives an
    /// accessor for the key's latest item. A tracked read of a row tracks the key set, so the reader wakes when the key
    /// leaves. Without <c>ProjectionOptions.CreateFirst</c> a factory failure is stored and raised by every read of the
    /// row; with it, the failure fails the pass as <c>createProjectionWithOptions</c> describes.
    /// </para>
    /// <para>
    /// <c>NewValueReader</c>, <c>AsObservableCollection</c> and the <c>Projection</c> combinators raise
    /// <c>NotSupportedException</c> on the projection.
    /// </para>
    /// </remarks>
    let createProjectionOnce
        (options: ProjectionOptions)
        (keyOf: 'T -> 'K)
        (factory: (unit -> 'T) -> 'V)
        (source: unit -> 'T seq)
        : Projection<'K, 'V> =
        let rows =
            new KeyedProjection<'T, 'K, 'V> (Graph.Current, keyOf, Unchecked.defaultof<'T -> 'V>, Unchecked.defaultof<_>, source)

        rows.CreateFirst <- (options &&& ProjectionOptions.CreateFirst) = ProjectionOptions.CreateFirst
        rows.UseOnce factory
        rows :> Projection<'K, 'V>

    /// <summary>
    /// <c>createProjectionWith keyOf (fun item -> fun () -> map (item ())) source</c>,
    /// with one fewer node per key. <c>map</c> re-runs when the key's item changes or
    /// a value it read changes, and raises <c>InvalidOperationException</c> if it
    /// creates an owned node; per-key nodes belong in <c>createProjectionWith</c>'s
    /// factory.
    /// </summary>
    let createProjection (keyOf: 'T -> 'K) (map: 'T -> 'V) (source: unit -> 'T seq) : Projection<'K, 'V> =
        new KeyedProjection<'T, 'K, 'V> (Graph.Current, keyOf, map, Unchecked.defaultof<_>, source) :> Projection<'K, 'V>

    /// <summary>
    /// <c>createProjectionWith</c> keyed by position: Solid's <c>indexArray</c>. The
    /// factory runs once per slot, and the accessor returns the slot's current
    /// item.
    /// </summary>
    let createIndexProjectionWith (factory: (unit -> 'T) -> (unit -> 'V)) (source: unit -> 'T seq) : Projection<int, 'V> =
        new IndexProjection<'T, 'V> (Graph.Current, Unchecked.defaultof<'T -> 'V>, factory, source) :> Projection<int, 'V>

    /// <summary>
    /// <c>createProjection</c> keyed by position: the row at a slot survives its
    /// item changing.
    /// </summary>
    let createIndexProjection (map: 'T -> 'V) (source: unit -> 'T seq) : Projection<int, 'V> =
        new IndexProjection<'T, 'V> (Graph.Current, map, Unchecked.defaultof<_>, source) :> Projection<int, 'V>

    /// <summary>
    /// A pointwise push-invalidated index over an open key domain: cells exist only while observed, and source transitions
    /// recompute only keys named by <c>affected</c>.
    /// </summary>
    /// <remarks>
    /// <c>affected prev next</c> must yield every key whose value can differ (<c>O(affected)</c> per transition,
    /// <c>O(observed keys)</c> space, <c>0</c> unobserved retention). <c>f</c> and <c>affected</c> are pure; <c>source</c> is
    /// owning.
    /// </remarks>
    let createLookup (f: 'S -> 'K -> 'V) (affected: 'S -> 'S -> 'K seq) (source: unit -> 'S) : Lookup<'K, 'V> =
        (new LookupOf<'S, 'K, 'V> (Graph.Current, f, affected, source)).Init()

    /// <summary>
    /// Pointwise membership in a single-valued selection: <c>selector.Get k</c> is <c>true</c> for the selected key and
    /// <c>false</c> for every other.
    /// </summary>
    /// <remarks>
    /// Time: <c>O(1)</c> per selection change, waking at most <c>{prev, next}</c> with zero intermediate allocations; space:
    /// <c>O(observed keys)</c> (<c>0</c> unobserved retention). Keys compare structurally.
    /// </remarks>
    let createSelector (source: unit -> 'K) : Lookup<'K, bool> =
        (new SelectorLookup<'K> (Graph.Current, source)).Init()

    let private createValueMemoTableCore<'K, 'V when 'K: equality>
        (graph: Graph)
        (valueEqual: IEqualityComparer<'V>)
        (weighOpt: ('V -> int64) voption)
        (maxWeight: int64)
        (maxDormantNodes: int)
        (keyComparer: IEqualityComparer<'K> voption)
        (onCycle: ('K -> 'V) voption)
        (compute: 'K -> 'V)
        : MemoTable<'K, 'V> =
        if Platform.isNull (box compute) then
            nullArg (nameof compute)

        graph.Entered (
            "Creating a node",
            fun () ->
                let tbl =
                    new ValueMemoTable<'K, 'V> (graph, compute, valueEqual, weighOpt, maxWeight, maxDormantNodes, keyComparer, onCycle)

                tbl.AttachToEnclosingOwner ()
                tbl :> MemoTable<'K, 'V>
        )

    let private createStampMemoTableCore<'K, 'V, 'Stamp when 'K: equality>
        (graph: Graph)
        (stampOf: 'V -> 'Stamp)
        (stampEqual: IEqualityComparer<'Stamp>)
        (weighOpt: ('V -> int64) voption)
        (maxWeight: int64)
        (maxDormantNodes: int)
        (keyComparer: IEqualityComparer<'K> voption)
        (onCycle: ('K -> 'V) voption)
        (compute: 'K -> 'V)
        : MemoTable<'K, 'V> =
        if Platform.isNull (box stampOf) then
            nullArg (nameof stampOf)

        if Platform.isNull (box compute) then
            nullArg (nameof compute)

        graph.Entered (
            "Creating a node",
            fun () ->
                let tbl =
                    new StampMemoTable<'K, 'V, 'Stamp> (
                        graph,
                        compute,
                        stampOf,
                        stampEqual,
                        weighOpt,
                        maxWeight,
                        maxDormantNodes,
                        keyComparer,
                        onCycle
                    )

                tbl.AttachToEnclosingOwner ()
                tbl :> MemoTable<'K, 'V>
        )

    /// <summary>
    /// A bounded reactive memoization table holding at most <c>maxEntries</c> resident values under the graph's
    /// equality policy. Evicted keys keep lightweight reactive slots for live observers and refill on demand.
    /// </summary>
    /// <remarks>Time: <c>O(1)</c> amortized hit/LRU update; space: bounded by <c>maxEntries</c>. See also <c>Ranvier.CE.memoTable</c>.</remarks>
    let createMemoTable<'K, 'V when 'K: equality> (maxEntries: int) (compute: 'K -> 'V) : MemoTable<'K, 'V> =
        if maxEntries < 0 then
            invalidArg (nameof maxEntries) "maxEntries must be non-negative."

        let g = Graph.Current

        createValueMemoTableCore g (g.EncodedComparer<'V>()) ValueNone (int64 maxEntries) Int32.MaxValue ValueNone ValueNone compute

    /// <summary>
    /// A bounded reactive memoization table holding at most <c>maxEntries</c> resident values, comparing resident
    /// recomputations with <c>comparer</c>.
    /// </summary>
    let createMemoTableWithComparer<'K, 'V when 'K: equality>
        (comparer: IEqualityComparer<'V>)
        (maxEntries: int)
        (compute: 'K -> 'V)
        : MemoTable<'K, 'V> =
        if Platform.isNull comparer then
            nullArg (nameof comparer)

        if maxEntries < 0 then
            invalidArg (nameof maxEntries) "maxEntries must be non-negative."

        let g = Graph.Current

        createValueMemoTableCore g (ComparerSentinel.encode comparer) ValueNone (int64 maxEntries) Int32.MaxValue ValueNone ValueNone compute

    /// <summary>
    /// A weighted bounded reactive memoization table whose resident payloads stay within <c>maxWeight</c> using
    /// <c>weigh</c> (negative weights clamp to <c>0L</c>; single values exceeding <c>maxWeight</c> return directly
    /// without evicting warm entries).
    /// </summary>
    let createMemoTableWeighted<'K, 'V when 'K: equality> (maxWeight: int64) (weigh: 'V -> int64) (compute: 'K -> 'V) : MemoTable<'K, 'V> =
        if Platform.isNull (box weigh) then
            nullArg (nameof weigh)

        let g = Graph.Current

        createValueMemoTableCore g (g.EncodedComparer<'V>()) (ValueSome weigh) maxWeight Int32.MaxValue ValueNone ValueNone compute

    /// <summary>
    /// A bounded reactive memoization table holding at most <c>maxEntries</c> resident payloads while retaining
    /// each slot's lightweight <c>'Stamp</c> across payload eviction so downstream cutoff and effect run counts
    /// are completely invariant to eviction.
    /// </summary>
    let createMemoTableByStamp<'K, 'V, 'Stamp when 'K: equality> (maxEntries: int) (stampOf: 'V -> 'Stamp) (compute: 'K -> 'V) : MemoTable<'K, 'V> =
        if maxEntries < 0 then
            invalidArg (nameof maxEntries) "maxEntries must be non-negative."

        let g = Graph.Current

        createStampMemoTableCore g stampOf (g.EncodedComparer<'Stamp>()) ValueNone (int64 maxEntries) Int32.MaxValue ValueNone ValueNone compute

    /// <summary>
    /// A weighted bounded reactive memoization table using <c>stampOf</c> for eviction-invariant cutoff and
    /// <c>weigh</c> against <c>maxWeight</c> for resident payload budgeting.
    /// </summary>
    let createMemoTableByStampWeighted<'K, 'V, 'Stamp when 'K: equality>
        (maxWeight: int64)
        (weigh: 'V -> int64)
        (stampOf: 'V -> 'Stamp)
        (compute: 'K -> 'V)
        : MemoTable<'K, 'V> =
        if Platform.isNull (box weigh) then
            nullArg (nameof weigh)

        let g = Graph.Current

        createStampMemoTableCore g stampOf (g.EncodedComparer<'Stamp>()) (ValueSome weigh) maxWeight Int32.MaxValue ValueNone ValueNone compute

    /// <summary>
    /// A memo holding <c>select ()</c>. While the inner value stays equal under the graph's equality policy, the memo
    /// keeps its previous <c>Some</c> instance and its dependents stay asleep.
    /// </summary>
    /// <remarks>
    /// A hand-written <c>createMemo</c> returning <c>Some</c> allocates a new wrapper per run and, on .NET, wakes its
    /// dependents on every run. A re-run that selects the same instance performs no inner comparison. Under
    /// <c>StructuralPolicy</c> the memo's own cutoff adds one deep compare of the inner value per re-run.
    /// </remarks>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body, such as a <c>createMemo</c> body.</exception>
    /// <example>
    /// <code lang="fsharp">
    /// let todo3 = createOptionMemo (fun () -> state.Value.Todos |> List.tryFind (fun t -> t.Id = 3))
    /// </code>
    /// </example>
    let createOptionMemo (select: unit -> 'A option) : Memo<'A option> =
        let graph = Graph.Current
        let equal = graph.EncodedComparer<'A>()

        let compute (last: 'A option voption) =
            let next = select ()

            match last, next with
            | ValueSome (Some previous as kept), Some current when
                Identity.same previous current
                || ComparerSentinel.equals equal previous current
                ->
                kept
            | _ -> next

        Memo.Create (graph, compute, ScopeMode.Pure)

    /// <summary>
    /// A value seeded by <c>seed</c> that accepts local edits. An edit is dropped once the seed publishes an unequal value.
    /// </summary>
    /// <remarks>
    /// <c>seed</c> is pure and receives its own last published value (<c>ValueNone</c> initially). Costs one signal and two
    /// memos (<c>O(1)</c>); see also <c>Ranvier.CE.editable</c>.
    /// </remarks>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body, such as a <c>createMemo</c> body.</exception>
    /// <example>
    /// <code lang="fsharp">
    /// let quantity = createEditable (fun _ -> order.Value.Quantity)
    /// quantity.Value &lt;- 3        // local edit
    /// order.Value &lt;- reloaded    // an unequal quantity drops the edit
    /// </code>
    /// </example>
    let createEditable (seed: 'T voption -> 'T) : Editable<'T> =
        Editable<'T>(Graph.Current, seed, false)

    /// <summary>
    /// A value seeded by <c>seed</c> that accepts local edits. An edit stays in force until <c>Reset</c>, whatever the
    /// seed publishes.
    /// </summary>
    /// <remarks>
    /// <c>seed</c> is pure and receives its own last published value (<c>ValueNone</c> initially); <c>Upstream</c> reads the
    /// live seed while edited. Costs one signal and two memos (<c>O(1)</c>); see also <c>Ranvier.CE.draft</c>.
    /// </remarks>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body, such as a <c>createMemo</c> body.</exception>
    /// <example>
    /// <code lang="fsharp">
    /// let name = createDraft (fun _ -> user.Value.Name)
    /// name.Value &lt;- "Ada"   // kept when user changes
    /// name.Reset ()          // reads user.Value.Name again
    /// </code>
    /// </example>
    let createDraft (seed: 'T voption -> 'T) : Editable<'T> =
        Editable<'T>(Graph.Current, seed, true)

[<Sealed>]
type internal StreamMemoAdapter<'T>(src: StreamMemo<'T>) =
    inherit CombinatorSource<'T>()

    override _.Graph = src.Graph
    override _.Source = src :> ISource
    override _.Node = src :> INode

    override _.RefreshAndCheckStale(n: MemoNode) =
        (src :> ISource).UpdateIfNecessary()

        if not n.IsDisposed && (src :> ISource).IsStale then
            CombinatorHelpers.markStaleAfterRefresh (n, src.IsSplit)

    override _.MarkStaleAfterPreRefresh(n: MemoNode) =
        if not n.IsDisposed && (src :> ISource).IsStale then
            CombinatorHelpers.markStaleAfterRefresh (n, src.IsSplit)

    override _.Status = src.Status
    override _.Peek = src.Peek
    override _.Failure = src.Failure

/// <summary>Updates and derived combinators over <see cref="T:Ranvier.Signal`1"/>.</summary>
/// <remarks>
/// Combinators allocate one static node in <c>O(1)</c> without <c>graph.Activate ()</c>; <c>post</c> and <c>createPort</c>
/// coalesce off-thread writes in <c>O(1)</c> time and <c>0 B</c> steady-state space. See also <c>Ranvier.CE.memo</c>.
/// </remarks>
[<RequireQualifiedAccess>]
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module Signal =
    /// <summary>
    /// Writes <c>f signal.Peek</c> to <c>signal</c>. Readers wake only when the result differs from the current value
    /// under the signal's cutoff comparer.
    /// </summary>
    /// <remarks>
    /// Untracked <c>O(1)</c> peek plus <c>O(observers)</c> mark on unequal value (<c>store |&gt; Signal.update f</c>).
    /// </remarks>
    /// <exception cref="T:System.InvalidOperationException">Called off the graph's thread under a guarded graph.</exception>
    /// <example>
    /// <code lang="fsharp">
    /// store |&gt; Signal.update (fun s -&gt; { s with Owner.Home.City = "Oslo" })
    /// </code>
    /// </example>
    let update (f: 'S -> 'S) (signal: Signal<'S>) : unit =
        signal.Value <- f signal.Peek

    /// <summary>
    /// Wraps <c>signal</c> in a <see cref="T:Ranvier.ReadOnlySignal`1"/> capability handle that hides write and post
    /// operations across an API boundary.
    /// </summary>
    /// <remarks>
    /// <c>ReadOnlySignal&lt;'T&gt;</c> provides no performance optimisation over <c>Signal&lt;'T&gt;</c> (in fact, it adds
    /// wrapper indirection and unwrapping cost) and is only used to establish stricter read-only interfaces as a cheaper
    /// (<c>0 B</c> node, <c>O(1)</c>) wrapper than an identity <c>Memo&lt;'T&gt;</c> (<c>Signal.map id</c>).
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>signal</c> is null.</exception>
    let readOnly (signal: Signal<'T>) : ReadOnlySignal<'T> =
        if Platform.isNull (box signal) then
            nullArg (nameof signal)

        signal.AsReadOnly ()

    /// <summary>Returns the canonical coalescing <see cref="T:Ranvier.SignalPort`1"/> for <c>signal</c>.</summary>
    /// <remarks>Time: <c>O(1)</c>; steady-state post allocation: <c>0 B</c>.</remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>signal</c> is null.</exception>
    let createPort (signal: Signal<'T>) : SignalPort<'T> =
        if Platform.isNull (box signal) then
            nullArg (nameof signal)

        signal.CreatePort ()

    /// <summary>
    /// Posts <c>value</c> to <c>signal</c> from any thread, coalescing off-thread bursts until <c>signal</c>'s graph
    /// drains its inbox. Silent no-op when the target graph is disposed.
    /// </summary>
    /// <remarks>Time: <c>O(1)</c>; steady-state space: <c>0 B</c> single-slot inbox coalescing.</remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>signal</c> is null.</exception>
    let post (value: 'T) (signal: Signal<'T>) : unit =
        if Platform.isNull (box signal) then
            nullArg (nameof signal)

        signal.Post value

    /// <summary>
    /// A pure <c>Memo&lt;'U&gt;</c> computing <c>mapping source.Value</c> with dependency tracking closed inside
    /// <c>mapping</c>.
    /// </summary>
    /// <remarks>
    /// Resolves <c>source</c>'s graph directly without requiring <c>graph.Activate ()</c>. Reading a pending source inside
    /// <c>mapping</c> fails the memo with <c>InvalidOperationException</c>.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>mapping</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let map (mapping: 'T -> 'U) (source: Signal<'T>) : Memo<'U> =
        CombinatorMemos.createSignalMap mapping source

    /// <summary>
    /// A pure <c>Memo&lt;'C&gt;</c> computing <c>mapping source1.Value source2.Value</c> with dependency tracking closed
    /// inside <c>mapping</c>.
    /// </summary>
    /// <remarks>Resolves <c>source1</c>'s graph directly without requiring <c>graph.Activate ()</c>.</remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>mapping</c>, <c>source1</c>, or <c>source2</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">
    /// <c>source1</c> and <c>source2</c> belong to different graphs, or called inside a pure body.
    /// </exception>
    let map2 (mapping: 'A -> 'B -> 'C) (source1: Signal<'A>) (source2: Signal<'B>) : Memo<'C> =
        CombinatorMemos.createSignalMap2 mapping source1 source2

    /// <summary>A pure <c>Memo&lt;'A * 'B&gt;</c> pairing <c>source1.Value</c> and <c>source2.Value</c>.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>source1</c> or <c>source2</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">
    /// <c>source1</c> and <c>source2</c> belong to different graphs, or called inside a pure body.
    /// </exception>
    let zip (source1: Signal<'A>) (source2: Signal<'B>) : Memo<'A * 'B> =
        CombinatorMemos.createSignalZip source1 source2

    /// <summary>
    /// Switches dynamically onto the inner <c>Memo&lt;'U&gt;</c> returned by <c>binder source.Value</c> whenever
    /// <c>source</c> changes to an unequal value.
    /// </summary>
    /// <remarks>
    /// Inner <c>Memo&lt;'U&gt;</c> updates refresh the result without re-running <c>binder</c> or discharging nodes and
    /// cleanups owned by <c>binder</c>. Returning a pre-existing <c>Memo&lt;'U&gt;</c> allocates no child scope.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>binder</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let bind (binder: 'T -> Memo<'U>) (source: Signal<'T>) : Memo<'U> =
        CombinatorMemos.createSignalBind binder source

/// <summary>
/// Reads and derived combinators over <see cref="T:Ranvier.ReadOnlySignal`1"/>.
/// </summary>
/// <remarks>
/// <c>ReadOnlySignal&lt;'T&gt;</c> provides no performance optimisation over <c>Signal&lt;'T&gt;</c> (it adds wrapper
/// indirection/unwrapping overhead) and exists solely to enforce stricter read-only interfaces as a cheaper
/// (<c>0 B</c> node) wrapper than an identity <c>Memo&lt;'T&gt;</c> (<c>Signal.map id</c>).
/// </remarks>
[<RequireQualifiedAccess>]
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module ReadOnlySignal =
    let inline private requireUnderlying (source: ReadOnlySignal<'T>) : Signal<'T> =
        let s = source.Signal

        if Platform.isNull (box s) then
            nullArg (nameof source)

        s

    /// <summary>Tracked read of <c>source.Value</c>.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>source</c> is null or default-initialized.</exception>
    let get (source: ReadOnlySignal<'T>) : 'T =
        (requireUnderlying source).Value

    /// <summary>Untracked read of <c>source.Peek</c>.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>source</c> is null or default-initialized.</exception>
    let peek (source: ReadOnlySignal<'T>) : 'T =
        (requireUnderlying source).Peek

    /// <summary>Non-throwing tracked read of <c>source.TryValue</c>.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>source</c> is null or default-initialized.</exception>
    let tryRead (source: ReadOnlySignal<'T>) : Reading<'T> =
        (requireUnderlying source).TryValue

    /// <summary>
    /// A pure <c>Memo&lt;'U&gt;</c> computing <c>mapping source.Value</c> with dependency tracking closed inside
    /// <c>mapping</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>mapping</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let map (mapping: 'T -> 'U) (source: ReadOnlySignal<'T>) : Memo<'U> =
        CombinatorMemos.createSignalMap mapping (requireUnderlying source)

    /// <summary>
    /// A pure <c>Memo&lt;'C&gt;</c> computing <c>mapping source1.Value source2.Value</c> with dependency tracking closed
    /// inside <c>mapping</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>mapping</c>, <c>source1</c>, or <c>source2</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">
    /// <c>source1</c> and <c>source2</c> belong to different graphs, or called inside a pure body.
    /// </exception>
    let map2 (mapping: 'A -> 'B -> 'C) (source1: ReadOnlySignal<'A>) (source2: ReadOnlySignal<'B>) : Memo<'C> =
        let s1 = requireUnderlying source1

        let s2 =
            let u = source2.Signal

            if Platform.isNull (box u) then
                nullArg (nameof source2)

            u

        CombinatorMemos.createSignalMap2 mapping s1 s2

    /// <summary>A pure <c>Memo&lt;'A * 'B&gt;</c> pairing <c>source1.Value</c> and <c>source2.Value</c>.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>source1</c> or <c>source2</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">
    /// <c>source1</c> and <c>source2</c> belong to different graphs, or called inside a pure body.
    /// </exception>
    let zip (source1: ReadOnlySignal<'A>) (source2: ReadOnlySignal<'B>) : Memo<'A * 'B> =
        let s1 = requireUnderlying source1

        let s2 =
            let u = source2.Signal

            if Platform.isNull (box u) then
                nullArg (nameof source2)

            u

        CombinatorMemos.createSignalZip s1 s2

    /// <summary>
    /// Switches dynamically onto the inner <c>Memo&lt;'U&gt;</c> returned by <c>binder source.Value</c> whenever
    /// <c>source</c> changes to an unequal value.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>binder</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let bind (binder: 'T -> Memo<'U>) (source: ReadOnlySignal<'T>) : Memo<'U> =
        CombinatorMemos.createSignalBind binder (requireUnderlying source)

/// <summary>Operations and cross-graph bindings over <see cref="T:Ranvier.SignalPort`1"/>.</summary>
/// <remarks>
/// Off-thread <c>post</c> coalesces in <c>O(1)</c> time and <c>0 B</c> steady-state space; see <c>Ranvier.CE.bridge</c> for
/// projected or multi-source cross-graph bindings.
/// </remarks>
[<RequireQualifiedAccess>]
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module SignalPort =
    /// <summary>
    /// Posts <c>value</c> to <c>port</c> from any thread, coalescing off-thread bursts until <c>port.Graph</c> drains its
    /// inbox. Silent no-op when <c>port.Graph</c> is disposed.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>port</c> is null.</exception>
    let post (value: 'T) (port: SignalPort<'T>) : unit =
        if Platform.isNull (box port) then
            nullArg (nameof port)

        port.Post value

    /// <summary>Returns the target <see cref="T:Ranvier.Signal`1"/> written by <c>port</c>.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>port</c> is null.</exception>
    let signal (port: SignalPort<'T>) : Signal<'T> =
        if Platform.isNull (box port) then
            nullArg (nameof port)

        port.Signal

    /// <summary>
    /// Bridges <c>source</c> on <c>source.Graph</c> into <c>port</c>, disposed with <c>source.Graph</c>'s current owner.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>source</c> or <c>port</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off <c>source.Graph</c>'s thread.</exception>
    let bindSignal (source: Signal<'T>) (port: SignalPort<'T>) : unit =
        if Platform.isNull (box source) then
            nullArg (nameof source)

        if Platform.isNull (box port) then
            nullArg (nameof port)

        if obj.ReferenceEquals (source, port.Signal) then
            invalidOp "Cannot bind a signal to itself."

        let g = source.Graph

        g.Entered (
            "Creating a node",
            fun () ->
                Binding<SignalPort<'T>, 'T>.OfSignal(g, source, port, fun p v -> p.Post v)
                |> ignore
        )

    /// <summary>
    /// Bridges settled values of <c>source</c> on <c>source.Graph</c> into <c>port</c>, disposed with
    /// <c>source.Graph</c>'s current owner.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>source</c> or <c>port</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off <c>source.Graph</c>'s thread.</exception>
    let bindMemo (source: Memo<'T>) (port: SignalPort<'T>) : unit =
        if Platform.isNull (box source) then
            nullArg (nameof source)

        if Platform.isNull (box port) then
            nullArg (nameof port)

        let g = source.Graph

        g.Entered (
            "Creating a node",
            fun () ->
                Binding<SignalPort<'T>, 'T>.OfMemo(g, source, port, fun p v -> p.Post v)
                |> ignore
        )

/// <summary>Derived combinators over <see cref="T:Ranvier.Memo`1"/>.</summary>
/// <remarks>
/// Allocates one static combinator node in <c>O(1)</c> without <c>graph.Activate ()</c> (<c>O(1)</c> overhead per transition);
/// prefer <c>Ranvier.CE.memo</c> when combining multiple sources or heterogeneous <c>IReactive</c> inputs.
/// </remarks>
[<RequireQualifiedAccess>]
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module Memo =
    /// <summary>
    /// A pure <c>Memo&lt;'U&gt;</c> computing <c>mapping source.Value</c> once <c>source</c> is ready, with dependency
    /// tracking closed inside <c>mapping</c>.
    /// </summary>
    /// <remarks>
    /// Propagates <c>source</c>'s <c>Pending</c> and <c>Failed</c> states (preserving <c>ErrorOrigin</c>) without running
    /// <c>mapping</c>. Unobserved linear chains sharing an <c>Owner</c> fuse in untraced unjournaled builds.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>mapping</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let map (mapping: 'T -> 'U) (source: Memo<'T>) : Memo<'U> =
        CombinatorMemos.createMemoMap mapping source

    /// <summary>
    /// A pure <c>Memo&lt;'C&gt;</c> computing <c>mapping source1.Value source2.Value</c> with left-to-right
    /// <c>Pending</c>/<c>Failed</c> precedence and tracking closed inside <c>mapping</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>mapping</c>, <c>source1</c>, or <c>source2</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">
    /// <c>source1</c> and <c>source2</c> belong to different graphs, or called inside a pure body.
    /// </exception>
    let map2 (mapping: 'A -> 'B -> 'C) (source1: Memo<'A>) (source2: Memo<'B>) : Memo<'C> =
        CombinatorMemos.createMemoMap2 mapping source1 source2

    /// <summary>
    /// A pure <c>Memo&lt;'A * 'B&gt;</c> pairing <c>source1.Value</c> and <c>source2.Value</c> with left-to-right
    /// <c>Pending</c>/<c>Failed</c> precedence.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>source1</c> or <c>source2</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">
    /// <c>source1</c> and <c>source2</c> belong to different graphs, or called inside a pure body.
    /// </exception>
    let zip (source1: Memo<'A>) (source2: Memo<'B>) : Memo<'A * 'B> =
        CombinatorMemos.createMemoZip source1 source2

    /// <summary>
    /// Switches dynamically onto the inner <c>Memo&lt;'U&gt;</c> returned by <c>binder source.Value</c> whenever
    /// <c>source</c> settles on an unequal value.
    /// </summary>
    /// <remarks>
    /// Transient <c>Pending</c> or <c>Failed</c> states on <c>source</c> surface immediately while keeping the current
    /// <c>binder</c> scope and inner <c>Memo&lt;'U&gt;</c> intact for recovery to an equal outer value.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>binder</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let bind (binder: 'T -> Memo<'U>) (source: Memo<'T>) : Memo<'U> =
        CombinatorMemos.createMemoBind binder source

/// <summary>Derived combinators and chained flights over <see cref="T:Ranvier.AsyncMemo`1"/>.</summary>
/// <remarks>
/// Allocates one static node in <c>O(1)</c> without <c>graph.Activate ()</c> (<c>O(1)</c> overhead per transition); see also
/// <c>Ranvier.CE.memo</c> and <c>Ranvier.CE.asyncMemo</c>.
/// </remarks>
[<RequireQualifiedAccess>]
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module AsyncMemo =
    /// <summary>
    /// A pure <c>Memo&lt;'U&gt;</c> computing <c>mapping source.Value</c> once <c>source</c> settles, with dependency
    /// tracking closed inside <c>mapping</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>mapping</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let map (mapping: 'T -> 'U) (source: AsyncMemo<'T>) : Memo<'U> =
        if UntrackedPhase.isNullFn1 mapping then
            nullArg (nameof mapping)

        if Platform.isNull (box source) then
            nullArg (nameof source)

        CombinatorMemos.createSourceMap mapping (AsyncMemoAdapter<'T>(source))

    /// <summary>
    /// A pure <c>Memo&lt;'C&gt;</c> computing <c>mapping source1.Value source2.Value</c> with left-to-right
    /// <c>Pending</c>/<c>Failed</c> precedence and tracking closed inside <c>mapping</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>mapping</c>, <c>source1</c>, or <c>source2</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">
    /// <c>source1</c> and <c>source2</c> belong to different graphs, or called inside a pure body.
    /// </exception>
    let map2 (mapping: 'A -> 'B -> 'C) (source1: AsyncMemo<'A>) (source2: AsyncMemo<'B>) : Memo<'C> =
        if UntrackedPhase.isNullFn2 mapping then
            nullArg (nameof mapping)

        if Platform.isNull (box source1) then
            nullArg (nameof source1)

        if Platform.isNull (box source2) then
            nullArg (nameof source2)

        CombinatorMemos.createSourceMap2 mapping (AsyncMemoAdapter<'A>(source1)) (AsyncMemoAdapter<'B>(source2))

    /// <summary>
    /// A pure <c>Memo&lt;'A * 'B&gt;</c> pairing <c>source1.Value</c> and <c>source2.Value</c> with left-to-right
    /// <c>Pending</c>/<c>Failed</c> precedence.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>source1</c> or <c>source2</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">
    /// <c>source1</c> and <c>source2</c> belong to different graphs, or called inside a pure body.
    /// </exception>
    let zip (source1: AsyncMemo<'A>) (source2: AsyncMemo<'B>) : Memo<'A * 'B> =
        if Platform.isNull (box source1) then
            nullArg (nameof source1)

        if Platform.isNull (box source2) then
            nullArg (nameof source2)

        CombinatorMemos.createSourceZip (AsyncMemoAdapter<'A>(source1)) (AsyncMemoAdapter<'B>(source2))

    /// <summary>
    /// Starts an untracked flight <c>binder x ct</c> whenever <c>source</c> settles on an unequal value <c>x</c>, using
    /// the graph's <c>FlightPolicy</c>.
    /// </summary>
    /// <remarks>
    /// Upstream <c>Pending</c> and <c>Failed</c> states propagate while keeping any active flight and settled value for
    /// recovery to an equal input.
    /// </remarks>
    /// <exception cref="T:System.ArgumentNullException"><c>binder</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let bind (binder: 'T -> CancellationToken -> Task<'U>) (source: AsyncMemo<'T>) : AsyncMemo<'U> =
        if UntrackedPhase.isNullFn2 binder then
            nullArg (nameof binder)

        if Platform.isNull (box source) then
            nullArg (nameof source)

        let g = source.Graph

        g.Entered (
            "Creating a node",
            fun () -> AsyncMemo<'U>.CreateOn(g, (fun () -> source.Value), (fun x _ ct -> binder x ct), ScopeMode.PureAsync, g.Options.FlightPolicy)
        )

    /// <summary>
    /// <c>AsyncMemo.bind</c>, managing overlapping flights under <c>policy</c> instead of the graph's default
    /// <c>FlightPolicy</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>binder</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let bindWithPolicy (policy: FlightPolicy) (binder: 'T -> CancellationToken -> Task<'U>) (source: AsyncMemo<'T>) : AsyncMemo<'U> =
        if UntrackedPhase.isNullFn2 binder then
            nullArg (nameof binder)

        if Platform.isNull (box source) then
            nullArg (nameof source)

        let g = source.Graph

        g.Entered (
            "Creating a node",
            fun () -> AsyncMemo<'U>.CreateOn(g, (fun () -> source.Value), (fun x _ ct -> binder x ct), ScopeMode.PureAsync, policy)
        )

/// <summary>Derived combinators and chained flights over <see cref="T:Ranvier.AsyncSource`1"/>.</summary>
/// <remarks>
/// Allocates one static node in <c>O(1)</c> without <c>graph.Activate ()</c> (<c>O(1)</c> overhead per transition); see also
/// <c>Ranvier.CE.memo</c> and <c>Ranvier.CE.asyncMemo</c>.
/// </remarks>
[<RequireQualifiedAccess>]
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module AsyncSource =
    /// <summary>
    /// A pure <c>Memo&lt;'U&gt;</c> computing <c>mapping source.Value</c> once <c>source</c> settles, with dependency
    /// tracking closed inside <c>mapping</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>mapping</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let map (mapping: 'T -> 'U) (source: AsyncSource<'T>) : Memo<'U> =
        if UntrackedPhase.isNullFn1 mapping then
            nullArg (nameof mapping)

        if Platform.isNull (box source) then
            nullArg (nameof source)

        CombinatorMemos.createSourceMap mapping (AsyncSourceAdapter<'T>(source))

    /// <summary>
    /// A pure <c>Memo&lt;'C&gt;</c> computing <c>mapping source1.Value source2.Value</c> with left-to-right
    /// <c>Pending</c>/<c>Failed</c> precedence and tracking closed inside <c>mapping</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>mapping</c>, <c>source1</c>, or <c>source2</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">
    /// <c>source1</c> and <c>source2</c> belong to different graphs, or called inside a pure body.
    /// </exception>
    let map2 (mapping: 'A -> 'B -> 'C) (source1: AsyncSource<'A>) (source2: AsyncSource<'B>) : Memo<'C> =
        if UntrackedPhase.isNullFn2 mapping then
            nullArg (nameof mapping)

        if Platform.isNull (box source1) then
            nullArg (nameof source1)

        if Platform.isNull (box source2) then
            nullArg (nameof source2)

        CombinatorMemos.createSourceMap2 mapping (AsyncSourceAdapter<'A>(source1)) (AsyncSourceAdapter<'B>(source2))

    /// <summary>
    /// A pure <c>Memo&lt;'A * 'B&gt;</c> pairing <c>source1.Value</c> and <c>source2.Value</c> with left-to-right
    /// <c>Pending</c>/<c>Failed</c> precedence.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>source1</c> or <c>source2</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">
    /// <c>source1</c> and <c>source2</c> belong to different graphs, or called inside a pure body.
    /// </exception>
    let zip (source1: AsyncSource<'A>) (source2: AsyncSource<'B>) : Memo<'A * 'B> =
        if Platform.isNull (box source1) then
            nullArg (nameof source1)

        if Platform.isNull (box source2) then
            nullArg (nameof source2)

        CombinatorMemos.createSourceZip (AsyncSourceAdapter<'A>(source1)) (AsyncSourceAdapter<'B>(source2))

    /// <summary>
    /// Starts an untracked flight <c>binder x ct</c> whenever <c>source</c> settles on an unequal value <c>x</c>, using
    /// the graph's <c>FlightPolicy</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>binder</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let bind (binder: 'T -> CancellationToken -> Task<'U>) (source: AsyncSource<'T>) : AsyncMemo<'U> =
        if UntrackedPhase.isNullFn2 binder then
            nullArg (nameof binder)

        if Platform.isNull (box source) then
            nullArg (nameof source)

        let g = source.Graph

        g.Entered (
            "Creating a node",
            fun () -> AsyncMemo<'U>.CreateOn(g, (fun () -> source.Value), (fun x _ ct -> binder x ct), ScopeMode.PureAsync, g.Options.FlightPolicy)
        )

/// <summary>Derived combinators and chained streams over <see cref="T:Ranvier.StreamMemo`1"/>.</summary>
/// <remarks>
/// Allocates one static node in <c>O(1)</c> without <c>graph.Activate ()</c> (<c>O(1)</c> overhead per item/transition); see
/// also <c>Ranvier.CE.memo</c> and <c>Ranvier.CE.stream</c>.
/// </remarks>
[<RequireQualifiedAccess>]
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module StreamMemo =
    /// <summary>
    /// A pure <c>Memo&lt;'U&gt;</c> computing <c>mapping source.Value</c> once <c>source</c> publishes, with dependency
    /// tracking closed inside <c>mapping</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>mapping</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let map (mapping: 'T -> 'U) (source: StreamMemo<'T>) : Memo<'U> =
        if UntrackedPhase.isNullFn1 mapping then
            nullArg (nameof mapping)

        if Platform.isNull (box source) then
            nullArg (nameof source)

        CombinatorMemos.createSourceMap mapping (StreamMemoAdapter<'T>(source))

    /// <summary>
    /// A pure <c>Memo&lt;'C&gt;</c> computing <c>mapping source1.Value source2.Value</c> with left-to-right
    /// <c>Pending</c>/<c>Failed</c> precedence and tracking closed inside <c>mapping</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>mapping</c>, <c>source1</c>, or <c>source2</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">
    /// <c>source1</c> and <c>source2</c> belong to different graphs, or called inside a pure body.
    /// </exception>
    let map2 (mapping: 'A -> 'B -> 'C) (source1: StreamMemo<'A>) (source2: StreamMemo<'B>) : Memo<'C> =
        if UntrackedPhase.isNullFn2 mapping then
            nullArg (nameof mapping)

        if Platform.isNull (box source1) then
            nullArg (nameof source1)

        if Platform.isNull (box source2) then
            nullArg (nameof source2)

        CombinatorMemos.createSourceMap2 mapping (StreamMemoAdapter<'A>(source1)) (StreamMemoAdapter<'B>(source2))

    /// <summary>
    /// A pure <c>Memo&lt;'A * 'B&gt;</c> pairing <c>source1.Value</c> and <c>source2.Value</c> with left-to-right
    /// <c>Pending</c>/<c>Failed</c> precedence.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>source1</c> or <c>source2</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">
    /// <c>source1</c> and <c>source2</c> belong to different graphs, or called inside a pure body.
    /// </exception>
    let zip (source1: StreamMemo<'A>) (source2: StreamMemo<'B>) : Memo<'A * 'B> =
        if Platform.isNull (box source1) then
            nullArg (nameof source1)

        if Platform.isNull (box source2) then
            nullArg (nameof source2)

        CombinatorMemos.createSourceZip (StreamMemoAdapter<'A>(source1)) (StreamMemoAdapter<'B>(source2))

    /// <summary>
    /// Connects to the <c>StreamSource&lt;'T&gt;</c> returned by <c>binder k ct</c> whenever <c>source</c> publishes an
    /// unequal key <c>k</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>binder</c> or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let bind (binder: 'K -> CancellationToken -> StreamSource<'T>) (source: StreamMemo<'K>) : StreamMemo<'T> =
        if UntrackedPhase.isNullFn2 binder then
            nullArg (nameof binder)

        if Platform.isNull (box source) then
            nullArg (nameof source)

        let g = source.Graph
        g.Entered ("Creating a node", fun () -> StreamMemo<'T>.CreateOn(g, (fun () -> source.Value), binder))

    /// <summary>
    /// Folds items from <c>binder k ct</c> into <c>seed</c>, restarting from <c>seed</c> whenever <c>source</c> publishes
    /// an unequal key <c>k</c>.
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>fold</c>, <c>binder</c>, or <c>source</c> is null.</exception>
    /// <exception cref="T:System.InvalidOperationException">Called inside a pure body or off the graph's thread.</exception>
    let bindFold (seed: 'S) (fold: 'S -> 'T -> 'S) (binder: 'K -> CancellationToken -> StreamSource<'T>) (source: StreamMemo<'K>) : StreamMemo<'S> =
        if UntrackedPhase.isNullFn2 fold then
            nullArg (nameof fold)

        if UntrackedPhase.isNullFn2 binder then
            nullArg (nameof binder)

        if Platform.isNull (box source) then
            nullArg (nameof source)

        let g = source.Graph
        g.Entered ("Creating a node", fun () -> StreamMemo<'S>.CreateFoldOn(g, seed, fold, (fun () -> source.Value), binder))

#if FABLE_COMPILER
/// <summary>Tracked read descriptor for <c>editable.IsEdited</c>.</summary>
[<Sealed; NoEquality; NoComparison; System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)>]
type EditableIsEdited<'T>(editable: Editable<'T>) =
    do
        if isNull (box editable) then
            nullArg (nameof editable)

    interface IReactive<bool> with
        member _.Graph = editable.Graph

        member _.ReadTracked() =
            editable.IsEdited

/// <summary>Tracked read descriptor for <c>editable.Upstream</c>.</summary>
[<Sealed; NoEquality; NoComparison; System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)>]
type EditableUpstream<'T>(editable: Editable<'T>) =
    do
        if isNull (box editable) then
            nullArg (nameof editable)

    interface IReactive<'T> with
        member _.Graph = editable.Graph

        member _.ReadTracked() =
            editable.Upstream
#else
/// <summary>Tracked read descriptor for <c>editable.IsEdited</c>.</summary>
[<Struct; NoEquality; NoComparison; System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)>]
type EditableIsEdited<'T> =
    val private editable: Editable<'T>

    /// <summary>Creates a tracked <c>Editable.IsEdited</c> descriptor.</summary>
    new(editable: Editable<'T>) =
        if isNull (box editable) then
            nullArg (nameof editable)

        { editable = editable }

    interface IReactive<bool> with
        member this.Graph = this.editable.Graph

        member this.ReadTracked() =
            this.editable.IsEdited

/// <summary>Tracked read descriptor for <c>editable.Upstream</c>.</summary>
[<Struct; NoEquality; NoComparison; System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)>]
type EditableUpstream<'T> =
    val private editable: Editable<'T>

    /// <summary>Creates a tracked <c>Editable.Upstream</c> descriptor.</summary>
    new(editable: Editable<'T>) =
        if isNull (box editable) then
            nullArg (nameof editable)

        { editable = editable }

    interface IReactive<'T> with
        member this.Graph = this.editable.Graph

        member this.ReadTracked() =
            this.editable.Upstream
#endif

/// <summary>Bindable property descriptors over <see cref="T:Ranvier.Editable`1"/>.</summary>
[<RequireQualifiedAccess>]
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module Editable =
    /// <summary>Tracked read of <c>editable.IsEdited</c> (<c>true</c> while a local edit is in force).</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>editable</c> is null.</exception>
    let inline isEdited (editable: Editable<'T>) : EditableIsEdited<'T> =
        if isNull (box editable) then
            nullArg (nameof editable)

        EditableIsEdited<'T>(editable)

    /// <summary>Tracked read of <c>editable.Upstream</c>, whether or not a local edit is in force.</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>editable</c> is null.</exception>
    let inline upstream (editable: Editable<'T>) : EditableUpstream<'T> =
        if isNull (box editable) then
            nullArg (nameof editable)

        EditableUpstream<'T>(editable)

/// <summary>Keyed copy-and-update over F# lists.</summary>
[<RequireQualifiedAccess>]
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module List =
    /// <summary>Replaces the first element <c>x</c> of <c>xs</c> whose key equals <c>key</c> with <c>f x</c>.</summary>
    /// <returns>
    /// <c>xs</c> itself when no key matches or <c>f x</c> is <c>x</c> (an equal value for a value type or a string, NaN included);
    /// otherwise a new list whose tail after the match is the tail of <c>xs</c>.
    /// </returns>
    /// <remarks>
    /// Keys compare under <c>HashIdentity.Structural</c>. Time: <c>O(N)</c> scan; space: <c>O(index)</c> prefix list cells and
    /// scratch array on change, or <c>0 B</c> when absent or unchanged.
    /// </remarks>
    /// <example>
    /// <code lang="fsharp">
    /// todos |> List.updateBy (fun t -> t.Id) 3 (fun t -> { t with Title = "three" })
    /// </code>
    /// </example>
    let updateBy (keyOf: 'T -> 'K) (key: 'K) (f: 'T -> 'T) (xs: 'T list) : 'T list =
        let mutable rest = xs
        let mutable index = 0

        while not rest.IsEmpty
              && not (Platform.keyEquals (keyOf rest.Head) key) do
            rest <- rest.Tail
            index <- index + 1

        match rest with
        | [] -> xs
        | x :: tail ->
            let y = f x

            if Identity.unchanged x y then
                xs
            else
                let prefix = Array.zeroCreate index
                let mutable walk = xs

                for i in 0 .. index - 1 do
                    prefix[i] <- walk.Head
                    walk <- walk.Tail

                let mutable result = y :: tail

                for i in index - 1 .. -1 .. 0 do
                    result <- prefix[i] :: result

                result

/// <summary>Keyed copy-and-update over arrays.</summary>
[<RequireQualifiedAccess>]
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module Array =
    /// <summary>Replaces the first element <c>x</c> of <c>xs</c> whose key equals <c>key</c> with <c>f x</c>.</summary>
    /// <returns>
    /// <c>xs</c> itself when no key matches or <c>f x</c> is <c>x</c> (an equal value for a value type or a string, NaN included);
    /// otherwise a copy of <c>xs</c>.
    /// </returns>
    /// <remarks>
    /// Keys compare under <c>HashIdentity.Structural</c>. Time: <c>O(N)</c> scan (plus <c>O(N)</c> copy on change); space:
    /// <c>O(N)</c> array copy on change, or <c>0 B</c> when absent or unchanged.
    /// </remarks>
    /// <example>
    /// <code lang="fsharp">
    /// todos |> Array.updateBy (fun t -> t.Id) 3 (fun t -> { t with Title = "three" })
    /// </code>
    /// </example>
    let updateBy (keyOf: 'T -> 'K) (key: 'K) (f: 'T -> 'T) (xs: 'T array) : 'T array =
        let mutable index = 0

        while index < xs.Length
              && not (Platform.keyEquals (keyOf xs[index]) key) do
            index <- index + 1

        if index = xs.Length then
            xs
        else
            let y = f xs[index]

            if Identity.unchanged xs[index] y then
                xs
            else
                let copy = Array.copy xs
                copy[index] <- y
                copy

#if FABLE_COMPILER
/// <summary>Pointwise tracked read descriptor for <c>table.Get key</c> and <c>table.TryRead key</c>.</summary>
[<Sealed; NoEquality; NoComparison; System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)>]
type MemoTableAt<'K, 'V when 'K: equality>(key: 'K, table: MemoTable<'K, 'V>) =
    do
        if isNull (box table) then
            nullArg (nameof table)

    interface IReactive<'V> with
        member _.Graph = table.Graph

        member _.ReadTracked() =
            table.Get key

    interface ITryReactive<'V> with
        member _.ReadTryTracked() =
            table.TryRead key

/// <summary>Pointwise live-slot tracked read descriptor for <c>table.TryGet key</c> and <c>tryRead</c>.</summary>
[<Sealed; NoEquality; NoComparison; System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)>]
type MemoTableTryAt<'K, 'V when 'K: equality>(key: 'K, table: MemoTable<'K, 'V>) =
    do
        if isNull (box table) then
            nullArg (nameof table)

    interface IReactive<'V voption> with
        member _.Graph = table.Graph

        member _.ReadTracked() =
            table.TryGet key

    interface ITryReactive<'V voption> with
        member _.ReadTryTracked() =
            table.TryReadExisting key
#else
/// <summary>Pointwise tracked read descriptor for <c>table.Get key</c> and <c>table.TryRead key</c>.</summary>
[<Struct; NoEquality; NoComparison; System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)>]
type MemoTableAt<'K, 'V when 'K: equality> =
    val private key: 'K
    val private table: MemoTable<'K, 'V>

    /// <summary>Creates a pointwise <c>MemoTable.Get</c> and <c>MemoTable.TryRead</c> descriptor.</summary>
    new(key: 'K, table: MemoTable<'K, 'V>) =
        if isNull (box table) then
            nullArg (nameof table)

        { key = key; table = table }

    interface IReactive<'V> with
        member this.Graph = this.table.Graph

        member this.ReadTracked() =
            this.table.Get this.key

    interface ITryReactive<'V> with
        member this.ReadTryTracked() =
            this.table.TryRead this.key

/// <summary>Pointwise live-slot tracked read descriptor for <c>table.TryGet key</c> and <c>tryRead</c>.</summary>
[<Struct; NoEquality; NoComparison; System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)>]
type MemoTableTryAt<'K, 'V when 'K: equality> =
    val private key: 'K
    val private table: MemoTable<'K, 'V>

    /// <summary>Creates a pointwise <c>MemoTable.TryGet</c> descriptor.</summary>
    new(key: 'K, table: MemoTable<'K, 'V>) =
        if isNull (box table) then
            nullArg (nameof table)

        { key = key; table = table }

    interface IReactive<'V voption> with
        member this.Graph = this.table.Graph

        member this.ReadTracked() =
            this.table.TryGet this.key

    interface ITryReactive<'V voption> with
        member this.ReadTryTracked() =
            this.table.TryReadExisting this.key
#endif

/// <summary>Configurable factories and functional helpers over <see cref="T:Ranvier.MemoTable`2"/>.</summary>
/// <remarks>
/// Pointwise <c>get</c>, <c>tryGet</c>, <c>tryRead</c>, and <c>evict</c> run in <c>O(1)</c> amortized time (<c>trim</c> is
/// <c>O(evicted)</c>); resident space is bounded by <c>maxEntries</c> or <c>maxWeight</c>. See also <c>Ranvier.CE.memoTable</c>.
/// </remarks>
[<AbstractClass; Sealed>]
type MemoTable private () =
    static member private UnwrapOpt(o: 'A option) =
        match o with
        | Some x ->
            if Platform.isNull (box x) then
                invalidArg "option" "Optional callback or comparer cannot be null."

            ValueSome x
        | None -> ValueNone

    static member private ResolveGraph(graph: Graph option) : Graph =
        match graph with
        | Some g ->
            if Platform.isNull (box g) then
                nullArg (nameof graph)

            g
        | None -> Graph.Current

    /// <summary>
    /// Creates an entry-bounded <see cref="T:Ranvier.MemoTable`2"/> with optional value comparer, key comparer,
    /// dormant-slot cap, cycle recovery callback, and explicit graph.
    /// </summary>
    static member Create<'K, 'V when 'K: equality>
        (
            maxEntries: int,
            compute: 'K -> 'V,
            ?comparer: IEqualityComparer<'V>,
            ?keyComparer: IEqualityComparer<'K>,
            ?maxDormantNodes: int,
            ?onCycle: 'K -> 'V,
            ?graph: Graph
        ) : MemoTable<'K, 'V> =
        if maxEntries < 0 then
            invalidArg (nameof maxEntries) "maxEntries must be non-negative."

        if Platform.isNull (box compute) then
            nullArg (nameof compute)

        let g = MemoTable.ResolveGraph graph

        let valEq =
            match comparer with
            | Some c ->
                if Platform.isNull c then
                    nullArg (nameof comparer)

                ComparerSentinel.encode c
            | None -> g.EncodedComparer<'V>()

        let maxDorm = defaultArg maxDormantNodes Int32.MaxValue
        let keyCmp = MemoTable.UnwrapOpt keyComparer
        let cyc = MemoTable.UnwrapOpt onCycle

        g.Entered (
            "Creating a node",
            fun () ->
                let tbl =
                    new ValueMemoTable<'K, 'V> (g, compute, valEq, ValueNone, int64 maxEntries, maxDorm, keyCmp, cyc)

                tbl.AttachToEnclosingOwner ()
                tbl :> MemoTable<'K, 'V>
        )

    /// <summary>
    /// Creates a weight-bounded <see cref="T:Ranvier.MemoTable`2"/> with optional value comparer, key comparer,
    /// dormant-slot cap, cycle recovery callback, and explicit graph.
    /// </summary>
    static member CreateWeighted<'K, 'V when 'K: equality>
        (
            maxWeight: int64,
            weigh: 'V -> int64,
            compute: 'K -> 'V,
            ?comparer: IEqualityComparer<'V>,
            ?keyComparer: IEqualityComparer<'K>,
            ?maxDormantNodes: int,
            ?onCycle: 'K -> 'V,
            ?graph: Graph
        ) : MemoTable<'K, 'V> =
        if Platform.isNull (box weigh) then
            nullArg (nameof weigh)

        if Platform.isNull (box compute) then
            nullArg (nameof compute)

        let g = MemoTable.ResolveGraph graph

        let valEq =
            match comparer with
            | Some c ->
                if Platform.isNull c then
                    nullArg (nameof comparer)

                ComparerSentinel.encode c
            | None -> g.EncodedComparer<'V>()

        let maxDorm = defaultArg maxDormantNodes Int32.MaxValue
        let keyCmp = MemoTable.UnwrapOpt keyComparer
        let cyc = MemoTable.UnwrapOpt onCycle

        g.Entered (
            "Creating a node",
            fun () ->
                let tbl =
                    new ValueMemoTable<'K, 'V> (g, compute, valEq, ValueSome weigh, maxWeight, maxDorm, keyCmp, cyc)

                tbl.AttachToEnclosingOwner ()
                tbl :> MemoTable<'K, 'V>
        )

    /// <summary>
    /// Creates an entry-bounded <see cref="T:Ranvier.MemoTable`2"/> with eviction-invariant <c>'Stamp</c> cutoff
    /// and optional stamp comparer, key comparer, dormant-slot cap, cycle recovery callback, and explicit graph.
    /// </summary>
    static member CreateByStamp<'K, 'V, 'Stamp when 'K: equality>
        (
            maxEntries: int,
            stampOf: 'V -> 'Stamp,
            compute: 'K -> 'V,
            ?stampComparer: IEqualityComparer<'Stamp>,
            ?keyComparer: IEqualityComparer<'K>,
            ?maxDormantNodes: int,
            ?onCycle: 'K -> 'V,
            ?graph: Graph
        ) : MemoTable<'K, 'V> =
        if maxEntries < 0 then
            invalidArg (nameof maxEntries) "maxEntries must be non-negative."

        if Platform.isNull (box stampOf) then
            nullArg (nameof stampOf)

        if Platform.isNull (box compute) then
            nullArg (nameof compute)

        let g = MemoTable.ResolveGraph graph

        let stEq =
            match stampComparer with
            | Some c ->
                if Platform.isNull c then
                    nullArg (nameof stampComparer)

                ComparerSentinel.encode c
            | None -> g.EncodedComparer<'Stamp>()

        let maxDorm = defaultArg maxDormantNodes Int32.MaxValue
        let keyCmp = MemoTable.UnwrapOpt keyComparer
        let cyc = MemoTable.UnwrapOpt onCycle

        g.Entered (
            "Creating a node",
            fun () ->
                let tbl =
                    new StampMemoTable<'K, 'V, 'Stamp> (g, compute, stampOf, stEq, ValueNone, int64 maxEntries, maxDorm, keyCmp, cyc)

                tbl.AttachToEnclosingOwner ()
                tbl :> MemoTable<'K, 'V>
        )

    /// <summary>
    /// Creates a weight-bounded <see cref="T:Ranvier.MemoTable`2"/> with eviction-invariant <c>'Stamp</c> cutoff
    /// and optional stamp comparer, key comparer, dormant-slot cap, cycle recovery callback, and explicit graph.
    /// </summary>
    static member CreateByStampWeighted<'K, 'V, 'Stamp when 'K: equality>
        (
            maxWeight: int64,
            weigh: 'V -> int64,
            stampOf: 'V -> 'Stamp,
            compute: 'K -> 'V,
            ?stampComparer: IEqualityComparer<'Stamp>,
            ?keyComparer: IEqualityComparer<'K>,
            ?maxDormantNodes: int,
            ?onCycle: 'K -> 'V,
            ?graph: Graph
        ) : MemoTable<'K, 'V> =
        if Platform.isNull (box weigh) then
            nullArg (nameof weigh)

        if Platform.isNull (box stampOf) then
            nullArg (nameof stampOf)

        if Platform.isNull (box compute) then
            nullArg (nameof compute)

        let g = MemoTable.ResolveGraph graph

        let stEq =
            match stampComparer with
            | Some c ->
                if Platform.isNull c then
                    nullArg (nameof stampComparer)

                ComparerSentinel.encode c
            | None -> g.EncodedComparer<'Stamp>()

        let maxDorm = defaultArg maxDormantNodes Int32.MaxValue
        let keyCmp = MemoTable.UnwrapOpt keyComparer
        let cyc = MemoTable.UnwrapOpt onCycle

        g.Entered (
            "Creating a node",
            fun () ->
                let tbl =
                    new StampMemoTable<'K, 'V, 'Stamp> (g, compute, stampOf, stEq, ValueSome weigh, maxWeight, maxDorm, keyCmp, cyc)

                tbl.AttachToEnclosingOwner ()
                tbl :> MemoTable<'K, 'V>
        )

    /// <summary>Tracked read of <c>key</c> from <c>table</c>.</summary>
    static member inline get (key: 'K) (table: MemoTable<'K, 'V>) : 'V =
        if Platform.isNull (box table) then
            nullArg (nameof table)

        table.Get key

    /// <summary>
    /// Tracked read of <c>key</c> from <c>table</c> when a live slot exists, or <c>ValueNone</c> untracked without
    /// creating a slot.
    /// </summary>
    static member inline tryGet (key: 'K) (table: MemoTable<'K, 'V>) : 'V voption =
        if Platform.isNull (box table) then
            nullArg (nameof table)

        table.TryGet key

    /// <summary>
    /// Non-throwing tracked read of <c>key</c> from <c>table</c>, creating and evaluating the slot on demand and
    /// returning <c>Ready</c>, <c>Pending</c>, or <c>Failed</c>.
    /// </summary>
    static member inline tryRead (key: 'K) (table: MemoTable<'K, 'V>) : Reading<'V> =
        if Platform.isNull (box table) then
            nullArg (nameof table)

        table.TryRead key

    /// <summary>Explicitly evicts <c>key</c>'s payload if resident, unpinned, and idle.</summary>
    static member inline evict (key: 'K) (table: MemoTable<'K, 'V>) : bool =
        if Platform.isNull (box table) then
            nullArg (nameof table)

        table.Evict key

    /// <summary>Trims resident payloads to <c>MaxWeight</c> and dormant slots to <c>MaxDormantNodes</c>.</summary>
    static member inline trim(table: MemoTable<'K, 'V>) : unit =
        if Platform.isNull (box table) then
            nullArg (nameof table)

        table.Trim ()

    /// <summary>Passively disposes <c>table</c>.</summary>
    static member inline dispose(table: MemoTable<'K, 'V>) : unit =
        if Platform.isNull (box table) then
            nullArg (nameof table)

        table.Dispose ()

    /// <summary>Pointwise bindable tracked read descriptor for <c>table.Get key</c> (also compatible with <c>tryRead</c>).</summary>
    /// <exception cref="T:System.ArgumentNullException"><c>table</c> is null.</exception>
    static member inline at (key: 'K) (table: MemoTable<'K, 'V>) : MemoTableAt<'K, 'V> =
        if Platform.isNull (box table) then
            nullArg (nameof table)

        MemoTableAt<'K, 'V>(key, table)

    /// <summary>
    /// Pointwise bindable tracked read descriptor returning <c>'V voption</c> via <c>table.TryGet key</c> (live slot
    /// only, without creating a slot when absent; also compatible with <c>tryRead</c>).
    /// </summary>
    /// <exception cref="T:System.ArgumentNullException"><c>table</c> is null.</exception>
    static member inline tryAt (key: 'K) (table: MemoTable<'K, 'V>) : MemoTableTryAt<'K, 'V> =
        if Platform.isNull (box table) then
            nullArg (nameof table)

        MemoTableTryAt<'K, 'V>(key, table)

/// <summary>Ambient activation extension methods on <see cref="T:Ranvier.Graph"/>.</summary>
[<AutoOpen>]
module GraphExtensions =
    type Graph with

        /// <summary>Activates the graph, runs <c>body</c>, and restores the previous ambient graph.</summary>
        /// <remarks>
        /// Enter and restore run in <c>O(1)</c> (<c>0 B</c> scope struct); prefer <c>graph { ... }</c> under
        /// <c>open Ranvier.CE</c>. The graph outlives the call so effects created inside <c>body</c> keep running.
        /// </remarks>
        member this.Run(body: unit -> 'T) : 'T =
            use _ = this.Activate ()
            body ()
