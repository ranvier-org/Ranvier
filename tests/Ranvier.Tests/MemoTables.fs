module Ranvier.Tests.MemoTables

open System
open System.Collections.Generic
open System.Threading.Tasks
open Expecto
open Ranvier
open Ranvier.CE

[<Sealed>]
type private HeavyPayload(id: int, tag: int) =
    member _.Id = id
    member _.Tag = tag

[<Sealed>]
type private CaseInsensitiveKeyComparer() =
    interface IEqualityComparer<string> with
        member _.Equals(a, b) =
            String.Equals (a, b, StringComparison.OrdinalIgnoreCase)

        member _.GetHashCode(s) =
            if isNull s then 0 else s.ToUpperInvariant().GetHashCode()

[<Sealed>]
type private ParityComparer() =
    interface IEqualityComparer<int> with
        member _.Equals(a, b) =
            (a &&& 1) = (b &&& 1)

        member _.GetHashCode(x) = x &&& 1

[<Sealed>]
type private ThrowingComparer(badVal: int) =
    interface IEqualityComparer<int> with
        member _.Equals(a, b) =
            if a = badVal || b = badVal then
                invalidOp "comparer boom"

            a = b

        member _.GetHashCode(x) = x

/// Deterministic xorshift32 PRNG for reproducible cross-platform randomized oracle testing.
type private Rng(seed: uint32) =
    let mutable state = if seed = 0u then 0x9E3779B9u else seed

    member _.NextUInt32() =
        let mutable x = state
        x <- x ^^^ (x <<< 13)
        x <- x ^^^ (x >>> 17)
        x <- x ^^^ (x <<< 5)
        state <- x
        x

    member this.Next(maxExclusive: int) =
        int (this.NextUInt32 () % uint32 maxExclusive)

let private captureSlots (table: MemoTable<'K, 'V>) (capture: TableSlot<'K, 'V> -> unit) =
    let ops = box table :?> IMemoTableOps<'K, 'V>

    table.SetOps
        { new IMemoTableOps<'K, 'V> with
            member _.KeepStampOnPayloadEvict = ops.KeepStampOnPayloadEvict

            member _.RefillCleanSlot(slot) =
                ops.RefillCleanSlot slot

            member _.CreateTypedSlot(key, node) =
                let slot = ops.CreateTypedSlot (key, node)
                capture slot
                slot
        }

[<Tests>]
let tests =
    testList
        "MemoTables"
        [
            test "unit weights evict the same LRU keys as the count budget" {
                use g = new Graph ()
                use _active = g.Activate ()
                let mutable calls = 0

                let compute k =
                    calls <- calls + 1
                    k

                let counted = MemoTable.Create (2, compute)
                let weighted = MemoTable.CreateWeighted (2L, (fun _ -> 1L), compute)

                for table in [ counted; weighted ] do
                    calls <- 0

                    for key in [ 1; 2; 1; 3; 1; 2 ] do
                        Expect.equal (table.Get key) key "payload"

                    Expect.equal calls 4 "recently touched key survived"
                    Expect.equal table.ResidentCount 2 "two resident keys"
            }

            test "hot cache hit, LRU eviction, and Clean refill keep live observers subscribed (T3, T6, T19, T23)" {
                use g = new Graph ()
                use _ = g.Activate ()

                let s1 = createSignal 10
                let s2 = createSignal 20
                let s3 = createSignal 30
                let evals = Dictionary<int, int>()

                let bump k =
                    let c =
                        match evals.TryGetValue k with
                        | true, v -> v
                        | false, _ -> 0

                    evals[k] <- c + 1

                let tbl =
                    createMemoTableByStamp 2 id (fun k ->
                        bump k

                        match k with
                        | 1 -> s1.Value * 2
                        | 2 -> s2.Value * 2
                        | _ -> s3.Value * 2)

                let observed1 = ResizeArray<int>()
                createEffect (fun () -> observed1.Add (tbl.Get 1))

                Expect.sequenceEqual observed1 [ 20 ] "initial effect read"
                Expect.equal tbl.ResidentCount 1 "key 1 resident"

                // Read keys 2 and 3 to push key 1 out of the 2-entry payload LRU while observed!
                Expect.equal (tbl.Get 2) 40 "key 2"
                Expect.equal (tbl.Get 3) 60 "key 3"
                Expect.equal tbl.ResidentCount 2 "resident count capped at 2"
                Expect.equal (tbl.PeekResident 1) ValueNone "key 1 payload was evicted despite live observer"
                Expect.isTrue (tbl.ContainsKey 1) "key 1 slot stays alive for live observer"

                // Clean refill of key 1 re-materializes value without incrementing dirty RunsField!
                let runsBeforeRefill = tbl.SlotRuns 1
                Expect.equal (tbl.Get 1) 20 "key 1 refilled cleanly"
                Expect.equal (tbl.SlotRuns 1) runsBeforeRefill "Clean refill does not increment dirty RunsField"
                Expect.equal (observed1.Count) 1 "Clean refill does not spuriously wake observer"

                // Evict key 1 again and mutate s1 -> live effect wakes even though key 1 was evicted!
                Expect.isTrue (tbl.Evict 1) "explicit evict of key 1"
                Expect.equal (tbl.PeekResident 1) ValueNone "key 1 evicted"

                s1.Value <- 15
                Expect.sequenceEqual observed1 [ 20; 30 ] "live observer woke across evicted slot"
            }

            test "ByStamp retains stamp across payload eviction so downstream Effect run counts are 100% invariant (R2, T8, T9a)" {
                use g = new Graph ()
                use _ = g.Activate ()

                let sigA = createSignal 100
                // Stamp is value / 10; Payload is a fresh HeavyPayload object per run.
                let tblEvicting =
                    createMemoTableByStamp 1 (fun (p: HeavyPayload) -> p.Tag) (fun k ->
                        let raw = sigA.Value + k * 1000
                        HeavyPayload (raw, raw / 10))

                let tblUnbounded =
                    createMemoTableByStamp 100 (fun (p: HeavyPayload) -> p.Tag) (fun k ->
                        let raw = sigA.Value + k * 1000
                        HeavyPayload (raw, raw / 10))

                let mutable runsEvicting = 0
                let mutable runsUnbounded = 0
                let mutable lastTagEv = -1
                let mutable lastTagUnb = -1

                createEffect (fun () ->
                    runsEvicting <- runsEvicting + 1
                    lastTagEv <- (tblEvicting.Get 1).Tag)

                createEffect (fun () ->
                    runsUnbounded <- runsUnbounded + 1
                    lastTagUnb <- (tblUnbounded.Get 1).Tag)

                // Evict key 1 from tblEvicting by reading keys 2 and 3.
                tblEvicting.Get 2 |> ignore
                tblEvicting.Get 3 |> ignore
                Expect.equal (tblEvicting.PeekResident 1) ValueNone "key 1 evicted in bounded table"
                Expect.isTrue (tblUnbounded.PeekResident 1).IsSome "key 1 resident in unbounded table"

                // Mutate sigA from 100 to 104: (1100 / 10 = 110) == (1104 / 10 = 110) -> stamp unchanged!
                sigA.Value <- 104
                Expect.equal runsEvicting 1 "evicted Stamp slot suppressed downstream effect run!"
                Expect.equal runsEvicting runsUnbounded "exact effect run count parity (T9a)"

                // Evict key 1 again and mutate sigA to 120 -> stamp changes to 112 -> both run once!
                tblEvicting.Get 2 |> ignore
                sigA.Value <- 120
                Expect.equal runsEvicting 2 "effect ran when stamp changed"
                Expect.equal runsEvicting runsUnbounded "exact effect run count parity after move"
                Expect.equal lastTagEv 112 "updated tag"
                Expect.equal lastTagUnb 112 "updated tag unbounded"
            }

            test "ByComparer drops cutoff on eviction and conservatively wakes observer while preserving settled values (R2, T9b, W4)" {
                use g = new Graph ()
                use _ = g.Activate ()

                let sigA = createSignal 2

                let tbl =
                    createMemoTableWithComparer (ParityComparer ()) 1 (fun k -> sigA.Value + k * 2)

                let mutable effRuns = 0
                let mutable settledParity = -1

                createEffect (fun () ->
                    effRuns <- effRuns + 1
                    settledParity <- (tbl.Get 1) &&& 1)

                Expect.equal effRuns 1 "initial run"
                Expect.equal settledParity 0 "even parity"

                // While resident, changing sigA from 2 -> 4 preserves parity -> cutoff suppresses effect!
                sigA.Value <- 4
                Expect.equal effRuns 1 "resident comparer suppressed equal-parity move"

                // Evict key 1 by reading key 2: comparer drops cutoff to None on eviction (Ruling R2).
                tbl.Get 2 |> ignore
                Expect.equal (tbl.PeekResident 1) ValueNone "key 1 evicted"

                // Changing sigA from 4 -> 6 conservatively wakes the observer once, settling to the exact parity 0.
                sigA.Value <- 6
                Expect.equal effRuns 2 "evicted comparer slot conservatively woke observer (W4 / T9b)"
                Expect.equal settledParity 0 "settled value remains exact"

                // Changing sigA from 6 -> 7 flips parity to 1 -> wakes observer and updates settled parity!
                tbl.Evict 1 |> ignore
                sigA.Value <- 7
                Expect.equal effRuns 3 "no lost wakeups on true change"
                Expect.equal settledParity 1 "odd parity settled"
            }

            test "Get on cache miss succeeds inside pure createMemo and inside untrack without caller scope capture (T1, W6)" {
                use g = new Graph ()
                use _ = g.Activate ()

                let baseSig = createSignal 5
                let tbl = createMemoTableByStamp 4 id (fun k -> baseSig.Value + k * 10)

                // Pure createMemo calling tbl.Get on brand-new keys dynamically!
                let keySelector = createSignal 1

                let derived =
                    createMemo (fun _ ->
                        tbl.Get keySelector.Value
                        + untrack (fun () -> tbl.Get 99))

                Expect.equal derived.Value (15 + 995) "cold misses inside pure createMemo and untrack succeeded"

                keySelector.Value <- 2
                Expect.equal derived.Value (25 + 995) "switching key inside pure createMemo succeeded"

                baseSig.Value <- 6
                Expect.equal derived.Value (26 + 996) "tracked key updated; untracked key also updated on read"

                // Verify pure violation STILL fires if compute itself creates an owned node (T18)!
                let impureTbl =
                    createMemoTable 4 (fun k ->
                        // fsharpanalyzer: ignore-line-next RAN010
                        let illegal = createMemo (fun _ -> k)
                        illegal.Value)

                let mutable caughtPureViolation = false

                try
                    impureTbl.Get 1 |> ignore
                with :? InvalidOperationException ->
                    caughtPureViolation <- true

                Expect.isTrue caughtPureViolation "creating owned node inside MemoTable compute is forbidden"
            }

            test "direct and mutual cycles throw CycleDetectedException with Key by default and recover cleanly with onCycle (R1, T15)" {
                use g = new Graph ()
                use _ = g.Activate ()

                let mode = createSignal 0
                let tblRef = ref Unchecked.defaultof<MemoTable<int, int>>

                let tbl =
                    createMemoTableByStamp 1 id (fun k ->
                        match mode.Value with
                        | 0 ->
                            // Direct self-cycle k -> k
                            tblRef.Value.Get k + 1
                        | 1 ->
                            // Mutual cycle 1 -> 2 -> 1 (with maxEntries = 1 forcing eviction pressure!)
                            if k = 1 then
                                tblRef.Value.Get 2 + 1
                            else
                                tblRef.Value.Get 1 + 1
                        | _ -> k * 10)

                tblRef.Value <- tbl

                let mutable directKey: obj = null

                try
                    tbl.Get 7 |> ignore
                with :? CycleDetectedException as ex ->
                    directKey <- ex.Key

                Expect.equal directKey (box 7) "direct self-cycle threw CycleDetectedException(7)"

                mode.Value <- 1
                let mutable mutualCaught = false

                try
                    tbl.Get 1 |> ignore
                with :? CycleDetectedException ->
                    mutualCaught <- true

                Expect.isTrue mutualCaught "mutual cycle threw CycleDetectedException even with maxEntries = 1"

                match tbl.TryRead 1 with
                | Failed (:? CycleDetectedException) -> ()
                | other -> failtestf "expected Failed CycleDetectedException from TryRead, got %A" other

                // Break the cycle dynamically via signal write -> slot recovers cleanly!
                mode.Value <- 2
                Expect.equal (tbl.Get 1) 10 "slot 1 recovered once signal broke cycle"
                Expect.equal (tbl.Get 2) 20 "slot 2 recovered once signal broke cycle"
                Expect.equal (tbl.Get 7) 70 "slot 7 recovered once signal broke cycle"

                // Verify CycleRecover (`onCycle`) across resident, evicted, and retired states!
                let recMode = createSignal true
                let recRef = ref Unchecked.defaultof<MemoTable<int, int>>

                let recTbl =
                    MemoTable.CreateByStamp (
                        1,
                        id,
                        (fun k ->
                            if recMode.Value then
                                if k = 1 then
                                    recRef.Value.Get 2 + 10
                                else
                                    recRef.Value.Get 1 + 20
                            else
                                k * 100),
                        maxDormantNodes = 0,
                        onCycle = (fun k -> k * 1000)
                    )

                recRef.Value <- recTbl

                // Trace: Get(1) -> Get(2) -> Get(1) [active -> onCycle(1) = 1000] -> k=2 yields 1020 -> k=1 yields 1030!
                Expect.equal (recTbl.Get 1) 1030 "mutual cycle with onCycle produced deterministic fallback"
                // Evict/retire everything and re-read -> identical result (eviction-invariant R1 / T15)!
                recTbl.Trim ()
                Expect.equal (recTbl.Get 1) 1030 "mutual cycle with onCycle is 100% eviction- and retirement-invariant"

                recMode.Value <- false
                Expect.equal (recTbl.Get 1) 100 "recovered to normal acyclic computation"
            }

            test "reentrant fan-out under maxWeight = 1 and maxDormantNodes = 0 preserves upstream edges via pre-Track pinning (T13, T14, W3)" {
                use g = new Graph ()
                use _ = g.Activate ()

                let leafSigs = Array.init 8 (fun i -> createSignal (i + 1))
                let tblRef = ref Unchecked.defaultof<MemoTable<int, int>>

                // Capacity 1 + maxDormantNodes 0: extreme eviction and retirement pressure during nested Get fan-out!
                let tbl =
                    MemoTable.CreateByStamp (
                        1,
                        id,
                        (fun k ->
                            if k = 100 then
                                let mutable sum = 0

                                for i in 0..7 do
                                    sum <- sum + tblRef.Value.Get i

                                sum
                            else
                                leafSigs[k].Value * 10),
                        maxDormantNodes = 0
                    )

                tblRef.Value <- tbl

                let observed = ResizeArray<int>()
                createEffect (fun () -> observed.Add (tbl.Get 100))

                // sum(1..8) * 10 = 36 * 10 = 360
                Expect.sequenceEqual observed [ 360 ] "initial fan-out sum"
                Expect.isTrue (tbl.TotalWeight <= tbl.MaxWeight) "weight budget respected after fan-out"

                // Mutate leaf 0 (the FIRST child read during fan-out, evicted 8 times during the fan-out!)
                leafSigs[0].Value <- 11
                Expect.sequenceEqual observed [ 360; 460 ] "first fan-out child kept its observer edge despite maxWeight=1 & maxDormantNodes=0!"

                // Mutate leaf 7 (the LAST child read during fan-out)
                leafSigs[7].Value <- 18
                Expect.sequenceEqual observed [ 360; 460; 560 ] "last fan-out child kept its observer edge"
            }

            test "oversized single values (w > maxWeight and maxWeight = 0) return directly without flushing warm cache (R5, T22)" {
                use g = new Graph ()
                use _ = g.Activate ()

                let scale = createSignal 1
                let evalCount = Dictionary<int, int>()

                let tbl =
                    MemoTable.CreateByStampWeighted (
                        10L,
                        (fun (k, v) -> if k = 99 then 50L else 4L),
                        snd,
                        (fun k ->
                            evalCount[k] <-
                                (match evalCount.TryGetValue k with
                                 | true, c -> c
                                 | _ -> 0)
                                + 1

                            (k, k * 10 * scale.Value))
                    )

                // Warm the cache with keys 1 and 2 (weight 4 + 4 = 8 <= 10).
                Expect.equal (tbl.Get 1) (1, 10) "warm key 1"
                Expect.equal (tbl.Get 2) (2, 20) "warm key 2"
                Expect.equal tbl.ResidentCount 2 "two warm entries"
                Expect.equal tbl.TotalWeight 8L "total weight 8"

                // Read oversized key 99 (weight 50 > maxWeight 10):
                // Must evaluate compute(99) ONCE, return (99, 990), leave keys 1 & 2 resident, and leave key 99 evicted!
                Expect.equal (tbl.Get 99) (99, 990) "oversized key 99 returned exact value"
                Expect.equal evalCount[99] 1 "oversized key evaluated once, not twice"
                Expect.equal (tbl.PeekResident 99) ValueNone "oversized key did not enter resident cache"
                Expect.equal (tbl.PeekResident 1) (ValueSome (1, 10)) "warm key 1 preserved (T22)"
                Expect.equal (tbl.PeekResident 2) (ValueSome (2, 20)) "warm key 2 preserved (T22)"
                Expect.equal tbl.TotalWeight 8L "warm weight unchanged"

                // Also test maxWeight = 0L (pure reactive dependency table with zero resident payloads!)
                let zeroTbl = createMemoTableByStamp 0 id (fun k -> scale.Value + k)
                let zeroObs = ResizeArray<int>()
                createEffect (fun () -> zeroObs.Add (zeroTbl.Get 5))

                Expect.sequenceEqual zeroObs [ 6 ] "maxWeight = 0 initial effect"
                Expect.equal zeroTbl.ResidentCount 0 "zero resident payloads"
                Expect.equal zeroTbl.TotalWeight 0L "zero resident weight"

                scale.Value <- 3
                Expect.sequenceEqual zeroObs [ 6; 8 ] "maxWeight = 0 still propagates reactive updates and stamp cutoffs!"
            }

            test "adding one to the maximum resident weight evicts the older payload (#438)" {
                use g = new Graph ()
                use _ = g.Activate ()
                let table = MemoTable.CreateWeighted (Int64.MaxValue, id, id)
                Expect.equal (table.Get Int64.MaxValue) Int64.MaxValue "maximum weight fits"
                Expect.equal (table.Get 1L) 1L "second value is admitted"
                Expect.equal (table.PeekResident Int64.MaxValue) ValueNone "older payload evicted"
                Expect.equal (table.PeekResident 1L) (ValueSome 1L) "new payload retained"
                Expect.equal table.TotalWeight 1L "remaining weight is exact"
                Expect.equal table.ResidentCount 1 "only the new payload is resident"
            }

            test "pinned resident weights retain carry across updates and eviction (#438)" {
                use g = new Graph ()
                use _ = g.Activate ()
                let weight = createSignal Int64.MaxValue

                let table =
                    MemoTable.CreateWeighted (Int64.MaxValue, id, (fun key -> if key = 3 then weight.Value else Int64.MaxValue))

                let slots = ResizeArray<TableSlot<int, int64>>()

                captureSlots table (fun slot ->
                    slot.SlotFlags <- SlotBits.PinStep
                    slots.Add slot)

                for key in 1..3 do
                    table.Get key |> ignore

                Expect.equal table.ResidentCount 3 "pinned entries survive trimming"
                Expect.equal table.TotalWeight Int64.MaxValue "three maximum weights saturate"
                weight.Value <- 2L
                Expect.equal (table.Get 3) 2L "updated total is exactly 2^64"
                Expect.equal table.TotalWeight Int64.MaxValue "nonzero high word saturates even when low word is zero"
                slots[0].SlotFlags <- slots[0].SlotFlags - SlotBits.PinStep
                table.Trim ()
                Expect.equal table.ResidentCount 2 "zero low word remains over budget"
                slots[1].SlotFlags <- slots[1].SlotFlags - SlotBits.PinStep
                table.Trim ()
                Expect.equal table.ResidentCount 1 "borrow leaves the exact outstanding excess"
                Expect.equal table.TotalWeight 2L "the final resident retains its weight"
                slots[2].SlotFlags <- slots[2].SlotFlags - SlotBits.PinStep
            }

            test "disposal in a cutoff or weight callback ends a dirty read or clean refill (#438)" {
                for stamped, callback, refill in
                    [
                        false, "weigh", false
                        false, "weigh", true
                        false, "equals", false
                        true, "stamp", false
                        true, "stamp", true
                        true, "equals", false
                        true, "equals", true
                        true, "weigh", false
                        true, "weigh", true
                    ] do
                    for throws in [ false; true ] do
                        use g = new Graph ()
                        use _ = g.Activate ()
                        let src = createSignal 1
                        let mutable table = Unchecked.defaultof<MemoTable<int, int>>
                        let mutable armed = false
                        let mutable lateCalls = 0

                        let invoke name =
                            if table.IsDisposed then
                                lateCalls <- lateCalls + 1
                            elif armed && name = callback then
                                table.Dispose ()

                                if throws then
                                    invalidOp "callback failure after disposal"

                        let comparer =
                            { new IEqualityComparer<int> with
                                member _.Equals(a, b) =
                                    invoke "equals"
                                    a = b

                                member _.GetHashCode(x) = x
                            }

                        let weigh _ =
                            invoke "weigh"
                            1L

                        let stamp v =
                            invoke "stamp"
                            v

                        let compute key =
                            key + src.Value

                        table <-
                            if stamped then
                                MemoTable.CreateByStampWeighted (1L, weigh, stamp, compute, stampComparer = comparer)
                            else
                                MemoTable.CreateWeighted (1L, weigh, compute, comparer = comparer)

                        let mutable retained = Unchecked.defaultof<TableSlot<int, int>>
                        captureSlots table (fun slot -> retained <- slot)
                        table.Get 1 |> ignore

                        if refill then
                            Expect.isTrue (table.Evict 1) "clean payload evicted"
                        else
                            src.Value <- 2

                        armed <- true
                        let mutable observedDisposal = false

                        try
                            if throws then
                                table.TryRead 1 |> ignore
                            else
                                table.Get 1 |> ignore
                        with ex when isDisposedError ex ->
                            observedDisposal <- true

                        Expect.isTrue observedDisposal $"disposed during {callback}, stamped={stamped}, refill={refill}, throws={throws}"
                        Expect.equal retained.Value unset<int> "detached slot released its payload"
                        Expect.equal retained.SlotFlags SlotBits.TagNonValue "pins and residency cleared"
                        Expect.equal lateCalls 0 "no later callback ran"
                        Expect.equal table.SlotCount 0 "slot map cleared"
                        Expect.equal table.ResidentCount 0 "no payload readmitted"
                        Expect.equal table.TotalWeight 0L "weight cleared"
            }

            test "exceptions in compute, stampOf, weigh, comparer, Pending async, and Ok->Evict->Error->Ok stamp clearing (T16, T17, T18, W5)" {
                use g = new Graph ()
                use _ = g.Activate ()

                // 1. Ok v0 -> Evict -> Error -> Ok v0 MUST clear stale stamp on Error so recovery to v0 wakes observer (T17, W5)!
                let failSwitch = createSignal false

                let tbl =
                    createMemoTableByStamp 1 id (fun k -> if k = 1 && failSwitch.Value then invalidOp "boom" else 42)

                let outcomes = ResizeArray<Result<int, string>>()

                createEffect (fun () ->
                    match tbl.TryRead 1 with
                    | Ready v -> outcomes.Add (Ok v)
                    | Failed ex -> outcomes.Add (Error ex.Message)
                    | Pending -> ())

                Expect.sequenceEqual outcomes [ Ok 42 ] "initial Ok 42"

                // Evict key 1 by reading key 2, then flip failSwitch -> true (Error), then back -> false (Ok 42)!
                tbl.Get 2 |> ignore
                Expect.equal (tbl.PeekResident 1) ValueNone "key 1 evicted before error"

                failSwitch.Value <- true
                Expect.sequenceEqual outcomes [ Ok 42; Error "boom" ] "transitioned to Error"

                failSwitch.Value <- false

                Expect.sequenceEqual
                    outcomes
                    [ Ok 42; Error "boom"; Ok 42 ]
                    "recovery back to 42 woke observer (stale stamp was cleared on Error, W5)!"

                // 2. Negative weights clamp to 0L; throwing weigh and throwing stampOf record Status.Error cleanly (T18).
                let weighThrow = createSignal false

                let wTbl =
                    createMemoTableByStampWeighted
                        5L
                        (fun v ->
                            if weighThrow.Value then invalidOp "weigh boom"
                            elif v < 0 then -999L
                            else int64 v)
                        (fun v -> if v = 999 then invalidOp "stamp boom" else v)
                        (fun k -> k)

                Expect.equal (wTbl.Get -5) -5 "negative weight value returned"
                Expect.equal wTbl.TotalWeight 0L "negative weight clamped to 0L"

                match wTbl.TryRead 999 with
                | Failed ex -> Expect.equal ex.Message "stamp boom" "throwing stampOf captured as Failed"
                | other -> failtestf "expected stamp boom failure, got %A" other

                weighThrow.Value <- true

                match wTbl.TryRead 3 with
                | Failed ex -> Expect.equal ex.Message "weigh boom" "throwing weigh captured as Failed"
                | other -> failtestf "expected weigh boom failure, got %A" other

                // 3. Throwing comparer captured cleanly (T18).
                let cmpSig = createSignal 1

                let cTbl =
                    createMemoTableWithComparer (ThrowingComparer 77) 4 (fun _ -> cmpSig.Value)

                Expect.equal (cTbl.Get 1) 1 "initial read ok"
                cmpSig.Value <- 77

                match cTbl.TryRead 1 with
                | Failed ex -> Expect.equal ex.Message "comparer boom" "throwing comparer captured as Failed"
                | other -> failtestf "expected comparer boom, got %A" other

                // 4. AsyncSource Pending propagation through Get / TryRead (T16).
                let asyncSrc = createAsyncSource<int>()
                let aTbl = createMemoTableByStamp 2 id (fun k -> asyncSrc.Value + k)

                Expect.equal (aTbl.TryGet 10) ValueNone "TryGet returns ValueNone untracked when no slot exists"
                Expect.equal aTbl.SlotCount 0 "TryGet on absent key allocated no slot"
                Expect.equal (aTbl.TryRead 10) Pending "Pending while upstream AsyncSource is unsettled"

                let suspVal = createSuspense (fun _ -> -1) (fun () -> aTbl.Get 10)
                Expect.equal suspVal.Value -1 "Suspense caught Pending from MemoTable.Get"

                asyncSrc.Settle 50
                Expect.equal suspVal.Value 60 "Suspense settled to 60 once AsyncSource resolved"
                Expect.equal (aTbl.TryRead 10) (Ready 60) "TryRead now Ready 60"
                Expect.equal (aTbl.TryGet 10) (ValueSome 60) "TryGet returns ValueSome 60 on live slot"
            }

            test "passive Dispose tears down without reentrant flushes, raises ObjectDisposedException afterwards, and obeys createRoot (R3, T2, T5)" {
                use g = new Graph ()
                use _ = g.Activate ()

                let src = createSignal 10
                let tbl1 = createMemoTableByStamp 4 id (fun k -> src.Value + k)
                let tbl2 = createMemoTableByStamp 4 id (fun k -> src.Value + k * 100)
                let activeTbl = createSignal tbl1

                let effectLog = ResizeArray<int>()
                createEffect (fun () -> effectLog.Add (activeTbl.Value.Get 2))

                Expect.sequenceEqual effectLog [ 12 ] "initial table 1 read"

                // Ruling R3: unbatched passive Dispose followed by signal swap must NOT trigger an intermediate flush
                // where the old effect re-runs against the disposed tbl1!
                tbl1.Dispose ()
                Expect.isTrue tbl1.IsDisposed "tbl1 marked disposed"
                Expect.equal tbl1.SlotCount 0 "tbl1 slots cleared"
                Expect.equal tbl1.ResidentCount 0 "tbl1 residents cleared"
                Expect.equal tbl1.TotalWeight 0L "tbl1 weight cleared"
                Expect.equal effectLog.Count 1 "passive Dispose queued ZERO reentrant effect runs!"

                // Idempotent second Dispose
                tbl1.Dispose ()

                activeTbl.Value <- tbl2
                Expect.sequenceEqual effectLog [ 12; 210 ] "effect swapped cleanly to tbl2 with zero ObjectDisposedException"

                // Post-dispose Get, TryGet, and TryRead raise ObjectDisposedException (R3, T5)
                let mutable getDisposed = false

                try
                    tbl1.Get 2 |> ignore
                with ex when isDisposedError ex ->
                    getDisposed <- true

                Expect.isTrue getDisposed "post-dispose Get raised ObjectDisposedException"

                let mutable tryGetDisposed = false

                try
                    tbl1.TryGet 2 |> ignore
                with ex when isDisposedError ex ->
                    tryGetDisposed <- true

                Expect.isTrue tryGetDisposed "post-dispose TryGet raised ObjectDisposedException"

                let mutable tryReadDisposed = false

                try
                    tbl1.TryRead 2 |> ignore
                with ex when isDisposedError ex ->
                    tryReadDisposed <- true

                Expect.isTrue tryReadDisposed "post-dispose TryRead raised ObjectDisposedException"

                // Enclosing createRoot disposal automatically disposes child MemoTable (T2)
                let mutable scopedTbl = Unchecked.defaultof<MemoTable<int, int>>

                let rootOwner =
                    createRoot (fun owner ->
                        scopedTbl <- createMemoTableByStamp 4 id (fun k -> src.Value * k)
                        Expect.equal (scopedTbl.Get 3) 30 "scoped table works while root alive"
                        owner)

                rootOwner.Dispose ()
                Expect.isTrue scopedTbl.IsDisposed "disposing enclosing createRoot disposed MemoTable"
            }

            test "custom keyComparer and null/Option keys work seamlessly" {
                use g = new Graph ()
                use _ = g.Activate ()

                let factor = createSignal 2

                let ciTbl =
                    MemoTable.CreateByStamp (
                        4,
                        id,
                        (fun (s: string) -> (if isNull s then 0 else s.Length) * factor.Value),
                        keyComparer = CaseInsensitiveKeyComparer ()
                    )

                Expect.equal (ciTbl.Get "Hello") 10 "initial Hello"
                Expect.equal (ciTbl.Get "hElLo") 10 "case-insensitive hit"
                Expect.equal ciTbl.SlotCount 1 "shared single slot across case variants"
                Expect.equal (ciTbl.Get null) 0 "null key with custom comparer"
                Expect.equal ciTbl.SlotCount 2 "null key slot + string slot"

                let optTbl =
                    createMemoTableByStamp 2 id (fun (ko: int option) ->
                        match ko with
                        | None -> factor.Value
                        | Some x -> factor.Value + x)

                Expect.equal (optTbl.Get None) 2 "None key"
                Expect.equal (optTbl.Get (Some 5)) 7 "Some 5 key"
                factor.Value <- 10
                Expect.equal (optTbl.Get None) 10 "None key updated"
                Expect.equal (optTbl.Get (Some 5)) 15 "Some 5 key updated"
            }

            test "explicit graph parameter works without ambient Graph.Activate across all MemoTable.Create* overloads" {
                use g = new Graph ()
                let s = Signal<int>(g, 10)
                let t1 = MemoTable.Create (2, (fun k -> k + s.Value), graph = g)

                let t2 =
                    MemoTable.CreateWeighted (4L, (fun _ -> 1L), (fun k -> k + s.Value), graph = g)

                let t3 = MemoTable.CreateByStamp (2, id, (fun k -> k + s.Value), graph = g)

                let t4 =
                    MemoTable.CreateByStampWeighted (4L, (fun _ -> 1L), id, (fun k -> k + s.Value), graph = g)

                Expect.equal (t1.Get 1) 11 "Create explicit graph"
                Expect.equal (t2.Get 2) 12 "CreateWeighted explicit graph"
                Expect.equal (t3.Get 3) 13 "CreateByStamp explicit graph"
                Expect.equal (t4.Get 4) 14 "CreateByStampWeighted explicit graph"
            }

            test
                "memoTable CE supports maxEntries, maxWeight, stamp, stampComparer, comparer, keyComparer, maxDormant, onCycle, and reentrant key stacking (T30)" {
                use g = new Graph ()

                // 1. Static source graph discovery outside g.Activate () + 3-way and! in every memoTable.key position
                let sA = Signal<int>(g, 10)
                let sB = Signal<int>(g, 100)

                let tblFirst =
                    memoTable {
                        maxEntries 1
                        stamp (fun (v: int) -> v % 10)
                        let! k = memoTable.key
                        and! a = sA
                        and! b = sB
                        return k + a + b
                    }

                let tblMid =
                    memoTable {
                        maxEntries 2
                        comparer (ParityComparer ())
                        let! a = sA
                        and! k = memoTable.key
                        and! b = sB
                        return k + a + b
                    }

                let tblLast =
                    memoTable {
                        maxEntries 2
                        let! a = sA
                        and! b = sB
                        and! k = memoTable.key
                        return k + a + b
                    }

                Expect.equal (tblFirst.Get 1) 111 "key first in 3-way and! outside Activate"
                Expect.equal (tblMid.Get 2) 112 "key middle in 3-way and! outside Activate"
                Expect.equal (tblLast.Get 3) 113 "key last in 3-way and! outside Activate"

                // 2. Closed tracking in return expression + reentrant memoTable.key preservation across nested Get & throw
                use _ = g.Activate ()
                let untrackedTailSig = createSignal 50
                let factor = createSignal 2
                let innerFail = createSignal false

                let innerTbl =
                    memoTable {
                        maxEntries 4
                        let! k = memoTable.key
                        let! f = factor
                        // fsharpanalyzer: ignore-line-next RAN017
                        let! failNow = innerFail

                        if failNow && k = 99 then
                            invalidOp "inner boom"

                        // fsharpanalyzer: ignore-line-next RAN016
                        return k * f + untrackedTailSig.Value
                    }

                let outerTbl =
                    memoTable {
                        maxWeight 100L (fun (v: int) -> int64 (abs v % 20))
                        stamp (fun v -> v % 100)
                        stampComparer (ParityComparer ())
                        maxDormant 2
                        let! kBefore = memoTable.key
                        let childOk = innerTbl.Get (kBefore + 10)

                        let childRecovered =
                            try
                                innerTbl.Get 99
                            with _ ->
                                -1

                        let! kAfter = memoTable.key
                        Expect.equal kAfter kBefore "reentrant innerTbl.Get (including throw) must restore outer memoTable.key"
                        return kBefore * 1000 + childOk + childRecovered
                    }

                Expect.equal (outerTbl.Get 5) (5000 + (15 * 2 + 50) + (99 * 2 + 50)) "initial nested memoTable evaluation"

                // Writing untrackedTailSig must NOT wake innerTbl because return ran with tracking closed!
                let mutable effectRuns = 0
                let mutable observedVal = 0

                createEffect (fun () ->
                    effectRuns <- effectRuns + 1
                    observedVal <- innerTbl.Get 15)

                Expect.equal effectRuns 1 "initial effect run"
                Expect.equal observedVal 80 "15 * 2 + 50"
                untrackedTailSig.Value <- 70
                Expect.equal effectRuns 1 "closed return tail did not subscribe to untrackedTailSig"

                innerFail.Value <- true
                factor.Value <- 3
                Expect.equal (outerTbl.Get 5) (5000 + (15 * 3 + 70) - 1) "reentrant throw inside innerTbl preserved outer memoTable.key"

                // 3. keyComparer + onCycle + graph header in memoTable CE
                let cycFlag = createSignal true
                let mutable cycTbl: MemoTable<string, int> = Unchecked.defaultof<_>

                cycTbl <-
                    memoTable {
                        graph g
                        maxEntries 4
                        keyComparer (CaseInsensitiveKeyComparer ())
                        onCycle (fun k -> k.Length * 100)
                        let! k = memoTable.key
                        let! c = cycFlag

                        if c then
                            let! selfVal = cycTbl |> MemoTable.at k
                            return selfVal + 1
                        else
                            return k.Length
                    }

                Expect.equal (cycTbl.Get "Abc") 301 "onCycle fallback inside memoTable CE"
                Expect.equal (cycTbl.Get "aBC") 301 "case-insensitive hit"
                Expect.equal cycTbl.SlotCount 1 "shared slot"
                cycFlag.Value <- false
                Expect.equal (cycTbl.Get "abc") 3 "recovered when cycle condition cleared"
            }

            test
                "MemoTable.at, MemoTable.tryAt, and tryRead compose naturally across memo, effect, editable, draft, boundary, row, asyncMemo, and stream (T29)" {
                use g = new Graph ()
                let baseSig = Signal<int>(g, 10)
                let asyncGate = AsyncSource<int>(g)
                let useAsync = Signal<bool>(g, false)

                let tbl =
                    memoTable {
                        graph g
                        maxEntries 2
                        stamp id
                        let! k = memoTable.key
                        and! b = baseSig
                        // fsharpanalyzer: ignore-line-next RAN017
                        let! gateOn = useAsync

                        if gateOn && k = 7 then
                            let! gVal = asyncGate
                            return k + b + gVal
                        elif k < 0 then
                            return invalidOp "negative key"
                        else
                            return k * 10 + b
                    }

                // 1. Static Phase-1 memo outside g.Activate () resolves tbl.Graph automatically!
                let staticMemo =
                    memo {
                        let! v1 = tbl |> MemoTable.at 1
                        and! v2 = tbl |> MemoTable.at 2
                        return v1 + v2
                    }

                Expect.equal staticMemo.Value (20 + 30) "static and! MemoTable.at outside Activate"

                use _ = g.Activate ()

                // 2. Dynamic key switching in memo + effect + withComparer
                let selectedKey = createSignal 1

                let dynMemo =
                    memo {
                        let! k = selectedKey
                        let! v = tbl |> MemoTable.at k
                        return v + 1
                    }

                let effLog = ResizeArray<int>()

                effect {
                    let! v =
                        tbl
                        |> MemoTable.at 1
                        |> withComparer (ParityComparer ())

                    effLog.Add v
                }

                Expect.equal dynMemo.Value 21 "dynamic key 1"
                Expect.equal (List.ofSeq effLog) [ 20 ] "initial effect withComparer"

                selectedKey.Value <- 3
                Expect.equal dynMemo.Value 41 "switched dynamic key to 3 (evicting key 1 payload while keeping effect subscribed)"

                // Parity unchanged (20 -> 22): withComparer suppresses effect action!
                baseSig.Value <- 12
                Expect.equal (List.ofSeq effLog) [ 20 ] "even parity suppressed by withComparer"
                Expect.equal dynMemo.Value 43 "dynMemo updated to 3*10 + 12 + 1"

                // Parity changed (22 -> 23): effect wakes!
                baseSig.Value <- 13
                Expect.equal (List.ofSeq effLog) [ 20; 23 ] "odd parity woke effect"

                // 3. editable, draft, row, boundary, tryRead, and MemoTable.tryAt
                let ed =
                    editable {
                        let! v = tbl |> MemoTable.at 2
                        return v * 2
                    }

                let dr =
                    draft {
                        let! v = tbl |> MemoTable.at 2
                        return v * 3
                    }

                Expect.equal ed.Value 66 "editable over MemoTable.at"
                Expect.equal dr.Value 99 "draft over MemoTable.at"

                let itemsSig = createSignal [ 1; 2 ]

                let proj =
                    createProjection id id (fun () -> itemsSig.Value)
                    |> Projection.mapWith (fun key readItem ->
                        row {
                            let! item = readItem
                            and! bonus = tbl |> MemoTable.at key
                            return item + bonus
                        })

                Expect.equal (proj.Get 1) (1 + 23) "row CE combining item accessor with MemoTable.at"
                Expect.equal (proj.Get 2) (2 + 33) "row CE key 2"

                // Pending & Failed propagation through boundary, tryRead, and MemoTable.tryAt
                useAsync.Value <- true

                let bnd =
                    boundary {
                        pending (fun _ -> -100)
                        failed (fun _ _ -> -200)
                        let! k = selectedKey
                        let! v = tbl |> MemoTable.at k
                        return v
                    }

                let badgeViaTryAt =
                    memo {
                        let! k = selectedKey

                        match! tryRead (tbl |> MemoTable.tryAt k) with
                        | Ready (ValueSome v) -> return $"ok:{v}"
                        | Ready ValueNone -> return "cold"
                        | Pending -> return "pending"
                        | Failed _ -> return "failed"
                    }

                let badgeViaTryRead =
                    memo {
                        let! k = selectedKey

                        match! tryRead (tbl |> MemoTable.at k) with
                        | Ready v -> return $"ok:{v}"
                        | Pending -> return "pending"
                        | Failed _ -> return "failed"
                    }

                selectedKey.Value <- 999
                Expect.equal badgeViaTryAt.Value "cold" "MemoTable.tryAt returns ValueNone untracked without allocating slot"
                Expect.isFalse (tbl.ContainsKey 999) "MemoTable.tryAt did not allocate slot 999"

                selectedKey.Value <- 7
                Expect.equal bnd.Value -100 "boundary catches Pending slot via MemoTable.at"
                Expect.equal badgeViaTryAt.Value "pending" "MemoTable.tryAt |> tryRead surfaces Pending on live slot"
                Expect.equal badgeViaTryRead.Value "pending" "tryRead (MemoTable.at) surfaces Pending"

                asyncGate.Settle 100
                Expect.equal bnd.Value (7 + 13 + 100) "boundary settles once asyncGate settles"
                Expect.equal badgeViaTryAt.Value "ok:120" "MemoTable.tryAt settles"
                Expect.equal badgeViaTryRead.Value "ok:120" "tryRead settles"

                selectedKey.Value <- -1
                Expect.equal bnd.Value -200 "boundary catches Failed slot via MemoTable.at"
                Expect.equal badgeViaTryAt.Value "failed" "MemoTable.tryAt surfaces Failed"
                Expect.equal badgeViaTryRead.Value "failed" "tryRead surfaces Failed"

                // 4. asyncMemo and stream consuming MemoTable.at
                selectedKey.Value <- 1

                let am =
                    asyncMemo {
                        let! v = tbl |> MemoTable.at 1
                        return! Task.FromResult (v + 5)
                    }

                let mutable streamSink: StreamSink<int> = Unchecked.defaultof<_>

                let st =
                    stream {
                        fold 0 (+)
                        let! v = tbl |> MemoTable.at 1

                        return
                            StreamSource.create (fun s _ ->
                                streamSink <- s
                                s.Next v
                                TaskCompletionSource<unit>().Task :> Task)
                    }

                // Trigger stream subscription by reading TryValue
                st.TryValue |> ignore
                streamSink.Next 7

                match st.TryValue with
                | Ready total -> Expect.equal total (23 + 7) "stream fold over MemoTable.at"
                | other -> failtestf "expected Ready stream fold, got %A" other

                // Settle synchronous Task.FromResult flight
                if g.PendingWork > 0 then
                    g.Pump () |> ignore

                match am.TryValue with
                | Ready v -> Expect.equal v 28 "asyncMemo over MemoTable.at settled synchronously"
                | Pending -> () // under promise delivery in Fable, microtask settles asynchronously
                | Failed ex -> raise ex
            }

            test "randomized 100-seed differential trace fuzzer vs unbounded Dictionary<K, Memo<V>> oracle (T9a & T9b)" {
                for seed in 1u .. 100u do
                    use g = new Graph ()
                    use _ = g.Activate ()
                    let rootOwner = getOwner ()
                    let rng = Rng seed

                    let sigs = Array.init 4 (fun i -> createSignal (i + 1))
                    let maxW = int64 (rng.Next 4) // includes 0, 1, 2, 3!
                    let maxDorm = rng.Next 3 // includes 0, 1, 2!
                    let useStamp = (seed % 2u) = 0u

                    let oracleMemos = Dictionary<int, Memo<int * int>>()
                    let mutable tblRef = Unchecked.defaultof<MemoTable<int, int * int>>

                    let rule (k: int) : int * int =
                        let sIdx = abs k % 4
                        let v0 = sigs[sIdx].Value

                        let raw =
                            if k >= 4 then
                                let childKey = k % 4
                                let _, cv = tblRef.Get childKey
                                v0 + cv + k
                            else
                                v0 * 3 + k

                        // Pair (raw, raw / 3): stamp/comparer compares snd (`raw / 3`)!
                        (raw, raw / 3)

                    // Pre-create all 8 keys in the unbounded Memo oracle at root scope (since Memo+runWithOwner inside Pure fails per W6!).
                    for k in 0..7 do
                        let sIdx = abs k % 4

                        let m =
                            createMemoWithComparer
                                { new IEqualityComparer<int * int> with
                                    member _.Equals((_, a), (_, b)) = a = b
                                    member _.GetHashCode((_, a)) = a
                                }
                                (fun _ ->
                                    let v0 = sigs[sIdx].Value

                                    let raw =
                                        if k >= 4 then
                                            let _, cv = oracleMemos[k % 4].Value
                                            v0 + cv + k
                                        else
                                            v0 * 3 + k

                                    (raw, raw / 3))

                        oracleMemos[k] <- m

                    let getOracle (k: int) : Memo<int * int> =
                        oracleMemos[k]

                    let tbl =
                        if useStamp then
                            MemoTable.CreateByStampWeighted (maxW, (fun (raw, _) -> int64 (abs raw % 5)), snd, rule, maxDormantNodes = maxDorm)
                        else
                            MemoTable.CreateWeighted (
                                maxW,
                                (fun (raw, _) -> int64 (abs raw % 5)),
                                rule,
                                comparer =
                                    { new IEqualityComparer<int * int> with
                                        member _.Equals((_, a), (_, b)) = a = b
                                        member _.GetHashCode((_, a)) = a
                                    },
                                maxDormantNodes = maxDorm
                            )

                    tblRef <- tbl

                    // Attach two persistent downstream effects on both MemoTable and the unbounded Memo oracle!
                    let mutable mtEffRuns0 = 0
                    let mutable orEffRuns0 = 0
                    let mutable mtSettled0 = -999
                    let mutable orSettled0 = -999

                    let mutable mtEffRuns1 = 0
                    let mutable orEffRuns1 = 0
                    let mutable mtSettled1 = -999
                    let mutable orSettled1 = -999

                    let kEff0 = rng.Next 8
                    let kEff1 = rng.Next 8

                    createEffect (fun () ->
                        mtEffRuns0 <- mtEffRuns0 + 1
                        mtSettled0 <- snd (tbl.Get kEff0))

                    createEffect (fun () ->
                        orEffRuns0 <- orEffRuns0 + 1
                        orSettled0 <- snd (getOracle kEff0).Value)

                    createEffect (fun () ->
                        mtEffRuns1 <- mtEffRuns1 + 1
                        mtSettled1 <- snd (tbl.Get kEff1))

                    createEffect (fun () ->
                        orEffRuns1 <- orEffRuns1 + 1
                        orSettled1 <- snd (getOracle kEff1).Value)

                    for step in 1..30 do
                        match rng.Next 5 with
                        | 0 ->
                            // Signal write
                            let si = rng.Next 4
                            let nv = rng.Next 20
                            sigs[si].Value <- nv
                        | 1 ->
                            // Batched multi-signal write
                            batch (fun () ->
                                sigs[rng.Next 4].Value <- rng.Next 20
                                sigs[rng.Next 4].Value <- rng.Next 20)
                        | 2 ->
                            // Direct Get comparison
                            let k = rng.Next 8
                            let (_, mtTag) = tbl.Get k
                            let (_, orTag) = (getOracle k).Value
                            Expect.equal mtTag orTag $"seed={seed} step={step} Get({k}) tag mismatch"
                        | 3 ->
                            // Explicit eviction
                            let k = rng.Next 8
                            tbl.Evict k |> ignore
                        | _ ->
                            // Dynamic MaxWeight resize & Trim
                            tbl.MaxWeight <- int64 (rng.Next 5)
                            tbl.Trim ()

                        // Invariant checks after every settled step:
                        Expect.isTrue
                            (tbl.TotalWeight <= tbl.MaxWeight)
                            $"seed={seed} step={step} TotalWeight={tbl.TotalWeight} > MaxWeight={tbl.MaxWeight}"

                        Expect.equal mtSettled0 orSettled0 $"seed={seed} step={step} eff0 settled mismatch"
                        Expect.equal mtSettled1 orSettled1 $"seed={seed} step={step} eff1 settled mismatch"

                        if useStamp then
                            // Theorem T9a: ByStamp guarantees EXACT effect run-count equality!
                            Expect.equal mtEffRuns0 orEffRuns0 $"seed={seed} step={step} ByStamp eff0 run count mismatch"
                            Expect.equal mtEffRuns1 orEffRuns1 $"seed={seed} step={step} ByStamp eff1 run count mismatch"
                        else
                            // Theorem T9b: ByComparer guarantees conservative wakeups (mtEffRuns >= orEffRuns) and exact settled value!
                            Expect.isTrue (mtEffRuns0 >= orEffRuns0) $"seed={seed} step={step} ByComparer eff0 lost wakeup"
                            Expect.isTrue (mtEffRuns1 >= orEffRuns1) $"seed={seed} step={step} ByComparer eff1 lost wakeup"
            }
#if !FABLE_COMPILER
            // .NET only: System.WeakReference and GC.Collect have no Fable implementation.
            untracedOnly (
                test "evicted payloads and oversized R5 reads release GC references while keeping live observers wired (T3, T22, T26)" {
                    use g = new Graph ()
                    use _ = g.Activate ()

                    let sigA = createSignal 1
                    let refs = ResizeArray<WeakReference>()

                    let allocateTracked k =
                        let p = HeavyPayload (k, k + sigA.Value)
                        refs.Add (WeakReference (box p))
                        p

                    let tbl =
                        MemoTable.CreateByStampWeighted (
                            4L,
                            (fun (p: HeavyPayload) -> if p.Id >= 500 then 100L else 1L),
                            (fun p -> p.Tag),
                            allocateTracked,
                            maxDormantNodes = 4
                        )

                    // Subscribe a persistent effect to key 0 (it will soon be payload-evicted, yet its observer stays live!).
                    let mutable observedTag0 = 0
                    createEffect (fun () -> observedTag0 <- (tbl.Get 0).Tag)
                    Expect.equal observedTag0 1 "initial key 0 tag"

                    let exerciseInHelperFrame () =
                        for k in 1..200 do
                            (tbl.Get k).Tag |> ignore

                        // Also exercise 50 oversized R5 reads (weight 100 > maxWeight 4)
                        for k in 500..549 do
                            (tbl.Get k).Tag |> ignore

                    exerciseInHelperFrame ()

                    GC.Collect ()
                    GC.WaitForPendingFinalizers ()
                    GC.Collect ()

                    let alive =
                        refs
                        |> Seq.filter (fun r -> r.IsAlive)
                        |> Seq.length

                    // Out of 251 HeavyPayload allocations, at most 4 resident + tiny JIT register slack can remain alive!
                    Expect.isTrue (alive <= 8) $"expected <= 8 HeavyPayload instances retained out of {refs.Count}, got {alive}"

                    // And key 0's live effect STILL wakes when sigA changes!
                    sigA.Value <- 10
                    Expect.equal observedTag0 10 "live effect on key 0 still woke after GC reclaimed its evicted payload!"
                }
            )
#endif
        ]
