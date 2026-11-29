module Ranvier.Tests.SignalPorts

open System
open System.Collections.Generic
open System.Threading
open System.Threading.Tasks
open Expecto
open Ranvier
open Ranvier.CE
open Ranvier.Tests.Support
open Ranvier.Tests.TimedTestClock

let private manualGraph () =
    new Graph (
        { GraphOptions.Default with
            Dispatcher = Some (ManualDispatcher () :> IGraphDispatcher)
        }
    )

let private parityComparer =
    { new IEqualityComparer<int> with
        member _.Equals(a, b) =
            (a &&& 1) = (b &&& 1)

        member _.GetHashCode x = x &&& 1
    }

let private caseInsensitiveComparer =
    { new IEqualityComparer<string> with
        member _.Equals(a, b) =
            if isNull a && isNull b then true
            elif isNull a || isNull b then false
            else a.ToLowerInvariant () = b.ToLowerInvariant ()

        member _.GetHashCode s =
            if isNull s then 0 else s.ToLowerInvariant().GetHashCode()
    }

#if !FABLE_COMPILER
let private runOffThread (work: unit -> 'T) : 'T =
    let mutable result = Unchecked.defaultof<'T>
    let mutable caught: exn = null

    let th =
        Thread (
            ThreadStart (fun () ->
                try
                    result <- work ()
                with ex ->
                    caught <- ex)
        )

    th.IsBackground <- true
    th.Start ()
    th.Join ()

    if not (isNull caught) then
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(caught).Throw()

    result

let private startOffThread (work: unit -> unit) : Thread =
    let th = Thread (ThreadStart work)
    th.IsBackground <- true
    th.Start ()
    th

[<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>]
let private runPortBurst (target: Signal<int>) (port: SignalPort<int>) (iters: int) =
    for i = 1 to iters do
        target.Post i
        port.Post (i + 1)
#endif

[<Tests>]
let tests =
    testList
        "SignalPorts"
        [
            test "CreatePort returns canonical port instance and exposes Signal and Graph" {
                use g = manualGraph ()
                let s = Signal (g, 10)
                let p1 = s.CreatePort ()
                let p2 = Signal.createPort s
                Expect.isTrue (obj.ReferenceEquals (p1, p2)) "canonical SignalPort instance"
                Expect.isTrue (obj.ReferenceEquals (p1.Signal, s)) "port.Signal"
                Expect.isTrue (obj.ReferenceEquals (SignalPort.signal p1, s)) "SignalPort.signal"
                Expect.isTrue (obj.ReferenceEquals (p1.Graph, g)) "port.Graph"
            }

            test "inline Post on owning thread updates synchronously and triggers effects" {
                use g = manualGraph ()
                let s = Signal (g, 1)
                let log = ResizeArray<int>()
                let _e = new Effect (g, fun () -> log.Add s.Value)
                Expect.sequenceEqual log [ 1 ] "initial run"
                s.Post 2
                Signal.post 3 s
                let port = s.CreatePort ()
                port.Post 4
                SignalPort.post 5 port
                Expect.equal s.Value 5 "final inline value"
                Expect.sequenceEqual log [ 1; 2; 3; 4; 5 ] "each unequal inline post flushed"
                Expect.equal g.PendingWork 0 "no inbox items queued on owning thread"
            }

            test "Post to a disposed graph is a silent no-op" {
                let g = manualGraph ()
                let s = Signal (g, 7)
                let port = s.CreatePort ()
                g.Dispose ()
                s.Post 8
                port.Post 9
                Signal.post 10 s
                SignalPort.post 11 port
                Expect.equal s.Peek 7 "disposed graph ignores inline posts"
                Expect.equal g.PendingWork 0 "disposed graph queues nothing"
            }

            test "null guards on Signal and SignalPort module functions and bridges" {
                use g = manualGraph ()
                let s = Signal (g, 1)
                let m = Make.Memo (g, fun _ -> s.Value + 1)
                let port = s.CreatePort ()

                Expect.throwsT<ArgumentNullException>
                    (fun () ->
                        Signal.createPort Unchecked.defaultof<Signal<int>>
                        |> ignore)
                    "null createPort"

                Expect.throwsT<ArgumentNullException> (fun () -> Signal.post 1 Unchecked.defaultof<Signal<int>>) "null Signal.post"
                Expect.throwsT<ArgumentNullException> (fun () -> SignalPort.post 1 Unchecked.defaultof<SignalPort<int>>) "null SignalPort.post"

                Expect.throwsT<ArgumentNullException>
                    (fun () ->
                        SignalPort.signal Unchecked.defaultof<SignalPort<int>>
                        |> ignore)
                    "null SignalPort.signal"

                Expect.throwsT<ArgumentNullException> (fun () -> bindSignalTo Unchecked.defaultof<Signal<int>> s) "null bindSignalTo source"
                Expect.throwsT<ArgumentNullException> (fun () -> bindSignalTo s Unchecked.defaultof<Signal<int>>) "null bindSignalTo target"
                Expect.throwsT<ArgumentNullException> (fun () -> bindMemoTo Unchecked.defaultof<Memo<int>> s) "null bindMemoTo source"
                Expect.throwsT<ArgumentNullException> (fun () -> bindMemoTo m Unchecked.defaultof<Signal<int>>) "null bindMemoTo target"

                Expect.throwsT<ArgumentNullException>
                    (fun () -> SignalPort.bindSignal Unchecked.defaultof<Signal<int>> port)
                    "null SignalPort.bindSignal source"

                Expect.throwsT<ArgumentNullException>
                    (fun () -> SignalPort.bindSignal s Unchecked.defaultof<SignalPort<int>>)
                    "null SignalPort.bindSignal port"

                Expect.throwsT<ArgumentNullException>
                    (fun () -> SignalPort.bindMemo Unchecked.defaultof<Memo<int>> port)
                    "null SignalPort.bindMemo source"

                Expect.throwsT<ArgumentNullException>
                    (fun () -> SignalPort.bindMemo m Unchecked.defaultof<SignalPort<int>>)
                    "null SignalPort.bindMemo port"

                Expect.throwsT<ArgumentNullException>
                    (fun () ->
                        BridgeBuilder<int>(Unchecked.defaultof<SignalPort<int>>)
                        |> ignore)
                    "null BridgeBuilder port"

                Expect.throwsT<ArgumentNullException>
                    (fun () ->
                        BridgeBuilder<int>(Unchecked.defaultof<Signal<int>>)
                        |> ignore)
                    "null BridgeBuilder signal"
            }

            test "bindSignalTo rejects binding a signal to itself" {
                use g = manualGraph ()
                let s = Signal (g, 1)
                Expect.throwsT<InvalidOperationException> (fun () -> bindSignalTo s s) "self bindSignalTo"
                Expect.throwsT<InvalidOperationException> (fun () -> SignalPort.bindSignal s (s.CreatePort ())) "self SignalPort.bindSignal"
            }

            test "bindSignalTo and bindMemoTo work across graphs without Activate and detach on owner disposal" {
                use srcGraph = manualGraph ()
                use dstGraph = manualGraph ()
                let srcSig = Signal (srcGraph, 10)
                let dstFromSig = Signal (dstGraph, 0)
                let dstFromMemo = Signal (dstGraph, 0)

                let srcAsync = AsyncSource<int>(srcGraph)

                let srcMemo =
                    Make.Memo (
                        srcGraph,
                        fun _ ->
                            let baseVal = srcSig.Value
                            let extra = srcAsync.Value

                            if extra < 0 then
                                failwith "bad extra"

                            baseVal + extra
                    )

                let owner =
                    srcGraph.CreateRoot (fun o ->
                        bindSignalTo srcSig dstFromSig
                        bindMemoTo srcMemo dstFromMemo
                        o)

                // Both graphs live on the current thread here, so Post runs inline.
                Expect.equal dstFromSig.Value 10 "initial signal bridge"
                Expect.equal dstFromMemo.Value 0 "pending source memo leaves target unchanged"

                srcAsync.Settle 5
                Expect.equal dstFromMemo.Value 15 "settled memo forwarded"

                // Failed recompute leaves target at 15.
                srcAsync.Settle -1
                Expect.equal dstFromMemo.Value 15 "failed memo leaves target unchanged"

                // Recovery with equal output (10 + 5 = 15) writes nothing; unequal output forwards.
                srcAsync.Settle 5
                dstFromMemo.Value <- 999
                srcSig.Value <- 10 // equal source write
                Expect.equal dstFromMemo.Value 999 "equal memo cutoff did not overwrite"

                srcSig.Value <- 20 // 20 + 5 = 25 (unequal)
                Expect.equal dstFromSig.Value 20 "updated signal bridge"
                Expect.equal dstFromMemo.Value 25 "updated memo bridge"

                owner.Dispose ()
                Expect.equal srcSig.ObserverCount 1 "bindSignalTo detached while srcMemo remains on root"
                srcMemo.Dispose ()
                Expect.equal srcSig.ObserverCount 0 "all observers detached"
                srcSig.Value <- 30
                Expect.equal dstFromSig.Value 20 "stopped after owner disposal"
                Expect.equal dstFromMemo.Value 25 "memo bridge stopped after owner disposal"
            }

            test "bindSignalTo, bindMemoTo, and bridge enforce pure memo scope restrictions" {
                use g = manualGraph ()
                use _ = g.Activate ()
                let a = createSignal 1
                let b = createSignal 0
                let m = createMemo (fun _ -> a.Value * 2)

                let bad1 =
                    createMemo (fun _ ->
                        bindSignalTo a b
                        a.Value)

                let bad2 =
                    createMemo (fun _ ->
                        bindMemoTo m b
                        a.Value)

                let bad3 =
                    createMemo (fun _ ->
                        bridge b {
                            let! x = a
                            return x
                        }

                        a.Value)

                Expect.throwsT<InvalidOperationException> (fun () -> bad1.Value |> ignore) "bindSignalTo forbidden in pure memo"
                Expect.throwsT<InvalidOperationException> (fun () -> bad2.Value |> ignore) "bindMemoTo forbidden in pure memo"
                Expect.throwsT<InvalidOperationException> (fun () -> bad3.Value |> ignore) "bridge forbidden in pure memo"
                Expect.equal a.ObserverCount 0 "no leaked observer on a"
            }

            test "bridge CE supports Signal and SignalPort targets, static 1-bind, intermediate let, and! merges, and closed Phase 2" {
                use srcGraph = manualGraph ()
                use dstGraph = manualGraph ()
                let s1 = Signal (srcGraph, 2)
                let s2 = Signal (srcGraph, 3)
                let untrackedExtra = Signal (srcGraph, 100)
                let outSig = Signal (dstGraph, 0)
                let outPortTarget = Signal (dstGraph, "")
                let outPort = outPortTarget.CreatePort ()

                // Static 1-bind with intermediate let (no srcGraph.Activate needed)
                bridge outSig {
                    let! x = s1
                    let doubled = x * 2
                    return doubled + untrackedExtra.Value
                }

                // Static and! targeting a SignalPort<'T> directly
                bridge outPort {
                    let! a = s1
                    and! b = s2
                    return $"{a}+{b}={a + b}"
                }

                Expect.equal outSig.Value 104 "initial 1-bind bridge"
                Expect.equal outPortTarget.Value "2+3=5" "initial and! bridge to port"

                // Changing untrackedExtra does NOT wake outSig because Phase 2 is closed!
                untrackedExtra.Value <- 200
                Expect.equal outSig.Value 104 "Phase 2 read was untracked"

                s1.Value <- 5
                Expect.equal outSig.Value 210 "s1 update ran closed Phase 2 with latest untrackedExtra"
                Expect.equal outPortTarget.Value "5+3=8" "s1 update ran and! bridge"
            }

            test "bridge CE applies two-level input and output cutoff, suppresses Pending/Failed, and supports node + timing headers" {
                use srcGraph = manualGraph ()
                use dstGraph = manualGraph ()
                let rawKey = Signal (srcGraph, "hello")
                let asyncIn = AsyncSource<int>(srcGraph)
                let dstWrites = ResizeArray<int>()
                let dstSig = Signal (dstGraph, -1)
                let _obs = new Effect (dstGraph, fun () -> dstWrites.Add dstSig.Value)
                dstWrites.Clear ()

                let mutable projRuns = 0

                // Input key uses case-insensitive comparer; output uses parityComparer!
                let bridgeNode =
                    bridge dstSig {
                        node
                        comparer parityComparer
                        let! k = rawKey |> withComparer caseInsensitiveComparer
                        and! n = asyncIn
                        projRuns <- projRuns + 1

                        if n < 0 then
                            failwith "phase2 boom"

                        return k.Length + n
                    }

                // Initially asyncIn is Pending -> 0 projection runs, dstSig untouched (-1).
                Expect.equal projRuns 0 "pending Phase 1 skips projection"
                Expect.equal (bridgeNode.Status &&& Status.Pending) Status.Pending "bridge node Pending"
                Expect.isEmpty dstWrites "no target write while Pending"

                // Settle asyncIn = 1 -> "hello".Length (5) + 1 = 6 (even) -> posts 6!
                asyncIn.Settle 1
                Expect.equal projRuns 1 "first settled run"
                Expect.sequenceEqual dstWrites [ 6 ] "6 posted"

                // Case-only key change "HELLO" -> Phase-1 cutoff skips projection completely!
                rawKey.Value <- "HELLO"
                Expect.equal projRuns 1 "Phase-1 withComparer cut off projection"
                Expect.sequenceEqual dstWrites [ 6 ] "no post"

                // Change key to "world!!" (length 7) + 1 = 8 (even, same parity as 6!) -> projection runs (projRuns = 2),
                // but Phase-2 output parityComparer cuts off BEFORE posting!
                dstSig.Value <- 101 // set odd locally on dstGraph so an un-cutoff post of 8 would be observable!
                dstWrites.Clear ()
                rawKey.Value <- "world!!"
                Expect.equal projRuns 2 "Phase-1 key changed so projection ran"
                Expect.isEmpty dstWrites "Phase-2 output comparer cut off equal-parity output before posting"

                // Phase-2 error sets Error status without posting; recovery with odd output (7 + 2 = 9) posts!
                asyncIn.Settle -5
                Expect.equal projRuns 3 "projection ran and threw"
                Expect.equal (bridgeNode.Status &&& Status.Error) Status.Error "bridge node Error"
                Expect.isEmpty dstWrites "failed Phase 2 did not post"

                asyncIn.Settle 2 // 7 + 2 = 9 (odd, unequal parity to lastOut = 6!)
                Expect.equal projRuns 4 "recovered projection ran"
                Expect.equal bridgeNode.Status Status.None "bridge node recovered"
                Expect.sequenceEqual dstWrites [ 9 ] "unequal parity output posted"

                // Early disposal via INode :?> IDisposable stops the bridge
                (bridgeNode :?> IDisposable).Dispose()
                asyncIn.Settle 3 // 7 + 3 = 10 (even)
                Expect.equal projRuns 4 "disposed bridge node stopped running"

                // Timing header (debounce + custom clock) on bridge CE
                let clk = ManualClock ()
                let fastSrc = Signal (srcGraph, 1)
                let timedDst = Signal (dstGraph, 0)

                bridge timedDst {
                    debounce (TimeSpan.FromMilliseconds 50.)
                    clock clk
                    let! x = fastSrc
                    return x * 10
                }

                // Initial value is immediate on debounce
                Expect.equal timedDst.Value 10 "initial debounced bridge value"
                fastSrc.Value <- 2
                fastSrc.Value <- 3
                Expect.equal timedDst.Value 10 "held during quiet window"
                clk.AdvanceTo 50.
                Expect.equal timedDst.Value 30 "published after debounce window"
            }

            test "bridge CE supports dynamic multi-bind branching and control flow" {
                use srcGraph = manualGraph ()
                use dstGraph = manualGraph ()
                let useFast = Signal (srcGraph, true)
                let fast = Signal (srcGraph, 10)
                let slow = Signal (srcGraph, 100)
                let out = Signal (dstGraph, 0)

                bridge out {
                    let! flag = useFast

                    if flag then
                        let! x = fast
                        return x + 1
                    else
                        let! y = slow
                        return y + 2
                }

                Expect.equal out.Value 11 "initial fast branch"
                slow.Value <- 200
                Expect.equal fast.ObserverCount 1 "fast observed"
                Expect.equal slow.ObserverCount 0 "inactive slow branch unobserved"
                Expect.equal out.Value 11 "inactive branch ignored"

                useFast.Value <- false
                Expect.equal out.Value 202 "switched to slow branch"
                Expect.equal fast.ObserverCount 0 "fast detached"
                Expect.equal slow.ObserverCount 1 "slow observed"

                // 0-bind ColdPhase bridge resolves uniquely without FS0041 on an activated graph
                let coldOut = Signal (dstGraph, 0)

                let _coldNode =
                    use _ = srcGraph.Activate ()

                    bridge coldOut {
                        node
                        comparer parityComparer
                        return fast.Value * 3
                    }

                Expect.equal coldOut.Value 30 "0-bind ColdPhase bridge initial run"
                fast.Value <- 11
                Expect.equal coldOut.Value 33 "0-bind ColdPhase bridge reactive update"
            }

            testList
                "off-thread SignalPort and Post"
                [
#if !FABLE_COMPILER
                    test "off-thread Post coalesces 1000-write burst into 1 inbox item and 1 dispatcher wake" {
                        let mutable wakeCount = 0

                        let countingDispatcher =
                            { new IGraphDispatcher with
                                member _.Post _ =
                                    Interlocked.Increment &wakeCount |> ignore
                            }

                        use g =
                            new Graph (
                                { GraphOptions.Default with
                                    Dispatcher = Some countingDispatcher
                                }
                            )

                        let s = Signal (g, 0)
                        let port = s.CreatePort ()

                        runOffThread (fun () ->
                            for i = 1 to 500 do
                                s.Post i
                                port.Post (i + 500))

                        Expect.equal g.PendingWork 1 "1000 posts coalesced to 1 inbox item"
                        Expect.equal wakeCount 1 "dispatcher woken once for the entire burst"
                        Expect.equal s.Value 0 "not applied before Pump"

                        let ran = g.Pump ()
                        Expect.equal ran 1 "Pump ran 1 coalesced item"
                        Expect.equal s.Value 1000 "latest value applied"
                        Expect.equal g.PendingWork 0 "inbox empty after Pump"
                    }

                    test "owning-thread Post supersedes pending off-thread Post and re-arms cleanly" {
                        use g = manualGraph ()
                        let s = Signal (g, 0)

                        // 1. Off-thread posts 10, then owning thread posts 20 before Pump -> Pump must keep 20!
                        runOffThread (fun () -> s.Post 10)
                        Expect.equal g.PendingWork 1 "off-thread post queued"
                        s.Post 20
                        Expect.equal s.Value 20 "inline post applied immediately"
                        let ran1 = g.Pump ()
                        Expect.equal ran1 1 "queued drain callback executed as superseded no-op"
                        Expect.equal s.Value 20 "stale off-thread 10 did NOT overwrite fresh inline 20"

                        // 2. Off-thread posts 10, owning thread posts 20, off-thread posts 30 before Pump -> still 1 inbox item, Pump yields 30!
                        runOffThread (fun () -> s.Post 10)
                        s.Post 20
                        runOffThread (fun () -> s.Post 30)
                        Expect.equal g.PendingWork 1 "re-armed single inbox slot without duplicate enqueue"
                        let ran2 = g.Pump ()
                        Expect.equal ran2 1 "ran single slot"
                        Expect.equal s.Value 30 "newer off-thread post after inline post applied"
                    }

                    test "cross-thread worker Graph bridged via bridge CE and bindSignalTo into UI Graph" {
                        use uiGraph = manualGraph ()
                        let uiMirror = Signal (uiGraph, 0)
                        let uiDerived = Signal (uiGraph, "")
                        let uiPort = uiDerived.CreatePort ()

                        runOffThread (fun () ->
                            use workerGraph = manualGraph ()
                            let a = Signal (workerGraph, 1)
                            let b = Signal (workerGraph, 2)
                            bindSignalTo a uiMirror

                            bridge uiPort {
                                let! x = a
                                and! y = b
                                return $"{x * 10}:{y * 10}"
                            }

                            workerGraph.Batch (fun () ->
                                a.Value <- 4
                                b.Value <- 5))

                        // Worker emitted initial + batched update off-thread; each target port coalesced to 1 item!
                        Expect.equal uiGraph.PendingWork 2 "1 inbox item per bridged target signal"
                        uiGraph.Pump () |> ignore
                        Expect.equal uiMirror.Value 4 "cross-thread bindSignalTo converged"
                        Expect.equal uiDerived.Value "40:50" "cross-thread bridge CE converged"
                    }

                    test "concurrent multi-producer off-thread Post contention converges cleanly" {
                        use g = manualGraph ()
                        let s = Signal (g, -1)
                        let port = s.CreatePort ()
                        use startGate = new ManualResetEventSlim (false)

                        let workers =
                            [|
                                for w = 0 to 7 do
                                    startOffThread (fun () ->
                                        startGate.Wait ()

                                        for i = 1 to 300 do
                                            port.Post (w * 1000 + i))
                            |]

                        startGate.Set ()

                        while workers |> Array.exists (fun th -> th.IsAlive) do
                            Expect.isLessThanOrEqual g.PendingWork 1 "never more than 1 queued item for port"
                            g.Pump () |> ignore
                            Thread.Yield () |> ignore

                        for th in workers do
                            th.Join ()

                        g.Pump () |> ignore
                        Expect.isGreaterThan s.Value 0 "converged to a valid posted value"
                        Expect.equal g.PendingWork 0 "inbox drained"
                    }

                    test "off-thread Post preserves async effect journal attribution and replays deterministically" {
                        let codec: JournalCodec<int> =
                            {
                                Name = "int"
                                Version = 1
                                Encode = string
                                Decode = fun txt -> Ok (Int32.Parse txt)
                            }

                        let build () =
                            let journal = MemoryJournal "port-journal"

                            let g =
                                new Graph (
                                    { GraphOptions.Default.WithJournal journal with
                                        Dispatcher = Some (ManualDispatcher () :> IGraphDispatcher)
                                    }
                                )

                            let trigger = Signal (g, 0) |> Journal.key "trigger" codec
                            let s = Signal (g, 0) |> Journal.key "count" codec
                            let mutable workerThread: Thread = null

                            g.Run (fun () ->
                                createEffect (fun () ->
                                    if
                                        trigger.Value > 0
                                        && Journal.replaying g <> Some ReplayMode.Diagnostic
                                    then
                                        workerThread <-
                                            startOffThread (fun () ->
                                                s.Post 11
                                                s.Post 42)))

                            journal, g, trigger, s, (fun () -> workerThread)

                        let journal, g, trigger, s, getWorker = build ()
                        trigger.Value <- 1
                        (getWorker ()).Join()
                        g.Pump () |> ignore
                        Expect.equal s.Value 42 "coalesced journaled post applied"
                        g.Dispose ()

                        let countWrites =
                            journal.Entries
                            |> List.filter (fun e ->
                                e.Kind = JournalEntryKind.Write
                                && e.Key = Some "count")

                        Expect.equal countWrites.Length 1 "coalesced burst recorded one journal write"
                        Expect.equal countWrites[0].Payload (JournalPayload.Encoded ("int", 1, "42")) "latest payload recorded"

                        match countWrites[0].Origin with
                        | JournalOrigin.Produced _ -> ()
                        | JournalOrigin.External -> failtest "expected Produced origin from effect async continuation"

                        let _, g2, trigger2, s2, _ = build ()
                        Journal.replay ReplayMode.Diagnostic g2 journal.Entries
                        Expect.equal trigger2.Peek 1 "replayed trigger"
                        Expect.equal s2.Peek 42 "replayed coalesced Signal.Post write"
                        g2.Dispose ()
                    }
#endif

#if !FABLE_COMPILER && !RANVIER_TRACE
                    test "steady-state SignalPort.Post allocates 0 B both inline and off-thread, and Signal<int> adds +0 B footprint" {
                        use g = manualGraph ()

                        // 1. Verify Signal<int> stays at exact baseline 72 B (no port reference field added; would be 80 B with a reference field)
                        let warm = Signal (g, 0)
                        GC.KeepAlive warm
                        let beforeSig = GC.GetAllocatedBytesForCurrentThread ()
                        let probe = Signal (g, 1)

                        let sigBytes =
                            GC.GetAllocatedBytesForCurrentThread ()
                            - beforeSig

                        GC.KeepAlive probe
                        Expect.equal sigBytes 72L $"Expected exact 72 B baseline per Signal<int> (+0 B added), got {sigBytes} B"

                        // 2. Verify inline Post allocates 0 B (warm up Tier-1 JIT first so OSR patchpoint doesn't pollute count)
                        let target = Signal (g, 0)
                        let port = target.CreatePort ()
                        runPortBurst target port 64
                        let beforeInline = GC.GetAllocatedBytesForCurrentThread ()
                        runPortBurst target port 200

                        let inlineAlloc =
                            GC.GetAllocatedBytesForCurrentThread ()
                            - beforeInline

                        Expect.equal inlineAlloc 0L "0 B allocated for inline Post"

                        // 3. Verify off-thread Post burst allocates 0 B on the posting thread
                        let offAlloc =
                            runOffThread (fun () ->
                                runPortBurst target port 64
                                let b0 = GC.GetAllocatedBytesForCurrentThread ()
                                runPortBurst target port 500
                                GC.GetAllocatedBytesForCurrentThread () - b0)

                        g.Pump () |> ignore
                        Expect.equal offAlloc 0L "0 B allocated for off-thread Post burst"
                    }
#endif
                ]
        ]
