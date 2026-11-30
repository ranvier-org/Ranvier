namespace Ranvier

open System
open System.Collections.Generic
open System.Threading
open System.Threading.Tasks

#if FABLE_COMPILER
open Fable.Core
#else
open System.Collections.Concurrent
#endif

/// <summary>Primitive implementations that differ between .NET and JavaScript.</summary>
/// <remarks><c>PlatformDispatcher.fs</c> holds the <c>SynchronizationContext</c> dispatcher in a separate file.</remarks>
module internal Platform =
    /// <summary>
    /// <c>true</c> for <c>null</c>, and under Fable also for <c>undefined</c>; the same
    /// result as FSharp.Core's <c>isNull</c>. Under Fable it compiles to an inline
    /// <c>value == null</c> instead of a call to fable-library's <c>Operators_IsNull</c>.
    /// </summary>
#if FABLE_COMPILER
    [<Emit("$0 == null")>]
    let isNull (value: 'T when 'T: null) : bool =
        nativeOnly

    /// <summary>Literal JavaScript <c>null</c>, avoiding fable-library's <c>defaultOf()</c> call on hot paths.</summary>
    [<Emit("null")>]
    let nil<'T when 'T: not struct> () : 'T = jsNative

    /// <summary>Uninitialized slot placeholder (<c>null</c> under Fable, <c>Unchecked.defaultof</c> on .NET).</summary>
    [<Emit("null")>]
    let zero<'T> () : 'T = jsNative

    /// <summary>Unbounded JavaScript <c>BigInt</c> addition without 64-bit wrapping or <c>fable-library</c> call overhead.</summary>
    [<Emit("$0 + $1")>]
    let bigAdd (a: int64) (b: int64) : int64 =
        nativeOnly

    /// <summary>Unbounded JavaScript <c>BigInt</c> subtraction without <c>fable-library</c> call overhead.</summary>
    [<Emit("$0 - $1")>]
    let bigSub (a: int64) (b: int64) : int64 =
        nativeOnly

    /// <summary>Direct JavaScript <c>BigInt</c> greater-than without <c>fable-library</c> <c>compare</c> call overhead.</summary>
    [<Emit("$0 > $1")>]
    let bigGt (a: int64) (b: int64) : bool =
        nativeOnly
#else
    let inline isNull (value: 'T when 'T: null) =
        Operators.isNull value

    /// <summary>Null reference for <c>'T</c>; compiles to <c>ldnull</c> on .NET.</summary>
    let inline nil<'T when 'T: not struct> () : 'T =
        Unchecked.defaultof<'T>

    /// <summary>Default slot placeholder for <c>'T</c>.</summary>
    let inline zero<'T> () : 'T =
        Unchecked.defaultof<'T>
#endif

    /// <summary>
    /// Reinterprets <c>value</c> as <c>'T</c> without a type check. The caller guarantees the runtime type: a tag stored
    /// beside the reference says what it is. <c>Unsafe.As</c> on .NET 8 and later, a checked <c>unbox</c> elsewhere.
    /// </summary>
#if FABLE_COMPILER
    let inline fastCast<'T when 'T: not struct> (value: obj) : 'T =
        unbox<'T> value
#else
#if NET8_0_OR_GREATER
    let inline fastCast<'T when 'T: not struct> (value: obj) : 'T =
        System.Runtime.CompilerServices.Unsafe.As<'T> value
#else
    let inline fastCast<'T when 'T: not struct> (value: obj) : 'T =
        unbox<'T> value
#endif
#endif

    /// <summary>
    /// The runtime type name of <c>value</c>: <c>"null"</c> for null, the CLR full name on .NET, and under Fable the
    /// constructor name of an object or the <c>typeof</c> of a primitive.
    /// </summary>
#if FABLE_COMPILER
    [<Emit("($0 == null ? 'null' : (typeof $0 === 'object' ? (($0.constructor && $0.constructor.name) || 'object') : typeof $0))")>]
    let typeName (value: obj) : string =
        nativeOnly

    /// <summary>True when <c>value</c> is a non-null instance of the exact JavaScript class of <c>exemplar</c> (excluding subclasses).</summary>
    [<Emit("($0 != null && Object.getPrototypeOf($0) === Object.getPrototypeOf($1))")>]
    let sameExactClass (value: obj) (exemplar: obj) : bool =
        nativeOnly
#else
    let typeName (value: obj) : string =
        match value with
        | null -> "null"
        | value -> value.GetType().FullName
#endif

#if FABLE_COMPILER
    /// <summary>
    /// Constant under Fable. With one thread the comparison is always true,
    /// which is exactly what <c>ThreadAffinity.Guarded</c> should conclude there.
    /// </summary>
    let inline currentThreadId () = 0
#else
    /// <summary>
    /// The calling thread's id, used only to compare a caller against the
    /// thread that constructed the graph.
    /// </summary>
    let inline currentThreadId () =
        Environment.CurrentManagedThreadId
#endif

    /// <summary>
    /// A task that has already finished, used as the seed of the queue a
    /// <c>FlightPolicy.Queue</c> node chains onto.
    /// </summary>
    let completedTask: Task =
#if FABLE_COMPILER
        // Fable's `Task` is a `Promise` with a five-function surface that does not
        // include `CompletedTask`, so this resolves one instead.
        Task.FromResult () :> Task
#else
        Task.CompletedTask
#endif

    /// <summary>
    /// Disposes a <c>CancellationTokenRegistration</c>; a no-op on <c>Unchecked.defaultof</c> under both runtimes.
    /// </summary>
#if FABLE_COMPILER
    let inline disposeRegistration (reg: CancellationTokenRegistration) =
        if not (isNull (box reg)) then
            (reg :> IDisposable).Dispose()
#else
    let inline disposeRegistration (reg: CancellationTokenRegistration) =
        reg.Dispose ()
#endif

    /// <summary>
    /// How a flight ended.
    /// </summary>
    [<Struct; NoComparison; NoEquality>]
    type FlightOutcome<'T> =
        | Completed of value: 'T
        /// <summary>
        /// The exception the body threw, without its transport wrapper.
        /// </summary>
        | Faulted of error: exn
        /// <summary>
        /// The flight was cancelled. Under Fable, a rejection carrying fable-library's
        /// <c>OperationCanceledException</c>.
        /// </summary>
        | Canceled of reason: exn

#if FABLE_COMPILER
    [<Emit("$0.then($1, $2)")>]
    let private thenBoth (task: Task<'T>) (onValue: 'T -> 'U) (onReason: exn -> 'U) : Task<'U> = jsNative

    [<Emit("$0.then($1)")>]
    let private thenValue (task: Task<'T>) (onValue: 'T -> Task) : Task = jsNative

    [<Emit("$0.then($1, $1)")>]
    let private thenEither (tail: Task) (next: unit -> Task) : Task = jsNative

    [<Emit("String($0)")>]
    let private jsString (value: obj) : string = jsNative

    /// <summary>
    /// True when <c>value</c> is an object carrying a member called <c>name</c>. Stands in for an interface type
    /// test, which Fable compiles to false; interface members compile to plain members of that name.
    /// </summary>
    [<Emit("($0 != null && typeof $0 === 'object' && $1 in $0)")>]
    let hasMember (value: obj) (name: string) : bool = jsNative

    /// <summary>
    /// True when <c>value</c> is a number with an integral value in the 32-bit signed range. Stands in for an
    /// <c>int</c> type test, which Fable compiles to the same <c>typeof</c> check as a <c>float</c> type test.
    /// </summary>
    [<Emit("(typeof $0 === 'number' && ($0 | 0) === $0)")>]
    let isInt32 (value: obj) : bool = jsNative

    /// <summary>
    /// Sets the <c>InnerException</c> of <c>error</c> to <c>inner</c>. Fable's exception types take no inner
    /// exception in their constructors.
    /// </summary>
    [<Emit("$0.innerException = $1")>]
    let setInner (error: exn) (inner: exn) : unit = jsNative

    /// <summary>
    /// The outcome of a rejection. A reason that is not an exception fails with one whose
    /// message is the reason as a string.
    /// </summary>
    let private rejected<'T> (reason: exn) : FlightOutcome<'T> =
        match box reason with
        | null -> FlightOutcome.Faulted (Exception "The flight was rejected without a reason.")
        | :? OperationCanceledException -> FlightOutcome.Canceled reason
        | :? exn -> FlightOutcome.Faulted reason
        | other -> FlightOutcome.Faulted (Exception (jsString other))

    /// <summary>Returns <c>error</c>: under Fable, every flight outcome holds its exception.</summary>
    let inline reasonOf (error: exn) : exn = error
#else
    /// <summary>The exception a cancelled task throws when awaited.</summary>
    let private cancellation (t: Task) : exn =
        try
            t.GetAwaiter().GetResult()
            OperationCanceledException () :> exn
        with ex ->
            ex

    let internal settledOutcome (t: Task<'T>) =
        if t.IsCanceled then
            FlightOutcome.Canceled (cancellation t)
        elif t.IsFaulted then
            FlightOutcome.Faulted (t.Exception.GetBaseException ())
        else
            FlightOutcome.Completed t.Result

    let internal settledUnitOutcome (t: Task) =
        if t.IsCanceled then
            FlightOutcome.Canceled (cancellation t)
        elif t.IsFaulted then
            FlightOutcome.Faulted (t.Exception.GetBaseException ())
        else
            FlightOutcome.Completed ()

    /// <summary>
    /// The placeholder reason of a cancelled flight. <c>reasonOf</c> replaces it with the exception the task throws
    /// when awaited.
    /// </summary>
    [<Sealed>]
    type private DeferredCancellation(task: Task) =
        inherit OperationCanceledException(null: string)
        member _.Task = task

    /// <summary>
    /// The outcome of the settled task <c>t</c>, as <c>settledOutcome</c> returns it, except that a cancellation
    /// carries a placeholder. <c>reasonOf</c> turns the placeholder into the exception the task throws when awaited.
    /// </summary>
    let internal deferredOutcome (t: Task<'T>) =
        if t.IsCanceled then
            FlightOutcome.Canceled (DeferredCancellation t)
        elif t.IsFaulted then
            FlightOutcome.Faulted (t.Exception.GetBaseException ())
        else
            FlightOutcome.Completed t.Result

    /// <summary>
    /// The exception a flight outcome's <c>error</c> stands for: for the placeholder of a <c>deferredOutcome</c>, the
    /// exception the cancelled task throws when awaited; otherwise <c>error</c>.
    /// </summary>
    let reasonOf (error: exn) : exn =
        match error with
        | :? DeferredCancellation as deferred -> cancellation deferred.Task
        | _ -> error

    let private invokeUnitSettled =
        Action<Task, obj>(fun t s -> (s :?> (FlightOutcome<unit> -> unit)) (settledUnitOutcome t))

    let private invokeAfter =
        Func<Task, obj, Task>(fun _ s -> (s :?> (unit -> Task)) ())

    /// <summary>Typed receiver notified when an async flight task completes, without allocating a closure.</summary>
    /// <remarks>The outcome is a <c>deferredOutcome</c>: pass a cancellation's reason through <c>reasonOf</c>.</remarks>
    type internal ISettledWaiter<'T> =
        abstract OnSettled: outcome: FlightOutcome<'T> * gen: int * seqNum: int -> unit

    /// <summary>Typed receiver notified when a unit stream task completes, without allocating a closure.</summary>
    type internal IDoneWaiter =
        abstract OnDone: outcome: FlightOutcome<unit> * gen: int -> unit

    [<Sealed>]
    type private FlightSettledWaiter<'T>(waiter: ISettledWaiter<'T>, gen: int, seqNum: int) =
        member _.Run(task: Task<'T>) =
            waiter.OnSettled (deferredOutcome task, gen, seqNum)

    [<Sealed>]
    type private StreamDoneWaiter(waiter: IDoneWaiter, gen: int) =
        member _.Run(task: Task) =
            waiter.OnDone (settledUnitOutcome task, gen)

    let private invokeDoneWaiter =
        Action<Task, obj>(fun t s -> (s :?> StreamDoneWaiter).Run t)

    [<Sealed>]
    type private SettledContinuation<'T>() =
        static member val InvokeSettled = Action<Task<'T>, obj>(fun t s -> (s :?> (FlightOutcome<'T> -> unit)) (settledOutcome t))

        static member val InvokeWaiter = Action<Task<'T>, obj>(fun t s -> (s :?> FlightSettledWaiter<'T>).Run t)

        static member val Outcome = Func<Task<'T>, FlightOutcome<'T>>(settledOutcome)

        static member val Apply = Func<Task<FlightOutcome<'T>>, obj, Task>(fun t s -> (s :?> (FlightOutcome<'T> -> Task)) t.Result)

    /// <summary>
    /// Attaches <c>waiter</c> to <c>flight</c> via a fault-containing, scheduler-neutral synchronous continuation.
    /// </summary>
    let attachSettled (flight: Task<'T>) (waiter: ISettledWaiter<'T>) (gen: int) (seqNum: int) : unit =
        let w = FlightSettledWaiter<'T>(waiter, gen, seqNum)

        flight.ContinueWith (
            SettledContinuation<'T>.InvokeWaiter,
            box w,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        )
        |> ignore

    /// <summary>
    /// Attaches <c>waiter</c> to <c>work</c> via a fault-containing, scheduler-neutral synchronous continuation.
    /// </summary>
    let attachDone (work: Task) (waiter: IDoneWaiter) (gen: int) : unit =
        let w = StreamDoneWaiter (waiter, gen)

        work.ContinueWith (invokeDoneWaiter, box w, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default)
        |> ignore
#endif

    /// <summary>
    /// Calls <c>settle</c> with the outcome of <c>flight</c>: inline on the completing thread
    /// on .NET, on a microtask under Fable. The returned task completes when
    /// <c>settle</c> returns.
    /// </summary>
    let whenSettled (flight: Task<'T>) (settle: FlightOutcome<'T> -> unit) : Task =
#if FABLE_COMPILER
        thenBoth flight (fun v -> settle (FlightOutcome.Completed v)) (fun reason -> settle (rejected reason))
#else
        if flight.IsCompleted then
            settle (settledOutcome flight)
            completedTask
        else
            flight.ContinueWith (
                SettledContinuation<'T>.InvokeSettled,
                box settle,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            )
#endif

    /// <summary>
    /// Calls <c>settle</c> with the outcome of <c>work</c>: inline on the completing thread on .NET, on a microtask
    /// under Fable. Observes <c>work</c> at once, so a rejection is handled.
    /// </summary>
    let whenDone (work: Task) (settle: FlightOutcome<unit> -> unit) : unit =
#if FABLE_COMPILER
        thenBoth (unbox<Task<unit>> work) (fun _ -> settle (FlightOutcome.Completed ())) (fun reason -> settle (rejected reason))
        |> ignore
#else
        if work.IsCompleted then
            settle (settledUnitOutcome work)
        else
            work.ContinueWith (
                invokeUnitSettled,
                box settle,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            )
            |> ignore
#endif

    /// <summary>
    /// The outcome of <c>flight</c>, as a task that always completes successfully.
    /// Observes the flight at once, so a rejection is handled even when the
    /// outcome is read later.
    /// </summary>
    let outcomeOf (flight: Task<'T>) : Task<FlightOutcome<'T>> =
#if FABLE_COMPILER
        thenBoth flight FlightOutcome.Completed rejected
#else
        if flight.IsCompleted then
            Task.FromResult (settledOutcome flight)
        else
            flight.ContinueWith (SettledContinuation<'T>.Outcome, TaskContinuationOptions.ExecuteSynchronously)
#endif

    /// <summary>
    /// Calls <c>settle</c> with <c>outcome</c> once it is available. The returned task completes when the task
    /// <c>settle</c> returns has completed.
    /// </summary>
    let apply (outcome: Task<FlightOutcome<'T>>) (settle: FlightOutcome<'T> -> Task) : Task =
#if FABLE_COMPILER
        thenValue outcome settle
#else
        outcome.ContinueWith(SettledContinuation<'T>.Apply, box settle, TaskContinuationOptions.ExecuteSynchronously).Unwrap()
#endif

    /// <summary>
    /// A task that completes once <c>tail</c> has completed in any state and the task
    /// <c>next</c> returns has completed.
    /// </summary>
    let after (tail: Task) (next: unit -> Task) : Task =
#if FABLE_COMPILER
        thenEither tail next
#else
        tail.ContinueWith(invokeAfter, box next, TaskContinuationOptions.ExecuteSynchronously).Unwrap()
#endif

#if FABLE_COMPILER
    /// <summary>A task completed by hand, once.</summary>
    type Deferred<'T> = { Task: Task<'T>; Resolve: 'T -> unit }

    [<Emit("new Promise($0)")>]
    let private promiseOf (executor: ('T -> unit) -> unit) : Task<'T> = jsNative

    /// <summary>A task that completes when <c>resolve</c> is called. Its awaiters resume on a later microtask.</summary>
    let deferred<'T> () : Deferred<'T> =
        let mutable resolver = Unchecked.defaultof<'T -> unit>
        let task = promiseOf (fun resolve -> resolver <- resolve)

        { Task = task; Resolve = resolver }

    /// <summary>The task a <c>Deferred</c> completes.</summary>
    let deferredTask (d: Deferred<'T>) : Task<'T> = d.Task

    /// <summary>Completes <c>d</c> with <c>value</c>. A second call has no effect.</summary>
    let resolve (d: Deferred<'T>) (value: 'T) =
        d.Resolve value
#else
    /// <summary>A task completed by hand, once.</summary>
    type Deferred<'T> = TaskCompletionSource<'T>

    /// <summary>
    /// A task that completes when <c>resolve</c> is called. Its awaiters resume on the thread pool, never inside
    /// <c>resolve</c>.
    /// </summary>
    let deferred<'T> () : Deferred<'T> =
        TaskCompletionSource<'T> TaskCreationOptions.RunContinuationsAsynchronously

    /// <summary>The task a <c>Deferred</c> completes.</summary>
    let deferredTask (d: Deferred<'T>) : Task<'T> = d.Task

    /// <summary>Completes <c>d</c> with <c>value</c>. A second call has no effect.</summary>
    let resolve (d: Deferred<'T>) (value: 'T) =
        d.TrySetResult value |> ignore
#endif

#if FABLE_COMPILER
    /// <summary>A task completed or faulted by hand, once.</summary>
    type Completion<'T> =
        {
            Task: Task<'T>
            Resolve: 'T -> unit
            Reject: exn -> unit
        }

    [<Emit("new Promise((resolve, reject) => $0(resolve, reject))")>]
    let private promiseWith (executor: ('T -> unit) -> (exn -> unit) -> unit) : Task<'T> = jsNative

    /// <summary>A task that completes or faults when <c>Resolve</c> or <c>Reject</c> is called. Awaiters resume on a later microtask.</summary>
    let completion<'T> () : Completion<'T> =
        let mutable resolver = Unchecked.defaultof<'T -> unit>
        let mutable rejecter = Unchecked.defaultof<exn -> unit>

        let task =
            promiseWith (fun resolve reject ->
                resolver <- resolve
                rejecter <- reject)

        {
            Task = task
            Resolve = resolver
            Reject = rejecter
        }
#else
    /// <summary>A task completed or faulted by hand, once.</summary>
    [<Struct; NoEquality; NoComparison>]
    type Completion<'T>(source: TaskCompletionSource<'T>) =
        member _.Task: Task<'T> = source.Task

        member _.Resolve(value: 'T) =
            source.TrySetResult value |> ignore

        member _.Reject(error: exn) =
            source.TrySetException error |> ignore

    /// <summary>
    /// A task that completes or faults when <c>Resolve</c> or <c>Reject</c> is called. Continuations run inline on the
    /// calling thread.
    /// </summary>
    let inline completion<'T> () : Completion<'T> =
        Completion<'T>(TaskCompletionSource<'T>())
#endif

    /// <summary>A task already completed with <c>value</c>.</summary>
    let completedWith (value: 'T) : Task<'T> =
        Task.FromResult value

#if !FABLE_COMPILER
    /// <summary>Detaches and restores graph tracking around flight continuations on .NET.</summary>
    type internal IContinuationHost =
        abstract EnterContinuation: frame: obj -> bool
        abstract LeaveContinuation: frame: obj -> unit

    /// <summary>The synchronous part of a flight body: live until the body returns.</summary>
    [<AllowNullLiteral; Sealed>]
    type private FlightFrame(host: IContinuationHost) =
        let mutable live = true

        member _.Live
            with get () = live
            and set v = live <- v

        member this.Enter() =
            host.EnterContinuation this

        member this.Leave() =
            host.LeaveContinuation this

    /// <summary>
    /// Flows with the execution context into every continuation of a flight
    /// body. The handler reports each switch into and out of a dead frame.
    /// </summary>
    /// <remarks>
    /// A switch between two dead frames is either a continuation nested inside another, or the
    /// end of the inner one. An <c>Enter</c> that returns true marks the nesting, and the outer
    /// frame stays entered.
    /// </remarks>
    let private flightFrame =
        AsyncLocal<FlightFrame>(fun args ->
            if args.ThreadContextChanged then
                let left = args.PreviousValue
                let entered = args.CurrentValue

                let nested =
                    not (isNull entered)
                    && not entered.Live
                    && entered.Enter ()

                if not nested && not (isNull left) && not left.Live then
                    left.Leave ())
#endif

    /// <summary>Runs the synchronous part of a flight body.</summary>
    /// <remarks>
    /// On .NET, <c>host</c> runs before and after each continuation of the body,
    /// on the thread the continuation starts on. Under Fable neither runs.
    /// </remarks>
#if FABLE_COMPILER
    let inline runFlightBodyWith (_host: obj) (f: 'A -> 'B -> 'T) (a: 'A) (b: 'B) : 'T = f a b
#else
    let runFlightBodyWith (host: IContinuationHost) (f: 'A -> 'B -> 'T) (a: 'A) (b: 'B) : 'T =
        let frame = FlightFrame host
        let previous = flightFrame.Value
        flightFrame.Value <- frame

        try
            f a b
        finally
            frame.Live <- false
            flightFrame.Value <- previous
#endif

    /// <summary>
    /// True when the runtime type of <c>ex</c> is exactly
    /// <c>InvalidOperationException</c>. Under Fable it is true for every
    /// exception; a caller that needs an exact match compares the message too.
    /// </summary>
    let inline isExactInvalidOperation (ex: exn) =
#if FABLE_COMPILER
        ignore ex
        true
#else
        ex.GetType () = typeof<InvalidOperationException>
#endif

    /// <summary>
    /// A stored failure, as accepted by <c>rethrowStored</c>: an <c>ExceptionDispatchInfo</c> on .NET, the exception
    /// itself under Fable.
    /// </summary>
#if FABLE_COMPILER
    type CapturedFailure = exn
#else
    type CapturedFailure = System.Runtime.ExceptionServices.ExceptionDispatchInfo
#endif

    /// <summary>
    /// The capture of <c>error</c>: <c>held</c> when <c>held</c> already captures the same instance, otherwise a
    /// new capture of <c>error</c> with its current stack trace.
    /// </summary>
    /// <remarks>
    /// A rethrow of a capture will carry the captured frames followed by the rethrowing reader's frames only,
    /// however many reads preceded it.
    /// </remarks>
#if FABLE_COMPILER
    let inline captureFailure (held: CapturedFailure) (error: exn) : CapturedFailure =
        ignore held
        error

    let inline captureSuppliedFailure (error: exn) : CapturedFailure = error
#else
    let private suppliedFailures =
        System.Runtime.CompilerServices.ConditionalWeakTable<exn, System.Runtime.ExceptionServices.ExceptionDispatchInfo>()

    let private createSuppliedFailure =
        System.Runtime.CompilerServices.ConditionalWeakTable<exn, System.Runtime.ExceptionServices.ExceptionDispatchInfo>.CreateValueCallback(
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture
        )

    let captureFailure (held: CapturedFailure) (error: exn) : CapturedFailure =
        if
            not (isNull held)
            && obj.ReferenceEquals (held.SourceException, error)
        then
            held
        else
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture error

    /// <summary>
    /// The baseline capture of an exception supplied as a value rather than caught at a synchronous throw site, cached
    /// weakly per instance so repeated <c>Fail</c> or fault deliveries of the same exception do not accumulate rethrow
    /// frames.
    /// </summary>
    let captureSuppliedFailure (error: exn) : CapturedFailure =
        suppliedFailures.GetValue (error, createSuppliedFailure)
#endif

    /// <summary>
    /// Raises the captured exception instance. On .NET its <c>StackTrace</c> keeps the frames of the original
    /// throw site, followed by the frames of this rethrow.
    /// </summary>
    let inline rethrowStored (captured: CapturedFailure) : 'T =
#if FABLE_COMPILER
        raise captured
#else
        captured.Throw ()
        Unchecked.defaultof<'T>
#endif

#if FABLE_COMPILER
    /// <summary>The sequence when it is a JavaScript array or typed array, else null.</summary>
    [<Fable.Core.Emit("(Array.isArray($0) || (ArrayBuffer.isView($0) && !($0 instanceof DataView))) ? $0 : null")>]
    let asArray (items: seq<'T>) : 'T[] =
        Fable.Core.Util.jsNative
#else
    /// <summary>The sequence when it is an array, else null.</summary>
    let asArray (items: seq<'T>) : 'T[] =
        match items with
        | :? ('T[]) as array -> array
        | _ -> null
#endif

    /// <summary>Lock-free cross-thread work queue drained by the graph's owning thread.</summary>
    /// <remarks>Backed by <c>ConcurrentQueue&lt;'T&gt;</c> on .NET and <c>Queue&lt;'T&gt;</c> under single-threaded Fable.</remarks>
    type Inbox<'T>() =
#if FABLE_COMPILER
        let queue = Queue<'T>()

        member _.Enqueue(item: 'T) =
            queue.Enqueue item

        member _.Count = queue.Count

        member _.IsEmpty = queue.Count = 0

        member _.TryTake() : 'T voption =
            if queue.Count = 0 then
                ValueNone
            else
                ValueSome (queue.Dequeue ())
#else
        let queue = ConcurrentQueue<'T>()

        member _.Enqueue(item: 'T) =
            queue.Enqueue item

        member _.Count = queue.Count

        member _.IsEmpty = queue.IsEmpty

        member _.TryTake() : 'T voption =
            let mutable item = Unchecked.defaultof<'T>

            if queue.TryDequeue &item then ValueSome item else ValueNone
#endif

    /// <summary>
    /// The dispatcher a graph gets when its options name none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Resolved per graph rather than once for the process: a static default
    /// would capture whichever synchronisation context happened to be current
    /// the first time it was touched.
    /// </para>
    /// <para>
    /// Under Fable there is no context to capture and no thread to marshal to,
    /// so a settle arriving from a promise continuation is already on the only
    /// thread there is. <c>ImmediateDispatcher</c> is then not a fallback but the
    /// right answer.
    /// </para>
    /// </remarks>
    let defaultDispatcher () : IGraphDispatcher =
#if FABLE_COMPILER
        ImmediateDispatcher () :> IGraphDispatcher
#else
        match SynchronizationContext.Current with
        | null -> ManualDispatcher () :> IGraphDispatcher
        | ctx -> SynchronizationContextDispatcher ctx :> IGraphDispatcher
#endif

    /// <summary>
    /// Drops the reference in <c>slots[index]</c>, where the caller is done with it
    /// but the list itself is being reused rather than cleared.
    /// </summary>
    /// <remarks>
    /// The caller must have established <c>index &lt; slots.Count</c>. Under Fable it is a raw
    /// <c>slots[index] = null</c>, without fable-library's bounds check.
    /// </remarks>
#if FABLE_COMPILER
    [<Emit("$0[$1] = null")>]
    let releaseSlot (slots: ResizeArray<'T>) (index: int) : unit = jsNative
#else
    let inline releaseSlot (slots: ResizeArray<'T>) (index: int) =
        slots[index] <- Unchecked.defaultof<'T>
#endif

    /// <summary>
    /// Unchecked <c>slots[index]</c> under Fable, and the standard array indexer on .NET.
    /// </summary>
    /// <remarks>The caller must establish <c>0 &lt;= index &lt; slots.Length</c> before calling.</remarks>
#if FABLE_COMPILER
    [<Emit("$1[$0]")>]
    let itemAt (index: int) (slots: 'T[]) : 'T = jsNative
#else
    let inline itemAt (index: int) (slots: 'T[]) =
        slots[index]
#endif

    /// <summary>
    /// <c>slots[index] &lt;- value</c>, without fable-library's bounds check: a generic array write compiles to
    /// <c>setItem(xs, i, v)</c> under Fable. Same caller obligation as <c>itemAt</c>.
    /// </summary>
#if FABLE_COMPILER
    [<Emit("$1[$0] = $2")>]
    let setItemAt (index: int) (slots: 'T[]) (value: 'T) : unit = jsNative
#else
    let inline setItemAt (index: int) (slots: 'T[]) (value: 'T) =
        slots[index] <- value
#endif

    /// <summary>
    /// An <c>int</c> array of <c>length</c> positions, each read only after it is written. Under Fable a plain
    /// JavaScript array: a typed array costs a backing store per allocation and a view per copy.
    /// </summary>
#if FABLE_COMPILER
    [<Emit("new Array($0)")>]
    let positions (length: int) : int[] = jsNative

    /// <summary>
    /// Fast rank comparison when both <c>a</c> and <c>b</c> are JS numbers, ordering <c>NaN</c> last in both
    /// directions and returning <c>2</c> when either operand is not a JS number.
    /// </summary>
    [<Emit("(typeof $0 === 'number' && typeof $1 === 'number' ? ($0 !== $0 ? ($1 !== $1 ? 0 : 1) : ($1 !== $1 ? -1 : ($2 ? ($1 < $0 ? -1 : ($1 > $0 ? 1 : 0)) : ($0 < $1 ? -1 : ($0 > $1 ? 1 : 0))))) : 2)")>]
    let compareNumberRanks (a: 'S) (b: 'S) (descending: bool) : int = jsNative

    [<Emit("($0.length = $1, $0)")>]
    let resizePositions (arr: int[]) (length: int) : int[] = jsNative

    [<Emit("$0.sort($1)")>]
    let sortPositions (arr: int[]) (cmp: System.Func<int, int, int>) : unit = jsNative
#else
    let positions (length: int) : int[] =
        Array.zeroCreate length
#endif

    /// <summary>
    /// Copies the first <c>count</c> positions of <c>source</c> into <c>target</c>, element by element.
    /// </summary>
    let copyPositions (source: int[]) (target: int[]) (count: int) =
        for i in 0 .. count - 1 do
            setItemAt i target (itemAt i source)

    /// <summary>
    /// <c>slots[index]</c> for a <c>ResizeArray</c>, without the bounds check. Same
    /// contract, same reason, same caller obligation as <c>itemAt</c>.
    /// </summary>
#if FABLE_COMPILER
    [<Emit("$1[$0]")>]
    let entryAt (index: int) (slots: ResizeArray<'T>) : 'T = jsNative

    /// <summary>Replaces an existing slot whose index the caller has already checked against the list's count.</summary>
    [<Emit("$1[$0] = $2")>]
    let setEntryAt (index: int) (slots: ResizeArray<'T>) (value: 'T) : unit = jsNative
#else
    let inline entryAt (index: int) (slots: ResizeArray<'T>) =
        slots[index]

    let inline setEntryAt (index: int) (slots: ResizeArray<'T>) (value: 'T) =
        slots[index] <- value
#endif

    /// <summary>Makes <c>slots</c> hold at least <c>count</c> entries without growing; does nothing under Fable.</summary>
#if FABLE_COMPILER
    let inline reserve (_slots: ResizeArray<'T>) (_count: int) = ()
#else
    let inline reserve (slots: ResizeArray<'T>) (count: int) =
        if slots.Capacity < count then
            slots.Capacity <- count
#endif

    /// <summary>Pairs in insertion order. <c>Clear</c> releases the pairs and keeps the list's capacity.</summary>
#if FABLE_COMPILER
    [<Sealed>]
    type PairList<'A, 'B> =
        // Pair i at slots 2i and 2i + 1: a struct tuple under Fable is an array allocated per pair.
        val Slots: ResizeArray<obj>
        val mutable Count: int

        new() =
            {
                Slots = ResizeArray<obj>()
                Count = 0
            }

        member this.Add(first: 'A, second: 'B) =
            let slot = 2 * this.Count

            if slot < this.Slots.Count then
                setEntryAt slot this.Slots (box first)
                setEntryAt (slot + 1) this.Slots (box second)
            else
                this.Slots.Add (box first)
                this.Slots.Add (box second)

            this.Count <- this.Count + 1

        member inline this.First(index: int) : 'A =
            unbox<'A>(entryAt (2 * index) this.Slots)

        member inline this.Second(index: int) : 'B =
            unbox<'B>(entryAt (2 * index + 1) this.Slots)

        member this.Clear() =
            for slot in 0 .. 2 * this.Count - 1 do
                setEntryAt slot this.Slots null

            this.Count <- 0

        /// <summary>Holds at least <c>count</c> pairs without growing; does nothing under Fable.</summary>
        member inline _.Reserve(_count: int) = ()
#else
    [<Sealed>]
    type PairList<'A, 'B>() =
        let pairs = ResizeArray<struct ('A * 'B)>()

        member _.Count = pairs.Count

        member _.Add(first: 'A, second: 'B) =
            pairs.Add (struct (first, second))

        member _.First(index: int) : 'A =
            let struct (first, _) = pairs[index]
            first

        member _.Second(index: int) : 'B =
            let struct (_, second) = pairs[index]
            second

        member _.Clear() =
            pairs.Clear ()

        /// <summary>Holds at least <c>count</c> pairs without growing.</summary>
        member _.Reserve(count: int) =
            reserve pairs count
#endif

#if FABLE_COMPILER
    [<Emit("$0.has($1)")>]
    let private tableHas (table: Dictionary<'K, 'V>) (key: 'K) : bool = jsNative

    [<Emit("$0.get($1)")>]
    let private tableGet (table: Dictionary<'K, 'V>) (key: 'K) : 'V = jsNative

    /// <summary>
    /// The value at <c>key</c>, or <c>Unchecked.defaultof&lt;'V></c> for an absent key. Under Fable it runs the
    /// <c>has</c> and <c>get</c> calls of fable-library's <c>tryGetValue</c>, without the <c>FSharpRef</c> for the out
    /// argument.
    /// </summary>
    let findOrDefault (table: Dictionary<'K, 'V>) (key: 'K) : 'V =
        if tableHas table key then
            tableGet table key
        else
            Unchecked.defaultof<'V>
#else
    let inline findOrDefault (table: Dictionary<'K, 'V>) (key: 'K) =
        match table.TryGetValue key with
        | true, value -> value
        | _ -> Unchecked.defaultof<'V>
#endif

    /// <summary>
    /// A position index keyed by object identity. Under Fable, removing a key
    /// releases the key's entry. On .NET the table keeps its peak capacity.
    /// </summary>


#if FABLE_COMPILER
    type RefIndex<'K> = JS.Map<'K, int>

    [<Emit("new Map()")>]
    let createRefIndex<'K> (capacity: int) : RefIndex<'K> = jsNative

    /// <summary>
    /// The position of <c>key</c>, or -1.
    /// </summary>
    [<Emit("($0.get($1) ?? -1)")>]
    let refIndexFind (index: RefIndex<'K>) (key: 'K) : int = jsNative

    [<Emit("$0.set($1, $2)")>]
    let refIndexSet (index: RefIndex<'K>) (key: 'K) (position: int) : unit = jsNative

    [<Emit("$0.delete($1)")>]
    let refIndexRemove (index: RefIndex<'K>) (key: 'K) : unit = jsNative
#else
    type RefIndex<'K> = Dictionary<'K, int>

    let inline createRefIndex<'K when 'K: not struct> (capacity: int) : RefIndex<'K> =
        Dictionary<'K, int>(capacity, HashIdentity.Reference)

    /// <summary>
    /// The position of <c>key</c>, or -1.
    /// </summary>
    let inline refIndexFind (index: RefIndex<'K>) (key: 'K) =
        match index.TryGetValue key with
        | true, i -> i
        | _ -> -1

    let inline refIndexSet (index: RefIndex<'K>) (key: 'K) (position: int) =
        index[key] <- position

    let inline refIndexRemove (index: RefIndex<'K>) (key: 'K) =
        index.Remove key |> ignore
#endif

#if FABLE_COMPILER
    /// <summary>
    /// Whether <c>key</c> is a JavaScript primitive, whose native <c>Map</c> key equality
    /// agrees with structural equality.
    /// </summary>
    [<Emit("(typeof $0 !== 'object' || $0 === null)")>]
    let primitiveKey (key: 'K) : bool = jsNative

    [<Emit("new Map()")>]
    let newJsMap<'K, 'V> () : JS.Map<'K, 'V> = jsNative

    [<Emit("new Set()")>]
    let newJsSet<'K> () : JS.Set<'K> = jsNative

    [<Emit("new WeakMap()")>]
    let newJsWeakMap () : obj = jsNative

    [<Emit("($0.get($1) ?? null)")>]
    let jsWeakMapGet (map: obj) (key: obj) : obj = jsNative

    [<Emit("$0.set($1, $2)")>]
    let jsWeakMapSet (map: obj) (key: obj) (value: obj) : unit = jsNative

    /// <summary>
    /// The value at <c>key</c>, or null.
    /// </summary>
    [<Emit("($0.get($1) ?? null)")>]
    let jsMapFind (map: JS.Map<'K, 'V>) (key: 'K) : 'V = jsNative

    [<Emit("(() => { for (const v of $0.values()) if ($1(v)) return true; return false })()")>]
    let jsMapExists (map: JS.Map<'K, 'V>) (predicate: 'V -> bool) : bool = jsNative
#endif

#if !FABLE_COMPILER
    let rec private canUseDefaultKeyComparer (t: Type) : bool =
        obj.ReferenceEquals (t, typeof<int>)
        || obj.ReferenceEquals (t, typeof<int64>)
        || obj.ReferenceEquals (t, typeof<string>)
        || obj.ReferenceEquals (t, typeof<Guid>)
        || obj.ReferenceEquals (t, typeof<uint32>)
        || obj.ReferenceEquals (t, typeof<uint64>)
        || obj.ReferenceEquals (t, typeof<int16>)
        || obj.ReferenceEquals (t, typeof<uint16>)
        || obj.ReferenceEquals (t, typeof<byte>)
        || obj.ReferenceEquals (t, typeof<sbyte>)
        || obj.ReferenceEquals (t, typeof<char>)
        || obj.ReferenceEquals (t, typeof<bool>)
        || obj.ReferenceEquals (t, typeof<nativeint>)
        || obj.ReferenceEquals (t, typeof<unativeint>)
        || obj.ReferenceEquals (t, typeof<float>)
        || obj.ReferenceEquals (t, typeof<float32>)
        || obj.ReferenceEquals (t, typeof<decimal>)
        || obj.ReferenceEquals (t, typeof<DateTime>)
        || obj.ReferenceEquals (t, typeof<DateTimeOffset>)
        || obj.ReferenceEquals (t, typeof<TimeSpan>)
        || (t.IsGenericType
            && t.Namespace = "System"
            && t.Name.StartsWith ("ValueTuple`", StringComparison.Ordinal)
            && Array.forall canUseDefaultKeyComparer (t.GetGenericArguments ()))

    type internal DefaultKeyTrait<'K when 'K: equality>() =
        static let useDefault = canUseDefaultKeyComparer typeof<'K>

        static let structural =
            if useDefault then
                EqualityComparer<'K>.Default :> IEqualityComparer<'K>
            else
                HashIdentity.Structural<'K>

        static member inline UseDefault = useDefault
        static member inline Structural = structural
#endif

#if FABLE_COMPILER
    [<Emit("($0 === $1 || ($0 !== $0 && $1 !== $1))")>]
    let primitiveKeyEquals (a: 'K) (b: 'K) : bool = jsNative

    let inline keyEquals<'K when 'K: equality> (a: 'K) (b: 'K) : bool =
        if primitiveKey a then primitiveKeyEquals a b else a = b
#else
    let inline primitiveKeyEquals (a: 'K) (b: 'K) : bool =
        EqualityComparer<'K>.Default.Equals(a, b)

    let inline keyEquals<'K when 'K: equality> (a: 'K) (b: 'K) : bool =
        if DefaultKeyTrait<'K>.UseDefault then
            EqualityComparer<'K>.Default.Equals(a, b)
        else
            DefaultKeyTrait<'K>.Structural.Equals(a, b)
#endif

    /// <summary>
    /// A map under structural key equality. Holds every key of <c>'K</c>, <c>None</c>
    /// and <c>()</c> included.
    /// </summary>
#if FABLE_COMPILER
    [<Sealed>]
    type KeyMap<'K, 'V when 'K: equality> =
        val Prims: JS.Map<'K, 'V>
        val mutable Objs: Dictionary<'K, 'V>

        new() =
            {
                Prims = newJsMap<'K, 'V>()
                Objs = nil ()
            }

        member inline this.Count =
            if isNull (box this.Objs) then
                this.Prims.size
            else
                this.Prims.size + this.Objs.Count

        /// <summary>
        /// The value at <c>key</c>, or <c>Unchecked.defaultof&lt;'V></c> for an absent key.
        /// </summary>
        member inline this.Find(key: 'K) : 'V =
            if primitiveKey key then jsMapFind this.Prims key
            elif isNull (box this.Objs) then Unchecked.defaultof<'V>
            else findOrDefault this.Objs key

        member internal this.SetObj(key: 'K, value: 'V) =
            if isNull (box this.Objs) then
                this.Objs <- Dictionary<'K, 'V>(HashIdentity.Structural)

            this.Objs[key] <- value

        member inline this.Set(key: 'K, value: 'V) =
            if primitiveKey key then
                this.Prims.set (key, value) |> ignore
            else
                this.SetObj (key, value)

        member inline this.Remove(key: 'K) =
            if primitiveKey key then
                this.Prims.delete key |> ignore
            elif not (isNull (box this.Objs)) then
                this.Objs.Remove key |> ignore

        member inline this.Clear() =
            this.Prims.clear ()

            if not (isNull (box this.Objs)) then
                this.Objs.Clear ()

        /// <summary>Holds at least <c>count</c> keys without growing; does nothing under Fable.</summary>
        member inline _.Reserve(_count: int) = ()

        /// <summary>
        /// Visits every entry: primitive keys first, then object keys.
        /// </summary>
        member inline this.Iterate([<InlineIfLambda>] f: 'K -> 'V -> unit) =
            this.Prims.forEach (fun value key _ -> f key value)

            if not (isNull (box this.Objs)) then
                for pair in this.Objs do
                    f pair.Key pair.Value

        /// <summary>
        /// Whether <c>predicate</c> holds for some value. Stops at the first match.
        /// </summary>
        member this.Exists(predicate: 'V -> bool) =
            let mutable found = jsMapExists this.Prims predicate

            if not found && not (isNull (box this.Objs)) then
                let mutable e = this.Objs.GetEnumerator ()

                while not found && e.MoveNext () do
                    found <- predicate e.Current.Value

            found
#else
    [<Sealed>]
    type KeyMap<'K, 'V when 'K: equality>() =
        let table =
            if DefaultKeyTrait<'K>.UseDefault then
                Dictionary<'K, 'V>()
            else
                Dictionary<'K, 'V>(DefaultKeyTrait<'K>.Structural)

        let mutable hasNull = false
        let mutable nullValue = Unchecked.defaultof<'V>

        member _.Table = table
        member _.HasNull = hasNull
        member _.NullValue = nullValue
        member _.Count = if hasNull then table.Count + 1 else table.Count

        /// <summary>
        /// The value at <c>key</c>, or <c>Unchecked.defaultof&lt;'V></c> for an absent key.
        /// </summary>
        member _.Find(key: 'K) : 'V =
            if isNull (box key) then
                nullValue
            else
                match table.TryGetValue key with
                | true, value -> value
                | _ -> Unchecked.defaultof<'V>

        member _.Set(key: 'K, value: 'V) =
            if isNull (box key) then
                hasNull <- true
                nullValue <- value
            else
                table[key] <- value

        member _.Remove(key: 'K) =
            if isNull (box key) then
                hasNull <- false
                nullValue <- Unchecked.defaultof<'V>
            else
                table.Remove key |> ignore

        member _.Clear() =
            hasNull <- false
            nullValue <- Unchecked.defaultof<'V>
            table.Clear ()

        /// <summary>Holds at least <c>count</c> keys without growing; does nothing under Fable.</summary>
        member _.Reserve(count: int) =
            table.EnsureCapacity count |> ignore

        /// <summary>
        /// Visits every entry: the null key first, then the rest.
        /// </summary>
        member inline this.Iterate([<InlineIfLambda>] f: 'K -> 'V -> unit) =
            if this.HasNull then
                f Unchecked.defaultof<'K> this.NullValue

            for pair in this.Table do
                f pair.Key pair.Value

        /// <summary>
        /// Whether <c>predicate</c> holds for some value. Stops at the first match.
        /// </summary>
        member inline this.Exists([<InlineIfLambda>] predicate: 'V -> bool) =
            let mutable found = this.HasNull && predicate this.NullValue
            let mutable e = this.Table.GetEnumerator ()

            while not found && e.MoveNext () do
                found <- predicate e.Current.Value

            found
#endif

    /// <summary>
    /// A set under structural equality. Holds every value of <c>'K</c>, <c>None</c> and
    /// <c>()</c> included.
    /// </summary>
#if FABLE_COMPILER
    [<Sealed>]
    type KeySet<'K when 'K: equality> =
        val Prims: JS.Set<'K>
        val mutable Objs: HashSet<'K>

        new() =
            {
                Prims = newJsSet<'K>()
                Objs = nil ()
            }

        member inline this.Count =
            if isNull (box this.Objs) then
                this.Prims.size
            else
                this.Prims.size + this.Objs.Count

        member inline this.Contains(key: 'K) =
            if primitiveKey key then this.Prims.has key
            elif isNull (box this.Objs) then false
            else this.Objs.Contains key

        member internal this.AddObj(key: 'K) =
            if isNull (box this.Objs) then
                this.Objs <- HashSet<'K>(HashIdentity.Structural)

            this.Objs.Add key

        /// <summary>
        /// Adds <c>key</c>. Returns false if it was already present.
        /// </summary>
        member inline this.Add(key: 'K) =
            if primitiveKey key then
                if this.Prims.has key then
                    false
                else
                    this.Prims.add key |> ignore
                    true
            else
                this.AddObj key

        member inline this.Remove(key: 'K) =
            if primitiveKey key then
                this.Prims.delete key |> ignore
            elif not (isNull (box this.Objs)) then
                this.Objs.Remove key |> ignore

        member inline this.Clear() =
            this.Prims.clear ()

            if not (isNull (box this.Objs)) then
                this.Objs.Clear ()

        /// <summary>Holds at least <c>count</c> keys without growing; does nothing under Fable.</summary>
        member inline _.Reserve(_count: int) = ()

        /// <summary>
        /// Visits every key: primitive keys first, then object keys.
        /// </summary>
        member inline this.Iterate([<InlineIfLambda>] f: 'K -> unit) =
            this.Prims.forEach (fun key _ _ -> f key)

            if not (isNull (box this.Objs)) then
                for key in this.Objs do
                    f key
#else
    [<Sealed>]
    type KeySet<'K when 'K: equality>() =
        let table =
            if DefaultKeyTrait<'K>.UseDefault then
                HashSet<'K>()
            else
                HashSet<'K>(DefaultKeyTrait<'K>.Structural)

        let mutable hasNull = false

        member _.Table = table
        member _.HasNull = hasNull
        member _.Count = if hasNull then table.Count + 1 else table.Count

        member _.Contains(key: 'K) =
            if isNull (box key) then hasNull else table.Contains key

        /// <summary>
        /// Adds <c>key</c>. Returns false if it was already present.
        /// </summary>
        member _.Add(key: 'K) =
            if isNull (box key) then
                let added = not hasNull
                hasNull <- true
                added
            else
                table.Add key

        member _.Remove(key: 'K) =
            if isNull (box key) then
                hasNull <- false
            else
                table.Remove key |> ignore

        member _.Clear() =
            hasNull <- false
            table.Clear ()

        /// <summary>Holds at least <c>count</c> keys without growing; does nothing under Fable.</summary>
        member _.Reserve(count: int) =
            table.EnsureCapacity count |> ignore

        /// <summary>
        /// Visits every key: the null key first, then the rest.
        /// </summary>
        member inline this.Iterate([<InlineIfLambda>] f: 'K -> unit) =
            if this.HasNull then
                f Unchecked.defaultof<'K>

            for key in this.Table do
                f key
#endif
