namespace Ranvier

open System
open System.Collections.Generic
open System.Collections.ObjectModel

module internal Awaited =
    /// <summary>
    /// The node as a source, or <c>ValueNone</c> for a node that is not one.
    /// </summary>
    /// <remarks>
    /// Under Fable, which cannot type-test an interface, every node is taken
    /// as a source. Every node the library raises in <c>NotReadyException</c> is one.
    /// </remarks>
    let source (node: INode) : ISource voption =
#if FABLE_COMPILER
        ValueSome (MemoHandles.unwrap (unbox<ISource> node))
#else
        match node with
        | :? ISource as source -> ValueSome (MemoHandles.unwrap source)
        | _ -> ValueNone
#endif

/// <summary>
/// Observes each pending row of a projection. A mark on a row marks the summary readers for a check and schedules a
/// refresh, so a row that settles or fails updates <c>AnyPending</c> and <c>PendingKeys</c> without a reader of its own.
/// </summary>
[<Sealed>]
type internal RowWatch(graph: Graph, touched: unit -> unit) =
    let id = graph.NextId ()
    do Tracer.RowWatchNew (graph, id)
    let mutable queued = false
    let mutable running = false
    let mutable refresh: unit -> unit = Unchecked.defaultof<_>

    /// <summary>Sets the refresh a scheduled run makes. Called once, before the first <c>Request</c>.</summary>
    member _.Bind(run: unit -> unit) =
        refresh <- run

    member this.Request() =
        if not queued && not running then
            queued <- true
            graph.Schedule (this :> IScheduled)

#if RANVIER_TRACE
    interface ITracedNode with
        member _.TraceGraph = box graph
#endif

    interface INode with
        member _.Id = id
        member _.Status = Status.None

    interface IComputation with
        member _.AddSource _ = ()

        /// <summary>Rows link through a <c>ForwardingEdge</c> each, and the watch holds no edge of its own.</summary>
        member _.MovedIn(_, _) = ()

        member _.HasReadSlot _ = false

        member this.MarkDirty() =
            touched ()
            this.Request ()

        member this.MarkCheck() =
            touched ()
            this.Request ()

    interface IScheduled with
        member _.Execute() =
            queued <- false
            running <- true

            try
                refresh ()
            finally
                running <- false

/// <summary>The projection behind a <c>ProjectionBeacon</c>.</summary>
type internal IBeaconHost =
    /// <summary>
    /// Refreshes the sources of a live projection whose last pass succeeded, then runs its pass if it is stale. A pass
    /// failure stays in <c>Error</c> and <c>Status</c> for the reader's own read to raise.
    /// </summary>
    abstract Refresh: unit -> unit

/// <summary>
/// A projection's dependency edge, tracked by every read of the projection alongside the row or summary node read.
/// </summary>
/// <remarks>
/// A pass that fails before it publishes anything still wakes its readers. The beacon carries no value and sends <c>Dirty</c>
/// only. Resolving <c>Check</c> through the beacon runs the stale passes of the projection and of the projections it
/// reads before the reader's body runs.
/// </remarks>
[<Sealed; NoEquality; NoComparison>]
type internal ProjectionBeacon(graph: Graph) =
    let id = graph.NextId ()
    let observers = ObserverSet ()
    do Tracer.Bind (observers, graph, id)
    do Tracer.BeaconNew (graph, id)
    let mutable host: IBeaconHost = Unchecked.defaultof<_>

    /// <summary>Sets the projection behind the beacon. Called once, before the beacon has an observer.</summary>
    member _.Bind(projection: IBeaconHost) =
        host <- projection

#if RANVIER_TRACE
    interface ITracedNode with
        member _.TraceGraph = box graph
#endif

    interface INode with
        member _.Id = id
        member _.Status = Status.None

    interface ISource with
        member _.AddObserver(c, slot) =
            observers.Add (c, slot)

        member _.TryAddObserver(c, slot) =
            observers.TryAdd (c, slot)

        member _.RemoveObserverAt(c, handle) =
            observers.RemoveAt (c, handle)

        member _.UpdateIfNecessary() =
            host.Refresh ()

        member _.IsStale = false

        member _.IsActive = false

    /// <summary>
    /// Marks everything watching the projection dirty, except <c>running</c>: the
    /// reader the failure is raised to.
    /// </summary>
    member _.NotifyFailure(running: IComputation) =
        observers.NotifyDirtyOther running

    member _.ObserverCount = observers.Count

/// <summary>
/// A row with its item source.
/// </summary>
[<AllowNullLiteral>]
type internal ItemRow<'T, 'K, 'V> =
    inherit RowEntry<'K, 'V>
    val Item: Signal<'T>

    new(key: 'K, item: Signal<'T>) =
        {
            inherit RowEntry<'K, 'V>(key)
            Item = item
        }

#if FABLE_COMPILER
    // The class constructor takes every field of RowEntry and ItemRow, in declaration order.
    [<Fable.Core.Emit("new $0(false, $1, null, null, null, false, null, true, $2)")>]
    static member private Construct(_ctor: obj, _key: 'K, _item: Signal<'T>) : ItemRow<'T, 'K, 'V> =
        Fable.Core.Util.jsNative

    /// <summary>A new row for <c>key</c> over <c>item</c>, allocated as one object.</summary>
    static member Create(key: 'K, item: Signal<'T>) : ItemRow<'T, 'K, 'V> =
        ItemRow<'T, 'K, 'V>.Construct(Fable.Core.JsInterop.jsConstructor<ItemRow<'T, 'K, 'V>>, key, item)
#else
    /// <summary>A new row for <c>key</c> over <c>item</c>.</summary>
    static member inline Create(key: 'K, item: Signal<'T>) : ItemRow<'T, 'K, 'V> =
        ItemRow<'T, 'K, 'V>(key, item)
#endif

/// <summary>
/// A row whose value is its factory's result, held without a row memo. <c>Row</c> is null. <c>Reader</c> is null,
/// <c>Constructing</c> while the factory runs, or raises the factory's failure.
/// </summary>
[<Sealed; AllowNullLiteral>]
type internal OnceRow<'T, 'K, 'V> =
    inherit ItemRow<'T, 'K, 'V>
    val mutable Value: 'V

    new(key: 'K, item: Signal<'T>) =
        {
            inherit ItemRow<'T, 'K, 'V>(key, item)
            Value = Unchecked.defaultof<'V>
        }

#if FABLE_COMPILER
    // The class constructor takes every field of RowEntry, ItemRow and OnceRow, in declaration order.
    [<Fable.Core.Emit("new $0(false, $1, null, null, null, false, null, true, $2, null)")>]
    static member private Construct(_ctor: obj, _key: 'K, _item: Signal<'T>) : OnceRow<'T, 'K, 'V> =
        Fable.Core.Util.jsNative

    /// <summary>A new row for <c>key</c> over <c>item</c>, allocated as one object.</summary>
    static member Create(key: 'K, item: Signal<'T>) : OnceRow<'T, 'K, 'V> =
        OnceRow<'T, 'K, 'V>.Construct(Fable.Core.JsInterop.jsConstructor<OnceRow<'T, 'K, 'V>>, key, item)
#else
    /// <summary>A new row for <c>key</c> over <c>item</c>.</summary>
    static member inline Create(key: 'K, item: Signal<'T>) : OnceRow<'T, 'K, 'V> =
        OnceRow<'T, 'K, 'V>(key, item)
#endif

    /// <summary>The <c>Reader</c> of a row whose factory is running.</summary>
    static member val Constructing: unit -> 'V = fun () -> Unchecked.defaultof<'V>

/// <summary>
/// A row keyed directly without a per-row item signal, optionally tagged with an upstream identity for reset detection.
/// </summary>
[<Sealed; AllowNullLiteral>]
type internal KeyRow<'K, 'V> =
    inherit RowEntry<'K, 'V>
    val mutable Tag: obj

    new(key: 'K, tag: obj) =
        {
            inherit RowEntry<'K, 'V>(key)
            Tag = tag
        }

#if FABLE_COMPILER
    // The class constructor takes every field of RowEntry and KeyRow, in declaration order.
    [<Fable.Core.Emit("new $0(false, $1, null, null, null, false, null, true, $2)")>]
    static member private Construct(_ctor: obj, _key: 'K, _tag: obj) : KeyRow<'K, 'V> =
        Fable.Core.Util.jsNative

    /// <summary>A new row for <c>key</c> tagged with <c>tag</c>, allocated as one object.</summary>
    static member Create(key: 'K, tag: obj) : KeyRow<'K, 'V> =
        KeyRow<'K, 'V>.Construct(Fable.Core.JsInterop.jsConstructor<KeyRow<'K, 'V>>, key, tag)
#else
    /// <summary>A new row for <c>key</c> tagged with <c>tag</c>.</summary>
    static member inline Create(key: 'K, tag: obj) : KeyRow<'K, 'V> =
        KeyRow<'K, 'V>(key, tag)
#endif

/// <summary>
/// The window of the key array at version <c>To</c> that can differ from the key array at version <c>From</c>: the
/// arrays agree before <c>Start</c>, and after <c>End</c> and <c>PreviousEnd</c>.
/// </summary>
[<AllowNullLiteral>]
type internal KeyRange =
    val mutable From: int
    val mutable To: int
    val mutable Start: int
    val mutable PreviousEnd: int
    val mutable End: int

    new() =
        {
            From = -1
            To = -1
            Start = 0
            PreviousEnd = -1
            End = -1
        }

/// <summary>
/// A read-only dictionary that enumerates in insertion order. Holds every key
/// of <c>'K</c>, <c>None</c> and <c>()</c> included.
/// </summary>
#if FABLE_COMPILER
[<Sealed; Fable.Core.AttachMembers>]
#else
[<Sealed>]
#endif
type internal RowSnapshot<'K, 'V when 'K: equality>(capacity: int) =
    let pairs = ResizeArray<KeyValuePair<'K, 'V>>(capacity)

    /// <summary>
    /// One past each key's index in <c>pairs</c>, and 0 for an absent key.
    /// </summary>
    let slots = Platform.KeyMap<'K, int>()

    /// <summary>
    /// Appends a row for a key not yet in the snapshot.
    /// </summary>
    member _.Add(key: 'K, value: 'V) =
        pairs.Add (KeyValuePair (key, value))
        slots.Set (key, pairs.Count)

    member private _.ValueAt(key: 'K) =
        let slot = slots.Find key

        if slot > 0 then
            (Platform.entryAt (slot - 1) pairs).Value
        else
            raise (KeyNotFoundException ("The snapshot has no key " + string key + "."))

    interface IReadOnlyDictionary<'K, 'V> with
        member _.Count = pairs.Count
        member _.Keys = pairs |> Seq.map _.Key
        member _.Values = pairs |> Seq.map _.Value

        member _.ContainsKey key =
            slots.Find key > 0

        member _.TryGetValue(key, value) =
            let slot = slots.Find key

            if slot > 0 then
                value <- (Platform.entryAt (slot - 1) pairs).Value
                true
            else
                value <- Unchecked.defaultof<'V>
                false

        member this.Item
            with get key = this.ValueAt key

        member _.GetEnumerator() : IEnumerator<KeyValuePair<'K, 'V>> =
            (pairs :> seq<_>).GetEnumerator()

        member _.GetEnumerator() : Collections.IEnumerator =
            (pairs :> Collections.IEnumerable).GetEnumerator()

#if FABLE_COMPILER
    // The read side of the JS `Map` API. The write members raise `NotSupportedException`.
    interface Fable.Core.JS.Map<'K, 'V> with
        member _.size = pairs.Count

        member _.has key =
            slots.Find key > 0

        member this.get key =
            this.ValueAt key

        member _.keys() =
            pairs |> Seq.map _.Key

        member _.values() =
            pairs |> Seq.map _.Value

        member _.entries() =
            pairs |> Seq.map (fun p -> p.Key, p.Value)

        member this.forEach(callback, _) =
            for p in pairs do
                callback p.Value p.Key this

        member _.set(_, _) =
            raise (NotSupportedException "The snapshot is read-only.")

        member _.delete _ =
            raise (NotSupportedException "The snapshot is read-only.")

        member _.clear() =
            raise (NotSupportedException "The snapshot is read-only.")
#endif

/// <summary>
/// A projection's pass steps, implemented by its subclasses.
/// </summary>
type internal IProjectionPass =
    /// <summary>
    /// Reads the source and calls the subclass's <c>Visit</c> once per item, in
    /// source order, inside the projection's tracking context.
    /// </summary>
    abstract Enumerate: unit -> unit

    /// <summary>
    /// Creates the rows for the keys this pass added and stores them in
    /// <c>Entries</c>. Runs untracked, inside the diff's batch.
    /// </summary>
    abstract CreateAdded: unit -> unit

    /// <summary>
    /// The number of distinct keys not in <c>Entries</c> staged by this pass, or negative when unknown.
    /// </summary>
    abstract AddedCount: int

    /// <summary>
    /// Writes the item source of every survivor this pass visited.
    /// </summary>
    abstract CommitWrites: unit -> unit

    /// <summary>
    /// Clears the adds and writes this pass staged.
    /// </summary>
    abstract ClearStaged: unit -> unit

    /// <summary>Runs after a snapshot pass's diff applies, once the key set is published.</summary>
    abstract Applied: unit -> unit

    /// <summary>Runs when a pass fails or suspends before its diff applies in full, and when the projection is disposed.</summary>
    abstract Abandoned: unit -> unit

/// <summary>Failures shared by projection passes, key checks and row reads.</summary>
module internal ProjectionFailures =
    let duplicateKey (key: 'K) =
        InvalidOperationException (
            "The projection produced the key "
            + string key
            + " twice in one pass. Keys must be unique; check the keyOf function."
        )

    /// <summary>The failure of a read of the row of <c>key</c> while its factory runs.</summary>
    let underConstruction (key: 'K) =
        InvalidOperationException (
            "The row of key "
            + string key
            + " is still being created."
        )

    /// <summary>
    /// A reader that raises the failure of the factory for <c>key</c>, or raises at once when <c>raiseNow</c> holds. A
    /// pending-source read becomes an <c>InvalidOperationException</c> whose message ends with <c>advice</c>.
    /// </summary>
    let factoryFailure<'K, 'V> (raiseNow: bool) (key: 'K) (error: exn) (advice: string) : unit -> 'V =
        match error with
        | NotReadyException _ ->
            let message =
                "The projection's factory for key "
                + string key
                + " read a pending source. The factory runs once per key, untracked, and cannot wait for a source to settle."
                + advice

            let failure =
#if FABLE_COMPILER
                let failure = InvalidOperationException message
                Platform.setInner failure error
                failure
#else
                InvalidOperationException (message, error)
#endif

            if raiseNow then
                raise failure

            fun () -> raise failure
        | _ ->
            let captured = Platform.captureFailure null error

            if raiseNow then
                Platform.rethrowStored captured

            fun () -> Platform.rethrowStored captured

/// <summary>
/// A keyed collection derived from a source collection: an ordered key array and one lazy reactive row per live key.
/// </summary>
/// <remarks>
/// Row readers wake when their row's value changes or its key leaves; <c>Keys</c> readers wake on membership or order
/// changes, and all readers wake on pass failure, suspension, or recovery. Space: <c>O(N)</c> for <c>N</c> live keys.
/// </remarks>
[<AbstractClass>]
#if FABLE_COMPILER
type Projection<'K, 'V when 'K: equality> internal (graph: Graph) as this =
#else
type Projection<'K, 'V when 'K: equality> private (graph: Graph, _tag: int) =
#endif
    let id = graph.NextId ()
    do Tracer.Reserve (graph, id)
    let mutable sources = SourceList.Create ()
    do Tracer.Bind (sources, graph, id)

    /// <summary>
    /// The beacons among <c>sources</c>: the sources that can be stale without marking the projection. Collected from
    /// <c>sources</c> by the first <c>Refresh</c> after each pass.
    /// </summary>
    let upstreamBeacons = ResizeArray<ISource>()
    let mutable beaconsStale = true

    /// <summary>
    /// Parent of every key scope, and of the rows in the value form.
    /// </summary>
    let scope = new Owner (graph.Root)

    /// <summary>
    /// Owner of the nodes the source and <c>keyOf</c> create, allocated by the
    /// first of them. Discharged before each pass.
    /// </summary>
    let mutable passScope: Owner = Unchecked.defaultof<Owner>

    /// <summary>
    /// The key set. Written only when order or membership moved.
    /// </summary>
    let keys = Signal<'K[]>(graph, Array.empty)

    let entries = Platform.KeyMap<'K, RowEntry<'K, 'V>>()

    /// <summary>The row of the last key <c>Get</c> found, or null. Valid only while <c>Live</c>: every removal retires the row.</summary>
    let mutable lastEntry: RowEntry<'K, 'V> = null

    /// <summary>The live key readers, and null while none exists.</summary>
    let mutable log: KeyLog<'K> = null

    let mutable values: ProjectionValues<'K, 'V> = Unchecked.defaultof<_>

    let beacon = ProjectionBeacon graph
#if !FABLE_COMPILER
    let mutable passCached: IProjectionPass = Unchecked.defaultof<_>
#endif

    /// <summary>
    /// Starts <c>Dirty</c> so the first read runs a pass.
    /// </summary>
    let mutable freshness = Freshness.Dirty

    /// <summary>
    /// The last pass's failure, as <c>Effect.Error</c>.
    /// </summary>
    let mutable failure: Failure = null

    /// <summary>The captured <c>NotReadyException</c> that suspended the last pass, or null.</summary>
    let mutable suspension: Platform.CapturedFailure = null
    let mutable status = Status.None
    let mutable disposed = false
    let mutable link: OwnerLink = null

    /// <summary>
    /// False until <c>Attach</c> returns. A projection attached to a disposed owner is disposed inside <c>Attach</c>,
    /// ahead of its subclass's constructor, and skips the pass's <c>Abandoned</c>.
    /// </summary>
    let mutable attached = false

    let mutable runs = 0
    let mutable queued = false

    /// <summary>
    /// Set while the diff disposes removed keys. An invalidation arriving then
    /// is deferred to the end of the pass.
    /// </summary>
    let mutable inCleanup = false
    let mutable deferredDirty = false

    /// <summary>
    /// Set when a source marks the projection dirty, and cleared by the next
    /// pass. A pass run without it is a reader's retry of a failure.
    /// </summary>
    let mutable invalidated = false

    /// <summary>
    /// Set when a source marks the projection for a check, and cleared by the
    /// next pass.
    /// </summary>
    let mutable checkPending = false

    /// <summary>
    /// Whether anything observed a row, the key set or a pending summary as of
    /// the last pass or read. A write to the source schedules a pass only while
    /// this holds.
    /// </summary>
    let mutable observed = false

    /// <summary>
    /// This pass's keys, in source order.
    /// </summary>
    let passKeys = ResizeArray<'K>()
    let seen = Platform.KeySet<'K>()

    /// <summary>
    /// The keys of this pass that keep their row and stay out of <c>Keys</c>. Null until the first such key.
    /// </summary>
    let mutable hidden: Platform.KeySet<'K> = Unchecked.defaultof<_>

    /// <summary>The <c>hidden</c> keys of the last applied pass. Null exactly while <c>hidden</c> is.</summary>
    let mutable lastHidden: Platform.KeySet<'K> = Unchecked.defaultof<_>

    /// <summary>
    /// Keys whose row is pending.
    /// </summary>
    let inFlight = Platform.KeySet<'K>()

    /// <summary>
    /// The computation reading the result of the pass in progress, left unmarked by the pass's writes and its beacon.
    /// Null outside <c>Keys</c> and <c>Snapshot</c>.
    /// </summary>
    let mutable puller: IComputation = Unchecked.defaultof<IComputation>

    /// <summary>Whether <c>inFlight</c> changed since <c>anyPending</c> was last written.</summary>
    let mutable anyMoved = false

    /// <summary>Whether <c>inFlight</c> changed since <c>inFlightVersion</c> was last written.</summary>
    let mutable versionMoved = false

    /// <summary>
    /// Whether <c>inFlight</c> is non-empty. Read by <c>AnyPending</c>.
    /// </summary>
    let anyPending = Signal<bool>.OfEncoded(graph, false, Unchecked.defaultof<_>)

    /// <summary>
    /// Bumped on every change to <c>inFlight</c>. Read by <c>PendingKeys</c>.
    /// </summary>
    let inFlightVersion = Signal<int>.OfEncoded(graph, 0, Unchecked.defaultof<_>)

    let removed = ResizeArray<'K>()
    let refreshing = ResizeArray<RowEntry<'K, 'V>>()

    /// <summary>Marks the readers of the summary for a check, which brings the pending rows current.</summary>
    let touchSummary () =
        Tracer.Unattributed graph
        anyPending.NotifyCheck ()
        inFlightVersion.NotifyCheck ()
        Tracer.Notified graph

    let watch = RowWatch (graph, touchSummary)

#if FABLE_COMPILER
    do this.Attach ()
#endif

    /// <summary>
    /// Links the source a suspended pass awaits into the running reader.
    /// </summary>
    let linkAwaited (ex: exn) =
        match ex with
        | NotReadyException node ->
            match Awaited.source node with
            | ValueSome awaited -> graph.Track awaited
            | ValueNone -> ()
        | _ -> ()

    /// <summary>Whether the pass in progress staged its removed keys in <c>removed</c>.</summary>
    let mutable removalsStaged = false

    /// <summary>Whether the pass in progress staged its key array.</summary>
    let mutable keysStaged = false

    /// <summary>The staged key array, or null when the pass kept the published keys.</summary>
    let mutable stagedKeys: 'K[] = null

    /// <summary>The number of writes of the keys cell.</summary>
    let mutable keysVersion = 0

    let mutable trackedReads = 0
    let mutable scopeRequests = 0

    /// <summary>
    /// Writes the keys cell when the key sequence differs from its content.
    /// </summary>
    let publishKeys () =
        if keysStaged then
            if not (Platform.isNull stagedKeys) then
                Tracer.Moved (graph, id, null)
                keysVersion <- keysVersion + 1
                keys.WriteExcept (stagedKeys, puller)
                Tracer.Notified graph
        else
            let current = keys.Peek
            let mutable same = current.Length = passKeys.Count
            let mutable i = 0

            while same && i < passKeys.Count do
                if not (Platform.keyEquals (Platform.itemAt i current) (Platform.entryAt i passKeys)) then
                    same <- false

                i <- i + 1

            if not same then
                Tracer.Moved (graph, id, null)
                keysVersion <- keysVersion + 1
                keys.WriteExcept (passKeys.ToArray (), puller)
                Tracer.Notified graph

    /// <summary>
    /// Whether anything other than the projection's <c>RowWatch</c> reads the row. A memo-free row is observed through
    /// the key set.
    /// </summary>
    let rowObserved (entry: RowEntry<'K, 'V>) =
        not (Platform.isNull (box entry.Row))
        && entry.Row.ObserverCount > (if entry.Watched then 1 else 0)

    /// <summary>
    /// Binds the beacon and the row watch to the projection and attaches it to the current owner. Disposing that owner
    /// disposes the projection. Run once, by the constructor.
    /// </summary>
    member private this.Attach() =
        beacon.Bind this
        watch.Bind this.RefreshSummary
        let owner = graph.CurrentOwner
        Tracer.ProjectionNew (graph, id, owner)
        Tracer.ScopeNew (scope, graph, id)
        Tracer.Part (graph, (keys :> INode).Id, id, null)
        Tracer.Part (graph, (beacon :> INode).Id, id, null)
        Tracer.Part (graph, (watch :> INode).Id, id, null)
        Tracer.Part (graph, (anyPending :> INode).Id, id, null)
        Tracer.Part (graph, (inFlightVersion :> INode).Id, id, null)
        link <- owner.AttachLinked this
        attached <- true

#if FABLE_COMPILER
    member inline private this.Pass = box this :?> IProjectionPass
#else
    member private this.Pass =
        if obj.ReferenceEquals (passCached, null) then
            passCached <- box this :?> IProjectionPass

        passCached
#endif

    member internal _.Graph = graph

    /// <summary>The row of <c>key</c>, or null. Answers from the last row found while that row is live.</summary>
    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)>]
    member private _.FindEntry(key: 'K) : RowEntry<'K, 'V> =
        let last = lastEntry

        if
            not (Platform.isNull last)
            && last.Live
            && Platform.keyEquals last.Key key
            && last.Live
            && not disposed
        then
            last
        else
            let found = entries.Find key

            if
                not (Platform.isNull found)
                && found.Live
                && not disposed
            then
                lastEntry <- found

            found

    /// <summary>
    /// Whether a read of <c>entry</c> needs nothing but its two tracked reads: the projection is live, clean and observed,
    /// and the row is live, clean and ready. False for a null entry.
    /// </summary>
    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)>]
    member private _.IsCleanHit(entry: RowEntry<'K, 'V>) : bool =
        not disposed
        && freshness = Freshness.Clean
        && observed
        && not (Platform.isNull entry)
        && entry.Live
        && not (Platform.isNull (box entry.Row))
        && entry.Row.IsCleanAndReady

    member internal _.Entries = entries
    member internal _.Scope = scope

    member internal _.PassKeys = passKeys
    member internal _.Seen = seen

    /// <summary>Sizes the pass's key list, its seen set and the row table for a pass over <c>count</c> items.</summary>
    member internal _.ReservePass(count: int) =
        Platform.reserve passKeys count
        seen.Reserve count
        entries.Reserve count

    member internal _.TrackedReads = trackedReads
    member internal _.ScopeRequests = scopeRequests
    member internal _.Removed = removed
    member internal _.PublishedKeys = keys.Peek
    member internal _.IsCheck = freshness = Freshness.Check
    member internal _.IsCheckQueued = checkPending && freshness <> Freshness.Clean
    member internal _.IsInvalidated = invalidated

    /// <summary>Marks <c>Removed</c> as the pass's removed keys; the diff skips its walk of the entries.</summary>
    member internal _.StageRemovals() =
        removalsStaged <- true

    /// <summary>Sets the key array the diff publishes; null keeps the published keys.</summary>
    member internal _.StageKeys(array: 'K[]) =
        keysStaged <- true
        stagedKeys <- array

    /// <summary>Whether a pass creates its added rows before it retires its removed ones.</summary>
    member val internal CreateFirst = false with get, set

    member internal _.PublishedVersion = keysVersion

    /// <summary>
    /// Makes the tracked reads of <c>Keys</c>, the beacon then the keys cell, and returns true when the projection is live,
    /// clean and observed and <c>reader</c> holds no reset, pending changes or cursor change. Returns false before any
    /// tracked read otherwise.
    /// </summary>
    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)>]
    member internal _.TrackCleanKeysIfIdle(reader: ProjectionReader<'K>) : bool =
        if
            freshness = Freshness.Clean
            && observed
            && not disposed
            && reader.IsIdleAt keys.Peek
        then
            graph.Track (beacon :> ISource)
            graph.Track (keys :> ISource)
            true
        else
            false

    member internal this.RecordKeyRange(fromVersion: int, start: int, prevEnd: int, nextEnd: int) =
        if Platform.isNull this.Range then
            this.Range <- KeyRange ()

        let r = this.Range
        r.From <- fromVersion
        r.To <- keysVersion
        r.Start <- start
        r.PreviousEnd <- prevEnd
        r.End <- nextEnd

    /// <summary>The changed window of the last keyed pass that recorded one, or null.</summary>
    member val internal Range: KeyRange = null with get, set

    /// <summary>The value of a memo-free row, or null while the projection's rows have memos.</summary>
    member val internal OnceValue: Func<RowEntry<'K, 'V>, 'V> = null with get, set

    /// <summary>Raises <c>NotSupportedException</c> naming <c>operation</c> when the rows have no row memos.</summary>
    member internal this.RequireRowMemos(operation: string) =
        if not (Platform.isNull this.OnceValue) then
            raise (
                NotSupportedException (
                    operation
                    + " reads row memos, and a projection from createProjectionOnce has none. Use createProjectionWith."
                )
            )

    member internal _.IsDisposedInternal = disposed

    /// <summary>
    /// Removes the row of <c>key</c> created by a failing create-first pass and disposes it with its scope.
    /// </summary>
    member internal this.Discard(key: 'K) =
        let entry = entries.Find key

        if not (Platform.isNull entry) then
            inCleanup <- true

            try
                entries.Remove key
                this.Retire entry
            finally
                inCleanup <- false

    /// <summary>The tracked input delta for a membership pass, or null for snapshot enumeration.</summary>
    member val internal ReadDelta: unit -> ProjectionDelta<'K> = Unchecked.defaultof<_> with get, set
    /// <summary>Stages an added or replaced key from the input delta.</summary>
    member val internal VisitDelta: 'K -> unit = Unchecked.defaultof<_> with get, set
    /// <summary>Resolves extra check sources alongside <c>sources</c> while the projection is in <c>Check</c>.</summary>
    member val internal ExtraCheck: unit -> unit = Unchecked.defaultof<_> with get, set
    /// <summary>Whether extra check sources remain queued.</summary>
    member val internal HasExtraCheck: unit -> bool = Unchecked.defaultof<_> with get, set
    /// <summary>Resolves extra check sources while a failed projection retries after a source moves.</summary>
    member val internal ExtraFailedCheck: unit -> unit = Unchecked.defaultof<_> with get, set

    /// <summary>
    /// Leaves the last key of <c>PassKeys</c> out of <c>Keys</c> while keeping its row. The key readers see the key as
    /// removed until a pass includes it again.
    /// </summary>
    member internal _.HideLast() =
        let last = passKeys.Count - 1
        let key = passKeys[last]
        passKeys.RemoveAt last

        if Platform.isNull (box hidden) then
            hidden <- Platform.KeySet<'K>()
            lastHidden <- Platform.KeySet<'K>()

        hidden.Add key |> ignore

    /// <summary>
    /// Marks <c>key</c> hidden for this pass without touching <c>PassKeys</c>: its row stays in <c>Entries</c> while
    /// key readers see it as absent until a pass stops hiding it.
    /// </summary>
    member internal _.StageHidden(key: 'K) =
        if Platform.isNull (box hidden) then
            hidden <- Platform.KeySet<'K>()
            lastHidden <- Platform.KeySet<'K>()

        hidden.Add key |> ignore

    member private _.RecordVisible(key: 'K, change: KeyChange) =
        if not (Platform.isNull log) then
            log.Record (key, change)

        if not (Platform.isNull (box values)) then
            values.Record (key, change, entries.Count)

    /// <summary>
    /// Records for the key readers each key that entered or left the hidden keys with its row intact, then makes this
    /// pass's hidden keys the last applied ones.
    /// </summary>
    member private this.SettleHidden() =
        if
            not (Platform.isNull log)
            || not (Platform.isNull (box values))
        then
            // A key added by this pass and hidden records Added then Removed, which cancel.
            hidden.Iterate (fun key ->
                if not (lastHidden.Contains key) then
                    this.RecordVisible (key, KeyChange.Removed))

            lastHidden.Iterate (fun key ->
                if
                    not (hidden.Contains key)
                    && not (Platform.isNull (entries.Find key))
                then
                    this.RecordVisible (key, KeyChange.Added))

        let swap = lastHidden
        lastHidden <- hidden
        hidden <- swap
        hidden.Clear ()

    /// <summary>Stores the row of an added key, and records the addition for the key readers.</summary>
    member internal this.AddEntry(key: 'K, entry: RowEntry<'K, 'V>) =
        entries.Set (key, entry)
        this.RecordVisible (key, KeyChange.Added)

    /// <summary>Whether a key reader is live.</summary>
    member internal _.HasKeyReaders = not (Platform.isNull log)

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    member internal this.FailRow(entry: RowEntry<'K, 'V>, ex: exn) =
        match ex with
        | NotReadyException _ -> this.Report (entry, true)
        | _ ->
            // The row memo records the projection as the origin: the row is internal.
            let recorded = graph.FailureOf (ex, this, null)
            this.Report (entry, false)
            graph.Raised recorded

    /// <summary>
    /// The row computation's body: the reader, reported to the pending
    /// summary.
    /// </summary>
    member internal this.RunRow(entry: RowEntry<'K, 'V>) : 'V =
        try
            let value = entry.Reader ()

            if not entry.Row.Violated then
                entry.Settled <- true

            this.Report (entry, false)
            value
        with ex ->
            this.FailRow (entry, ex)
            reraise ()

    /// <summary>
    /// Records whether a live row is pending. A pending row is observed by
    /// <c>watch</c>, so its settle reaches the summary without a reader.
    /// </summary>
    member internal this.Report(entry: RowEntry<'K, 'V>, pending: bool) =
        if entry.Live && pending <> entry.Watched then
            entry.Watched <- pending

            if pending then
                if Platform.isNull (box entry.WatchEdge) then
                    entry.WatchEdge <- ForwardingEdge watch

                let edge = entry.WatchEdge
                edge.Handle <- (entry.Row :> ISource).AddObserver(edge, 0)
                inFlight.Add entry.Key |> ignore
            else
                this.Unwatch entry
                inFlight.Remove entry.Key

            this.MoveSummary ()
            watch.Request ()

    /// <summary>Removes the row's edge to <c>watch</c>.</summary>
    member private _.Unwatch(entry: RowEntry<'K, 'V>) =
        let edge = entry.WatchEdge
        (entry.Row :> ISource).RemoveObserverAt(edge, edge.Handle)
        edge.Handle <- EdgeHandle.Unlinked

    /// <summary>
    /// Records a change to <c>inFlight</c>: marks the summary readers for a check and schedules the summary write.
    /// </summary>
    member private _.MoveSummary() =
        anyMoved <- true
        versionMoved <- true
        touchSummary ()
        graph.RequestFlush ()

    /// <summary>Brings every pending row current, then publishes the summary.</summary>
    member private this.RefreshSummary() =
        if not disposed then
            this.RefreshRows ()
            this.PublishSummary ()

    /// <summary>Brings every pending row current, in the caller's tracking context.</summary>
    member private _.RefreshRows() =
        if inFlight.Count > 0 then
            inFlight.Iterate (fun key ->
                let entry = entries.Find key

                if not (Platform.isNull entry) then
                    refreshing.Add entry)

            Tracer.Walk (graph, id)

            for i in 0 .. refreshing.Count - 1 do
                ((Platform.entryAt i refreshing).Row :> ISource).UpdateIfNecessary()

            Tracer.Walked (graph, id)
            refreshing.Clear ()

    /// <summary>Writes <c>anyPending</c> if it moved, leaving <c>running</c> unmarked.</summary>
    member private _.PublishAny(running: IComputation) =
        if anyMoved then
            anyMoved <- false
            anyPending.WriteExcept (inFlight.Count > 0, running)

    /// <summary>Bumps <c>inFlightVersion</c> if it moved, leaving <c>running</c> unmarked.</summary>
    member private _.PublishVersion(running: IComputation) =
        if versionMoved then
            versionMoved <- false
            inFlightVersion.WriteExcept (inFlightVersion.Peek + 1, running)

    /// <summary>Writes each summary cell that moved.</summary>
    member private this.PublishSummary() =
        if anyMoved || versionMoved then
            graph.RunBatch (fun () ->
                this.PublishAny Unchecked.defaultof<IComputation>
                this.PublishVersion Unchecked.defaultof<IComputation>)

    /// <summary>
    /// Drops a removed key's row from the summary and disposes the row with
    /// every node its factory created.
    /// </summary>
    member private this.Retire(entry: RowEntry<'K, 'V>) =
        entry.Live <- false

        if obj.ReferenceEquals (lastEntry, entry) then
            lastEntry <- null

        if not (Platform.isNull (box values)) then
            values.Retire entry

        if
            Platform.isNull (box lastHidden)
            || not (lastHidden.Contains entry.Key)
        then
            this.RecordVisible (entry.Key, KeyChange.Removed)

        if entry.Watched then
            entry.Watched <- false
            this.Unwatch entry
            inFlight.Remove entry.Key
            this.MoveSummary ()

        if not (Platform.isNull (box entry.Row)) then
            entry.Row.NotifyRemoved ()

        if Platform.isNull (box entry.Scope) then
            entry.Row.Dispose ()
        else
            entry.Scope.Dispose ()

    /// <summary>The reader the pass in progress leaves unmarked.</summary>
    member private _.Running =
        if Platform.isNull (box puller) then
            graph.CurrentComputation
        else
            puller

    /// <summary>Retires a row whose upstream identity changed during snapshot recovery.</summary>
    member internal this.RetireChanged(key: 'K) =
        let entry = entries.Find key

        if not (Platform.isNull entry) then
            graph.RunUntracked (fun () ->
                graph.RunBatch (fun () ->
                    inCleanup <- true

                    try
                        entries.Remove key
                        this.Retire entry
                    finally
                        inCleanup <- false))

#if !FABLE_COMPILER
    static member val private ApplyPassFn: struct (Projection<'K, 'V> * ProjectionDelta<'K> * int) -> unit =
        fun (struct (p, delta, mine)) ->
            if Platform.isNull (box delta) then
                p.ApplyDiff mine
            else
                p.ApplyDelta (delta, mine)
#endif

#if FABLE_COMPILER
    member private this.PullPass(previousStatus: Status) : ProjectionDelta<'K> =
        try
            graph.RunHosted (
                this :> IComputation,
                fun () ->
                    let delta =
                        if not (Platform.isNull (box this.ReadDelta)) then
                            this.ReadDelta ()
                        else
                            Unchecked.defaultof<_>

                    if
                        Platform.isNull (box delta)
                        || delta.IsReset
                        || previousStatus <> Status.None
                    then
                        this.Pass.Enumerate ()
                        Unchecked.defaultof<_>
                    else
                        delta
            )
        finally
            if disposed then
                sources.Clear (this :> IComputation)
            else
                sources.EndRun (this :> IComputation)

            beaconsStale <- true
#else
    member private this.PullPass(previousStatus: Status) : ProjectionDelta<'K> =
        let saved = graph.EnterHosted (this :> IComputation)

        try
            let delta =
                if not (Platform.isNull (box this.ReadDelta)) then
                    this.ReadDelta ()
                else
                    Unchecked.defaultof<_>

            let result =
                if
                    Platform.isNull (box delta)
                    || delta.IsReset
                    || previousStatus <> Status.None
                then
                    this.Pass.Enumerate ()
                    Unchecked.defaultof<_>
                else
                    delta

            graph.CheckRaised ()
            result
        finally
            graph.LeaveHosted saved

            if disposed then
                sources.Clear (this :> IComputation)
            else
                sources.EndRun (this :> IComputation)

            beaconsStale <- true
#endif

    /// <summary>
    /// Runs a pass. A nested pass that runs during the enumeration or the diff supersedes the pass: the pass stops
    /// applying, discards its own exception, and leaves the projection in the nested pass's state. The caller
    /// receives the nested pass's outcome: its failure, its suspension, or a normal return.
    /// </summary>
    member private this.Run() =
        sources.BeginRun ()
        runs <- runs + 1
        let mine = runs
        suspension <- null
        Tracer.RunStart (graph, id, runs)
        freshness <- Freshness.Clean

        passKeys.Clear ()
        seen.Clear ()

        if not (Platform.isNull (box hidden)) then
            hidden.Clear ()

        this.Pass.ClearStaged ()
        removed.Clear ()
        removalsStaged <- false
        keysStaged <- false
        stagedKeys <- null
        let previousStatus = status
        let previousFailure = failure
        let retry = not invalidated
        invalidated <- false
        checkPending <- false
        failure <- null
        status <- Status.None

        // The guard covers the diff as well as `Enumerate`: a failure in either
        // leaves the projection `Dirty`, and the next pass diffs against
        // whatever the failed one applied.
        try
            let delta = this.PullPass previousStatus

            if runs = mine && not disposed then
#if FABLE_COMPILER
                graph.RunUntrackedBatch (fun () ->
                    if Platform.isNull (box delta) then
                        this.ApplyDiff mine
                    else
                        this.ApplyDelta (delta, mine))
#else
                graph.RunUntrackedBatchWith (Projection<'K, 'V>.ApplyPassFn, struct (this, delta, mine))
#endif
            elif runs = mine && disposed then
                this.Pass.ClearStaged ()
                removed.Clear ()
                passKeys.Clear ()
                seen.Clear ()
                stagedKeys <- null

            if runs = mine then
                // Readers parked on a pending or failed pass wake when it
                // resolves, whether or not any row moved.
                if not disposed && previousStatus <> Status.None then
                    Tracer.Moved (graph, id, null)
                    beacon.NotifyFailure this.Running
                    Tracer.Notified graph

                Tracer.RunEnd (graph, id, status)
        with
        | _ when runs <> mine -> ()
        | NotReadyException _ as ex ->
            // Membership is unknown until the awaited source settles. The
            // reader that pulled links that source itself (see `linkAwaited`);
            // the beacon wakes every other reader on the transition into
            // pending.
            this.Pass.ClearStaged ()
            this.Abandon ()
            status <- Status.Pending
            suspension <- Platform.captureFailure null ex

            if not (StatusBits.isPending previousStatus) then
                Tracer.Moved (graph, id, null)
                beacon.NotifyFailure this.Running
                Tracer.Notified graph

            Tracer.RunEnd (graph, id, status)
            reraise ()
        | ex ->
            // The beacon wakes other readers on the transition into Error,
            // and on a new exception after a source change. Each reader's pull
            // re-runs a failed pass, so waking on a retry would bounce between
            // two readers indefinitely.
            let recorded = graph.FailureOf (ex, this, previousFailure)
            this.Pass.ClearStaged ()
            this.Abandon ()
            failure <- recorded
            status <- Status.Error

            if
                not (StatusBits.isError previousStatus)
                || (not retry
                    && Failure.Moved (recorded, previousFailure))
            then
                Tracer.Moved (graph, id, null)
                beacon.NotifyFailure this.Running
                Tracer.Notified graph

            Tracer.RunEnd (graph, id, status)
            // The reader that pulled the pass catches the exception next.
            graph.Raised recorded
            reraise ()

        if runs <> mine then
            this.Superseded previousStatus

    /// <summary>
    /// Ends a superseded pass with the outcome of the pass that superseded it: raises its failure or suspension, or
    /// returns after waking the readers parked on <c>previousStatus</c>.
    /// </summary>
    member private this.Superseded(previousStatus: Status) =
        this.Pass.ClearStaged ()
        removed.Clear ()
        Tracer.RunEnd (graph, id, status)

        if not disposed then
            if status = Status.Error then
                graph.Raise failure
            elif status = Status.Pending then
                Platform.rethrowStored suspension
            elif previousStatus <> Status.None then
                Tracer.Moved (graph, id, null)
                beacon.NotifyFailure this.Running
                Tracer.Notified graph

    /// <summary>
    /// Leaves the projection <c>Dirty</c> after an unfinished pass. A projection
    /// whose beacon has a reader becomes eager, so a write to any of its
    /// sources schedules the retry.
    /// </summary>
    member private this.Abandon() =
        this.Pass.Abandoned ()
        freshness <- Freshness.Dirty
        let sourceMoved = deferredDirty && this.CreateFirst
        deferredDirty <- false

        if beacon.ObserverCount > 0 then
            observed <- true

        // A source written by a rolled-back row's cleanup invalidates the failed pass.
        if sourceMoved then
            (this :> IComputation).MarkDirty()

    /// <summary>
    /// Disposes removed keys, creates added rows, writes changed items and publishes the key set, in one batch. With
    /// <c>CreateFirst</c> the added rows are created before the removed keys retire. The pass stops after the removals
    /// if a removed key's cleanup disposes the projection, and after any step that runs a nested pass.
    /// </summary>
    member private this.ApplyDiff(mine: int) =
        if not removalsStaged then
            let addedCount = this.Pass.AddedCount

            if
                addedCount < 0
                || entries.Count + addedCount <> seen.Count
            then
                entries.Iterate (fun key _ ->
                    if not (seen.Contains key) then
                        removed.Add key)

        try
            if this.CreateFirst then
                this.Pass.CreateAdded ()

                if runs = mine then
                    this.RetireRemoved mine

                    if not disposed && runs = mine then
                        this.SettleAdditions ()
            else
                this.RetireRemoved mine

                if not disposed && runs = mine then
                    this.Pass.CreateAdded ()

                    if runs = mine then
                        this.SettleAdditions ()
        finally
            removed.Clear ()

    /// <summary>Retires the rows of <c>removed</c>, and stops when a cleanup runs a nested pass.</summary>
    member private this.RetireRemoved(mine: int) =
        if removed.Count > 0 then
            inCleanup <- true

            try
                let mutable i = 0

                while i < removed.Count && runs = mine do
                    let key = Platform.entryAt i removed
                    i <- i + 1
                    let entry = entries.Find key

                    if not (Platform.isNull entry) then
                        entries.Remove key
                        this.Retire entry
            finally
                inCleanup <- false

    /// <summary>
    /// The diff after its creations and removals: hidden keys, item writes and the key set.
    /// </summary>
    member private this.SettleAdditions() =
        if not (Platform.isNull (box hidden)) then
            this.SettleHidden ()

        this.Pass.CommitWrites ()
        this.Pass.ClearStaged ()
        publishKeys ()
        this.Pass.Applied ()

        this.ObservePass ()

    /// <summary>
    /// Applies an input delta: retires its removed and replaced keys, then creates and writes its added and replaced
    /// ones and publishes its keys. Stops after the retirements if a cleanup disposes the projection or runs a nested
    /// pass.
    /// </summary>
    member private this.ApplyDelta(delta: ProjectionDelta<'K>, mine: int) =
        inCleanup <- true

        try
            for i in 0 .. delta.ChangeCount - 1 do
                let change = delta.ChangeAt i

                if
                    runs = mine
                    && (change.Value = KeyChange.Removed
                        || change.Value = KeyChange.Replaced)
                then
                    let entry = entries.Find change.Key

                    if not (Platform.isNull entry) then
                        entries.Remove change.Key
                        this.Retire entry
        finally
            inCleanup <- false

        if not disposed && runs = mine then
            for i in 0 .. delta.ChangeCount - 1 do
                let change = delta.ChangeAt i

                if
                    change.Value = KeyChange.Added
                    || change.Value = KeyChange.Replaced
                then
                    this.VisitDelta change.Key

            this.Pass.CreateAdded ()
            this.Pass.CommitWrites ()
            this.Pass.ClearStaged ()

            if not (obj.ReferenceEquals (keys.Peek, delta.Keys)) then
                keysVersion <- keysVersion + 1
                keys.WriteExcept (delta.Keys, puller)

            this.ObservePass ()

    member private this.ObservePass() =

        observed <-
            keys.ObserverCount > 0
            || anyPending.ObserverCount > 0
            || inFlightVersion.ObserverCount > 0

        if
            not observed
            && not (Platform.isNull (box this.ExtraObserved))
        then
            observed <- this.ExtraObserved ()

        // Memo-free rows are observed through the key set alone.
        if not observed && Platform.isNull this.OnceValue then
            observed <- entries.Exists rowObserved

        if deferredDirty then
            deferredDirty <- false
            (this :> IComputation).MarkDirty()

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    member private this.CheckActiveSource(i: int) =
        if freshness = Freshness.Check then
            let source = sources.SourceAt i

            if source.IsStale && source.IsActive then
                (this :> IComputation).MarkDirty()

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    member private this.ResolveCheckAgain() =
        let mutable again =
            sources.HasStaleSource ()
            || (not (Platform.isNull (box this.HasExtraCheck))
                && this.HasExtraCheck ())

        while again do
            let before = graph.StaleTransitions
            let mutable i = 0

            while freshness = Freshness.Check && i < sources.Count do
                sources.RefreshSourceAt i

                if graph.ActiveSkips <> 0 then
                    this.CheckActiveSource i

                i <- i + 1

            if
                freshness = Freshness.Check
                && not (Platform.isNull (box this.ExtraCheck))
            then
                this.ExtraCheck ()

            again <-
                freshness = Freshness.Check
                && graph.StaleTransitions <> before
                && (sources.HasStaleSource ()
                    || (not (Platform.isNull (box this.HasExtraCheck))
                        && this.HasExtraCheck ()))

    member private this.ResolveCheck() =
        Tracer.CheckStart (graph, id)
        let before = graph.StaleTransitions
        let mutable i = 0

        while freshness = Freshness.Check && i < sources.Count do
            sources.RefreshSourceAt i

            if graph.ActiveSkips <> 0 then
                this.CheckActiveSource i

            i <- i + 1

        if
            freshness = Freshness.Check
            && not (Platform.isNull (box this.ExtraCheck))
        then
            this.ExtraCheck ()

        if
            freshness = Freshness.Check
            && graph.StaleTransitions <> before
        then
            this.ResolveCheckAgain ()

        Tracer.CheckResolved (graph, id, (freshness = Freshness.Dirty))

        if freshness = Freshness.Check then
            freshness <- Freshness.Clean
            checkPending <- false

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    member private this.CheckActiveSourceFailed(i: int) =
        if not invalidated then
            let source = sources.SourceAt i

            if source.IsStale && source.IsActive then
                (this :> IComputation).MarkDirty()

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    member private this.ResolveFailedCheckAgain() =
        let mutable again =
            sources.HasStaleSource ()
            || (not (Platform.isNull (box this.HasExtraCheck))
                && this.HasExtraCheck ())

        while again do
            let before = graph.StaleTransitions
            let mutable i = 0

            while not invalidated && i < sources.Count do
                sources.RefreshSourceAt i

                if graph.ActiveSkips <> 0 then
                    this.CheckActiveSourceFailed i

                i <- i + 1

            if
                not invalidated
                && not (Platform.isNull (box this.ExtraFailedCheck))
            then
                this.ExtraFailedCheck ()

            again <-
                not invalidated
                && graph.StaleTransitions <> before
                && (sources.HasStaleSource ()
                    || (not (Platform.isNull (box this.HasExtraCheck))
                        && this.HasExtraCheck ()))

    /// <summary>
    /// Brings the sources of a failed projection current, so a source that
    /// moved marks the projection dirty before the retry.
    /// </summary>
    member private this.ResolveFailedCheck() =
        Tracer.CheckStart (graph, id)
        let before = graph.StaleTransitions
        let mutable i = 0

        while not invalidated && i < sources.Count do
            sources.RefreshSourceAt i

            if graph.ActiveSkips <> 0 then
                this.CheckActiveSourceFailed i

            i <- i + 1

        if
            not invalidated
            && not (Platform.isNull (box this.ExtraFailedCheck))
        then
            this.ExtraFailedCheck ()

        if
            not invalidated
            && graph.StaleTransitions <> before
        then
            this.ResolveFailedCheckAgain ()

        if not invalidated then
            checkPending <- false

        Tracer.CheckResolved (graph, id, invalidated)

    member internal this.EnsureCurrent() =
        if freshness <> Freshness.Clean && not disposed then
            graph.EnterPull ()

            try
                if freshness = Freshness.Check then
                    this.ResolveCheck ()
                elif
                    checkPending
                    && not invalidated
                    && status = Status.Error
                then
                    this.ResolveFailedCheck ()

                if
                    freshness = Freshness.Dirty
                    && this.CreateFirst
                    && status = Status.Error
                    && not invalidated
                then
                    // A create-first pass that failed holds its error until a source it
                    // depends on changes.
                    graph.Raise failure
                elif freshness = Freshness.Dirty then
                    if Platform.isNull (box passScope) then
                        this.Run ()
                    else
                        // A pass run by a cleanup's read replaces this one,
                        // and a write after that read starts over, as on
                        // `Memo.Recompute`.
                        let before = runs
                        freshness <- Freshness.Clean
                        graph.Discharge passScope

                        if not disposed then
                            if runs = before then
                                this.Run ()
                            elif freshness = Freshness.Dirty then
                                this.EnsureCurrent ()
            finally
                graph.ExitPull ()

    /// <summary><c>EnsureCurrent</c> for <c>reader</c>, which reads the result of the pass in its current run.</summary>
    member private this.PullFor(reader: IComputation) =
        let outer = puller
        puller <- reader

        try
            this.EnsureCurrent ()
        finally
            puller <- outer

    interface IScopeHost with
        member _.CanOwn = true

        member _.Scope =
            scopeRequests <- scopeRequests + 1

            if Platform.isNull (box passScope) then
                passScope <- new Owner (graph.Root)
                Tracer.ScopeNew (passScope, graph, id)

                if disposed then
                    passScope.Dispose ()

            passScope

    interface IBeaconHost with
        member this.Refresh() =
            if this.HasRefreshWork () then
                this.RefreshStale ()

    /// <summary>
    /// Whether <c>RefreshStale</c> changes anything: a stale, failed or disposed projection, an upstream beacon to bring
    /// current, a pending row, or a summary to publish. Always true in the traced build, which logs every walk.
    /// </summary>
    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)>]
    member private _.HasRefreshWork() =
#if !RANVIER_TRACE
        freshness <> Freshness.Clean
        || status <> Status.None
        || disposed
        || beaconsStale
        || upstreamBeacons.Count > 0
        || inFlight.Count > 0
        || anyMoved
        || versionMoved
#else
        true
#endif

    member private this.RefreshStale() =
        if status = Status.None && not disposed then
            try
                // A projection stays `Clean` until an upstream projection
                // republishes, so the upstream passes run first. Every other
                // source marks the projection when it goes stale.
                if beaconsStale then
                    beaconsStale <- false
                    upstreamBeacons.Clear ()

                    for i in 0 .. sources.Count - 1 do
                        match sources.SourceAt i with
                        | :? ProjectionBeacon as source -> upstreamBeacons.Add source
                        | _ -> ()

                Tracer.Walk (graph, id)
                let mutable i = 0

                while freshness = Freshness.Clean
                      && i < upstreamBeacons.Count do
                    (Platform.entryAt i upstreamBeacons).UpdateIfNecessary()
                    i <- i + 1

                Tracer.Walked (graph, id)
                this.EnsureCurrent ()
            with _ ->
                ()

        this.RefreshSummary ()

#if RANVIER_TRACE
    interface ITracedNode with
        member _.TraceGraph = box graph
#endif

    interface INode with
        member _.Id = id
        member _.Status = status ||| Staleness.ofFreshness freshness

    interface IComputation with
        member this.AddSource s =
            if not disposed then
                trackedReads <- trackedReads + 1
                sources.Add (this :> IComputation, s)

        member _.MovedIn(slot, handle) =
            sources.MovedIn (slot, handle)

        member _.HasReadSlot _ = false

        member this.MarkDirty() =
            if not disposed then
                if inCleanup then
                    deferredDirty <- true
                else
                    invalidated <- true
                    freshness <- Freshness.Dirty

                    if observed && not queued then
                        queued <- true
                        graph.SchedulePass (this :> IScheduled)

        member this.MarkCheck() =
            if not disposed then
                if inCleanup then
                    deferredDirty <- true
                else
                    checkPending <- true

                    if freshness = Freshness.Clean then
                        freshness <- Freshness.Check

                    if observed && not queued then
                        queued <- true
                        graph.SchedulePass (this :> IScheduled)

    interface IScheduled with
        member this.Execute() =
            queued <- false

            if not disposed then
                try
                    this.EnsureCurrent ()
                with _ ->
                    // `Graph.Flush` has no handler of its own, and one failing
                    // pass must not strand the items queued behind it. `Run`
                    // already recorded the failure in `Error` and `Status` and
                    // woke the beacon; the next pull retries the pass and
                    // raises there.
                    ()

    /// <summary>
    /// Links the reader to the row of <c>key</c>, if the key is live. Called when
    /// the pass raises, so the reader keeps an edge to the row it asked for.
    /// </summary>
    member private _.TrackRow(key: 'K) =
        let existing = entries.Find key

        if not (Platform.isNull existing) then
            if Platform.isNull (box existing.Row) then
                graph.Track (keys :> ISource)
            else
                graph.Track (existing.Row.Node :> ISource)

    /// <summary>Marks the projection observed, and schedules a pass when it is dirty.</summary>
    member private this.MarkObserved() =
        observed <- true

        if
            freshness = Freshness.Dirty
            && not queued
            && not disposed
        then
            queued <- true
            graph.SchedulePass (this :> IScheduled)

    /// <summary>
    /// Links the reader of an absent key to the keys cell, so it wakes when
    /// membership changes.
    /// </summary>
    member private this.TrackAbsent() =
        graph.Track (keys :> ISource)

        if not observed && keys.ObserverCount > 0 then
            this.MarkObserved ()

    /// <summary>
    /// A tracked read of a row. A pending row raises <c>NotReadyException</c> naming the source its reader awaits, and
    /// links the caller to that source as well as to the row. A memo-free row is a tracked read of the key set. A memo
    /// or memo-free row whose factory is still running raises <c>InvalidOperationException</c>.
    /// </summary>
    member private this.ReadRow(entry: RowEntry<'K, 'V>) : 'V =
        if
            Platform.isNull (box entry.Row)
            && Platform.isNull this.OnceValue
        then
            raise (ProjectionFailures.underConstruction entry.Key)

        if Platform.isNull (box entry.Row) then
            graph.Track (keys :> ISource)

            if not observed && keys.ObserverCount > 0 then
                this.MarkObserved ()

            this.OnceValue.Invoke entry
        else
            try
                try
                    entry.Row.Value
                with NotReadyException _ ->
                    let pending = entry.Row.PendingSource

                    let awaited =
                        if Platform.isNull (box pending) then
                            entry.Row :> INode
                        else
                            pending

                    match Awaited.source awaited with
                    | ValueSome source -> graph.Track source
                    | ValueNone -> ()

                    raise (graph.NotReady awaited)
            finally
                if not observed && rowObserved entry then
                    this.MarkObserved ()

    /// <summary>The key set, in source order, as a tracked read of the keys cell.</summary>
    /// <remarks>Time: <c>O(1)</c> when the projection is clean; runs any stale pass first.</remarks>
    member this.Keys: 'K[] =
        graph.Track (beacon :> ISource)

        try
            this.PullFor graph.CurrentComputation
        with ex ->
            // The pass ran inside this reader's tracked call, so the reader's
            // `EndRun` prunes any edge the throw skipped. A reader that ends
            // with no sources never wakes again. The edge is linked on the
            // failing path only: on success the keys write below it would
            // mark the reader dirty over the value it is about to read.
            graph.Track (keys :> ISource)
            linkAwaited ex
            reraise ()

        let result = keys.Value

        if not observed && keys.ObserverCount > 0 then
            this.MarkObserved ()

        result

    /// <summary>How many keys are live, as a tracked read of <c>Keys</c>.</summary>
    /// <remarks>Time: <c>O(1)</c> when the projection is clean.</remarks>
    member this.Count: int = this.Keys.Length

    /// <summary>The version of <c>Keys</c>: every new key array has a new version.</summary>
    /// <remarks>A tracked read of the keys, as <c>Keys</c>.</remarks>
    member this.KeysVersion: int =
        this.Keys |> ignore
        keysVersion

    /// <summary>
    /// The positions of <c>Keys</c> that can differ from the keys at <c>version</c>, an earlier <c>KeysVersion</c>, as
    /// <c>(start, previousEnd, end)</c>, or <c>ValueNone</c>. The keys before <c>start</c> equal the keys at
    /// <c>version</c> at the same positions, and the keys after <c>end</c> equal the keys at <c>version</c> after
    /// <c>previousEnd</c>, in order.
    /// </summary>
    /// <remarks>
    /// A tracked read of the keys, as <c>Keys</c>, and O(1) after it. At the current version the range is empty:
    /// <c>start</c> is the key count. After a keyed pass that changed one window of positions, the window is available
    /// against the version before the pass. Any other version gives <c>ValueNone</c>.
    /// </remarks>
    member this.ChangedSince(version: int) : struct (int * int * int) voption =
        let current = this.Keys
        let range = this.Range

        if version = keysVersion then
            ValueSome (struct (current.Length, current.Length - 1, current.Length - 1))
        elif
            not (Platform.isNull range)
            && range.To = keysVersion
            && range.From = version
        then
            ValueSome (struct (range.Start, range.PreviousEnd, range.End))
        else
            ValueNone

    /// <summary>
    /// The value of the row at <c>key</c>, as a tracked read of that row, or of <c>Keys</c> when <c>key</c> is absent.
    /// </summary>
    /// <remarks>
    /// Time: <c>O(1)</c> amortized hash lookup plus the row memo read when clean (recomputing the row if stale). Pending rows
    /// raise <c>NotReadyException</c>, failed rows re-raise their exception, and absent keys raise <c>KeyNotFoundException</c>.
    /// </remarks>
    member this.Get(key: 'K) : 'V =
        if
            not disposed
            && freshness = Freshness.Clean
            && observed
        then
            let entry = this.FindEntry key

            // A clean, observed projection whose row is live, clean and ready: the same two tracked reads as the general
            // path, without the pass check or the handlers that only a stale, pending or failed read needs.
            if this.IsCleanHit entry then
                let row = entry.Row
                graph.Track (beacon :> ISource)
                graph.Track (row.Node :> ISource)
                row.Peek
            else
                this.GetRow (key, false)
        else
            this.GetRow (key, false)

    /// <summary>
    /// <c>Get</c>, returning the last settled value of a pending row that has settled before. A failed row raises as in
    /// <c>Get</c>.
    /// </summary>
    member internal this.GetSettled(key: 'K) : 'V =
        this.GetRow (key, true)

    /// <summary>
    /// Brings the pass current, then reads <c>cell</c> tracked. A read raises what the pass raised, as <c>Keys</c> does.
    /// </summary>
    member internal this.ReadAfterPass(cell: Signal<'T>) : 'T =
        graph.Track (beacon :> ISource)

        try
            this.EnsureCurrent ()
        with ex ->
            // See `Keys`.
            graph.Track (cell :> ISource)
            linkAwaited ex
            reraise ()

        let result = cell.Value

        if not observed && cell.ObserverCount > 0 then
            this.MarkObserved ()

        result

    member private this.GetRow(key: 'K, keepSettled: bool) : 'V =
        if disposed && this.GetRaisesDisposed then
            raise (ObjectDisposedException "The projection was disposed.")

        graph.Track (beacon :> ISource)

        try
            this.EnsureCurrent ()
        with ex ->
            // See `Keys`.
            this.TrackRow key
            linkAwaited ex
            reraise ()

        let entry = this.FindEntry key

        if Platform.isNull entry then
            this.TrackAbsent ()
            raise (KeyNotFoundException ("The projection has no key " + string key + "."))

        if keepSettled && entry.Settled then
            match entry.Row.TryValue with
            | Pending ->
                if not observed && rowObserved entry then
                    this.MarkObserved ()

                entry.Row.Peek
            | _ -> this.ReadRow entry
        else
            this.ReadRow entry

    /// <summary>
    /// Reads the row of <c>entry</c> directly when <c>entry.Live</c> holds after bringing the pass current, falling back
    /// to <c>entries.Find key</c> when retired or null.
    /// </summary>
    member internal this.ReadEntry(key: 'K, entry: RowEntry<'K, 'V>) : 'V =
        if
            not (Platform.isNull entry)
            && entry.Live
            && this.IsCleanHit entry
        then
            graph.Track (beacon :> ISource)
            entry.Row.Value
        elif not (Platform.isNull entry) && entry.Live then
            if disposed && this.GetRaisesDisposed then
                raise (ObjectDisposedException "The projection was disposed.")

            graph.Track (beacon :> ISource)

            try
                this.EnsureCurrent ()
            with ex ->
                this.TrackRow key
                linkAwaited ex
                reraise ()

            if entry.Live then
                this.ReadRow entry
            else
                let current = entries.Find key

                if Platform.isNull current then
                    this.TrackAbsent ()
                    raise (KeyNotFoundException ("The projection has no key " + string key + "."))
                else
                    this.ReadRow current
        else
            this.GetRow (key, false)

    /// <summary><c>Get</c>, returning <c>ValueNone</c> when <c>key</c> is absent.</summary>
    /// <remarks>
    /// Time: <c>O(1)</c> amortized hash lookup plus the row memo read when clean. Pending or failed rows raise as <c>Get</c>
    /// does.
    /// </remarks>
    member this.TryGet(key: 'K) : 'V voption =
        graph.Track (beacon :> ISource)

        try
            this.EnsureCurrent ()
        with ex ->
            // See `Keys`.
            this.TrackRow key
            linkAwaited ex
            reraise ()

        let entry = entries.Find key

        if Platform.isNull entry then
            this.TrackAbsent ()
            ValueNone
        else
            ValueSome (this.ReadRow entry)

    member private this.ReadRowTryEntry(entry: RowEntry<'K, 'V>) : Reading<'V> =
        if
            Platform.isNull (box entry.Row)
            && Platform.isNull this.OnceValue
        then
            Failed (ProjectionFailures.underConstruction entry.Key)
        elif Platform.isNull (box entry.Row) then
            graph.Track (keys :> ISource)

            if not observed && keys.ObserverCount > 0 then
                this.MarkObserved ()

            try
                Ready (this.OnceValue.Invoke entry)
            with
            | NotReadyException _ as ex ->
                linkAwaited ex
                Pending
            | ex -> Failed ex
        else
            try
                match entry.Row.TryValue with
                | Ready v -> Ready v
                | Pending ->
                    let pending = entry.Row.PendingSource

                    let awaited =
                        if Platform.isNull (box pending) then
                            entry.Row :> INode
                        else
                            pending

                    match Awaited.source awaited with
                    | ValueSome source -> graph.Track source
                    | ValueNone -> ()

                    Pending
                | Failed ex -> Failed ex
            finally
                if not observed && rowObserved entry then
                    this.MarkObserved ()

    /// <summary>
    /// Non-throwing tracked read of <c>key</c>, returning <c>Ready (ValueSome v)</c> when present and settled,
    /// <c>Ready ValueNone</c> when absent, <c>Pending</c> while the pass or row is suspended, or <c>Failed ex</c>
    /// when the pass or row failed.
    /// </summary>
    /// <remarks>Time: <c>O(1)</c> amortized hash lookup plus the row memo read when clean.</remarks>
    member this.TryRead(key: 'K) : Reading<'V voption> =
        if disposed && this.GetRaisesDisposed then
            raise (ObjectDisposedException "The projection was disposed.")

        graph.Track (beacon :> ISource)

        let mutable passErr: exn = Platform.nil ()

        try
            this.EnsureCurrent ()
        with ex ->
            this.TrackRow key
            linkAwaited ex
            passErr <- ex

        if not (Platform.isNull passErr) then
            match passErr with
            | NotReadyException _ -> Pending
            | ex -> Failed ex
        else
            let entry = entries.Find key

            if Platform.isNull entry then
                this.TrackAbsent ()
                Ready ValueNone
            else
                match this.ReadRowTryEntry entry with
                | Ready v -> Ready (ValueSome v)
                | Pending -> Pending
                | Failed ex -> Failed ex

    member internal this.TryReadPresent(key: 'K) : Reading<'V> =
        if disposed && this.GetRaisesDisposed then
            raise (ObjectDisposedException "The projection was disposed.")

        graph.Track (beacon :> ISource)

        let mutable passErr: exn = Platform.nil ()

        try
            this.EnsureCurrent ()
        with ex ->
            this.TrackRow key
            linkAwaited ex
            passErr <- ex

        if not (Platform.isNull passErr) then
            match passErr with
            | NotReadyException _ -> Pending
            | ex -> Failed ex
        else
            let entry = this.FindEntry key

            if Platform.isNull entry then
                this.TrackAbsent ()
                Failed (KeyNotFoundException ("The projection has no key " + string key + ".") :> exn)
            else
                this.ReadRowTryEntry entry

#if !FABLE_COMPILER
    /// <summary>
    /// <c>TryGet</c> in the <c>TryGetValue</c> shape: true with the value when <c>TryGet</c> returns one.
    /// </summary>
    member this.TryGetValue(key: 'K, [<System.Runtime.InteropServices.Out>] value: byref<'V>) : bool =
        match this.TryGet key with
        | ValueSome found ->
            value <- found
            true
        | ValueNone ->
            value <- Unchecked.defaultof<'V>
            false
#endif

    /// <summary>
    /// Brings the projection and its pending rows current, then reads <c>summary</c> tracked. <c>publish</c> writes
    /// <c>summary</c>, leaving the reader unmarked.
    /// </summary>
    member private this.PullSummary(summary: Signal<'T>, publish: IComputation -> unit) : 'T =
        graph.Track (beacon :> ISource)

        try
            this.EnsureCurrent ()
        with ex ->
            // See `Keys`.
            graph.Track (summary :> ISource)
            linkAwaited ex
            reraise ()

        let reader = graph.CurrentComputation
        this.RefreshRows ()
        publish reader
        let result = summary.Value

        if not observed && summary.ObserverCount > 0 then
            this.MarkObserved ()

        result

    /// <summary>Whether any computed row is pending. An unread row is not counted.</summary>
    /// <remarks>
    /// Tracked, and wakes its reader only when the answer changes. O(1) while no row is pending, and a pass over the
    /// pending rows otherwise. A row the reader's own run makes pending shows only in the run's later reads. A read
    /// raises what the pass raised, as <c>Keys</c> does.
    /// </remarks>
    member this.AnyPending: bool = this.PullSummary (anyPending, this.PublishAny)

    /// <summary>
    /// The computed rows that are pending, in key order, followed by any pending keys a derived view holds outside
    /// <c>Keys</c>.
    /// </summary>
    /// <remarks>
    /// Tracked, and wakes its reader when the set of pending rows changes, and while two or more rows are pending, when
    /// the key order changes. O(N) per read while any row is pending, against a pass over the pending rows for
    /// <c>AnyPending</c>. A read raises what the pass raised, as <c>Keys</c> does.
    /// </remarks>
    member this.PendingKeys: 'K[] =
        this.PullSummary (inFlightVersion, this.PublishVersion)
        |> ignore

        let own =
            match inFlight.Count with
            | 0 -> Array.empty
            | 1 -> keys.Peek |> Array.filter inFlight.Contains
            | _ -> keys.Value |> Array.filter inFlight.Contains

        if Platform.isNull (box this.PendingExtra) then
            own
        else
            let extra = this.PendingExtra ()

            if extra.Length = 0 then own
            elif own.Length = 0 then extra
            else Array.append own extra

    /// <summary>
    /// Pending keys absent from <c>Keys</c>, appended to <c>PendingKeys</c> once the pass is current, or null. Read in the
    /// caller's tracking context.
    /// </summary>
    member val internal PendingExtra: unit -> 'K[] = Unchecked.defaultof<unit -> 'K[]> with get, set

    /// <summary>
    /// Whether a derived view's own cell, read through <c>ReadAfterPass</c>, has a reader, or null. Keeps the projection
    /// observed across passes.
    /// </summary>
    member val internal ExtraObserved: unit -> bool = Unchecked.defaultof<unit -> bool> with get, set

    /// <summary>Whether <c>Get</c> on the disposed projection raises <c>ObjectDisposedException</c>.</summary>
    member val internal GetRaisesDisposed = false with get, set

    /// <summary>The rows with a settled value, in key order, read untracked after refreshing stale rows.</summary>
    /// <remarks>
    /// Time: <c>O(N)</c> across <c>N</c> live keys (plus any stale row evaluations); space: <c>O(N)</c> dictionary copy.
    /// Pending or failed rows hold their last settled value (absent before first settle); a suspended pass raises
    /// <c>NotReadyException</c> and wakes the caller on settle.
    /// </remarks>
    member this.Snapshot: IReadOnlyDictionary<'K, 'V> =
        let reader = graph.CurrentComputation

        try
            graph.RunUntracked (fun () -> this.PullFor reader)
        with ex ->
            // See `Keys`. Only the suspension edges are tracked.
            graph.Track (beacon :> ISource)
            linkAwaited ex
            reraise ()

        graph.RunUntracked (fun () ->
            let copy = RowSnapshot<'K, 'V>(entries.Count)
            Tracer.Walk (graph, id)

            let shown = keys.Peek

            for i in 0 .. shown.Length - 1 do
                let key = Platform.itemAt i shown
                let entry = entries.Find key

                if not (Platform.isNull entry) then
                    if Platform.isNull (box entry.Row) then
                        if Platform.isNull (box entry.Reader) then
                            copy.Add (key, this.OnceValue.Invoke entry)
                    else
                        (entry.Row :> ISource).UpdateIfNecessary()

                        if entry.Settled then
                            copy.Add (key, entry.Row.Peek)

            Tracer.Walked (graph, id)
            copy :> IReadOnlyDictionary<'K, 'V>)

#if !FABLE_COMPILER
    /// <summary>
    /// A new <c>ObservableCollection</c> holding settled row values in key order, kept current by an effect owned by the
    /// calling scope. Raises <c>InvalidOperationException</c> inside a pure body.
    /// </summary>
    /// <remarks>
    /// Time: <c>O(changed rows)</c> for value-only edits and <c>O(N log N)</c> for membership, order, or reset diffs; space:
    /// <c>O(N)</c>. Pending and failed rows retain their last settled value (absent before first settle), a suspended pass
    /// keeps the last contents, and updates stop when either the calling scope or the projection is disposed.
    /// </remarks>
    member this.AsObservableCollection() : ObservableCollection<'V> =
        this.RequireRowMemos "AsObservableCollection"

        if disposed then
            raise (ObjectDisposedException (this.GetType().Name))

        let view = ObservableCollection<'V>()
        let equal = graph.EncodedComparer<'V>()
        // The keys and values the view shows, and one more than each shown key's index.
        let shown = ref Array.empty<'K>
        let shownValues = ref Array.empty<'V>
        let shownIndex = ref (Platform.KeyMap<'K, int>())
        let nextIndex = ref (Platform.KeyMap<'K, int>())
        let populated = ref false

        let reader = this.NewValueReader ()

        let applyValues (delta: ProjectionDelta<'K>) =
            let mutable reconcile =
                not populated.Value
                || delta.IsReset
                || delta.OrderChanged

            if not reconcile then
                try
                    for i in 0 .. delta.ChangeCount - 1 do
                        let change = delta.ChangeAt i
                        let position = shownIndex.Value.Find change.Key
                        let accepted = values.TryAccepted change.Key

                        match accepted with
                        | ValueSome value when position > 0 ->
                            if
                                change.Value = KeyChange.Replaced
                                || not (ComparerSentinel.equals equal shownValues.Value[position - 1] value)
                            then
                                view[position - 1] <- value
                                shownValues.Value[position - 1] <- value
                        | ValueNone when position = 0 -> ()
                        | _ -> reconcile <- true
                with _ ->
                    populated.Value <- false
                    reraise ()

            reconcile

        Effect.Create (
            graph,
            fun () ->
                if not disposed then
                    let delta = reader.Read ()

                    if applyValues delta then
                        let current = delta.Keys
                        let visible = ResizeArray<'K>(current.Length)
                        let nextValues = ResizeArray<'V>(current.Length)

                        for i in 0 .. current.Length - 1 do
                            let key = Platform.itemAt i current

                            match values.TryAccepted key with
                            | ValueSome value ->
                                visible.Add key
                                nextValues.Add value
                            | ValueNone -> ()

                        let visible = visible.ToArray ()
                        let values = nextValues.ToArray ()
                        let positions = nextIndex.Value
                        positions.Clear ()

                        for i in 0 .. visible.Length - 1 do
                            positions.Set (visible[i], i + 1)

                        try
                            if not populated.Value then
                                populated.Value <- true
                                view.Clear ()

                                for i in 0 .. values.Length - 1 do
                                    view.Add (Platform.itemAt i values)
                            else
                                for edit in Positional.diff shown.Value visible do
                                    match edit with
                                    | PositionalChange.RemoveAt index -> view.RemoveAt index
                                    | PositionalChange.InsertAt (index, key) -> view.Insert (index, values[positions.Find key - 1])
                                    | PositionalChange.Move (oldIndex, newIndex) -> view.Move (oldIndex, newIndex)

                                if delta.IsReset then
                                    for i in 0 .. visible.Length - 1 do
                                        let previous = shownIndex.Value.Find visible[i]

                                        if
                                            previous > 0
                                            && not (ComparerSentinel.equals equal shownValues.Value[previous - 1] values[i])
                                        then
                                            view[i] <- values[i]
                                else
                                    for i in 0 .. delta.ChangeCount - 1 do
                                        let change = delta.ChangeAt i

                                        if
                                            change.Value = KeyChange.Replaced
                                            || change.Value = KeyChange.Changed
                                        then
                                            let pos = positions.Find change.Key

                                            if pos > 0 then
                                                let previous = shownIndex.Value.Find change.Key

                                                if
                                                    previous > 0
                                                    && (change.Value = KeyChange.Replaced
                                                        || not (ComparerSentinel.equals equal shownValues.Value[previous - 1] values[pos - 1]))
                                                then
                                                    view[pos - 1] <- values[pos - 1]
                        with _ ->
                            // A view left partway through the edits is rebuilt on the next run.
                            populated.Value <- false
                            reraise ()

                        shown.Value <- visible
                        shownValues.Value <- values
                        nextIndex.Value <- shownIndex.Value
                        shownIndex.Value <- positions
        )
        |> ignore

        view

#endif
    /// <summary>
    /// How many passes the projection has run.
    /// </summary>
    member _.Runs = runs

    /// <summary>
    /// The exception from the last pass, or null. Describes the pass alone:
    /// the source, <c>keyOf</c> and duplicate keys. A failed row raises its own
    /// exception from <c>Get</c>.
    /// </summary>
    /// <remarks>
    /// A pass the scheduler runs has no reader to raise to, so its failure is
    /// visible here, as with <c>Effect.Error</c>.
    /// </remarks>
    member _.Error = Failure.ErrorOf failure

    /// <summary>The node the last pass's failure originated in, or null when the pass did not fail.</summary>
    /// <remarks>
    /// The projection itself when its source, <c>keyOf</c> or a duplicate key raised the exception; the upstream node when
    /// the source rethrew the exception of a failed read. A failed row reports its origin through the reader of the row:
    /// the projection when its reader or factory raised the exception.
    /// </remarks>
    member _.ErrorOrigin: INode = Failure.OriginOf failure

    /// <summary>
    /// <c>Pending</c> if the last pass suspended, <c>Error</c> if it failed, <c>None</c>
    /// otherwise. Describes the pass alone; <c>AnyPending</c> reports rows.
    /// </summary>
    member _.Status = status

    /// <summary>
    /// Disposes every row with the nodes its factory created and detaches the projection's edges. A disposed projection reads
    /// as empty, waking <c>Keys</c> readers to the empty key set.
    /// </summary>
    /// <remarks>Time: <c>O(N)</c> in live rows and owned key scopes.</remarks>
    member this.Dispose() =
        if not disposed then
            disposed <- true

            if attached then
                this.Pass.Abandoned ()

            Tracer.NodeDispose (graph, id)

            if not (Platform.isNull link) then
                link.Detach ()
                link <- null

            sources.Clear (this :> IComputation)

            entries.Iterate (fun _ entry -> entry.Live <- false)

            lastEntry <- null
            entries.Clear ()
            inFlight.Clear ()

            if not (Platform.isNull (box hidden)) then
                hidden.Clear ()
                lastHidden.Clear ()

            if not (Platform.isNull log) then
                log.Reset ()

            if not (Platform.isNull (box values)) then
                values.Dispose ()
                values <- Unchecked.defaultof<_>

            scope.Dispose ()

            if not (Platform.isNull (box passScope)) then
                graph.Retire passScope

            if keys.Peek.Length > 0 then
                graph.RunBatch (fun () ->
                    keysVersion <- keysVersion + 1
                    keys.Value <- Array.empty)

    /// <summary>An unowned reader of the projection's membership and order, stopped explicitly by its internal owner.</summary>
    member internal this.NewInternalKeyReader() : ProjectionReader<'K> =
        let reader = new ProjectionReader<'K> (this)

        if not disposed then
            if Platform.isNull log then
                log <- KeyLog<'K>()

            log.Add reader

        reader

    /// <summary>
    /// A new reader of the projection's membership and order, owned by the calling scope. Its first <c>Read</c> reports a
    /// reset; each later one reports the keys added, removed or replaced since the previous read.
    /// </summary>
    /// <remarks>
    /// Each addition or removal costs one map update per live reader. A disposed projection gives a reader whose first read
    /// reports a reset with empty <c>Keys</c>.
    /// </remarks>
    member this.NewKeyReader() : ProjectionReader<'K> =
        let reader = this.NewInternalKeyReader ()
        reader.Link <- graph.CurrentOwner.AttachLinked reader
        reader

    /// <summary>A reader of membership, order and settled row-value changes, owned by the calling scope.</summary>
    /// <remarks>
    /// Observes visible rows while it lives. Pending and failed rows retain their last accepted value; their status changes
    /// alone do not report <c>Changed</c>. The first read and overflow report a reset, as <c>NewKeyReader</c> does.
    /// </remarks>
    member this.NewValueReader() : ProjectionReader<'K> =
        this.RequireRowMemos "NewValueReader"

        if not disposed && Platform.isNull (box values) then
            values <-
                ProjectionValues (
                    graph,
                    entries.Find,
                    (fun () -> this.Keys),
                    (fun key ->
                        if not (Platform.isNull log) then
                            log.RecordValue key)
                )

        let host =
            { new IKeyLogHost<'K> with
                member _.ReadKeys() =
                    let current = this.Keys

                    if not (Platform.isNull (box values)) then
                        values.Read current

                    current

                member _.LiveCount = entries.Count

                member _.Detach reader =
                    this.DetachReader reader
            }

        let reader = new ProjectionReader<'K> (host, values = true)

        if not disposed then
            if Platform.isNull log then
                log <- KeyLog<'K>()

            log.Add reader

        reader.Link <- graph.CurrentOwner.AttachLinked reader
        reader

    member private _.DetachReader(reader: ProjectionReader<'K>) =
        if not (Platform.isNull log) then
            log.Remove reader

            if
                reader.ReadsValues
                && log.ValueCount = 0
                && not (Platform.isNull (box values))
            then
                values.Dispose ()
                values <- Unchecked.defaultof<_>

            if log.Count = 0 then
                log <- null

    interface IKeyLogHost<'K> with
        member this.ReadKeys() = this.Keys
        member _.LiveCount = entries.Count

        member this.Detach reader =
            this.DetachReader reader

    interface IDisposable with
        member this.Dispose() =
            this.Dispose ()

    interface IOwned with
        member this.Release() =
            link <- null
            this.Dispose ()

// The constructor lives in an intrinsic augmentation: it attaches the projection it built, which needs a self-identifier,
// and on the type's own declaration that would put an initialisation check on every member of the type and of each
// subclass. Fable cannot translate a secondary constructor with a self-identifier; under Fable the primary constructor
// attaches. The attribute comes first because F# reads an accessibility keyword directly after `with` as the start of a
// property accessor.
#if !FABLE_COMPILER
type Projection<'K, 'V when 'K: equality> with
    [<System.Diagnostics.DebuggerStepThrough>]
    internal new(graph: Graph) as this =
        new Projection<'K, 'V> (graph, 0)
        then this.Attach ()
#endif

/// <summary>
/// The rows of a projection over items of type <c>'T</c>: one item source per key,
/// written when the key's item changes.
/// </summary>
/// <remarks>
/// Exactly one of <c>map</c> and <c>factory</c> is non-null. With <c>map</c>, the reader is
/// <c>map</c> over the item and the row owns no scope. With <c>factory</c>, the factory
/// runs once per key inside the key's scope and returns the reader.
/// </remarks>
[<AbstractClass>]
type internal RowsOf<'T, 'K, 'V when 'K: equality>(graph: Graph, map: 'T -> 'V, factory: (unit -> 'T) -> (unit -> 'V)) =
    inherit Projection<'K, 'V>(graph)

    let valueForm = not (Platform.isNull (box map))

    let rowMode =
        if valueForm then
            ScopeMode.ValueRow
        else
            ScopeMode.FactoryRow

    let adds = Platform.PairList<'K, 'T>()
    let writes = ResizeArray<struct (Signal<'T> * 'T)>()
    let encodedItemEqual = graph.EncodedComparer<'T>()
    let encodedValueEqual = graph.EncodedComparer<'V>()

#if !RANVIER_TRACE
#if FABLE_COMPILER
    let skipRefSame = Platform.isNull (box encodedItemEqual)
#else
    let skipRefSame =
        not typeof<'T>.IsValueType
        && obj.ReferenceEquals (encodedItemEqual, null)
#endif
#endif

    /// <summary>The memo-free factory, or null.</summary>
    let mutable once: (unit -> 'T) -> 'V = Unchecked.defaultof<_>

    /// <summary>Runs <c>once</c> for a memo-free row; null until <c>UseOnce</c>.</summary>
    let mutable construct: OnceRow<'T, 'K, 'V> -> unit = Unchecked.defaultof<_>

    member inline internal _.CanSkipIdenticalWrites =
#if !RANVIER_TRACE
        skipRefSame && Platform.isNull graph.Journal
#else
        false
#endif

    /// <summary>
    /// Stages one item of the pass: a write to a survivor's item source, or a
    /// row to create.
    /// </summary>
    member internal this.Visit(key: 'K, item: 'T) =
        if not (this.Seen.Add key) then
            // Two items, one key: one of them would silently disappear. The
            // throw fails the pass, and reaches the boundary around the read.
            raise (ProjectionFailures.duplicateKey key)

        this.PassKeys.Add key
        this.Stage (key, item)

    /// <summary>Stages a write to the item source of the row of <c>key</c>, or a row to create when it has none.</summary>
    member internal this.Stage(key: 'K, item: 'T) =
        let entry = this.Entries.Find key

        if Platform.isNull entry then
            adds.Add (key, item)
        else
            let itemSignal = (entry :?> ItemRow<'T, 'K, 'V>).Item
#if !RANVIER_TRACE
            if
                not (
                    this.CanSkipIdenticalWrites
                    && obj.ReferenceEquals (box itemSignal.Peek, box item)
                )
            then
                writes.Add (struct (itemSignal, item))
#else
            writes.Add (struct (itemSignal, item))
#endif

    /// <summary>
    /// The memo body of a mapped row from the row and its item, or null. Set by a projection whose live rows keep one
    /// item for their lifetime and whose row value is a read of the item that always succeeds. The body returns that
    /// value and sets the row's <c>Settled</c>; the row observes only the sources the body reads.
    /// </summary>
    member val internal DirectBody: Func<RowEntry<'K, 'V>, 'T, 'V voption -> 'V> = null with get, set

#if !RANVIER_TRACE
    /// <summary>
    /// True for a projection whose item is the <c>Signal</c> of the row's value, kept for the row's lifetime: the row
    /// is then a memo whose body is a read of the signal, created settled, with no body function.
    /// </summary>
    member val internal DirectSignalRow = false with get, set
#endif

    member internal this.HasRow(key: 'K) =
        not (Platform.isNull (this.Entries.Find key))

    /// <summary>
    /// Sizes the pass's tables for <c>count</c> items, and the staged additions for the items beyond the current rows.
    /// </summary>
    member internal this.Reserve(count: int) =
        this.ReservePass count
        adds.Reserve (count - this.Entries.Count)

    abstract Applied: unit -> unit
    default _.Applied() = ()

    abstract Abandoned: unit -> unit
    default _.Abandoned() = ()

    member private this.NewRow(key: 'K, item: 'T) =
        let entry =
            ItemRow<'T, 'K, 'V>.Create(key, Signal<'T>.OfEncoded(graph, item, encodedItemEqual))

        Tracer.Part (graph, (entry.Item :> INode).Id, (this :> INode).Id, box key)
        this.AddEntry (key, entry)
        entry

    member private this.Compute(entry: RowEntry<'K, 'V>) : 'V voption -> 'V =
        fun _ -> this.RunRow entry

    member private this.RunMappedItem(entry: ItemRow<'T, 'K, 'V>) : 'V =
        try
            let value = map entry.Item.Value

            if not entry.Row.Violated then
                entry.Settled <- true

            this.Report (entry, false)
            value
        with ex ->
            this.FailRow (entry, ex)
            reraise ()

    member private this.CreateMapped() =
        let direct = this.DirectBody

        for i in 0 .. adds.Count - 1 do
            let key = adds.First i
            let item = adds.Second i
            let entry = this.NewRow (key, item)

#if !RANVIER_TRACE
            if this.DirectSignalRow then
                entry.Row <- Memo<'V>.CreateSignalRowEncoded(graph, Platform.fastCast<Signal<'V>>(box item), encodedValueEqual)
            else
                let body =
                    if Platform.isNull direct then
                        fun _ -> this.RunMappedItem entry
                    else
                        direct.Invoke (entry, item)

                entry.Row <- Memo<'V>.CreateEncoded(graph, body, rowMode, encodedValueEqual)
#else
            let body =
                if Platform.isNull direct then
                    fun _ -> this.RunMappedItem entry
                else
                    direct.Invoke (entry, item)

            entry.Row <- Memo<'V>.CreateEncoded(graph, body, rowMode, encodedValueEqual)
#endif
            Tracer.Part (graph, (entry.Row :> INode).Id, (this :> INode).Id, box key)

    member private this.FactoryFailure(key: 'K, error: exn, advice: string, before: int) : unit -> 'V =
        ProjectionFailures.factoryFailure (this.CreateFirst && this.Runs = before) key error advice

    member private this.CreateFactored(key: 'K, item: 'T) =
        let entry = this.NewRow (key, item)
        let source = entry.Item
        let keyScope = new Owner (graph.Root)
        keyScope.AttachToParent this.Scope
        entry.Scope <- keyScope
        Tracer.PartScope (graph, keyScope, (this :> INode).Id, box key)
#if RANVIER_COUNTERS
        Counters.FactoryRowCreated ()
#endif
        let before = this.Runs

        graph.RunOwned (
            keyScope,
            fun () ->
                entry.Reader <-
                    try
                        factory (fun () -> source.Value)
                    with ex ->
                        this.FactoryFailure (key, ex, " Read the source inside the reader the factory returns.", before)

                entry.Row <- Memo<'V>.CreateEncoded(graph, this.Compute entry, rowMode, encodedValueEqual)
                Tracer.Part (graph, (entry.Row :> INode).Id, (this :> INode).Id, box key)
        )

    /// <summary>Makes every row a memo-free row: the factory's result, stored once per key.</summary>
    member internal this.UseOnce(factory: (unit -> 'T) -> 'V) =
        once <- factory
        construct <- fun entry -> this.ConstructOnce entry

        this.OnceValue <-
            Func<RowEntry<'K, 'V>, 'V>(fun entry ->
                let row = entry :?> OnceRow<'T, 'K, 'V>

                if Platform.isNull (box row.Reader) then
                    row.Value
                elif LanguagePrimitives.PhysicalEquality row.Reader OnceRow<'T, 'K, 'V>.Constructing then
                    raise (ProjectionFailures.underConstruction row.Key)
                else
                    row.Reader ())

    member private this.CreateOnce(key: 'K, item: 'T) =
        let entry =
            OnceRow<'T, 'K, 'V>.Create(key, Signal<'T>.OfEncoded(graph, item, encodedItemEqual))

        Tracer.Part (graph, (entry.Item :> INode).Id, (this :> INode).Id, box key)
        this.AddEntry (key, entry)
        let keyScope = new Owner (graph.Root)
        keyScope.AttachToParent this.Scope
        entry.Scope <- keyScope
        Tracer.PartScope (graph, keyScope, (this :> INode).Id, box key)
#if RANVIER_COUNTERS
        Counters.OnceRowCreated ()
#endif
        graph.RunOwnedWith (keyScope, construct, entry)

    /// <summary>Stores the result of <c>once</c> on <c>entry</c>, or a reader that raises its failure.</summary>
    member private this.ConstructOnce(entry: OnceRow<'T, 'K, 'V>) =
        let before = this.Runs
        let source = entry.Item
        entry.Reader <- OnceRow<'T, 'K, 'V>.Constructing

        try
            entry.Value <- once (fun () -> source.Value)
            entry.Reader <- Unchecked.defaultof<_>
        with ex ->
            entry.Reader <- this.FactoryFailure (entry.Key, ex, "", before)

    abstract Enumerate: unit -> unit

    interface IProjectionPass with
        member this.Enumerate() =
            this.Enumerate ()

        member this.CreateAdded() =
            this.CreateAdded ()

        member _.AddedCount = adds.Count

        member _.CommitWrites() =
            for i in 0 .. writes.Count - 1 do
                let struct (source, item) = Platform.entryAt i writes
                source.Value <- item

        member _.ClearStaged() =
            adds.Clear ()
            writes.Clear ()

        member this.Applied() =
            this.Applied ()

        member this.Abandoned() =
            this.Abandoned ()

    /// <summary>Creates the added rows in source order, and stops when a factory runs a nested pass.</summary>
    member private this.CreateAdded() =
        if adds.Count > 0 then
            if valueForm then
                graph.RunOwned (this.Scope, this.CreateMapped)
            elif this.CreateFirst then
                this.CreateAddedFirst ()
            else
                let mine = this.Runs
                let memoFree = not (Platform.isNull (box once))
                let mutable i = 0

                while i < adds.Count && this.Runs = mine do
                    let key = adds.First i
                    let item = adds.Second i
                    i <- i + 1

                    if memoFree then
                        this.CreateOnce (key, item)
                    else
                        this.CreateFactored (key, item)

    /// <summary>
    /// Creates the added rows in source order, and stops when a factory disposes the projection or runs a nested pass.
    /// A factory failure disposes the rows created by this pass, in reverse creation order, and raises.
    /// </summary>
    member private this.CreateAddedFirst() =
        let mine = this.Runs
        let memoFree = not (Platform.isNull (box once))
        let mutable started = 0

        try
            while started < adds.Count
                  && not this.IsDisposedInternal
                  && this.Runs = mine do
                let key = adds.First started
                let item = adds.Second started
                started <- started + 1

                if memoFree then
                    this.CreateOnce (key, item)
                else
                    this.CreateFactored (key, item)
        with _ ->
            let mutable index = started - 1

            while index >= 0 && this.Runs = mine do
                let key = adds.First index
                index <- index - 1
                this.Discard key

            reraise ()

/// <summary>
/// The rows of a derived projection whose live keys are invariant over each row's lifetime, avoiding per-row item signals.
/// </summary>
[<AbstractClass>]
type internal RowsByKey<'K, 'V when 'K: equality>
    (graph: Graph, map: 'K -> 'V, factory: 'K -> (unit -> 'V), ?tagged: bool, ?mapEntry: KeyRow<'K, 'V> -> 'V) =
    inherit Projection<'K, 'V>(graph)

    let tagged = defaultArg tagged false
    let mapEntry = defaultArg mapEntry Unchecked.defaultof<_>
    let hasMapEntry = not (Platform.isNull (box mapEntry))
    let valueForm = hasMapEntry || not (Platform.isNull (box map))

    let rowMode =
        if valueForm then
            ScopeMode.ValueRow
        else
            ScopeMode.FactoryRow

    let adds = ResizeArray<struct ('K * obj)>()
    let encodedValueEqual = graph.EncodedComparer<'V>()

    /// <summary>Stages <c>key</c> with an upstream identity tag, creating a row only when absent from <c>Entries</c>.</summary>
    member internal this.VisitTagged(key: 'K, tag: obj) =
        if not (this.Seen.Add key) then
            raise (ProjectionFailures.duplicateKey key)

        this.PassKeys.Add key
        let entry = this.Entries.Find key

        if Platform.isNull entry then
            adds.Add (struct (key, tag))
        else
            (entry :?> KeyRow<'K, 'V>).Tag <- tag

    /// <summary>Stages <c>key</c> without an identity tag.</summary>
    member internal this.Visit(key: 'K) =
        if not (this.Seen.Add key) then
            raise (ProjectionFailures.duplicateKey key)

        this.PassKeys.Add key

        if Platform.isNull (this.Entries.Find key) then
            adds.Add (struct (key, null))

    /// <summary>Stages creation of <c>key</c>'s row when absent from <c>Entries</c>, without adding to <c>PassKeys</c>.</summary>
    member internal this.StageAdd(key: 'K) =
        if Platform.isNull (this.Entries.Find key) then
            adds.Add (struct (key, null))

    /// <summary>Sizes the pass's tables for <c>count</c> keys, and the staged additions for keys beyond the current rows.</summary>
    member internal this.Reserve(count: int) =
        this.ReservePass count
        Platform.reserve adds (count - this.Entries.Count)

    member private this.Compute(entry: RowEntry<'K, 'V>) : 'V voption -> 'V =
        fun _ -> this.RunRow entry

    member private this.RunMappedKey(entry: RowEntry<'K, 'V>) : 'V =
        try
            let value = map entry.Key

            if not entry.Row.Violated then
                entry.Settled <- true

            this.Report (entry, false)
            value
        with ex ->
            this.FailRow (entry, ex)
            reraise ()

    member private this.RunMappedKeyRow(entry: KeyRow<'K, 'V>) : 'V =
        try
            let value = mapEntry entry

            if not entry.Row.Violated then
                entry.Settled <- true

            this.Report (entry, false)
            value
        with ex ->
            this.FailRow (entry, ex)
            reraise ()

    member private this.CreateMapped() =
        for i in 0 .. adds.Count - 1 do
            let struct (key, tag) = Platform.entryAt i adds

            if hasMapEntry then
                let kr = KeyRow<'K, 'V>.Create(key, tag)
                let entry = kr :> RowEntry<'K, 'V>
                this.AddEntry (key, entry)
                entry.Row <- Memo<'V>.CreateEncoded(graph, (fun _ -> this.RunMappedKeyRow kr), rowMode, encodedValueEqual)
                Tracer.Part (graph, (entry.Row :> INode).Id, (this :> INode).Id, box key)
            else
                let entry =
                    if tagged then
                        KeyRow<'K, 'V>.Create(key, tag) :> RowEntry<'K, 'V>
                    else
                        RowEntry<'K, 'V> key

                this.AddEntry (key, entry)
                entry.Row <- Memo<'V>.CreateEncoded(graph, (fun _ -> this.RunMappedKey entry), rowMode, encodedValueEqual)
                Tracer.Part (graph, (entry.Row :> INode).Id, (this :> INode).Id, box key)

    member private this.CreateFactored(key: 'K, tag: obj) =
        let entry =
            if tagged then
                KeyRow<'K, 'V>.Create(key, tag) :> RowEntry<'K, 'V>
            else
                RowEntry<'K, 'V> key

        this.AddEntry (key, entry)
        let keyScope = new Owner (graph.Root)
        keyScope.AttachToParent this.Scope
        entry.Scope <- keyScope
        Tracer.PartScope (graph, keyScope, (this :> INode).Id, box key)
#if RANVIER_COUNTERS
        Counters.FactoryRowCreated ()
#endif
        let before = this.Runs

        graph.RunOwned (
            keyScope,
            fun () ->
                entry.Reader <-
                    try
                        factory key
                    with ex ->
                        ProjectionFailures.factoryFailure
                            (this.CreateFirst && this.Runs = before)
                            key
                            ex
                            " Read the source inside the reader the factory returns."

                entry.Row <- Memo<'V>.CreateEncoded(graph, this.Compute entry, rowMode, encodedValueEqual)
                Tracer.Part (graph, (entry.Row :> INode).Id, (this :> INode).Id, box key)
        )

    member private this.CreateAdded() =
        if adds.Count > 0 then
            if valueForm then
                graph.RunOwned (this.Scope, this.CreateMapped)
            elif this.CreateFirst then
                this.CreateAddedFirst ()
            else
                let mine = this.Runs
                let mutable i = 0

                while i < adds.Count && this.Runs = mine do
                    let struct (key, tag) = Platform.entryAt i adds
                    i <- i + 1
                    this.CreateFactored (key, tag)

    member private this.CreateAddedFirst() =
        let mine = this.Runs
        let mutable started = 0

        try
            while started < adds.Count
                  && not this.IsDisposedInternal
                  && this.Runs = mine do
                let struct (key, tag) = Platform.entryAt started adds
                started <- started + 1
                this.CreateFactored (key, tag)
        with _ ->
            let mutable index = started - 1

            while index >= 0 && this.Runs = mine do
                let struct (key, _) = adds[index]
                index <- index - 1
                this.Discard key

            reraise ()

    abstract Enumerate: unit -> unit
    abstract Applied: unit -> unit
    default _.Applied() = ()
    abstract Abandoned: unit -> unit
    default _.Abandoned() = ()

    interface IProjectionPass with
        member this.Enumerate() =
            this.Enumerate ()

        member this.CreateAdded() =
            this.CreateAdded ()

        member _.AddedCount = adds.Count
        member _.CommitWrites() = ()

        member _.ClearStaged() =
            adds.Clear ()

        member this.Applied() =
            this.Applied ()

        member this.Abandoned() =
            this.Abandoned ()

/// <summary>
/// A projection keyed by a function of the item.
/// </summary>
type internal KeyedProjection<'T, 'K, 'V when 'K: equality>
    (graph: Graph, keyOf: 'T -> 'K, map: 'T -> 'V, factory: (unit -> 'T) -> (unit -> 'V), source: unit -> 'T seq) =
    inherit RowsOf<'T, 'K, 'V>(graph, map, factory)

    /// <summary>The items of the last pass, in <c>lastItems[0 .. lastCount - 1]</c>.</summary>
    let mutable lastItems: 'T[] = Array.empty
    let mutable lastCount = 0

    /// <summary>A private copy of the key array of the last installed pass, in <c>lastKeys[0 .. keyCount - 1]</c>.</summary>
    let mutable lastKeys: 'K[] = Array.empty
    let mutable keyCount = 0

    /// <summary>The published key array <c>lastKeys</c> was copied from.</summary>
    let mutable lastPublished: 'K[] = null

    /// <summary>The version of <c>lastPublished</c>.</summary>
    let mutable lastVersion = -1

    /// <summary>A reusable buffer for a source that is not an array, or null while a pass holds it.</summary>
    let mutable spare: 'T[] = Array.empty

    /// <summary>The <c>Runs</c> of the pass whose items <c>lastItems</c> holds, or -1.</summary>
    let mutable passRun = -1

    /// <summary>
    /// Whether <c>lastItems</c> and <c>lastKeys</c> describe the rows. True only between an installing <c>Applied</c> and
    /// the next <c>Enumerate</c>.
    /// </summary>
    let mutable trimValid = false

    /// <summary>False once a <c>keyOf</c> call has read a tracked source, created a node or used the pass's owner. Never reset.</summary>
    let mutable keyPure = true

    /// <summary>The key array staged by the last trimmed pass, until the next <c>Applied</c>; or null.</summary>
    let mutable trimmedKeys: 'K[] = null

    /// <summary>
    /// The first position at which <c>trimmedKeys</c> can differ from <c>lastKeys</c>, or -1 when they can differ at the
    /// positions in <c>changedAt</c> alone.
    /// </summary>
    let mutable trimmedFrom = 0

    /// <summary>The changed window of the last trimmed pass: its first position, and its last previous and current positions.</summary>
    let mutable trimmedStart = 0
    let mutable trimmedEnd0 = -1
    let mutable trimmedEnd1 = -1

    /// <summary>The keys at the changed positions of the last installed pass, while a trimmed pass runs.</summary>
    let previousChanged = Platform.KeySet<'K>()

    /// <summary>The keys this pass added to <c>previousChanged</c>.</summary>
    let previousKeys = ResizeArray<'K>()

    /// <summary>The keys at the changed positions of the trimmed pass in progress.</summary>
    let changed = Platform.KeySet<'K>()

    /// <summary>The keys this pass added to <c>changed</c>.</summary>
    let changedKeys = ResizeArray<'K>()

    /// <summary>The changed previous positions of the trimmed pass in progress.</summary>
    let changedAt = ResizeArray<int>()

    let same = graph.EncodedComparer<'T>()

    /// <summary><c>buffer</c> when it has <c>size</c> slots, else a larger array holding <c>buffer[0 .. count - 1]</c>.</summary>
    let grow (buffer: 'a[]) (count: int) (size: int) : 'a[] =
        if buffer.Length >= size then
            buffer
        else
            let next = Array.zeroCreate (max size (buffer.Length * 2))
            Array.blit buffer 0 next 0 count
            next

    let identityItems =
#if FABLE_COMPILER
        Platform.isNull (box same)
#else
        not typeof<'T>.IsValueType
        && obj.ReferenceEquals (same, null)
#endif

    let safeKey (key: 'K) =
#if FABLE_COMPILER
        Platform.primitiveKey key
#else
        typeof<'K>.IsPrimitive
        || typeof<'K>.IsEnum
        || typeof<'K> = typeof<string>
#endif

    /// <summary>A buffer of at least <c>size</c> items: <c>spare</c> when it fits, else a new array.</summary>
    let take (size: int) =
        let buffer = spare
        spare <- null

        if Platform.isNull buffer || buffer.Length < size then
            Array.zeroCreate (max size (max 8 (if Platform.isNull buffer then 0 else buffer.Length * 2)))
        else
            buffer

    /// <summary>
    /// Makes <c>items[0 .. count - 1]</c> the items of the last pass. An <c>owned</c> buffer, from <c>take</c>, becomes
    /// <c>lastItems</c>; any other array is copied.
    /// </summary>
    let install (items: 'T[]) (count: int) (owned: bool) =
        if owned then
            if lastCount > 0 then
                Array.fill lastItems 0 lastCount Unchecked.defaultof<'T>

            spare <- lastItems
            lastItems <- items
        else
            lastItems <- grow lastItems 0 count
            Array.blit items 0 lastItems 0 count

            if lastCount > count then
                Array.fill lastItems count (lastCount - count) Unchecked.defaultof<'T>

        lastCount <- count

    /// <summary>
    /// The items of the source and their count: the source array itself, or an <c>owned</c> buffer from <c>take</c>
    /// holding the enumerated items.
    /// </summary>
    member private this.Read() : struct ('T[] * int * bool) =
        let items = source ()
        let array = Platform.asArray items

        if Platform.isNull array then
            let mutable buffer = take 8
            let mutable count = 0

            for item in items do
                if count = buffer.Length then
                    buffer <- grow buffer count (count + 1)

                Platform.setItemAt count buffer item
                count <- count + 1

            struct (buffer, count, true)
        else
            struct (array, array.Length, false)

    /// <summary>
    /// <c>keyOf</c>, clearing <c>keyPure</c> when the call reads a tracked source, creates a node or uses the pass's owner.
    /// </summary>
    member private this.KeyOf(item: 'T) =
        let reads = this.TrackedReads
        let scopes = this.ScopeRequests
        let nodes = graph.NodeCount

        try
            keyOf item
        finally
            if
                this.TrackedReads <> reads
                || this.ScopeRequests <> scopes
                || graph.NodeCount <> nodes
            then
                keyPure <- false

    member private this.EnumerateReverse(cur: 'T[], count: int, owned: bool) =
        let mine = this.Runs
        let previous = lastItems
        let previousKeys = lastKeys
        let keys = Array.zeroCreate<'K> count
        // A selector can mutate its input array. Validate the same snapshot as a full pass.
        let items =
            if owned then
                cur
            else
                let buffer = take count
                Array.Copy (cur, buffer, count)
                buffer

        let mutable reverse = true
        let mutable i = 0

        while i < count
              && this.Runs = mine
              && not this.IsDisposedInternal do
            let item = Platform.itemAt i items
            let key = this.KeyOf item

            if this.Runs = mine && not this.IsDisposedInternal then
                if reverse then
                    let j = count - 1 - i
                    let oldKey = Platform.itemAt j previousKeys

                    if
                        obj.ReferenceEquals (box item, box (Platform.itemAt j previous))
                        && safeKey key
                        && safeKey oldKey
                        && Platform.keyEquals key oldKey
                        && this.HasRow key
                    then
                        Platform.setItemAt i keys key
                    else
                        reverse <- false
                        this.Reserve count

                        for k in 0 .. i - 1 do
                            this.Visit (Platform.itemAt k keys, Platform.itemAt k items)

                if not reverse then
                    this.Visit (key, item)

            i <- i + 1

        if this.Runs = mine && not this.IsDisposedInternal then
            install items count true

            if reverse then
                this.StageRemovals ()
                this.StageKeys keys

    /// <summary>
    /// Reconciles the positions whose item differs from the last pass, after trimming the common prefix and suffix, and
    /// stages the removed keys and the key array. Installs <c>cur[0 .. n1 - 1]</c> as the items of the pass by writing the
    /// changed positions and every position after them. Stops after a <c>keyOf</c> call that runs a nested pass. Returns
    /// false when the caller must enumerate the full snapshot.
    /// </summary>
    member private this.Trim(cur: 'T[], n1: int, owned: bool) : bool =
        let mine = this.Runs
        let prev = lastItems
        let prevKeys = lastKeys
        let n0 = lastCount
        let limit = min n0 n1
        let mutable start = 0

        let mutable end0 = n0 - 1
        let mutable end1 = n1 - 1

        if identityItems then
            while start < limit
                  && obj.ReferenceEquals (box (Platform.itemAt start prev), box (Platform.itemAt start cur)) do
                start <- start + 1

            while end0 >= start
                  && end1 >= start
                  && obj.ReferenceEquals (box (Platform.itemAt end0 prev), box (Platform.itemAt end1 cur)) do
                end0 <- end0 - 1
                end1 <- end1 - 1
        else
            while start < limit
                  && ComparerSentinel.equals same (Platform.itemAt start prev) (Platform.itemAt start cur) do
                start <- start + 1

            while end0 >= start
                  && end1 >= start
                  && ComparerSentinel.equals same (Platform.itemAt end0 prev) (Platform.itemAt end1 cur) do
                end0 <- end0 - 1
                end1 <- end1 - 1

        // Equal-length middles compare index by index.
        let aligned = n0 = n1
        changedAt.Clear ()

        let mutable untrimmable = start = 0 && end0 = n0 - 1

        if aligned then
            for i in start..end0 do
                if not (ComparerSentinel.equals same (Platform.itemAt i prev) (Platform.itemAt i cur)) then
                    changedAt.Add i

            untrimmable <- n0 > 0 && changedAt.Count = n0

        let singleSplice =
            (end0 < start && end1 = start)
            || (end1 < start && end0 = start)

        if untrimmable && not singleSplice then
            changedAt.Clear ()

            if
                aligned
                && n0 >= 4
                && identityItems
                && this.CanSkipIdenticalWrites
                && safeKey (Platform.itemAt (n0 - 1) prevKeys)
                && obj.ReferenceEquals (box (Platform.itemAt 0 cur), box (Platform.itemAt (n0 - 1) prev))
            then
                this.EnumerateReverse (cur, n1, owned)
                true
            else
                false
        else
            if not aligned && not singleSplice then
                for i in start..end0 do
                    changedAt.Add i

            if owned then
                install cur n1 true
            elif aligned then
                for k in 0 .. changedAt.Count - 1 do
                    let i = Platform.entryAt k changedAt
                    Platform.setItemAt i prev (Platform.itemAt i cur)
            else
                lastItems <- grow prev start n1
                Array.blit cur start lastItems start (n1 - start)

                if n0 > n1 then
                    Array.fill lastItems n1 (n0 - n1) Unchecked.defaultof<'T>

                lastCount <- n1

            let items = lastItems

            if singleSplice then
                let inserting = n1 > n0

                let key =
                    if inserting then
                        this.KeyOf (Platform.itemAt start items)
                    else
                        Platform.itemAt start prevKeys

                if this.Runs = mine then
                    let next = Array.zeroCreate<'K> n1
                    Array.Copy (prevKeys, 0, next, 0, start)
                    Array.Copy (prevKeys, end0 + 1, next, end1 + 1, n0 - end0 - 1)

                    if inserting then
                        if this.HasRow key then
                            raise (ProjectionFailures.duplicateKey key)

                        this.Stage (key, Platform.itemAt start items)
                        Platform.setItemAt start next key
                    else
                        this.Removed.Add key

                    this.StageRemovals ()
                    this.StageKeys next
                    trimmedKeys <- next
                    trimmedFrom <- start
                    trimmedStart <- start
                    trimmedEnd0 <- end0
                    trimmedEnd1 <- end1
            elif aligned && changedAt.Count = 1 then
                let i0 = Platform.entryAt 0 changedAt
                let item0 = Platform.itemAt i0 items
                let pk0 = Platform.itemAt i0 prevKeys
                let k0 = this.KeyOf item0

                if this.Runs = mine then
                    if not (Platform.keyEquals k0 pk0) && this.HasRow k0 then
                        raise (ProjectionFailures.duplicateKey k0)

                    this.Stage (k0, item0)

                    if Platform.keyEquals k0 pk0 then
                        this.StageRemovals ()
                        this.StageKeys null
                    else
                        let next = Array.sub prevKeys 0 n0
                        Platform.setItemAt i0 next k0
                        this.Removed.Add pk0
                        this.StageRemovals ()
                        this.StageKeys next
                        trimmedKeys <- next

                    trimmedFrom <- -1
                    trimmedStart <- start
                    trimmedEnd0 <- end0
                    trimmedEnd1 <- end1
            elif aligned && changedAt.Count = 2 then
                let i0 = Platform.entryAt 0 changedAt
                let i1 = Platform.entryAt 1 changedAt
                let pk0 = Platform.itemAt i0 prevKeys
                let pk1 = Platform.itemAt i1 prevKeys
                let item0 = Platform.itemAt i0 items
                let k0 = this.KeyOf item0

                if this.Runs = mine then
                    if
                        not (Platform.keyEquals k0 pk0)
                        && not (Platform.keyEquals k0 pk1)
                        && this.HasRow k0
                    then
                        raise (ProjectionFailures.duplicateKey k0)

                    this.Stage (k0, item0)
                    let item1 = Platform.itemAt i1 items
                    let k1 = this.KeyOf item1

                    if this.Runs = mine then
                        if Platform.keyEquals k1 k0 then
                            raise (ProjectionFailures.duplicateKey k1)

                        if
                            not (Platform.keyEquals k1 pk0)
                            && not (Platform.keyEquals k1 pk1)
                            && this.HasRow k1
                        then
                            raise (ProjectionFailures.duplicateKey k1)

                        this.Stage (k1, item1)

                        if
                            Platform.keyEquals k0 pk0
                            && Platform.keyEquals k1 pk1
                        then
                            this.StageRemovals ()
                            this.StageKeys null
                        else
                            let next = Array.sub prevKeys 0 n0
                            Platform.setItemAt i0 next k0
                            Platform.setItemAt i1 next k1

                            if
                                not (Platform.keyEquals pk0 k0)
                                && not (Platform.keyEquals pk0 k1)
                            then
                                this.Removed.Add pk0

                            if
                                not (Platform.keyEquals pk1 k0)
                                && not (Platform.keyEquals pk1 k1)
                            then
                                this.Removed.Add pk1

                            this.StageRemovals ()
                            this.StageKeys next
                            trimmedKeys <- next

                        trimmedFrom <- -1
                        trimmedStart <- start
                        trimmedEnd0 <- end0
                        trimmedEnd1 <- end1
            else
                let mutable nextKeys: 'K[] = null

                // Returns `next` with the key of position `i` written, allocated on the first aligned change.
                let visit (i: int) (next: 'K[]) : 'K[] =
                    let item = Platform.itemAt i items
                    let key = this.KeyOf item

                    if this.Runs <> mine then
                        next
                    else
                        if not (changed.Add key) then
                            raise (ProjectionFailures.duplicateKey key)

                        changedKeys.Add key

                        if
                            not (previousChanged.Contains key)
                            && this.HasRow key
                        then
                            // The key belongs to a kept position.
                            raise (ProjectionFailures.duplicateKey key)

                        this.Stage (key, item)

                        if aligned then
                            if Platform.keyEquals key (Platform.itemAt i prevKeys) then
                                next
                            else
                                let next =
                                    if Platform.isNull next then
                                        Array.sub prevKeys 0 n0
                                    else
                                        next

                                Platform.setItemAt i next key
                                next
                        else
                            Platform.setItemAt i next key
                            next

                try
                    for k in 0 .. changedAt.Count - 1 do
                        let key = Platform.itemAt (Platform.entryAt k changedAt) prevKeys
                        previousKeys.Add key
                        previousChanged.Add key |> ignore

                    if not aligned then
                        if n1 <= n0 then
                            nextKeys <- Array.sub prevKeys 0 n1
                        else
                            nextKeys <- Array.zeroCreate n1
                            Array.blit prevKeys 0 nextKeys 0 start

                        Array.blit prevKeys (end0 + 1) nextKeys (end1 + 1) (n0 - end0 - 1)

                    if aligned then
                        let mutable k = 0

                        while this.Runs = mine && k < changedAt.Count do
                            nextKeys <- visit (Platform.entryAt k changedAt) nextKeys
                            k <- k + 1
                    else
                        let mutable i = start

                        while this.Runs = mine && i <= end1 do
                            nextKeys <- visit i nextKeys
                            i <- i + 1

                    if this.Runs = mine then
                        let removed = this.Removed

                        for k in 0 .. changedAt.Count - 1 do
                            let key = Platform.itemAt (Platform.entryAt k changedAt) prevKeys

                            if not (changed.Contains key) then
                                removed.Add key

                        this.StageRemovals ()
                        this.StageKeys nextKeys
                        trimmedKeys <- nextKeys
                        trimmedFrom <- if aligned then -1 else start
                        trimmedStart <- start
                        trimmedEnd0 <- end0
                        trimmedEnd1 <- end1
                finally
                    for k in 0 .. previousKeys.Count - 1 do
                        previousChanged.Remove (Platform.entryAt k previousKeys)

                    previousKeys.Clear ()

                    for k in 0 .. changedKeys.Count - 1 do
                        changed.Remove (Platform.entryAt k changedKeys)

                    changedKeys.Clear ()

            true

    override this.Enumerate() =
        let trim = trimValid && keyPure
        trimValid <- false
        passRun <- -1
        let struct (items, count, owned) = this.Read ()
        passRun <- this.Runs

        if not (trim && this.Trim (items, count, owned)) then
            install items count owned
            this.Reserve count
            let mine = this.Runs
            let items = lastItems
            let mutable i = 0

            while this.Runs = mine
                  && not this.IsDisposedInternal
                  && i < count do
                let item = Platform.itemAt i items
                i <- i + 1
                let key = this.KeyOf item

                if this.Runs = mine && not this.IsDisposedInternal then
                    this.Visit (key, item)

    override this.Applied() =
        if this.Runs = passRun && keyPure then
            let published = this.PublishedKeys

            if not (obj.ReferenceEquals (published, lastPublished)) then
                let count = published.Length

                if
                    not (Platform.isNull trimmedKeys)
                    && obj.ReferenceEquals (published, trimmedKeys)
                then
                    if Platform.isNull this.Range then
                        this.Range <- KeyRange ()

                    let range = this.Range
                    range.From <- lastVersion
                    range.To <- this.PublishedVersion
                    range.Start <- trimmedStart
                    range.PreviousEnd <- trimmedEnd0
                    range.End <- trimmedEnd1

                    if trimmedFrom < 0 then
                        for k in 0 .. changedAt.Count - 1 do
                            let i = Platform.entryAt k changedAt
                            lastKeys[i] <- Platform.itemAt i published
                    else
                        lastKeys <- grow lastKeys trimmedFrom count
                        Array.blit published trimmedFrom lastKeys trimmedFrom (count - trimmedFrom)
                else
                    lastKeys <- grow lastKeys 0 count
                    Array.blit published 0 lastKeys 0 count

                if keyCount > count then
                    Array.fill lastKeys count (keyCount - count) Unchecked.defaultof<'K>

                keyCount <- count
                lastPublished <- published
                lastVersion <- this.PublishedVersion

            trimValid <- true
        else
            trimValid <- false

        trimmedKeys <- null

    override this.Abandoned() =
        trimValid <- false

        if this.IsDisposedInternal then
            trimmedKeys <- null
            lastItems <- Array.empty
            lastCount <- 0
            lastKeys <- Array.empty
            keyCount <- 0
            lastPublished <- null
            spare <- Array.empty
            passRun <- -1

/// <summary>
/// A projection keyed by position: Solid's <c>indexArray</c>. The row at a slot
/// survives its item changing, and a reorder writes the item source of every
/// slot whose item moved.
/// </summary>
type internal IndexProjection<'T, 'V>(graph: Graph, map: 'T -> 'V, factory: (unit -> 'T) -> (unit -> 'V), source: unit -> 'T seq) =
    inherit RowsOf<'T, int, 'V>(graph, map, factory)

    let same = graph.EncodedComparer<'T>()
    let mutable lastItems: 'T[] = Array.empty
    let mutable lastCount = 0
    let mutable spare: 'T[] = Array.empty
    let mutable diffValid = false
    let mutable passValid = false
    let mutable passWasDiff = false
    let mutable passItems: 'T[] = null
    let mutable passCount = 0
    let mutable passOwned = false
    let mutable passPrevCount = 0
    let mutable lastVersion = -1

    let grow (buffer: 'a[]) (count: int) (size: int) : 'a[] =
        if buffer.Length >= size then
            buffer
        else
            let next = Array.zeroCreate (max size (buffer.Length * 2))
            Array.blit buffer 0 next 0 count
            next

    let take (size: int) =
        let buffer = spare
        spare <- null

        if Platform.isNull buffer || buffer.Length < size then
            Array.zeroCreate (max size (max 8 (if Platform.isNull buffer then 0 else buffer.Length * 2)))
        else
            buffer

    let install (items: 'T[]) (count: int) (owned: bool) =
        if owned then
            if lastCount > 0 then
                Array.fill lastItems 0 lastCount Unchecked.defaultof<'T>

            spare <- lastItems
            lastItems <- items
        else
            lastItems <- grow lastItems 0 count
            Array.blit items 0 lastItems 0 count

            if lastCount > count then
                Array.fill lastItems count (lastCount - count) Unchecked.defaultof<'T>

        lastCount <- count

    member private _.Read() : struct ('T[] * int * bool) =
        let items = source ()
        let array = Platform.asArray items

        if Platform.isNull array then
            let mutable buffer = take 8
            let mutable count = 0

            for item in items do
                if count = buffer.Length then
                    buffer <- grow buffer count (count + 1)

                Platform.setItemAt count buffer item
                count <- count + 1

            struct (buffer, count, true)
        else
            struct (array, array.Length, false)

    override this.Enumerate() =
        let mine = this.Runs
        let canDiff = diffValid
        diffValid <- false
        passValid <- false
        passWasDiff <- false
        let struct (cur, count, owned) = this.Read ()

        if this.Runs = mine then
            passItems <- cur
            passCount <- count
            passOwned <- owned
            passValid <- true

            if canDiff then
                let prevCount = lastCount
                let prev = lastItems
                let overlap = min prevCount count

                if count > prevCount then
                    this.Reserve count

                for i in 0 .. overlap - 1 do
                    let item = Platform.itemAt i cur

                    if not (ComparerSentinel.equals same (Platform.itemAt i prev) item) then
                        this.Stage (i, item)

                for i in overlap .. count - 1 do
                    this.Stage (i, Platform.itemAt i cur)

                if prevCount > count then
                    let removed = this.Removed

                    for i = prevCount - 1 downto count do
                        removed.Add i

                this.StageRemovals ()

                if count = prevCount then
                    this.StageKeys null
                else
                    this.StageKeys (if count = 0 then Array.empty else Array.init count id)

                passPrevCount <- prevCount
                passWasDiff <- true
            elif
                this.Entries.Count = 0
                && this.PublishedKeys.Length = 0
            then
                this.Reserve count

                for i in 0 .. count - 1 do
                    this.Stage (i, Platform.itemAt i cur)

                this.StageRemovals ()

                if count = 0 then
                    this.StageKeys null
                else
                    this.StageKeys (Array.init count id)

                passPrevCount <- 0
                passWasDiff <- true
            else
                this.Reserve count
                let mutable i = 0

                while this.Runs = mine && i < count do
                    this.Visit (i, Platform.itemAt i cur)
                    i <- i + 1

    override this.Applied() =
        if passValid then
            if passWasDiff && passPrevCount <> passCount then
                if Platform.isNull this.Range then
                    this.Range <- KeyRange ()

                let range = this.Range
                range.From <- lastVersion
                range.To <- this.PublishedVersion
                range.Start <- min passPrevCount passCount
                range.PreviousEnd <- passPrevCount - 1
                range.End <- passCount - 1

            install passItems passCount passOwned
            lastVersion <- this.PublishedVersion
            passItems <- null
            passValid <- false
            passWasDiff <- false
            diffValid <- true
        else
            diffValid <- false

    override this.Abandoned() =
        diffValid <- false

        if
            passValid
            && passOwned
            && not (Platform.isNull passItems)
        then
            if passCount > 0 then
                Array.fill passItems 0 passCount Unchecked.defaultof<'T>

            spare <- passItems

        passItems <- null
        passValid <- false
        passWasDiff <- false

        if this.IsDisposedInternal then
            lastItems <- Array.empty
            lastCount <- 0
            spare <- Array.empty

/// <summary>
/// A lookup's source-facing steps, implemented by its subclass.
/// </summary>
type internal ILookupSource<'K, 'V> =
    /// <summary>
    /// The value at <c>key</c> against the current source. Always called untracked.
    /// </summary>
    abstract Compute: key: 'K -> 'V

    /// <summary>
    /// Brings the lookup's state up to date with the source, recomputing the
    /// cells a change affects. Called at the start of every read.
    /// </summary>
    abstract Refresh: unit -> unit

/// <summary>Receives the key of each of its lookup cells that loses its last observer.</summary>
type internal ICellOrphans<'K> =
    abstract Orphaned: key: 'K -> unit

/// <summary>
/// One live key of a <c>Lookup</c>: a value, the exception computing it raised, or
/// a suspension while its source is pending.
/// </summary>
/// <remarks>
/// <para>
/// A failed cell raises its exception on read; a suspended cell raises
/// <c>NotReadyException</c>. A write that clears a failure or a suspension notifies
/// readers even when the value compares equal.
/// </para>
/// <para>
/// Writes notify observers and request no flush: a lookup writes cells only
/// while a flush is pending or running, and that flush runs the readers.
/// </para>
/// <para>
/// <c>owner</c> receives <c>key</c> each time the cell loses its last observer.
/// </para>
/// </remarks>
[<Sealed; NoEquality; NoComparison>]
type internal LookupCell<'K, 'V>(graph: Graph, equal: IEqualityComparer<'V>, owner: ICellOrphans<'K>, key: 'K) =
    let id = graph.NextId ()
    let observers = ObserverSet ()
    do Tracer.Bind (observers, graph, id)
    do Tracer.LookupCellNew (graph, id)
    let mutable value = Unchecked.defaultof<'V>
    let mutable failure: Failure = null
    let mutable pending = false

#if RANVIER_TRACE
    interface ITracedNode with
        member _.TraceGraph = box graph
#endif

    interface INode with
        member _.Id = id

        member _.Status =
            if pending then Status.Pending
            elif not (Platform.isNull failure) then Status.Error
            else Status.None

    interface ISource with
        member _.AddObserver(c, slot) =
            observers.Add (c, slot) ||| EdgeHandle.SignalBit

        member _.TryAddObserver(c, slot) =
            let h = observers.TryAdd (c, slot)

            if h >= 0 then h ||| EdgeHandle.SignalBit else h

        member _.RemoveObserverAt(c, handle) =
            observers.RemoveAt (c, handle)

            if observers.Count = 0 then
                owner.Orphaned key

        member _.UpdateIfNecessary() = ()

        member _.IsStale = false

        member _.IsActive = false

    /// <summary>
    /// Tracked read. Raises <c>NotReadyException</c> if the cell is suspended, and
    /// the stored exception if the cell has failed.
    /// </summary>
    member this.Read() : 'V =
        graph.Track (this :> ISource)

        if pending then
            raise (graph.NotReady (this :> INode))

        if not (Platform.isNull failure) then
            graph.Raise failure

        value

    member this.ReadTry() : Reading<'V> =
        graph.Track (this :> ISource)

        if pending then Pending
        elif not (Platform.isNull failure) then Failed failure.Error
        else Ready value

    /// <summary>
    /// Stores <c>v</c>, notifying readers when it differs from the stored value. Returns false when the comparer throws:
    /// the cell then fails with the comparer's exception and keeps its value.
    /// </summary>
    member this.Write(v: 'V) : bool =
        let mutable moved = pending || not (Platform.isNull failure)
        let mutable comparerError: exn = null

        if not moved then
            try
                moved <- not (ComparerSentinel.equals equal value v)
            with ex ->
                comparerError <- ex

        if not (Platform.isNull comparerError) then
            this.Fail (Failure (comparerError, (this :> INode)))
            false
        else
            if moved then
                pending <- false
                failure <- null
                value <- v
                Tracer.Moved (graph, id, box v)
                observers.NotifyDirty ()
                Tracer.Notified graph

            true

    member _.Fail(recorded: Failure) =
        pending <- false
        failure <- recorded
        Tracer.Moved (graph, id, Failure.Payload (recorded, null))
        observers.NotifyDirty ()
        Tracer.Notified graph

    /// <summary>
    /// Marks the cell as waiting on its source. Readers are notified on the
    /// transition into the suspended state only.
    /// </summary>
    member _.Suspend() =
        if not pending then
            pending <- true
            failure <- null
            Tracer.Moved (graph, id, null)
            observers.NotifyDirty ()
            Tracer.Notified graph

    member _.ObserverCount = observers.Count

/// <summary>
/// A pointwise push-invalidated index over an open key domain whose cells exist only while observed.
/// </summary>
/// <remarks>
/// Source transitions cost <c>O(affected)</c>; unobserved cells auto-evict in <c>O(1)</c> amortized time on the next read or
/// transition (<c>O(observed keys)</c> space, <c>0</c> unobserved retention). Pure per-key computations suspend or fail on
/// pending or failed sources; prefer <c>MemoTable</c> for bounded LRU pull caches and <c>KeyedCollection</c> for mutable maps.
/// </remarks>
[<AbstractClass>]
#if FABLE_COMPILER
type Lookup<'K, 'V when 'K: equality> internal (graph: Graph) as this =
#else
type Lookup<'K, 'V when 'K: equality> private (graph: Graph, _tag: int) =
#endif
    let scope = new Owner (graph.Root)
    let equal = graph.EncodedComparer<'V>()
    let cells = Platform.KeyMap<'K, LookupCell<'K, 'V>>()

    /// <summary>
    /// Keys whose cell holds an exception or is suspended.
    /// </summary>
    let failed = Platform.KeySet<'K>()

    /// <summary>
    /// Keys whose cell has lost its last observer since the last eviction.
    /// </summary>
    let orphans = Platform.KeySet<'K>()
    let mutable invalidating = false
    let mutable unionBuf: Platform.KeySet<'K> = Unchecked.defaultof<_>
    let mutable revisitBuf: ResizeArray<'K> = null

    let mutable disposed = false
    let mutable link: OwnerLink = null

    /// <summary>
    /// Set when the pure body in progress creates an owned node.
    /// </summary>
    let mutable violated = false

    /// <summary>
    /// The message the pure body in progress fails with.
    /// </summary>
    let mutable rule = ScopeMessages.lookup

#if RANVIER_TRACE
    let mutable traceHost = 0
#endif

#if !FABLE_COMPILER
    let mutable sourceCached: ILookupSource<'K, 'V> = Unchecked.defaultof<_>
    let mutable computeCached: 'K -> 'V = Unchecked.defaultof<_>
#endif

#if FABLE_COMPILER
    // One function object for every key's computation, built by Attach. A let-bound lambda compiles to a method, and
    // passing it as a value allocates a closure at every use.
    let mutable computeKey: 'K -> 'V = Unchecked.defaultof<_>
    do this.Attach ()

    member private this.Source = box this :?> ILookupSource<'K, 'V>

    member inline internal _.BindSource(_: ILookupSource<'K, 'V>, _: 'K -> 'V) = ()
#else
    member internal _.BindSource(source: ILookupSource<'K, 'V>, compute: 'K -> 'V) =
        sourceCached <- source
        computeCached <- compute

    member inline private _.Source = sourceCached
#endif

    /// <summary>
    /// Attaches the lookup to the current owner. Disposing that owner disposes the lookup. Run once, by the constructor.
    /// </summary>
    member private this.Attach() =
#if FABLE_COMPILER
        computeKey <- fun key -> this.Source.Compute key
#endif
        let owner = graph.CurrentOwner
        Tracer.OwnerAdopt (owner, scope, false)
        link <- owner.AttachLinked this

    member internal _.Graph = graph

    member internal _.Scope = scope
    member internal _.IsDisposed = disposed

#if RANVIER_TRACE
    interface ITracedHost with
        member _.TraceHost
            with get () = traceHost
            and set value = traceHost <- value
#endif

    member private this.NewCell(key: 'K) =
        let cell = LookupCell<'K, 'V>(graph, equal, this, key)

        Tracer.LookupPart (graph, this, (cell :> INode).Id, box key)
        cell

    /// <summary>
    /// Removes the cells of orphaned keys that are still unobserved.
    /// </summary>
    member private _.Evict() =
        if orphans.Count > 0 then
            orphans.Iterate (fun key ->
                let cell = cells.Find key

                if
                    not (Platform.isNull (box cell))
                    && cell.ObserverCount = 0
                then
                    cells.Remove key
                    failed.Remove key)

            orphans.Clear ()

    /// <summary>
    /// <c>Evict</c>, keeping the cell of <c>kept</c>. An orphaned <c>kept</c> stays orphaned,
    /// so the next eviction removes it if it is still unobserved.
    /// </summary>
    member private this.EvictExcept(kept: 'K) =
        if orphans.Count > 0 then
            let orphaned = orphans.Contains kept

            if orphaned then
                orphans.Remove kept

            this.Evict ()

            if orphaned then
                orphans.Add kept |> ignore

    /// <summary>
    /// Evaluates <c>body</c> untracked under the lookup's pure rule. Raises
    /// <c>InvalidOperationException</c> with <c>message</c> when <c>body</c> creates an owned
    /// node, even when <c>body</c> catches the exception. A nested call keeps its
    /// own verdict.
    /// </summary>
    member internal this.RunPure(message: string, body: unit -> 'T) : 'T =
        let outerViolated = violated
        let outerRule = rule
        violated <- false
        rule <- message

        try
            try
                let result = graph.RunUntrackedHosted (this :> IScopeHost, body)

                if violated then
                    raise (InvalidOperationException message)

                result
            with
            | ex when violated && ScopeMessages.isViolation message ex -> reraise ()
            | _ when violated -> raise (InvalidOperationException message)
        finally
            violated <- outerViolated
            rule <- outerRule

    member internal this.RunPureWith(message: string, body: 'A -> 'T, arg: 'A) : 'T =
        let outerViolated = violated
        let outerRule = rule
        violated <- false
        rule <- message

        try
            try
                let result = graph.RunUntrackedHostedArg (this :> IScopeHost, body, arg)

                if violated then
                    raise (InvalidOperationException message)

                result
            with
            | ex when violated && ScopeMessages.isViolation message ex -> reraise ()
            | _ when violated -> raise (InvalidOperationException message)
        finally
            violated <- outerViolated
            rule <- outerRule

#if FABLE_COMPILER
    member private this.RunCompute(key: 'K) =
        this.RunPureWith (ScopeMessages.lookup, computeKey, key)
#else
    member private this.RunCompute(key: 'K) =
        this.RunPureWith (ScopeMessages.lookup, computeCached, key)
#endif

    member private this.Recompute(key: 'K, cell: LookupCell<'K, 'V>) =
        let mutable v = Unchecked.defaultof<'V>
        let mutable failure: exn = null

        let mutable suspended = false
        Tracer.RunStart (graph, (cell :> INode).Id, 0)

        try
            v <- this.RunCompute key
        with
        | NotReadyException _ -> suspended <- true
        | ex -> failure <- ex

        if suspended then
            failed.Add key |> ignore
            cell.Suspend ()
            Tracer.RunEnd (graph, (cell :> INode).Id, (cell :> INode).Status)
        elif Platform.isNull failure then
            if cell.Write v then
                failed.Remove key
            else
                failed.Add key |> ignore

            Tracer.RunEnd (graph, (cell :> INode).Id, (cell :> INode).Status)
        else
            failed.Add key |> ignore
            cell.Fail (graph.FailureOf (failure, cell, null))
            Tracer.RunEnd (graph, (cell :> INode).Id, (cell :> INode).Status)

    member internal this.InvalidateEmpty() =
        if not disposed then
            this.Evict ()

            if failed.Count > 0 then
                if invalidating then
                    let union = Platform.KeySet<'K>()
                    failed.Iterate (fun key -> union.Add key |> ignore)
                    let keys = ResizeArray<'K>(union.Count)
                    union.Iterate (fun key -> keys.Add key)

                    for i in 0 .. keys.Count - 1 do
                        this.Revisit (Platform.entryAt i keys)
                else
                    if Platform.isNull (box unionBuf) then
                        unionBuf <- Platform.KeySet<'K>()
                        revisitBuf <- ResizeArray<'K>()

                    let union = unionBuf
                    let keys = revisitBuf
                    invalidating <- true

                    try
                        failed.Iterate (fun key -> union.Add key |> ignore)
                        Platform.reserve keys union.Count
                        union.Iterate (fun key -> keys.Add key)

                        for i in 0 .. keys.Count - 1 do
                            this.Revisit (Platform.entryAt i keys)
                    finally
                        union.Clear ()
                        keys.Clear ()
                        invalidating <- false

    member internal this.InvalidateBuffer(affectedKeys: ResizeArray<'K>) =
        if not disposed then
            this.Evict ()

            if failed.Count = 0 then
                for i in 0 .. affectedKeys.Count - 1 do
                    this.Revisit (Platform.entryAt i affectedKeys)
            elif invalidating then
                let union = Platform.KeySet<'K>()
                failed.Iterate (fun key -> union.Add key |> ignore)

                for i in 0 .. affectedKeys.Count - 1 do
                    union.Add (Platform.entryAt i affectedKeys)
                    |> ignore

                let keys = ResizeArray<'K>(union.Count)
                union.Iterate (fun key -> keys.Add key)

                for i in 0 .. keys.Count - 1 do
                    this.Revisit (Platform.entryAt i keys)
            else
                if Platform.isNull (box unionBuf) then
                    unionBuf <- Platform.KeySet<'K>()
                    revisitBuf <- ResizeArray<'K>()

                let union = unionBuf
                let keys = revisitBuf
                invalidating <- true

                try
                    failed.Iterate (fun key -> union.Add key |> ignore)

                    for i in 0 .. affectedKeys.Count - 1 do
                        union.Add (Platform.entryAt i affectedKeys)
                        |> ignore

                    Platform.reserve keys union.Count
                    union.Iterate (fun key -> keys.Add key)

                    for i in 0 .. keys.Count - 1 do
                        this.Revisit (Platform.entryAt i keys)
                finally
                    union.Clear ()
                    keys.Clear ()
                    invalidating <- false

    /// <summary>
    /// <c>Invalidate</c> specialised to a two-key pair, avoiding intermediate sequence and list allocations.
    /// </summary>
    member internal this.InvalidatePair(prev: 'K, next: 'K) =
        if not disposed then
            this.Evict ()

            if failed.Count = 0 then
                this.Revisit prev
                this.Revisit next
            elif invalidating then
                let union = Platform.KeySet<'K>()
                failed.Iterate (fun key -> union.Add key |> ignore)
                union.Add prev |> ignore
                union.Add next |> ignore
                let keys = ResizeArray<'K>(union.Count)
                union.Iterate (fun key -> keys.Add key)

                for i in 0 .. keys.Count - 1 do
                    this.Revisit (Platform.entryAt i keys)
            else
                if Platform.isNull (box unionBuf) then
                    unionBuf <- Platform.KeySet<'K>()
                    revisitBuf <- ResizeArray<'K>()

                let union = unionBuf
                let keys = revisitBuf
                invalidating <- true

                try
                    failed.Iterate (fun key -> union.Add key |> ignore)
                    union.Add prev |> ignore
                    union.Add next |> ignore
                    Platform.reserve keys union.Count
                    union.Iterate (fun key -> keys.Add key)

                    for i in 0 .. keys.Count - 1 do
                        this.Revisit (Platform.entryAt i keys)
                finally
                    union.Clear ()
                    keys.Clear ()
                    invalidating <- false

    /// <summary>
    /// Recomputes the cell of <c>key</c>, or evicts it when unobserved.
    /// </summary>
    member private this.Revisit(key: 'K) =
        let cell = cells.Find key

        if not (Platform.isNull (box cell)) then
            if cell.ObserverCount = 0 then
                cells.Remove key
                failed.Remove key
            else
                this.Recompute (key, cell)

    /// <summary>
    /// Fails every live cell with <c>recorded</c>.
    /// </summary>
    member internal _.FailAll(recorded: Failure) =
        if not disposed then
            cells.Iterate (fun key cell ->
                failed.Add key |> ignore
                cell.Fail recorded)

    /// <summary>
    /// Suspends every live cell until the next recompute.
    /// </summary>
    member internal _.SuspendAll() =
        if not disposed then
            cells.Iterate (fun key cell ->
                failed.Add key |> ignore
                cell.Suspend ())

    /// <summary>
    /// Tracked read of <c>key</c>'s cell, creating and evaluating the cell on first read. Raises
    /// <c>ObjectDisposedException</c> once disposed.
    /// </summary>
    /// <remarks>
    /// Time: <c>O(1)</c> amortized hash lookup plus cell read (and stale source refresh); unobserved cells auto-evict in
    /// <c>O(1)</c> on the next transition or <c>Get</c>. Effects woken while computing keys run after the read returns.
    /// </remarks>
    member this.Get(key: 'K) : 'V =
        if disposed then
            raise (ObjectDisposedException (nameof Lookup))

        graph.EnterPull ()

        try
            this.EvictExcept key
            this.Source.Refresh ()

            let existing = cells.Find key

            if not (Platform.isNull (box existing)) then
                existing.Read ()
            else
                let cell = this.NewCell key
                cells.Set (key, cell)
                this.Recompute (key, cell)

                try
                    cell.Read ()
                finally
                    if cell.ObserverCount = 0 then
                        orphans.Add key |> ignore
        finally
            graph.ExitPull ()

    /// <summary>
    /// Tracked read of <c>key</c> when its cell is live, or <c>ValueNone</c> untracked without creating a cell. Raises
    /// <c>ObjectDisposedException</c> once disposed.
    /// </summary>
    /// <remarks>Time: <c>O(1)</c> amortized hash lookup plus cell read when live.</remarks>
    member this.TryGet(key: 'K) : 'V voption =
        if disposed then
            raise (ObjectDisposedException (nameof Lookup))

        graph.EnterPull ()

        try
            this.Source.Refresh ()

            let cell = cells.Find key

            if Platform.isNull (box cell) then
                ValueNone
            else
                ValueSome (cell.Read ())
        finally
            graph.ExitPull ()

    /// <summary>
    /// Non-throwing tracked read of <c>key</c>'s cell, creating the cell on first read and returning <c>Ready</c>,
    /// <c>Pending</c>, or <c>Failed</c>. Raises <c>ObjectDisposedException</c> once disposed.
    /// </summary>
    /// <remarks>Time: <c>O(1)</c> amortized hash lookup plus cell read; unobserved cells auto-evict in <c>O(1)</c>.</remarks>
    member this.TryRead(key: 'K) : Reading<'V> =
        if disposed then
            raise (ObjectDisposedException (nameof Lookup))

        graph.EnterPull ()

        try
            this.EvictExcept key
            this.Source.Refresh ()

            let existing = cells.Find key

            if not (Platform.isNull (box existing)) then
                existing.ReadTry ()
            else
                let cell = this.NewCell key
                cells.Set (key, cell)
                this.Recompute (key, cell)

                try
                    cell.ReadTry ()
                finally
                    if cell.ObserverCount = 0 then
                        orphans.Add key |> ignore
        finally
            graph.ExitPull ()

    member internal this.TryReadExisting(key: 'K) : Reading<'V voption> =
        if disposed then
            raise (ObjectDisposedException (nameof Lookup))

        graph.EnterPull ()

        try
            this.Source.Refresh ()

            let cell = cells.Find key

            if Platform.isNull (box cell) then
                Ready ValueNone
            else
                match cell.ReadTry () with
                | Ready v -> Ready (ValueSome v)
                | Pending -> Pending
                | Failed ex -> Failed ex
        finally
            graph.ExitPull ()

#if !FABLE_COMPILER
    /// <summary>
    /// <c>TryGet</c> in the <c>TryGetValue</c> shape: true with the value when <c>TryGet</c> returns one.
    /// </summary>
    member this.TryGetValue(key: 'K, [<System.Runtime.InteropServices.Out>] value: byref<'V>) : bool =
        match this.TryGet key with
        | ValueSome found ->
            value <- found
            true
        | ValueNone ->
            value <- Unchecked.defaultof<'V>
            false
#endif

    /// <summary>The number of live cells, read untracked in <c>O(1)</c>.</summary>
    member _.CellCount = cells.Count

    member internal _.Cells = cells

    /// <summary>Disposes the lookup, clearing live cells and releasing its owned scope. Idempotent.</summary>
    /// <remarks>Time: <c>O(live cells)</c>.</remarks>
    member _.Dispose() =
        if not disposed then
            disposed <- true

            if not (Platform.isNull link) then
                link.Detach ()
                link <- null

            cells.Clear ()
            failed.Clear ()
            orphans.Clear ()

            if not (Platform.isNull (box unionBuf)) then
                unionBuf.Clear ()
                revisitBuf.Clear ()

            scope.Dispose ()

    interface IScopeHost with
        member _.CanOwn = false

        member _.Scope =
            violated <- true
            raise (InvalidOperationException rule)

    interface IDisposable with
        member this.Dispose() =
            this.Dispose ()

    interface IOwned with
        member this.Release() =
            link <- null
            this.Dispose ()

    interface ICellOrphans<'K> with
        member _.Orphaned(key) =
            if not disposed then
                orphans.Add key |> ignore

// The constructor lives in an intrinsic augmentation, as on `Projection`.
#if !FABLE_COMPILER
type Lookup<'K, 'V when 'K: equality> with
    [<System.Diagnostics.DebuggerStepThrough>]
    internal new(graph: Graph) as this =
        new Lookup<'K, 'V> (graph, 0)
        then this.Attach ()
#endif

/// <summary>
/// A lookup over a source of type <c>'S</c>. The source is held in a memo; an
/// effect over that memo invalidates the keys returned by <c>affected</c> on each change,
/// and every read brings the state current first, so a read after a write in
/// the same batch or flush sees the write.
/// </summary>
type internal LookupOf<'S, 'K, 'V when 'K: equality>(graph: Graph, f: 'S -> 'K -> 'V, affected: 'S -> 'S -> 'K seq, source: unit -> 'S) =
    inherit Lookup<'K, 'V>(graph)

    let stateEqual = graph.EncodedComparer<'S>()
    let mutable state: Memo<'S> = Unchecked.defaultof<_>

#if FABLE_COMPILER
    let applyF prev key =
        f prev key

    let collectAffected =
        fun (struct (prev: 'S, current: 'S, buf: ResizeArray<'K>)) ->
            for key in affected prev current do
                buf.Add key
#else
    let fFn = OptimizedClosures.FSharpFunc<'S, 'K, 'V>.Adapt f
    let affectedFn = OptimizedClosures.FSharpFunc<'S, 'S, 'K seq>.Adapt affected

    let applyF prev key =
        fFn.Invoke (prev, key)

    let collectAffected =
        fun (struct (prev: 'S, current: 'S, buf: ResizeArray<'K>)) ->
            for key in affectedFn.Invoke (prev, current) do
                buf.Add key
#endif

    /// <summary>
    /// The state the live cells were computed against. Meaningful once
    /// <c>primed</c> is set.
    /// </summary>
    let mutable previous = Unchecked.defaultof<'S>
    let mutable primed = false
    let mutable syncedRun = -1

    /// <summary>
    /// The source's failure, while the source is failing.
    /// </summary>
    let mutable sourceError: Failure = null

    /// <summary>
    /// Set while the source is pending.
    /// </summary>
    let mutable sourcePending = false

    let mutable affectedBuf: ResizeArray<'K> = null
    let mutable collectingAffected = false

    member internal this.Init() : Lookup<'K, 'V> =
        let st =
            graph.RunOwned (this.Scope, (fun () -> Memo<'S>.Create(graph, (fun _ -> source ()), ScopeMode.Owning)))

        state <- st
        this.BindSource (this, this.Compute)

        let refresh =
            graph.RunOwned (
                this.Scope,
                fun () ->
                    Effect.Create (
                        graph,
                        fun () ->
                            graph.Track (state.Node :> ISource)
                            this.Refresh ()
                    )
            )

        refresh.Publishes <- true
        Tracer.Part (graph, (refresh :> INode).Id, (st :> INode).Id, null)
        Tracer.Host (this, (st :> INode).Id)
        this :> Lookup<'K, 'V>

    interface ILookupSource<'K, 'V> with
        member this.Compute key =
            this.Compute key

        member this.Refresh() =
            this.Refresh ()

    member private _.Compute(key: 'K) =
        if sourcePending then
            raise (graph.NotReady (state :> INode))

        if not (Platform.isNull sourceError) then
            graph.Raise sourceError

        applyF previous key

    member private this.Refresh() =
        if
            not this.IsDisposed
            && not (syncedRun = state.Runs && state.IsCleanAndReady)
        then
            let mutable next = Unchecked.defaultof<'S>
            let mutable failure: exn = null
            let mutable stateFailure: Failure = null
            let mutable pending = false
            let mutable moved = false

            match state.TryValueUntracked () with
            | Ready v -> next <- v
            | Pending -> pending <- true
            | Failed ex ->
                failure <- ex
                stateFailure <- state.Failure

            // A throwing comparer fails every live cell as a throwing source does.
            if primed && not pending && Platform.isNull failure then
                if sourcePending || not (Platform.isNull sourceError) then
                    moved <- true
                else
                    try
                        moved <- not (ComparerSentinel.equals stateEqual previous next)
                    with ex ->
                        failure <- ex

            if pending then
                syncedRun <- -1

                if not sourcePending then
                    sourcePending <- true
                    sourceError <- null
                    this.SuspendAll ()
            elif not (Platform.isNull failure) then
                syncedRun <- -1

                if
                    sourcePending
                    || not (obj.ReferenceEquals (failure, Failure.ErrorOf sourceError))
                then
                    sourcePending <- false

                    sourceError <-
                        if not (Platform.isNull stateFailure) then
                            stateFailure
                        else
                            graph.FailureOf (failure, state, null)

                    this.FailAll sourceError
            elif not primed then
                primed <- true
                previous <- next
                sourcePending <- false
                sourceError <- null
                syncedRun <- state.Runs
                this.InvalidateEmpty ()
            elif moved then
                let prev = previous
                let current = next
                previous <- current
                sourcePending <- false
                sourceError <- null

                let isPool = not collectingAffected

                let buf =
                    if isPool then
                        collectingAffected <- true

                        if Platform.isNull affectedBuf then
                            affectedBuf <- ResizeArray<'K>()

                        affectedBuf
                    else
                        ResizeArray<'K>()

                let mutable affectedError: exn = null

                try
                    try
                        this.RunPureWith (ScopeMessages.lookupAffected, collectAffected, struct (prev, current, buf))
                    with ex ->
                        affectedError <- ex

                    if Platform.isNull affectedError then
                        syncedRun <- state.Runs
                        this.InvalidateBuffer buf
                    else
                        syncedRun <- -1
                        this.FailAll (graph.FailureOf (affectedError, state, null))
                finally
                    if isPool then
                        buf.Clear ()
                        collectingAffected <- false
            else
                syncedRun <- state.Runs

/// <summary>
/// Dedicated <c>createSelector</c> lookup: invalidates <c>prev</c> and <c>next</c> directly without intermediate list or
/// buffer allocations.
/// </summary>
type internal SelectorLookup<'K when 'K: equality>(graph: Graph, source: unit -> 'K) =
    inherit Lookup<'K, bool>(graph)

    let stateEqual = graph.EncodedComparer<'K>()
    let mutable state: Memo<'K> = Unchecked.defaultof<_>
    let mutable previous = Unchecked.defaultof<'K>
    let mutable primed = false
    let mutable syncedRun = -1
    let mutable sourceError: Failure = null
    let mutable sourcePending = false

    member internal this.Init() : Lookup<'K, bool> =
        let st =
            graph.RunOwned (this.Scope, (fun () -> Memo<'K>.Create(graph, (fun _ -> source ()), ScopeMode.Owning)))

        state <- st
        this.BindSource (this, this.Compute)

        let refresh =
            graph.RunOwned (
                this.Scope,
                fun () ->
                    Effect.Create (
                        graph,
                        fun () ->
                            graph.Track (state.Node :> ISource)
                            this.Refresh ()
                    )
            )

        refresh.Publishes <- true
        Tracer.Part (graph, (refresh :> INode).Id, (st :> INode).Id, null)
        Tracer.Host (this, (st :> INode).Id)
        this :> Lookup<'K, bool>

    interface ILookupSource<'K, bool> with
        member this.Compute key =
            this.Compute key

        member this.Refresh() =
            this.Refresh ()

    member private _.Compute(key: 'K) =
        if sourcePending then
            raise (graph.NotReady (state :> INode))

        if not (Platform.isNull sourceError) then
            graph.Raise sourceError

        Platform.keyEquals previous key

    member private this.Refresh() =
        if
            not this.IsDisposed
            && not (syncedRun = state.Runs && state.IsCleanAndReady)
        then
            let mutable next = Unchecked.defaultof<'K>
            let mutable failure: exn = null
            let mutable stateFailure: Failure = null
            let mutable pending = false
            let mutable moved = false

            match state.TryValueUntracked () with
            | Ready v -> next <- v
            | Pending -> pending <- true
            | Failed ex ->
                failure <- ex
                stateFailure <- state.Failure

            if primed && not pending && Platform.isNull failure then
                if sourcePending || not (Platform.isNull sourceError) then
                    moved <- true
                else
                    try
                        moved <- not (ComparerSentinel.equals stateEqual previous next)
                    with ex ->
                        failure <- ex

            if pending then
                syncedRun <- -1

                if not sourcePending then
                    sourcePending <- true
                    sourceError <- null
                    this.SuspendAll ()
            elif not (Platform.isNull failure) then
                syncedRun <- -1

                if
                    sourcePending
                    || not (obj.ReferenceEquals (failure, Failure.ErrorOf sourceError))
                then
                    sourcePending <- false

                    sourceError <-
                        if not (Platform.isNull stateFailure) then
                            stateFailure
                        else
                            graph.FailureOf (failure, state, null)

                    this.FailAll sourceError
            elif not primed then
                primed <- true
                previous <- next
                sourcePending <- false
                sourceError <- null
                syncedRun <- state.Runs
                this.InvalidateEmpty ()
            elif moved then
                let prev = previous
                let current = next
                previous <- current
                sourcePending <- false
                sourceError <- null
                syncedRun <- state.Runs
                this.InvalidatePair (prev, current)
            else
                syncedRun <- state.Runs
