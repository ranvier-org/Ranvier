namespace Ranvier

open System
open System.Collections.Generic

/// <summary>
/// Pending, error, initialization, and staleness bitflags of a reactive node.
/// </summary>
[<Flags>]
type Status =
    /// <summary>Ready and clean: neither pending, failed, uninitialized, nor stale.</summary>
    | None = 0uy
    /// <summary>Waiting on an asynchronous flight, stream, or upstream pending source.</summary>
    | Pending = (1uy <<< 0)
    /// <summary>Failed with an unhandled exception.</summary>
    | Error = (1uy <<< 1)
    /// <summary>Created and not yet evaluated or settled to a value.</summary>
    | Uninitialized = (1uy <<< 2)
    /// <summary>
    /// A computation whose sources changed after its last run: it re-runs, or confirms its value, on its next read or
    /// flush. Reading the flag runs nothing and records no dependency.
    /// </summary>
    | Stale = (1uy <<< 3)

/// <summary>
/// Options of a keyed projection.
/// </summary>
[<Flags>]
type ProjectionOptions =
    /// <summary>Default pass behaviour without transactional pre-creation of added rows.</summary>
    | None = 0
    /// <summary>
    /// A pass creates its added rows before it retires its removed rows. A factory failure fails the pass, and every
    /// row, item and key stays as the previous pass applied it.
    /// </summary>
    | CreateFirst = 1

/// <summary>
/// Whether the graph checks that mutation happens on the thread that owns it.
/// </summary>
type ThreadAffinity =
    /// <summary>Off-thread mutation raises <c>InvalidOperationException</c>.</summary>
    /// <remarks>Compares the caller's thread token against the owning thread at graph entry in <c>O(1)</c>.</remarks>
    | Guarded
    /// <summary>Skips thread-ownership checks; the caller guarantees single-threaded graph access (default under Fable).</summary>
    | Unchecked
    /// <summary>
    /// Any thread may enter the graph, one at a time, on the synchronisation context current at construction. An entry
    /// from another context raises, and an entry while another thread is inside the graph raises.
    /// </summary>
    /// <remarks>
    /// For a Blazor Server circuit, whose work items run on its context but on varying pool threads. Work posted
    /// by a thread outside the graph, settles included, is queued to the dispatcher. Under Fable it behaves as
    /// <c>Unchecked</c>.
    /// </remarks>
    | Serialised

    /// <summary>The case name.</summary>
    override this.ToString() =
        match this with
        | Guarded -> "Guarded"
        | Unchecked -> "Unchecked"
        | Serialised -> "Serialised"

/// <summary>What an async memo does when a source changes while a flight is in progress.</summary>
type FlightPolicy =
    /// <summary>
    /// Cancels the superseded flight's token, discards its result, and stays pending until the newest flight settles.
    /// </summary>
    | CancelPrevious
    /// <summary>
    /// Discards the superseded flight's result and stays pending until the newest flight settles.
    /// </summary>
    /// <remarks>Leaves the superseded flight's cancellation token uncancelled.</remarks>
    | KeepLatest
    /// <summary>
    /// Applies every flight's outcome, Ready or Failed, in start order, while later flights may still be in progress.
    /// </summary>
    /// <remarks>
    /// A new run makes the memo Pending until the next outcome is applied. While the newest run is suspended on a
    /// pending source, the memo stays Pending: a Ready outcome becomes the <c>Peek</c> value and a Failed outcome is discarded.
    /// </remarks>
    | Queue
    /// <summary>
    /// Lets the flight in progress finish, then runs the body once more against the current inputs. Every change during
    /// the flight folds into that one trailing run.
    /// </summary>
    /// <remarks>
    /// When a flight settles with a change owed, a <c>Ready</c> outcome updates <c>Peek</c> and <c>Previous</c>, a <c>Failed</c>
    /// outcome is discarded, and the memo stays <c>Pending</c> until the trailing run starts on its next read and settles.
    /// Without a change owed, outcomes apply as under <c>KeepLatest</c>.
    /// </remarks>
    | FinishCurrent
    /// <summary>
    /// Discards every change that arrives while a flight is in progress. The flight's outcome is applied as under
    /// <c>KeepLatest</c>, and the first change after it settles starts a flight.
    /// </summary>
    /// <remarks>
    /// Discarded changes leave the settled value current until a source changes again. Settling refreshes the memo's sources,
    /// so a stale memo source recomputes and an async source starts its flight, whose later settle triggers a new run.
    /// </remarks>
    | Drop
    /// <summary>
    /// Discards the changes that arrive while a flight is pending. A Ready outcome is applied as under <c>Drop</c>. A
    /// Failed outcome of a flight that discarded a change is replaced by one more run against the current inputs.
    /// </summary>
    /// <remarks>
    /// The memo stays Pending through the replacing run, which starts at the memo's next read and receives as its
    /// <c>Previous</c> the value published before the failed flight. Otherwise a Failed outcome is applied as under
    /// <c>KeepLatest</c>.
    /// </remarks>
    | DropWhilePending

    // AoT compat
    /// <summary>The case name.</summary>
    override this.ToString() =
        match this with
        | CancelPrevious -> "CancelPrevious"
        | KeepLatest -> "KeepLatest"
        | Queue -> "Queue"
        | FinishCurrent -> "FinishCurrent"
        | Drop -> "Drop"
        | DropWhilePending -> "DropWhilePending"

/// <summary>
/// Supplies typed cutoff comparers resolved once per node at construction.
/// </summary>
/// <remarks>
/// A comparer that throws during a computed node's cutoff fails the node with that exception (preserving its previous value
/// and bypassing a boundary's <c>recover</c>; <c>createEffectOn</c> records the error and skips <c>act</c>). A throwing
/// comparer on a signal write raises to the writer and leaves the signal's value unchanged.
/// </remarks>
type IEqualityPolicy =
    /// <summary>Returns the cutoff equality comparer for values of type <c>'T</c>, resolved once per node at construction.</summary>
    abstract Comparer<'T> : unit -> IEqualityComparer<'T>

/// <summary>
/// A participant in the dependency graph.
/// </summary>
type INode =
    /// <summary>Graph-local identifier assigned monotonically at node construction.</summary>
    abstract Id: int
    /// <summary>Current status flags, including <c>Stale</c>, read without running computations or recording dependencies.</summary>
    abstract Status: Status

// ~20% can be gained by using a preallocated exception which the CLR specially treats
// by injecting 0 frames. Unfortunately, we cannot register our own preallocated exception,
// and using a known preallocated exception is poor API.
/// <summary>
/// Raised by a tracked read of a pending source to unwind the reading computation and record <c>source</c> as its dependency.
/// </summary>
/// <remarks>Allocated per throw and caught by enclosing memos, effects, and suspense boundaries.</remarks>
exception NotReadyException of source: INode with
    // Does not prevent CLR from evaluating stack
    // override this.StackTrace = null
    /// <summary><c>NotReadyException</c>, then the source's <c>ToString</c> text, or <c>null</c>.</summary>
    override this.Message =
        match box this.source with
        | null -> "NotReadyException null"
        | source -> "NotReadyException " + source.ToString ()


/// <summary>
/// Wakes the graph when work arrives from another thread: <c>Post</c> receives a request to drain the graph's inbox.
/// </summary>
/// <remarks>
/// Work queued before a posted drain starts joins that drain without a second <c>Post</c>. Under <c>Guarded</c>, draining off
/// the owning thread raises <c>InvalidOperationException</c> and leaves work queued; under <c>Serialised</c>, every queued
/// item posts and a drain contended by another thread inside the graph defers to that thread's exit.
/// </remarks>
type IGraphDispatcher =
    /// <summary>Schedules <c>drain</c> to run on the graph's owning thread or synchronisation context.</summary>
    abstract Post: drain: Action -> unit

/// <summary>
/// Drains the graph's inbox synchronously on the calling thread inside <c>Post</c>.
/// </summary>
/// <remarks>
/// Safe only when every caller already runs on one thread (such as Fable, or single-threaded test harnesses using
/// <c>ThreadAffinity.Unchecked</c>). Off-thread posts under <c>ThreadAffinity.Guarded</c> raise immediately.
/// </remarks>
type ImmediateDispatcher() =
    interface IGraphDispatcher with
        member _.Post drain =
            drain.Invoke ()

/// <summary>
/// Queues off-thread work in the graph's inbox without scheduling automatic drains.
/// </summary>
/// <remarks>
/// Default on .NET threads without a <c>SynchronizationContext</c>. Queued settles, posts, and dispatches take effect when
/// the owning thread calls <c>Graph.Pump()</c>.
/// </remarks>
type ManualDispatcher() =
    interface IGraphDispatcher with
        member _.Post _ = ()

#if FABLE_COMPILER
type internal ReferenceComparerBase() = class end
#endif

/// <summary>
/// Reference identity, for reference types only.
/// </summary>
/// <remarks>
/// <c>box</c> here is a representation-preserving cast, not an allocation: this is
/// only ever instantiated at types that are already pointers.
/// </remarks>
type internal ReferenceComparer<'T>() =
#if FABLE_COMPILER
    inherit ReferenceComparerBase()
#endif
    interface IEqualityComparer<'T> with
        member _.Equals(x, y) =
            Object.ReferenceEquals (box x, box y)

        member _.GetHashCode(x) =
            LanguagePrimitives.PhysicalHash (box x)

/// <summary>IEEE 754 <c>float</c> equality (<c>=</c>) matching JavaScript <c>===</c>.</summary>
/// <remarks>
/// Propagates <c>nan</c> writes (<c>nan = nan</c> is false) and equates <c>-0.0</c> with <c>0.0</c> on both targets.
/// </remarks>
type internal DoubleIeeeComparer() =
    interface IEqualityComparer<float> with
        member _.Equals(x, y) = x = y

        member _.GetHashCode(x) =
            x.GetHashCode ()

/// <summary>
/// <c>DoubleIeeeComparer</c> at single precision.
/// </summary>
type internal SingleIeeeComparer() =
    interface IEqualityComparer<float32> with
        member _.Equals(x, y) = x = y

        member _.GetHashCode(x) =
            x.GetHashCode ()

/// <summary>
/// Which comparer <c>JsIdentityPolicy</c> hands out, chosen once per closed type.
/// </summary>
/// <remarks>
/// Whole conditional bindings rather than an <c>#if</c> inside the expression: the
/// latter is not something fantomas can parse.
/// </remarks>
module internal ComparerResolution =
#if FABLE_COMPILER
    /// <summary>
    /// <c>===</c> at every type: value comparison at a primitive, reference comparison at every other.
    /// </summary>
    /// <remarks>
    /// Differs from the .NET binding at value types that compile to objects: structs, struct tuples,
    /// <c>DateTime</c>, <c>decimal</c> and <c>KeyValuePair</c> compare by reference. <c>Some x</c> erases to
    /// <c>x</c> and compares as <c>x</c> does.
    /// </remarks>
    let resolve<'T> () : IEqualityComparer<'T> =
        ReferenceComparer<'T>() :> IEqualityComparer<'T>
#else
    /// <summary>
    /// <c>===</c> at primitives, strings and reference types; value comparison at every other value type.
    /// </summary>
    let resolve<'T> () : IEqualityComparer<'T> =
        // The two casts run once per closed type, not per write: this is called
        // from a static field initialiser on a generic type.
        if typeof<'T> = typeof<float> then
            box (DoubleIeeeComparer ()) :?> IEqualityComparer<'T>
        elif typeof<'T> = typeof<float32> then
            box (SingleIeeeComparer ()) :?> IEqualityComparer<'T>
        elif
            typeof<'T>.IsValueType
            || typeof<'T> = typeof<string>
        then
            EqualityComparer<'T>.Default
        else
            ReferenceComparer<'T>() :> IEqualityComparer<'T>
#endif

/// <summary>
/// Resolved once per closed type. A static field on a generic type is
/// initialised per instantiation, so the <c>typeof</c> test runs once for <c>int</c>,
/// once for <c>string</c>, and never again.
/// </summary>
type internal JsComparer<'T>() =
    static member val Instance: IEqualityComparer<'T> = ComparerResolution.resolve<'T>()

/// <summary>
/// Cutoff equality matching JavaScript <c>===</c>: primitives and strings compare by value (IEEE 754 for floats),
/// and reference types compare by reference.
/// </summary>
/// <remarks>
/// On .NET every value type compares by value; under Fable a value type compiled as a JavaScript object compares by reference.
/// </remarks>
type JsIdentityPolicy() =
    interface IEqualityPolicy with
        member _.Comparer<'T>() =
            JsComparer<'T>.Instance

/// <summary>
/// Structural cutoff equality using <c>EqualityComparer&lt;'T&gt;.Default</c> for all types.
/// </summary>
/// <remarks>
/// Compares records, unions, and collections deeply on every write. Cuts off <c>nan</c> over <c>nan</c> on .NET and propagates it under Fable.
/// </remarks>
type StructuralPolicy() =
    interface IEqualityPolicy with
        member _.Comparer<'T>() =
            EqualityComparer<'T>.Default

/// <summary>The input site a journal entry records.</summary>
[<RequireQualifiedAccess>]
type JournalEntryKind =
    /// <summary>An external write to a signal.</summary>
    | Write
    /// <summary>A value published by an async source.</summary>
    | Settle
    /// <summary>A failure published by an async source.</summary>
    | Fail
    /// <summary>A message dispatched to a journaled MVU loop.</summary>
    | Message
    /// <summary>The end of a flush pass that followed at least one recorded entry.</summary>
    | Flush
    /// <summary>
    /// The setup work of the graph: the async works it started before its first input. Recorded with <c>Seq</c> 0, ahead
    /// of the first entry, when the graph started such work.
    /// </summary>
    /// <remarks>
    /// The payload is encoded by the <c>setup</c> codec, version 1. Its data lists the works in start order, separated
    /// by <c>", "</c>: <c>effect</c> for an effect's run and <c>work</c> for other work, each followed by the quoted
    /// application key it was named after by <c>Journal.name</c>, such as an <c>Mvu</c>'s key for its initial commands.
    /// </remarks>
    | Setup

    // AoT compat
    /// <summary>The case name.</summary>
    override this.ToString() =
        match this with
        | JournalEntryKind.Write -> "Write"
        | JournalEntryKind.Settle -> "Settle"
        | JournalEntryKind.Fail -> "Fail"
        | JournalEntryKind.Message -> "Message"
        | JournalEntryKind.Flush -> "Flush"
        | JournalEntryKind.Setup -> "Setup"

/// <summary>The value a journal entry carries.</summary>
[<RequireQualifiedAccess>]
type JournalPayload =
    /// <summary>The payload of a <c>Flush</c> entry.</summary>
    | Empty
    /// <summary>The value as <c>data</c>, encoded by the codec named <c>codec</c> at <c>version</c>.</summary>
    | Encoded of codec: string * version: int * data: string
    /// <summary>
    /// A value of <c>payloadType</c> written to an unkeyed node, or one its codec failed to encode. Replay fails on it.
    /// </summary>
    | NonReplayable of payloadType: string

    // AoT compat
    /// <summary>The case name and its fields.</summary>
    override this.ToString() =
        match this with
        | JournalPayload.Empty -> "Empty"
        | JournalPayload.Encoded (codec, version, data) ->
            "Encoded ("
            + codec
            + ", "
            + string version
            + ", "
            + data
            + ")"
        | JournalPayload.NonReplayable payloadType -> "NonReplayable " + payloadType

/// <summary>Where a journaled input came from.</summary>
[<RequireQualifiedAccess>]
type JournalOrigin =
    /// <summary>From outside the graph's computations and the application's attributed async work.</summary>
    | External
    /// <summary>
    /// From the application's own async work: an <c>Mvu</c> command dispatch after its synchronous part, an input passed to
    /// <c>Journal.produce</c>, or, on .NET, an input in a continuation of an effect's body.
    /// </summary>
    /// <remarks>
    /// <c>started</c> is the <c>Seq</c> of the last non-<c>Flush</c> entry before the work started (0 before the first entry),
    /// and <c>index</c> is its 0-based position among works started after <c>started</c>. <c>call</c> is the 0-based index among
    /// that work's <c>Journal.produce</c> calls, <c>Mvu</c> command dispatches, or (.NET) async effect-continuation inputs.
    /// </remarks>
    | Produced of started: int * index: int * call: int

    // AoT compat
    /// <summary>The case name, followed by the work's <c>started</c>, <c>index</c> and <c>call</c> for <c>Produced</c>.</summary>
    override this.ToString() =
        match this with
        | JournalOrigin.External -> "External"
        | JournalOrigin.Produced (started, index, call) ->
            "Produced ("
            + string started
            + ", "
            + string index
            + ", "
            + string call
            + ")"

/// <summary>One input to a graph, in the order the graph thread observed it.</summary>
type JournalEntry =
    {
        /// <summary>The entry format version, 3.</summary>
        Schema: int

        /// <summary>The <c>Stream</c> of the journal that recorded the entry.</summary>
        Stream: string

        /// <summary>
        /// The 1-based position of the entry in its graph's journal, or 0 for the <c>Setup</c> entry. A replay of the
        /// entries after a position needs the <c>Setup</c> entry too when they hold an input of setup work.
        /// </summary>
        Seq: int

        /// <summary>The input site or boundary recorded by this entry.</summary>
        Kind: JournalEntryKind

        /// <summary>
        /// The application key of the input node; <c>None</c> for an unkeyed node, for <c>Flush</c> and for <c>Setup</c>.
        /// </summary>
        Key: string option

        /// <summary>The runtime type name of the value; empty for <c>Flush</c>, and <c>setup</c> for <c>Setup</c>.</summary>
        PayloadType: string

        /// <summary>The encoded value, empty marker, or non-replayable type record carried by this entry.</summary>
        Payload: JournalPayload

        /// <summary><c>External</c> for <c>Flush</c> and <c>Setup</c>.</summary>
        Origin: JournalOrigin
    }

/// <summary>Receives a graph's external inputs as they happen, on the graph thread.</summary>
type IInputJournal =
    /// <summary>The stream name copied into every recorded entry.</summary>
    abstract Stream: string

    /// <summary>Stores <c>entry</c>. An exception raised here propagates to the input that produced the entry.</summary>
    abstract Record: entry: JournalEntry -> unit

/// <summary>How a journal replay treats the async inputs it reaches.</summary>
[<RequireQualifiedAccess>]
type ReplayMode =
    /// <summary>
    /// Reproduces the recorded run: every entry is applied, and async sources settle and fail with the recorded
    /// values. A re-run work's input is dropped while the replayed entries hold an unmatched <c>Produced</c> entry of
    /// the same work and call; its other inputs are live.
    /// </summary>
    | Diagnostic
    /// <summary>
    /// Re-enacts the recorded run: the <c>External</c> entries are applied, and the <c>Produced</c> entries are skipped.
    /// The application's async work runs again and produces them.
    /// </summary>
    | Reenact

    // AoT compat
    /// <summary>The case name.</summary>
    override this.ToString() =
        match this with
        | ReplayMode.Diagnostic -> "Diagnostic"
        | ReplayMode.Reenact -> "Reenact"

/// <summary>
/// Construction-time configuration for a <see cref="T:Ranvier.Graph"/>.
/// </summary>
type GraphOptions =
    {
        /// <summary>
        /// Cutoff equality policy used by signals, memos, and row derivations unless overridden per node.
        /// </summary>
        Equality: IEqualityPolicy

        /// <summary>
        /// What an async memo does when a source changes
        /// while a flight/compute is in progress.
        /// </summary>
        FlightPolicy: FlightPolicy

        /// <summary>
        /// Whether the graph guards mutation on its owning thread.
        /// </summary>
        ThreadAffinity: ThreadAffinity

        /// <summary>
        /// <c>None</c> lets the graph choose between the ambient synchronisation context
        /// or the given manual pump otherwise.
        /// </summary>
        Dispatcher: IGraphDispatcher option

        /// <summary>
        /// The journal recording the graph's external inputs: signal writes, async-source settles and failures,
        /// journaled messages and flush boundaries. <c>None</c> records nothing.
        /// </summary>
        Journal: IInputJournal option
    }

    /// <summary>
    /// Default options: <c>JsIdentityPolicy</c>, <c>FlightPolicy.CancelPrevious</c>, <c>ThreadAffinity.Guarded</c>,
    /// ambient dispatcher, and no journal.
    /// </summary>
    static member Default =
        {
            Equality = JsIdentityPolicy ()
            FlightPolicy = CancelPrevious
            ThreadAffinity = Guarded
            Dispatcher = None
            Journal = None
        }

    /// <summary>These options, with <c>equality</c> deciding when a value has moved.</summary>
    member this.WithEquality(equality: IEqualityPolicy) =
        { this with Equality = equality }

    /// <summary>These options, with <c>policy</c> deciding what a change during a flight does.</summary>
    member this.WithFlightPolicy(policy: FlightPolicy) =
        { this with FlightPolicy = policy }

    /// <summary>These options, with <c>affinity</c> deciding how a call off the graph's thread is treated.</summary>
    member this.WithThreadAffinity(affinity: ThreadAffinity) =
        { this with ThreadAffinity = affinity }

    /// <summary>These options, with <c>dispatcher</c> draining the graph's inbox.</summary>
    member this.WithDispatcher(dispatcher: IGraphDispatcher) =
        { this with
            Dispatcher = Some dispatcher
        }

    /// <summary>These options, with <c>journal</c> recording the graph's external inputs.</summary>
    member this.WithJournal(journal: IInputJournal) =
        { this with Journal = Some journal }

    // AoT compat
    /// <summary>The record's fields, one per line, in F# record syntax.</summary>
    override this.ToString() =
        let text (value: obj) =
            match value with
            | null -> "null"
            | value -> value.ToString ()

        let dispatcher =
            match this.Dispatcher with
            | Some dispatcher -> "Some " + text dispatcher
            | None -> "None"

        let journal =
            match this.Journal with
            | Some journal -> "Some " + text journal
            | None -> "None"

        "{ Equality = "
        + text this.Equality
        + "\n  FlightPolicy = "
        + this.FlightPolicy.ToString ()
        + "\n  ThreadAffinity = "
        + this.ThreadAffinity.ToString ()
        + "\n  Dispatcher = "
        + dispatcher
        + "\n  Journal = "
        + journal
        + " }"

/// <summary>
/// Non-throwing result of reading a reactive node: ready value, pending state, or captured exception.
/// </summary>
[<Struct; NoComparison>]
type Reading<'T> =
    /// <summary>The node holds a settled value.</summary>
    | Ready of value: 'T
    /// <summary>The node is waiting on an asynchronous source, flight, or stream.</summary>
    | Pending
    /// <summary>The node failed. <c>error</c> is a non-null exception on both targets.</summary>
    | Failed of error: exn

    // AoT compat
    /// <summary>The case name and its payload.</summary>
    override this.ToString() =
        let text (value: obj) =
            match value with
            | null -> "null"
            | :? string as s -> "\"" + s + "\""
            | value -> string value

        match this with
        | Ready value ->
            let payload = text (box value)

            if
                payload.Contains " "
                && "([{\"".IndexOf payload[0] < 0
            then
                "Ready (" + payload + ")"
            else
                "Ready " + payload
        | Pending -> "Pending"
        | Failed error -> "Failed " + text error

#if !FABLE_COMPILER
    /// <summary>True with the value when the reading is <c>Ready</c>.</summary>
    member this.TryGetValue([<System.Runtime.InteropServices.Out>] value: byref<'T>) : bool =
        match this with
        | Ready ready ->
            value <- ready
            true
        | _ ->
            value <- Unchecked.defaultof<'T>
            false

    /// <summary>True with the error when the reading is <c>Failed</c>.</summary>
    member this.TryGetError([<System.Runtime.InteropServices.Out>] error: byref<exn>) : bool =
        match this with
        | Failed failed ->
            error <- failed
            true
        | _ ->
            error <- null
            false
#endif

module internal TestAccess =
    [<assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Ranvier.Tests")>]
    [<assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Ranvier.Tests.Fable")>]
    [<assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Ranvier.Benchmarks")>]
    [<assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Ranvier.Counters")>]
    [<assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Ranvier.Query")>]
    [<assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Ranvier.Elmish")>]
    [<assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Ranvier.CSharp")>]
    do ()
