namespace Ranvier

open System
open System.Collections.Generic

/// <summary>The clock and optional capture/publication equality comparer of a timed value.</summary>
type TimedOptions<'T> =
    {
        /// <summary>The monotonic clock used for admission deadlines.</summary>
        Clock: TimedClock
        /// <summary>The comparer, or None to use the graph's equality policy.</summary>
        Comparer: IEqualityComparer<'T> option
    }

/// <summary>Default clock and equality options for timed values.</summary>
[<RequireQualifiedAccess>]
module TimedOptions =
    /// <summary>Uses the system clock and the constructing graph's equality policy.</summary>
    let defaults<'T> : TimedOptions<'T> =
        {
            Clock = TimedClock.system
            Comparer = None
        }

/// <summary>The node's debounce or throttle admission rule.</summary>
type internal TimedMode =
    | Debounce = 0
    | First = 1
    | Last = 2
    | Both = 3

/// <summary>A tracked read-only value that captures source changes eagerly and publishes them under a timing rule.</summary>
/// <remarks>
/// The first ready value and any failure publish immediately; pending captures hold the last published state. Runs in <c>O(1)</c>
/// time per upstream change and <c>O(1)</c> space, reusing one timer per node with zero per-event queue growth. Also configurable
/// via <c>Ranvier.CE</c> timing headers (<c>debounce</c>, <c>throttle</c>, <c>throttleFirst</c>, <c>throttleLast</c>, <c>clock</c>).
/// </remarks>
[<Sealed>]
type Timed<'T> internal (graph: Graph, options: TimedOptions<'T>, duration: TimeSpan, mode: TimedMode, read: unit -> 'T) =
    let id = graph.NextId ()
    let mutable sources = SourceList.Create ()
    do Tracer.Bind (sources, graph, id)
#if !RANVIER_TRACE
#if FABLE_COMPILER
    let mutable observers: ObserverList = Platform.nil ()
#else
    let mutable observers = ObserverList.Create ()
#endif
#else
    let observers = ObserverSet ()
    do Tracer.Bind (observers, graph, id)
#endif
    let clock = options.Clock

    let equal =
        match options.Comparer with
        | Some comparer -> ComparerSentinel.encode comparer
        | None -> graph.EncodedComparer<'T>()

    let milliseconds = duration.TotalMilliseconds
    let mutable freshness = Freshness.Clean
    let mutable queued = false
    let mutable disposed = false
    let mutable violated = false
    let mutable link: OwnerLink = Platform.nil ()
    let mutable status = Status.Uninitialized
    let mutable captureStatus = Status.Uninitialized
    let mutable failure: Failure = Platform.nil ()
    let mutable value = Unchecked.defaultof<'T>
    let mutable captured = Unchecked.defaultof<'T>
    let mutable everReady = false
    let mutable candidate = Unchecked.defaultof<'T>
    let mutable hasCandidate = false
    let mutable windowStart = Double.NegativeInfinity
    let mutable timer: TimedTimer = Platform.nil ()
#if !FABLE_COMPILER
    let mutable wakePost: unit -> unit = Platform.nil ()
#endif
    let mutable armed = false
    let mutable wakePosted = 0
    let mutable runs = 0

    do
        if duration < TimeSpan.Zero then
            raise (ArgumentOutOfRangeException (nameof duration))

        if Platform.isNull (box clock) then
            nullArg "options.Clock"

        if Platform.isNull (box read) then
            nullArg (nameof read)
#if RANVIER_COUNTERS
        Counters.MemoCreated ()
#endif

    member private this.Wake() =
#if FABLE_COMPILER
        wakePosted <- 0
#else
        Threading.Volatile.Write (&wakePosted, 0)
#endif
        if not disposed then
            armed <- false
            this.Enqueue ()
            graph.RequestFlush ()

#if !FABLE_COMPILER
    member private this.WakeFromInbox() =
        Threading.Volatile.Write (&wakePosted, 0)

        if not disposed then
            armed <- false
            this.Enqueue ()
            graph.RequestFlushFromEntered ()
#endif

    member private this.OnTimerFired() =
#if FABLE_COMPILER
        let previous = wakePosted
        wakePosted <- 1

        if previous = 0 then
            this.Wake ()
#else
        if Threading.Interlocked.Exchange (&wakePosted, 1) = 0 then
            if graph.IsOnGraphThread then
                this.Wake ()
            else
                if Platform.isNull (box wakePost) then
                    wakePost <- this.WakeFromInbox

                graph.PostQueued wakePost
#endif

    member private this.StartPull() =
#if !FABLE_COMPILER || !RANVIER_TRACE
        if graph.TryEnterPullFast () then
            try
                this.Capture () |> ignore
            with _ ->
                graph.ExitPullFastOnException ()
                reraise ()

            if graph.ExitPullFast () then
                graph.FinishPullSettle ()
        else
            graph.EnterPull ()

            try
                this.Capture () |> ignore
            finally
                graph.ExitPull ()
#else
        graph.EnterPull ()

        try
            this.Capture () |> ignore
        finally
            graph.ExitPull ()
#endif

    /// <summary>Attaches the node to its owner and captures its initial state.</summary>
    member internal this.Start() =
        let owner = graph.CurrentOwner
        link <- owner.AttachLinked this
        Tracer.TimedNew (graph, id, owner, clock)

        if graph.Deferring then
            this.Capture () |> ignore
            graph.ClearLastRaisedIfTop ()
        else
            this.StartPull ()

    member private this.Enqueue() =
        if not queued then
            queued <- true
            graph.Schedule (this :> IScheduled)

    member private _.ClearCandidate(cancelled: bool) =
        Tracer.TimedEventIf (graph, id, cancelled && hasCandidate, 53, 0, 0, null)

        hasCandidate <- false
        candidate <- Unchecked.defaultof<_>

        if armed then
            timer.Disarm ()

        armed <- false

    member private this.Cancel() =
        this.ClearCandidate true

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    member private this.CreateTimer() =
        timer <- clock.CreateTimer (Action this.OnTimerFired)

    member private this.Arm(now: float) =
        if Platform.isNull (box timer) then
            this.CreateTimer ()

        armed <- true
        let remaining = milliseconds - (now - windowStart)
#if FABLE_COMPILER
        timer.Arm (
            unbox<TimeSpan>(
                if remaining > 0. then
                    if remaining < 2147483647. then remaining else 2147483647.
                else
                    0.
            )
        )
#else
        timer.Arm (TimeSpan.FromMilliseconds (min 2147483647. (max 0. remaining)))
#endif

    member private _.Notify() =
        Tracer.TimedMoved (graph, id, Failure.Payload (failure, box value))
#if !RANVIER_TRACE
#if FABLE_COMPILER
        if
            not (Platform.isNull observers)
            && observers.Count <> 0
        then
            graph.NotifyMovedList observers
#else
        if observers.Count <> 0 then
            graph.NotifyMovedList &observers
#endif
#else
        graph.NotifyMoved observers
#endif
        Tracer.Notified graph

    member private this.Fail(ex: exn) =
        this.Cancel ()
        captureStatus <- Status.Error
        let next = graph.FailureOf (ex, this, failure)

        let moved =
            status <> Status.Error
            || Failure.Moved (next, failure)

        failure <- next
        status <- Status.Error
        Tracer.TimedEvent (graph, id, 50, int (byte captureStatus), 0, box ex)
        Tracer.TimedEvent (graph, id, 54, int (byte status), (if moved then 1 else 0), box ex)

        if moved then
            this.Notify ()

    member private this.Admit(next: 'T) =
        try
            let moved =
                status <> Status.None
                || not (ComparerSentinel.equals equal value next)

            value <- next
            status <- Status.None

            if not (Platform.isNull failure) then
                failure <- Platform.nil ()

            everReady <- true
            Tracer.TimedEvent (graph, id, 54, int (byte status), (if moved then 1 else 0), box next)

            if not moved then
                Tracer.TimedEvent (graph, id, 52, 2, 0, null)

            if moved then
                this.Notify ()
        with ex ->
            this.Fail ex

    member private this.Capture() : float =
        freshness <- Freshness.Clean
        runs <- runs + 1
#if RANVIER_COUNTERS
        Counters.MemoRecomputed ()
#endif
        Tracer.RunStart (graph, id, runs)
        sources.BeginRun ()
        let mutable capturedNow = Double.NaN

        try
            try
                let next =
#if !RANVIER_TRACE
                    graph.RunTimedRead (this :> IComputation, read)
#else
#if FABLE_COMPILER
                    graph.RunHosted (this :> IComputation, read)
#else
                    let saved = graph.EnterHosted (this :> IComputation)

                    try
                        let r = read ()
                        graph.CheckRaised ()
                        r
                    finally
                        graph.LeaveHosted saved
#endif
#endif

                if violated then
                    raise (InvalidOperationException (ScopeMessages.forMode ScopeMode.Pure))

                if not disposed then
                    let changed =
                        captureStatus <> Status.None
                        || not (ComparerSentinel.equals equal captured next)

                    captured <- next
                    captureStatus <- Status.None

                    if changed then
                        Tracer.TimedEvent (graph, id, 50, int (byte captureStatus), 0, box next)

                        if not everReady || milliseconds = 0. then
                            this.Admit next
                        else
                            let now = clock.NowMilliseconds
                            capturedNow <- now

                            match mode with
                            | TimedMode.First ->
                                if (now - windowStart) >= milliseconds then
                                    windowStart <- now
                                    this.Admit next
                                else
                                    Tracer.TimedEvent (graph, id, 52, 3, 0, null)
                            | TimedMode.Both when (now - windowStart) >= milliseconds ->
                                this.Cancel ()
                                windowStart <- now
                                this.Admit next
                            | _ ->
                                Tracer.TimedEvent (graph, id, 51, int mode, (if hasCandidate then 1 else 0), box milliseconds)

                                if
                                    mode = TimedMode.Debounce
                                    || not hasCandidate && mode = TimedMode.Last
                                then
                                    windowStart <- now

                                candidate <- next
                                hasCandidate <- true

                                if not armed then
                                    if Platform.isNull (box timer) then
                                        this.CreateTimer ()
                                        capturedNow <- Double.NaN
                                    else
                                        this.Arm now
                    else
                        Tracer.TimedEvent (graph, id, 52, 1, 0, null)
            finally
                if disposed then
                    sources.Clear (this :> IComputation)
                else
                    sources.EndRun (this :> IComputation)
        with
        | ex when violated ->
            violated <- false
            this.Fail (ScopeMessages.failure ScopeMode.Pure ex)
        | NotReadyException _ ->
            this.Cancel ()
            captureStatus <- Status.Pending
            let moved = not everReady && status <> Status.Pending

            if not everReady then
                status <- Status.Pending

                if not (Platform.isNull failure) then
                    failure <- Platform.nil ()

            Tracer.TimedEvent (graph, id, 50, int (byte captureStatus), 0, null)

            Tracer.TimedEventIf (graph, id, not everReady, 54, int (byte status), (if moved then 1 else 0), Failure.Payload (failure, box value))

            if moved then
                this.Notify ()
        | ex -> this.Fail ex

        Tracer.RunEnd (graph, id, captureStatus)
        Tracer.TimedState (graph, id, clock, this)
        capturedNow

#if RANVIER_TRACE
    interface ITracedNode with
        member _.TraceGraph = box graph
#endif

    interface INode with
        member _.Id = id
        member _.Status = status ||| Staleness.ofFreshness freshness

    interface ISource with
#if !RANVIER_TRACE
#if FABLE_COMPILER
        member _.AddObserver(observer, slot) =
            if Platform.isNull observers then
                observers <- ObserverList.Create ()

            observers.Add (observer, slot)

        member _.TryAddObserver(observer, slot) =
            if Platform.isNull observers then
                observers <- ObserverList.Create ()

            observers.TryAdd (observer, slot)

        member _.RemoveObserverAt(observer, handle) =
            if not (Platform.isNull observers) then
                observers.RemoveAt (observer, handle)
#else
        member _.AddObserver(observer, slot) =
            observers.Add (observer, slot)

        member _.TryAddObserver(observer, slot) =
            observers.TryAdd (observer, slot)

        member _.RemoveObserverAt(observer, handle) =
            observers.RemoveAt (observer, handle)
#endif
#else
        member _.AddObserver(observer, slot) =
            observers.Add (observer, slot)

        member _.TryAddObserver(observer, slot) =
            observers.TryAdd (observer, slot)

        member _.RemoveObserverAt(observer, handle) =
            observers.RemoveAt (observer, handle)
#endif

        member _.UpdateIfNecessary() = ()

        member _.IsStale = false

        member _.IsActive = false

    interface IComputation with
        member this.AddSource source =
#if !RANVIER_TRACE
            if
                sources.cursor = 0
                && sources.count > 0
                && obj.ReferenceEquals (sources.first, source)
            then
                sources.cursor <- 1
            else
                sources.Add (this :> IComputation, source)
#else
            sources.Add (this :> IComputation, source)
#endif

        member _.MovedIn(slot, handle) =
            sources.MovedIn (slot, handle)

        member _.HasReadSlot slot =
            slot < sources.Cursor

        member this.MarkDirty() =
            if not disposed then
                freshness <- Freshness.Dirty
                this.Enqueue ()

        member this.MarkCheck() =
            if not disposed then
                if freshness = Freshness.Clean then
                    freshness <- Freshness.Check

                this.Enqueue ()

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    member private this.CheckActiveSource(i: int) =
        if freshness = Freshness.Check then
            let source = sources.SourceAt i

            if source.IsStale && source.IsActive then
                (this :> IComputation).MarkDirty()

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    member private this.ResolveCheckAgain() =
        let mutable again = sources.HasStaleSource ()

        while again do
            let before = graph.StaleTransitions
            let mutable i = 0

            while freshness = Freshness.Check && i < sources.Count do
                sources.RefreshSourceAt i

                if graph.ActiveSkips <> 0 then
                    this.CheckActiveSource i

                i <- i + 1

            again <-
                freshness = Freshness.Check
                && graph.StaleTransitions <> before
                && sources.HasStaleSource ()

    interface IScheduled with
        member this.Execute() =
            if disposed then
                queued <- false
            else
                if freshness = Freshness.Check then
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
                        && graph.StaleTransitions <> before
                    then
                        this.ResolveCheckAgain ()

                    Tracer.CheckResolved (graph, id, (freshness = Freshness.Dirty))

                    if freshness = Freshness.Check then
                        freshness <- Freshness.Clean

                queued <- false
                let mutable capturedNow = Double.NaN

                if freshness = Freshness.Dirty then
                    capturedNow <- this.Capture ()

                if hasCandidate then
                    let now =
                        if Double.IsNaN capturedNow then
                            clock.NowMilliseconds
                        else
                            capturedNow

                    if (now - windowStart) >= milliseconds then
                        let next = candidate
                        this.ClearCandidate false

                        if mode = TimedMode.Both then
                            windowStart <- now

                        this.Admit next
                        Tracer.TimedState (graph, id, clock, this)
                    elif not armed then
                        this.Arm now

    interface IScopeHost with
        member _.CanOwn = false

        member _.Scope =
            violated <- true
            raise (InvalidOperationException (ScopeMessages.forMode ScopeMode.Pure))

    interface IOwned with
        member this.Release() =
            link <- Platform.nil ()
            this.Dispose ()

    /// <summary>The graph that owns this value.</summary>
    member _.Graph = graph
    /// <summary>The published state, independent of a held candidate's state.</summary>
    member _.Status = status
    /// <summary>The number of source captures, including failed and pending captures.</summary>
    member _.Runs = runs
    /// <summary>The last published value, read in <c>O(1)</c> without tracking or raising its pending or failed state.</summary>
    member _.Peek = value
    /// <summary>The source responsible for the published failure, or null when no failure is published.</summary>
    member _.ErrorOrigin = Failure.OriginOf failure

    member inline internal _.Failure = failure

    /// <summary>Tracks and reads the published value in <c>O(1)</c>; raises when that state is pending or failed.</summary>
#if FABLE_COMPILER
    member this.Value =
        graph.Track (this :> ISource)

        if StatusBits.isUnready status then
            if StatusBits.isPending status then
                raise (graph.NotReady (this :> INode))

            graph.Raise failure

        value
#else
    member this.Value = this.GetFast ()

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)>]
    member private this.GetFast() : 'T =
        graph.Track (this :> ISource)

        if StatusBits.isUnready status then
            this.RaiseUnready ()
        else
            value

    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
    member private this.RaiseUnready() : 'T =
        if StatusBits.isPending status then
            raise (graph.NotReady (this :> INode))

        graph.Raise failure
        value
#endif

    /// <summary>Tracks and returns the published <c>Ready</c>, <c>Pending</c>, or <c>Failed</c> state in <c>O(1)</c>.</summary>
    member this.TryValue =
        graph.Track (this :> ISource)

        if StatusBits.isUnready status then
            if StatusBits.isPending status then
                Pending
            else
                Failed failure.Error
        else
            Ready value

    /// <summary>Detaches dependencies, disposes the timer, and releases ownership in <c>O(sources)</c>. Idempotent.</summary>
    member this.Dispose() =
        graph.Entered (
            "Disposing a node",
            fun () ->
                if not disposed then
                    disposed <- true
                    this.Cancel ()

                    if not (Platform.isNull (box timer)) then
                        timer.Dispose ()

                    sources.Clear (this :> IComputation)

                    if not (Platform.isNull link) then
                        link.Detach ()
                        link <- null

                    Tracer.NodeDispose (graph, id)
                    Tracer.TimedState (graph, id, clock, this)
        )

    interface IDisposable with
        member this.Dispose() =
            this.Dispose ()

    interface IReactive<'T> with
        member _.Graph = graph

        member this.ReadTracked() =
            this.Value

    interface ITryReactive<'T> with
        member this.ReadTryTracked() =
            this.TryValue

#if RANVIER_TRACE
    interface ITimedTrace with
        member _.TimingGraph = box graph

        member _.Timing =
            let log = ((box graph) :?> ITraced).TraceLog
            let struct (capture, _) = log.TimedCapture id

            let now = clock.NowMilliseconds

            let windowOpen =
                not disposed
                && (hasCandidate
                    || (mode = TimedMode.First || mode = TimedMode.Both)
                       && (now - windowStart) < milliseconds)

            {
                Mode =
                    match mode with
                    | TimedMode.First -> "throttleFirst"
                    | TimedMode.Last -> "throttleLast"
                    | TimedMode.Both -> "throttle"
                    | _ -> "debounce"
                CapturedStatus = captureStatus
                PublishedStatus = status
                WindowOpen = windowOpen
                RemainingMilliseconds =
                    if windowOpen then
                        max 0. (milliseconds - (now - windowStart))
                    else
                        0.
                WinningCapture = if hasCandidate then capture else log.TimedWinner id
            }
#endif

[<Sealed>]
type internal TimedAdapter<'T>(src: Timed<'T>) =
    inherit CombinatorSource<'T>()

    override _.Graph = src.Graph
    override _.Source = src :> ISource
    override _.Node = src :> INode
    override _.RefreshAndCheckStale(_n: MemoNode) = ()
    override _.MarkStaleAfterPreRefresh(_n: MemoNode) = ()
    override _.Status = src.Status
    override _.Peek = src.Peek
    override _.Failure = src.Failure
