namespace Ranvier

open System
open System.Collections.Generic
open System.Runtime.CompilerServices

/// <summary>
/// Raised when a <see cref="T:Ranvier.MemoTable`2"/> computation recursively demands a key that is already
/// active on the current evaluation stack and no <c>onCycle</c> recovery function was configured.
/// </summary>
#if FABLE_COMPILER
type CycleDetectedException(key: obj, ?message: string) =
    inherit
        Exception(
            match message with
            | Some m -> m
            | None ->
                let rendered =
                    if obj.ReferenceEquals (key, null) then
                        "<null>"
                    else
                        string key in

                $"A MemoTable dependency cycle was detected while evaluating key '{rendered}'."
        )

    /// <summary>The boxed key whose active slot was re-entered.</summary>
    member _.Key = key
#else
type CycleDetectedException(key: obj, message: string) =
    inherit InvalidOperationException(message)

    /// <summary>Creates a cycle exception naming the offending key.</summary>
    new(key: obj) =
        CycleDetectedException (
            key,
            let rendered =
                if obj.ReferenceEquals (key, null) then
                    "<null>"
                else
                    string key in

            $"A MemoTable dependency cycle was detected while evaluating key '{rendered}'."
        )

    /// <summary>The boxed key whose active slot was re-entered.</summary>
    member _.Key = key
#endif

/// <summary>
/// Bit-packed control flags for a <c>TableSlot</c>.
/// </summary>
/// <remarks>
/// Bits 0..1 hold payload tag (0 = NonValue, 1 = Resident, 2 = Evicted), bit 2 HasStamp, bit 3 InPayloadLru,
/// bit 4 InDormantRing, bit 5 Refilling, and bits 6..29 a 24-bit pin count (step = 64, Smi-safe &lt; 2^30).
/// </remarks>
module internal SlotBits =
    [<Literal>]
    let TagNonValue = 0

    [<Literal>]
    let TagResident = 1

    [<Literal>]
    let TagEvicted = 2

    [<Literal>]
    let TagMask = 0x3

    [<Literal>]
    let HasStamp = 0x4

    [<Literal>]
    let InPayloadLru = 0x8

    [<Literal>]
    let InDormantRing = 0x10

    [<Literal>]
    let Refilling = 0x20

    [<Literal>]
    let LowFlagsMask = 0x3F

    [<Literal>]
    let HotResidentMask = 0x23

    [<Literal>]
    let CleanReadyIdleMask = 0x33C

    [<Literal>]
    let PinStep = 64

/// <summary>
/// Key map supporting both <see cref="T:Ranvier.Platform.KeyMap`2"/> (default structural/equatable keys, null-safe)
/// and an explicit custom <see cref="T:System.Collections.Generic.IEqualityComparer`1"/> (also null-safe).
/// </summary>
[<Sealed; AllowNullLiteral>]
type internal SlotKeyMap<'K, 'V when 'K: equality and 'V: not struct>(customComparer: IEqualityComparer<'K> voption) =
    let useCustom =
        match customComparer with
        | ValueSome _ -> true
        | ValueNone -> false

    let defaultMap =
        match customComparer with
        | ValueSome _ -> Unchecked.defaultof<Platform.KeyMap<'K, 'V>>
        | ValueNone -> Platform.KeyMap<'K, 'V>()

    let customDict =
        match customComparer with
        | ValueSome cmp -> Dictionary<'K, 'V>(cmp)
        | ValueNone -> null

    let mutable hasNull = false
    let mutable nullVal = Unchecked.defaultof<'V>

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    static member inline private IsNullKey(key: 'K) =
#if FABLE_COMPILER
        obj.ReferenceEquals (box key, null)
#else
        not typeof<'K>.IsValueType
        && obj.ReferenceEquals (box key, null)
#endif

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    member _.Find(key: 'K) : 'V =
        if not useCustom then
            defaultMap.Find key
        elif SlotKeyMap<'K, 'V>.IsNullKey key then
            if hasNull then nullVal else Unchecked.defaultof<'V>
        else
            let mutable found = Unchecked.defaultof<'V>

            if customDict.TryGetValue (key, &found) then
                found
            else
                Unchecked.defaultof<'V>

    member _.Set(key: 'K, value: 'V) =
        if not useCustom then
            defaultMap.Set (key, value)
        elif SlotKeyMap<'K, 'V>.IsNullKey key then
            hasNull <- true
            nullVal <- value
        else
            customDict[key] <- value

    member _.Remove(key: 'K) =
        if not useCustom then
            defaultMap.Remove key
        elif SlotKeyMap<'K, 'V>.IsNullKey key then
            hasNull <- false
            nullVal <- Unchecked.defaultof<'V>
        else
            customDict.Remove key |> ignore

    member _.Count =
        if not useCustom then
            defaultMap.Count
        else
            customDict.Count + (if hasNull then 1 else 0)

    member _.Clear() =
        if not useCustom then
            defaultMap.Clear ()
        else
            customDict.Clear ()
            hasNull <- false
            nullVal <- Unchecked.defaultof<'V>

    member _.Iterate(f: 'K -> 'V -> unit) =
        if not useCustom then
            defaultMap.Iterate f
        else
            if hasNull then
                f Unchecked.defaultof<'K> nullVal

            for kv in customDict do
                f kv.Key kv.Value

/// <summary>
/// Base per-key reactive control block owned by a <see cref="T:Ranvier.MemoTable`2"/>.
/// </summary>
/// <remarks>
/// Holds the <c>MemoNode</c>, cached payload, bit-packed <c>SlotFlags</c> + 24-bit pin count, cached weight (<c>-1L</c> marks a
/// transient oversized value awaiting unpin), and intrusive doubly-linked payload-LRU and dormant-ring pointers.
/// </remarks>
[<AbstractClass>]
type internal TableSlot<'K, 'V>(key: 'K, initialNode: MemoNode) =
#if FABLE_COMPILER && !RANVIER_TRACE
    inherit MemoOnRunner<obj>()
#endif
    let mutable node = initialNode

    [<DefaultValue>]
    val mutable Value: 'V

    [<DefaultValue>]
    val mutable SlotFlags: int

    [<DefaultValue>]
    val mutable Weight: int64

    [<DefaultValue>]
    val mutable LruPrev: TableSlot<'K, 'V>

    [<DefaultValue>]
    val mutable LruNext: TableSlot<'K, 'V>

    [<DefaultValue>]
    val mutable DormantPrev: TableSlot<'K, 'V>

    [<DefaultValue>]
    val mutable DormantNext: TableSlot<'K, 'V>

#if FABLE_COMPILER && !RANVIER_TRACE
    [<DefaultValue>]
    val mutable FableMemo: Memo<obj>
#endif

    member _.Key = key

    member _.Node
        with [<MethodImpl(MethodImplOptions.AggressiveInlining)>] get () = node
        and internal set v = node <- v

    member inline this.IsPinned = this.SlotFlags >= SlotBits.PinStep

    member inline this.IsResident =
        (this.SlotFlags &&& SlotBits.TagMask) = SlotBits.TagResident

    member inline this.IsEvicted =
        (this.SlotFlags &&& SlotBits.TagMask) = SlotBits.TagEvicted

    member inline this.IsActiveOrRefilling =
        let n = node

        let nodeActive =
#if !RANVIER_TRACE
            (n.Flags &&& NodeFlags.ActiveMask) <> 0
#else
#if FABLE_COMPILER
            n.Active <> 0uy
#else
            n.ActiveField <> 0uy
#endif
#endif

        nodeActive
        || (this.SlotFlags &&& SlotBits.Refilling) <> 0

    member inline _.IsStaleAndLive =
        let n = node
#if !RANVIER_TRACE
        (n.Flags &&& NodeFlags.FreshMask) <> 0
        && (n.Flags &&& NodeFlags.Disposed) = 0
#else
#if FABLE_COMPILER
        n.Freshness <> Freshness.Clean && not n.Disposed
#else
        n.FreshnessField <> Freshness.Clean
        && not n.DisposedField
#endif
#endif

    member inline this.IsCleanReadyIdleResident =
        let n = node
#if !RANVIER_TRACE
        (n.Flags &&& SlotBits.CleanReadyIdleMask) = 0
        && (this.SlotFlags &&& SlotBits.HotResidentMask) = SlotBits.TagResident
#else
#if FABLE_COMPILER
        StatusBits.isCleanAndReady n.Freshness n.StatusField
        && n.Active = 0uy
        && (this.SlotFlags &&& SlotBits.HotResidentMask) = SlotBits.TagResident
#else
        StatusBits.isCleanAndReady n.FreshnessField n.StatusField
        && n.ActiveField = 0uy
        && (this.SlotFlags &&& SlotBits.HotResidentMask) = SlotBits.TagResident
#endif
#endif

    abstract RunDirtyFromNode: MemoNode -> unit
    abstract ClearStampField: unit -> unit
#if RANVIER_TRACE
    abstract BoxedStamp: obj
#endif

#if FABLE_COMPILER && !RANVIER_TRACE
    override this.Execute
        (
            origin: INode,
            n: MemoNode,
            _outputEqual: IEqualityComparer<obj>,
            _previous: obj,
            previousStatus: Status,
            previousFailure: Failure,
            _previousPending: INode
        ) : obj =
        this.Moved <- this.ExecuteFableBody (origin, n, previousStatus, previousFailure)
        null

    abstract ExecuteFableBody: INode * MemoNode * Status * Failure -> bool
#endif

#if RANVIER_TRACE
    interface ITracedNode with
        member _.TraceGraph = box node.Graph
#endif

    interface INode with
        member _.Id = node.NodeId

        member _.Status =
            node.Status
            ||| Staleness.ofFreshness node.Freshness

type internal IMemoTableOps<'K, 'V> =
    abstract KeepStampOnPayloadEvict: bool
    abstract CreateTypedSlot: key: 'K * node: MemoNode -> TableSlot<'K, 'V>
    abstract RefillCleanSlot: slot: TableSlot<'K, 'V> -> 'V

/// <summary>
/// Bounded on-demand reactive memoization table mapping <c>'K</c> to derived <c>'V</c> under an <c>O(1)</c> intrusive weighted LRU
/// cache (<c>TotalWeight &lt;= MaxWeight</c> when unpinned); also configurable via <c>Ranvier.CE.memoTable</c>.
/// </summary>
/// <remarks>
/// Uses <c>O(ResidentCount)</c> payloads plus <c>O(observed + min(unobserved, MaxDormantNodes))</c> slots (+ 1 <c>'Stamp</c>/slot
/// when stamped), preserving observer edges across eviction and owning slots internally (safe in <c>createMemo</c>/<c>untrack</c>).
/// Use <c>Lookup&lt;'K, 'V&gt;</c> for <c>affected</c>-driven state projections and <c>KeyedCollection&lt;'K, 'V&gt;</c> for mutable rows.
/// </remarks>
[<AbstractClass>]
type MemoTable<'K, 'V when 'K: equality>
    internal
    (
        graph: Graph,
        compute: 'K -> 'V,
        weighOpt: ('V -> int64) voption,
        initialMaxWeight: int64,
        initialMaxDormantNodes: int,
        keyComparer: IEqualityComparer<'K> voption,
        onCycle: ('K -> 'V) voption
    ) =
    do
        if initialMaxWeight < 0L then
            invalidArg "maxWeight" "maxWeight must be non-negative."

        if initialMaxDormantNodes < 0 then
            invalidArg "maxDormantNodes" "maxDormantNodes must be non-negative."

    let scope = new Owner (graph.Root)
#if RANVIER_TRACE
    let tableTraceId = graph.NextId ()
#endif
    let hasWeigh = weighOpt.IsSome
    let mutable link: OwnerLink = null
    let mutable disposed = false
    let mutable maxWeight = initialMaxWeight

    let mutable maxEntries =
#if FABLE_COMPILER
        if Platform.bigGt initialMaxWeight 2147483647L then
            2147483647
        else
            int initialMaxWeight
#else
        if initialMaxWeight > 2147483647L then
            2147483647
        else
            int initialMaxWeight
#endif

    let mutable maxDormantNodes = initialMaxDormantNodes

    let slots = SlotKeyMap<'K, TableSlot<'K, 'V>>(keyComparer)

    // Intrusive O(1) doubly-linked payload LRU ring (head = MRU, tail = LRU).
    let mutable lruHead: TableSlot<'K, 'V> = Unchecked.defaultof<_>
    let mutable lruTail: TableSlot<'K, 'V> = Unchecked.defaultof<_>
    let mutable residentCount = 0
#if FABLE_COMPILER
    let mutable totalWeight = 0L
#else
    let mutable weightHi = 0
    let mutable weightLo = 0UL
#endif

    // Intrusive O(1) doubly-linked dormant candidate ring (head = newest, tail = oldest).
    let mutable dormantHead: TableSlot<'K, 'V> = Unchecked.defaultof<_>
    let mutable dormantTail: TableSlot<'K, 'V> = Unchecked.defaultof<_>
    let mutable dormantCount = 0

    // Pure-scope host state for cycle recovery (`onCycle`).
    let mutable cycleViolated = false
    let mutable ops: IMemoTableOps<'K, 'V> = Unchecked.defaultof<_>

#if !FABLE_COMPILER && !RANVIER_TRACE
    [<DefaultValue>]
    static val mutable private slotCbField: Func<MemoNode, Node, bool>

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    static member private InitSlotCb() =
        let cb =
            Func<MemoNode, Node, bool>(fun n _child ->
                (Platform.fastCast<TableSlot<'K, 'V>> n.OwnerMemo).RunDirtyFromNode n
                false)

        MemoTable<'K, 'V>.slotCbField <- cb
        cb

    static member inline private SlotCb =
        let cb = MemoTable<'K, 'V>.slotCbField

        if obj.ReferenceEquals (cb, null) then
            MemoTable<'K, 'V>.InitSlotCb()
        else
            cb
#endif
#if FABLE_COMPILER && RANVIER_TRACE
    static let slotRunFn: MemoNode -> unit =
        fun (n: MemoNode) -> (Platform.fastCast<TableSlot<'K, 'V>> n.OwnerMemo).RunDirtyFromNode n
#endif
#if !FABLE_COMPILER && RANVIER_TRACE
    [<DefaultValue>]
    static val mutable private slotRunFnField: Action<MemoNode>

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    static member private InitSlotRunFn() =
        let fn =
            Action<MemoNode>(fun n -> (Platform.fastCast<TableSlot<'K, 'V>> n.OwnerMemo).RunDirtyFromNode n)

        MemoTable<'K, 'V>.slotRunFnField <- fn
        fn

    static member inline private SlotRunFn =
        let fn = MemoTable<'K, 'V>.slotRunFnField

        if obj.ReferenceEquals (fn, null) then
            MemoTable<'K, 'V>.InitSlotRunFn()
        else
            fn
#endif

    member internal this.AttachToEnclosingOwner() =
        ops <- box this :?> IMemoTableOps<'K, 'V>
        let owner = graph.CurrentOwner
#if RANVIER_TRACE
        Tracer.MemoTableNew (graph, tableTraceId, owner)
#endif
        Tracer.OwnerAdopt (owner, scope, false)
        link <- owner.AttachLinked this

    member internal _.Graph = graph
#if RANVIER_TRACE
    member internal _.TableTraceId = tableTraceId
#endif
    member internal _.TableScope = scope
    member internal _.ComputeFn = compute
    member internal _.WeighOpt = weighOpt

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    member internal _.EvalWeight(v: 'V) : int64 =
        match weighOpt with
        | ValueNone -> 1L
        | ValueSome wf ->
            let raw = wf v
            if raw <= 0L then 0L else raw

    // -------------------------------------------------------------------------
    // Intrusive O(1) Payload LRU operations (Theorem T24)
    // -------------------------------------------------------------------------

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    member internal _.TouchLru(slot: TableSlot<'K, 'V>) =
        if not (obj.ReferenceEquals (lruHead, slot)) then
            let prv = slot.LruPrev
            let nxt = slot.LruNext

            if not (obj.ReferenceEquals (prv, null)) then
                prv.LruNext <- nxt

            if not (obj.ReferenceEquals (nxt, null)) then
                nxt.LruPrev <- prv
            else
                lruTail <- prv

            slot.LruPrev <- Unchecked.defaultof<_>
            slot.LruNext <- lruHead

            if not (obj.ReferenceEquals (lruHead, null)) then
                lruHead.LruPrev <- slot
            else
                lruTail <- slot

            lruHead <- slot

#if FABLE_COMPILER
    member private _.AddWeight(weight: int64) =
        totalWeight <- Platform.bigAdd totalWeight weight

    member private _.SubtractWeight(weight: int64) =
        totalWeight <- Platform.bigSub totalWeight weight

    member private _.ExceedsMaxWeight() =
        if hasWeigh then
            Platform.bigGt totalWeight maxWeight
        else
            residentCount > maxEntries
#else
    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    member private _.AddWeight(weight: int64) =
        let next = weightLo + uint64 weight

        if next < weightLo then
            weightHi <- weightHi + 1

        weightLo <- next

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    member private _.SubtractWeight(weight: int64) =
        let amount = uint64 weight

        if weightLo < amount then
            weightHi <- weightHi - 1

        weightLo <- weightLo - amount

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    member private _.ExceedsMaxWeight() =
        if hasWeigh then
            weightHi <> 0 || weightLo > uint64 maxWeight
        else
            residentCount > maxEntries
#endif

    member internal this.AdmitUnit
        (
            slot: TableSlot<'K, 'V>,
            nextVal: 'V,
            clearMask: int,
            extraFlags: int,
            hasOuterReaderPin: bool
#if RANVIER_TRACE
            ,
            evictedTraceState: int,
            boxedStamp: obj
#endif
        ) =
        if maxEntries = 0 then
            this.UnlinkLru slot

            slot.SlotFlags <-
                (slot.SlotFlags &&& clearMask)
                ||| SlotBits.TagEvicted
                ||| extraFlags

            if hasOuterReaderPin then
                slot.Value <- nextVal
                slot.Weight <- -1L
            else
                slot.Value <- Unchecked.defaultof<'V>
                slot.Weight <- 0L
#if RANVIER_TRACE
            Tracer.SlotState (graph, slot.Node.NodeId, tableTraceId, evictedTraceState, true, boxedStamp)
#endif
        else
            slot.Value <- nextVal

            let fl =
                (slot.SlotFlags &&& clearMask)
                ||| SlotBits.TagResident
                ||| extraFlags

            if (fl &&& SlotBits.InPayloadLru) <> 0 then
                slot.SlotFlags <- fl
                this.TouchLru slot
            else
                slot.SlotFlags <- fl ||| SlotBits.InPayloadLru
                slot.LruPrev <- Unchecked.defaultof<_>
                slot.LruNext <- lruHead

                if not (obj.ReferenceEquals (lruHead, null)) then
                    lruHead.LruPrev <- slot
                else
                    lruTail <- slot

                lruHead <- slot
                residentCount <- residentCount + 1

#if RANVIER_TRACE
            Tracer.SlotState (graph, slot.Node.NodeId, tableTraceId, int TraceSlotState.Resident, false, boxedStamp)
#endif

            if residentCount > maxEntries then
                let mutable cur = lruTail

                while residentCount > maxEntries
                      && not (obj.ReferenceEquals (cur, null)) do
                    let prev = cur.LruPrev

                    if not cur.IsPinned && not cur.IsActiveOrRefilling then
                        this.EvictResident cur

                    cur <- prev

    member internal this.PushOrUpdateLru(slot: TableSlot<'K, 'V>, newWeight: int64) =
        let fl = slot.SlotFlags

        if (fl &&& SlotBits.InPayloadLru) <> 0 then
            this.SubtractWeight slot.Weight
            this.AddWeight newWeight
            slot.Weight <- newWeight
            this.TouchLru slot
        else
            slot.Weight <- newWeight
            slot.SlotFlags <- fl ||| SlotBits.InPayloadLru
            slot.LruPrev <- Unchecked.defaultof<_>
            slot.LruNext <- lruHead

            if not (obj.ReferenceEquals (lruHead, null)) then
                lruHead.LruPrev <- slot
            else
                lruTail <- slot

            lruHead <- slot
            residentCount <- residentCount + 1
            this.AddWeight newWeight

    member internal this.UnlinkLru(slot: TableSlot<'K, 'V>) =
        let fl = slot.SlotFlags

        if (fl &&& SlotBits.InPayloadLru) <> 0 then
            let prv = slot.LruPrev
            let nxt = slot.LruNext

            if not (obj.ReferenceEquals (prv, null)) then
                prv.LruNext <- nxt
            else
                lruHead <- nxt

            if not (obj.ReferenceEquals (nxt, null)) then
                nxt.LruPrev <- prv
            else
                lruTail <- prv

            slot.LruPrev <- Unchecked.defaultof<_>
            slot.LruNext <- Unchecked.defaultof<_>

            if hasWeigh then
                this.SubtractWeight slot.Weight
                slot.Weight <- 0L

            residentCount <- residentCount - 1
            slot.SlotFlags <- fl &&& ~~~SlotBits.InPayloadLru

    // -------------------------------------------------------------------------
    // Intrusive O(1) Dormant candidate ring operations (Theorem T4, T26)
    // -------------------------------------------------------------------------

    member internal _.PushDormant(slot: TableSlot<'K, 'V>) =
        let fl = slot.SlotFlags

        if (fl &&& SlotBits.InDormantRing) = 0 then
            slot.SlotFlags <- fl ||| SlotBits.InDormantRing
            slot.DormantPrev <- Unchecked.defaultof<_>
            slot.DormantNext <- dormantHead

            if not (obj.ReferenceEquals (dormantHead, null)) then
                dormantHead.DormantPrev <- slot
            else
                dormantTail <- slot

            dormantHead <- slot
            dormantCount <- dormantCount + 1

    member internal _.UnlinkDormant(slot: TableSlot<'K, 'V>) =
        let fl = slot.SlotFlags

        if (fl &&& SlotBits.InDormantRing) <> 0 then
            let prv = slot.DormantPrev
            let nxt = slot.DormantNext

            if not (obj.ReferenceEquals (prv, null)) then
                prv.DormantNext <- nxt
            else
                dormantHead <- nxt

            if not (obj.ReferenceEquals (nxt, null)) then
                nxt.DormantPrev <- prv
            else
                dormantTail <- prv

            slot.DormantPrev <- Unchecked.defaultof<_>
            slot.DormantNext <- Unchecked.defaultof<_>
            dormantCount <- dormantCount - 1
            slot.SlotFlags <- fl &&& ~~~SlotBits.InDormantRing

    member internal _.SetOps(v: IMemoTableOps<'K, 'V>) = ops <- v

    member private this.EvictResident(slot: TableSlot<'K, 'V>) =
        this.UnlinkLru slot
        slot.Value <- Unchecked.defaultof<'V>

        if ops.KeepStampOnPayloadEvict then
            slot.SlotFlags <-
                (slot.SlotFlags &&& ~~~SlotBits.TagMask)
                ||| SlotBits.TagEvicted
        else
            slot.ClearStampField ()

            slot.SlotFlags <-
                (slot.SlotFlags
                 &&& ~~~(SlotBits.TagMask ||| SlotBits.HasStamp))
                ||| SlotBits.TagEvicted

        if slot.Node.ObserverCount = 0 then
            this.PushDormant slot

#if RANVIER_TRACE
        let evictState =
            if (slot.SlotFlags &&& SlotBits.HasStamp) <> 0 then
                int TraceSlotState.StampEvicted
            else
                int TraceSlotState.Evicted

        Tracer.SlotState (graph, slot.Node.NodeId, tableTraceId, evictState, false, slot.BoxedStamp)
#endif

    member internal this.EvictSlotPayload(slot: TableSlot<'K, 'V>) : bool =
        if
            slot.IsPinned
            || slot.IsActiveOrRefilling
            || not slot.IsResident
        then
            false
        else
            this.EvictResident slot
            true

    member internal this.TrimLru() =
        if not hasWeigh then
            let mutable cur = lruTail

            while residentCount > maxEntries
                  && not (obj.ReferenceEquals (cur, null)) do
                let prev = cur.LruPrev

                if not cur.IsPinned && not cur.IsActiveOrRefilling then
                    this.EvictResident cur

                cur <- prev
        else
            let mutable cur = lruTail

            while this.ExceedsMaxWeight ()
                  && not (obj.ReferenceEquals (cur, null)) do
                let prev = cur.LruPrev

                if not cur.IsPinned && not cur.IsActiveOrRefilling then
                    this.EvictResident cur

                cur <- prev

    member internal this.RetireDormantSlot(slot: TableSlot<'K, 'V>) : bool =
        let n = slot.Node

        if
            slot.IsPinned
            || slot.IsActiveOrRefilling
            || n.ObserverCount <> 0
        then
            false
        else
            this.UnlinkLru slot
            this.UnlinkDormant slot
            slots.Remove slot.Key
            slot.Value <- Unchecked.defaultof<'V>
            slot.ClearStampField ()
            slot.SlotFlags <- SlotBits.TagNonValue

            if not n.IsDisposed then
                n.SetDisposed ()
                Tracer.NodeDispose (graph, n.NodeId)
                n.Detach ()
                n.SourcesField.Clear (n :> IComputation)

            true

    member internal this.TrimDormant() =
        let mutable cur = dormantTail

        while dormantCount > maxDormantNodes
              && not (obj.ReferenceEquals (cur, null)) do
            let prev = cur.DormantPrev

            if cur.Node.ObserverCount <> 0 then
                this.UnlinkDormant cur
            elif not cur.IsPinned && not cur.IsActiveOrRefilling then
                this.RetireDormantSlot cur |> ignore

            cur <- prev

    member private this.NewSlot(key: 'K) : TableSlot<'K, 'V> =
#if !FABLE_COMPILER && !RANVIER_TRACE
        let n = MemoNode (graph, ScopeMode.Pure, false, MemoTable<'K, 'V>.SlotCb)
        let slot = ops.CreateTypedSlot (key, n)
        n.OwnerMemo <- box slot
#if RANVIER_COUNTERS
        Counters.MemoCreated ()
#endif
        Tracer.Bind (n.Observers, graph, n.NodeId)
        Tracer.Bind (n.SourcesField, graph, n.NodeId)
        Tracer.MemoNew (graph, n.NodeId, scope)
        scope.AttachLink n
        this.PushDormant slot
        slots.Set (key, slot)
        slot
#else
#if FABLE_COMPILER && !RANVIER_TRACE
        let slot = ops.CreateTypedSlot (key, Unchecked.defaultof<MemoNode>)

        let m =
            graph.RunOwned (scope, fun () -> Memo<obj>.CreateCombinator(graph, box slot, 5uy, Unchecked.defaultof<_>))

        let n = Platform.fastCast<MemoNode>((m :> IMemoHandle).UnwrapMemoNode())
        slot.Node <- n
        slot.FableMemo <- m
        this.PushDormant slot
        slots.Set (key, slot)
        slot
#else
#if FABLE_COMPILER
        let n = MemoNode (graph, ScopeMode.Pure, slotRunFn)
#else
        let n = MemoNode (graph, ScopeMode.Pure, MemoTable<'K, 'V>.SlotRunFn)
#endif
        let slot = ops.CreateTypedSlot (key, n)
        n.OwnerMemo <- box slot
#if RANVIER_COUNTERS
        Counters.MemoCreated ()
#endif
        Tracer.Bind (n.Observers, graph, n.NodeId)
        Tracer.Bind (n.SourcesField, graph, n.NodeId)
        Tracer.MemoNew (graph, n.NodeId, scope)
        Tracer.Part (graph, n.NodeId, tableTraceId, box key)
        scope.AttachLink n
        this.PushDormant slot
        slots.Set (key, slot)
        slot
#endif
#endif

    member private this.RunPureCycle(recoverFn: 'K -> 'V, key: 'K) : 'V =
        let outerViolated = cycleViolated
        cycleViolated <- false

        try
            try
                let result = graph.RunUntrackedHostedArg (this :> IScopeHost, recoverFn, key)

                if cycleViolated then
                    raise (InvalidOperationException (ScopeMessages.forMode ScopeMode.Pure))

                result
            with
            | ex when
                cycleViolated
                && ScopeMessages.isViolation (ScopeMessages.forMode ScopeMode.Pure) ex
                ->
                reraise ()
            | _ when cycleViolated -> raise (InvalidOperationException (ScopeMessages.forMode ScopeMode.Pure))
        finally
            cycleViolated <- outerViolated

    // -------------------------------------------------------------------------
    // Public Hot-Path & Slow-Path Read API (Theorem T19)
    // -------------------------------------------------------------------------

    /// <summary>
    /// Tracked read of <c>key</c>'s memoized value, creating its slot on miss, refreshing stale dependencies, and refilling
    /// evicted payloads within <c>MaxWeight</c>.
    /// </summary>
    /// <remarks>
    /// <c>O(1)</c> amortized hash lookup and intrusive LRU move when resident and clean; <c>O(compute + stale deps + evictions)</c>
    /// on cache miss, stale refresh, or clean payload refill.
    /// </remarks>
    /// <exception cref="T:System.ObjectDisposedException">The table has been disposed.</exception>
    /// <exception cref="T:Ranvier.CycleDetectedException"><c>key</c> is already active and no <c>onCycle</c> handler was provided.</exception>
    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    member this.Get(key: 'K) : 'V =
        if disposed then
            this.ThrowDisposed ()

        let slot = slots.Find key

        if not (obj.ReferenceEquals (slot, null)) then
            if slot.IsCleanReadyIdleResident then
                this.TouchLru slot
                graph.Track (slot.Node :> ISource)
                slot.Value
            else
                this.GetSlow (key, slot)
        else
            this.GetSlow (key, Unchecked.defaultof<_>)

    /// <summary>
    /// Non-throwing tracked read of <c>key</c>, creating and evaluating its slot on demand and returning <c>Ready</c>,
    /// <c>Pending</c>, or <c>Failed</c>.
    /// </summary>
    /// <remarks>
    /// <c>O(1)</c> amortized hash lookup and intrusive LRU move when resident and clean; <c>O(compute + stale deps + evictions)</c>
    /// on miss, stale refresh, or refill.
    /// </remarks>
    /// <exception cref="T:System.ObjectDisposedException">The table has been disposed.</exception>
    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    member this.TryRead(key: 'K) : Reading<'V> =
        if disposed then
            this.ThrowDisposed ()

        let slot = slots.Find key

        if not (obj.ReferenceEquals (slot, null)) then
            if slot.IsCleanReadyIdleResident then
                this.TouchLru slot
                graph.Track (slot.Node :> ISource)
                Ready slot.Value
            else
                this.TryReadSlow (key, slot)
        else
            this.TryReadSlow (key, Unchecked.defaultof<_>)

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    member private _.ThrowDisposed<'R>() : 'R =
        raise (ObjectDisposedException (nameof MemoTable))

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    member private this.GetSlow(key: 'K, existing: TableSlot<'K, 'V>) : 'V =
        if
            not (obj.ReferenceEquals (existing, null))
            && existing.IsActiveOrRefilling
        then
            match onCycle with
            | ValueSome recoverFn -> this.RunPureCycle (recoverFn, key)
            | ValueNone -> raise (CycleDetectedException (box key))
        else
            let slot =
                if obj.ReferenceEquals (existing, null) then
                    this.NewSlot key
                else
                    existing

            // Pre-Track pin (+64) protects slot across RefreshForRead, RefillClean, pull settlement, and Track (T13, T14).
            slot.SlotFlags <- slot.SlotFlags + SlotBits.PinStep

            try
                let n = slot.Node
                let needsSettle = NodeOps.RefreshForRead n

                if disposed then
                    if needsSettle then
                        graph.FinishPullSettle ()

                    this.ThrowDisposed ()

                let st = n.Status

                if StatusBits.isUnready st then
                    let fail = n.FailureField

                    if needsSettle then
                        graph.FinishPullSettle ()

                    graph.Track (n :> ISource)

                    if needsSettle && slot.IsStaleAndLive then
                        graph.MarkReaderCheck ()

                    if StatusBits.isPending st then
                        raise (graph.NotReady (slot :> INode))

                    graph.Raise fail
                    Unchecked.defaultof<'V>
                elif slot.IsResident then
                    let currentVal = slot.Value
                    this.TouchLru slot

                    if needsSettle then
                        graph.FinishPullSettle ()
                        graph.Track (n :> ISource)

                        if slot.IsStaleAndLive then
                            graph.MarkReaderCheck ()
                    else
                        graph.Track (n :> ISource)

                    currentVal
                elif slot.Weight = -1L then
                    // Ruling R5: consume transient oversized value computed during RefreshForRead without second eval.
                    let oversizedVal = slot.Value
                    slot.Value <- Unchecked.defaultof<'V>
                    slot.Weight <- 0L

                    if needsSettle then
                        graph.FinishPullSettle ()
                        graph.Track (n :> ISource)

                        if slot.IsStaleAndLive then
                            graph.MarkReaderCheck ()
                    else
                        graph.Track (n :> ISource)

                    oversizedVal
                else
                    // Clean + Evicted slot: refill payload without incrementing RunsField or clearing Unannounced (T6, T7, T23).
                    let refilledVal = this.RefillCleanWithPull (slot, needsSettle)

                    if disposed then
                        if needsSettle then
                            graph.FinishPullSettle ()

                        this.ThrowDisposed ()

                    let stAfter = n.Status

                    if StatusBits.isUnready stAfter then
                        let failAfter = n.FailureField

                        if needsSettle then
                            graph.FinishPullSettle ()

                        graph.Track (n :> ISource)

                        if needsSettle && slot.IsStaleAndLive then
                            graph.MarkReaderCheck ()

                        if StatusBits.isPending stAfter then
                            raise (graph.NotReady (slot :> INode))

                        graph.Raise failAfter
                        Unchecked.defaultof<'V>
                    else
                        if needsSettle then
                            graph.FinishPullSettle ()

                        graph.Track (n :> ISource)

                        if needsSettle && slot.IsStaleAndLive then
                            graph.MarkReaderCheck ()

                        refilledVal
            finally
                let fl = slot.SlotFlags - SlotBits.PinStep
                slot.SlotFlags <- fl

                if fl < SlotBits.PinStep then
                    if slot.Weight = -1L then
                        slot.Weight <- 0L
                        slot.Value <- Unchecked.defaultof<'V>

                    if not disposed then
                        if this.ExceedsMaxWeight () then
                            this.TrimLru ()

                        if dormantCount > maxDormantNodes then
                            this.TrimDormant ()

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    member private this.TryReadSlow(key: 'K, existing: TableSlot<'K, 'V>) : Reading<'V> =
        if
            not (obj.ReferenceEquals (existing, null))
            && existing.IsActiveOrRefilling
        then
            match onCycle with
            | ValueSome recoverFn ->
                try
                    Ready (this.RunPureCycle (recoverFn, key))
                with ex ->
                    Failed ex
            | ValueNone -> Failed (CycleDetectedException (box key) :> exn)
        else
            let slot =
                if obj.ReferenceEquals (existing, null) then
                    this.NewSlot key
                else
                    existing

            slot.SlotFlags <- slot.SlotFlags + SlotBits.PinStep

            try
                let n = slot.Node
                let needsSettle = NodeOps.RefreshForRead n

                if disposed then
                    if needsSettle then
                        graph.FinishPullSettle ()

                    this.ThrowDisposed ()

                let st = n.Status

                if StatusBits.isUnready st then
                    let fail = n.FailureField

                    if needsSettle then
                        graph.FinishPullSettle ()

                    graph.Track (n :> ISource)

                    if needsSettle && slot.IsStaleAndLive then
                        graph.MarkReaderCheck ()

                    if StatusBits.isPending st then
                        Pending
                    else
                        Failed fail.Error
                elif slot.IsResident then
                    let currentVal = slot.Value
                    this.TouchLru slot

                    if needsSettle then
                        graph.FinishPullSettle ()
                        graph.Track (n :> ISource)

                        if slot.IsStaleAndLive then
                            graph.MarkReaderCheck ()
                    else
                        graph.Track (n :> ISource)

                    Ready currentVal
                elif slot.Weight = -1L then
                    let oversizedVal = slot.Value
                    slot.Value <- Unchecked.defaultof<'V>
                    slot.Weight <- 0L

                    if needsSettle then
                        graph.FinishPullSettle ()
                        graph.Track (n :> ISource)

                        if slot.IsStaleAndLive then
                            graph.MarkReaderCheck ()
                    else
                        graph.Track (n :> ISource)

                    Ready oversizedVal
                else
                    let refilledVal = this.RefillCleanWithPull (slot, needsSettle)

                    if disposed then
                        if needsSettle then
                            graph.FinishPullSettle ()

                        this.ThrowDisposed ()

                    let stAfter = n.Status

                    if StatusBits.isUnready stAfter then
                        let failAfter = n.FailureField

                        if needsSettle then
                            graph.FinishPullSettle ()

                        graph.Track (n :> ISource)

                        if needsSettle && slot.IsStaleAndLive then
                            graph.MarkReaderCheck ()

                        if StatusBits.isPending stAfter then
                            Pending
                        else
                            Failed failAfter.Error
                    else
                        if needsSettle then
                            graph.FinishPullSettle ()

                        graph.Track (n :> ISource)

                        if needsSettle && slot.IsStaleAndLive then
                            graph.MarkReaderCheck ()

                        Ready refilledVal
            finally
                let fl = slot.SlotFlags - SlotBits.PinStep
                slot.SlotFlags <- fl

                if fl < SlotBits.PinStep then
                    if slot.Weight = -1L then
                        slot.Weight <- 0L
                        slot.Value <- Unchecked.defaultof<'V>

                    if not disposed then
                        if this.ExceedsMaxWeight () then
                            this.TrimLru ()

                        if dormantCount > maxDormantNodes then
                            this.TrimDormant ()

    member private _.RefillCleanWithPull(slot: TableSlot<'K, 'V>, outerPullActive: bool) : 'V =
        if outerPullActive || graph.Deferring then
            ops.RefillCleanSlot slot
        else
            graph.EnterPull ()

            try
                ops.RefillCleanSlot slot
            finally
                graph.ExitPull ()

    /// <summary>
    /// Tracked read of <c>key</c> if a live slot exists; returns <c>ValueNone</c> untracked in <c>O(1)</c> time and <c>O(1)</c>
    /// space without allocating a slot when absent.
    /// </summary>
    /// <remarks>
    /// When a live slot exists, matches <c>Get</c>: <c>O(1)</c> when resident and clean, or <c>O(compute + stale deps + evictions)</c>
    /// when stale or evicted, raising on pending, failed, or cyclic state.
    /// </remarks>
    /// <exception cref="T:System.ObjectDisposedException">The table has been disposed.</exception>
    member this.TryGet(key: 'K) : 'V voption =
        if disposed then
            this.ThrowDisposed ()

        let slot = slots.Find key

        if obj.ReferenceEquals (slot, null) then
            ValueNone
        else
            ValueSome (this.Get key)

    member internal this.TryReadExisting(key: 'K) : Reading<'V voption> =
        if disposed then
            this.ThrowDisposed ()

        let slot = slots.Find key

        if obj.ReferenceEquals (slot, null) then
            Ready ValueNone
        else
            match this.TryRead key with
            | Ready v -> Ready (ValueSome v)
            | Pending -> Pending
            | Failed ex -> Failed ex

#if !FABLE_COMPILER
    /// <summary>
    /// <c>TryGet</c> in the <c>TryGetValue</c> shape: <c>true</c> with the value when a live slot exists for <c>key</c>
    /// (<c>O(1)</c> time and <c>O(1)</c> space when absent or clean-resident).
    /// </summary>
    /// <exception cref="T:System.ObjectDisposedException">The table has been disposed.</exception>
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
    /// Untracked <c>O(1)</c>-time, <c>O(1)</c>-space lookup returning <c>ValueSome</c> when <c>key</c> holds a resident LRU
    /// payload, or <c>ValueNone</c> when absent, evicted, or unready, without refreshing or moving LRU order.
    /// </summary>
    member _.PeekResident(key: 'K) : 'V voption =
        if disposed then
            ValueNone
        else
            let slot = slots.Find key

            if
                not (obj.ReferenceEquals (slot, null))
                && slot.IsResident
            then
                ValueSome slot.Value
            else
                ValueNone

    /// <summary>
    /// Untracked <c>O(1)</c>-time, <c>O(1)</c>-space check returning <c>true</c> when <c>key</c> has a live slot (resident or evicted).
    /// </summary>
    member _.ContainsKey(key: 'K) : bool =
        not disposed
        && not (obj.ReferenceEquals (slots.Find key, null))

    /// <summary>
    /// Untracked <c>O(1)</c> diagnostic returning the dirty recompute count of <c>key</c>'s live slot, or <c>0</c> when absent.
    /// </summary>
    member _.SlotRuns(key: 'K) : int =
        if disposed then
            0
        else
            let slot = slots.Find key

            if obj.ReferenceEquals (slot, null) then
                0
            else
                slot.Node.RunsField

    /// <summary>
    /// Evicts <c>key</c>'s cached payload <c>'V</c> if resident, unpinned, and idle, retaining its reactive slot for live
    /// observers. Returns <c>true</c> when a resident payload was evicted.
    /// </summary>
    /// <remarks>
    /// <c>O(1)</c> when pinned, absent, or retained for observers; <c>O(sources)</c> if dormant-ring trimming retires an
    /// unobserved slot.
    /// </remarks>
    member this.Evict(key: 'K) : bool =
        if disposed then
            false
        else
            let slot = slots.Find key

            if obj.ReferenceEquals (slot, null) then
                false
            else
                let evicted = this.EvictSlotPayload slot

                if dormantCount > maxDormantNodes then
                    this.TrimDormant ()

                evicted

    /// <summary>
    /// Enforces <c>MaxWeight</c> on resident payloads and <c>MaxDormantNodes</c> on unobserved slots.
    /// </summary>
    /// <remarks>
    /// Runs in <c>O(evicted entries)</c> for LRU weight trimming, plus an <c>O(SlotCount)</c> slot scan and <c>O(retired sources)</c>
    /// detach when <c>SlotCount &gt; MaxDormantNodes</c>.
    /// </remarks>
    member this.Trim() =
        if not disposed then
            this.TrimLru ()

            if slots.Count > maxDormantNodes then
                slots.Iterate (fun _ slot ->
                    if
                        slot.Node.ObserverCount = 0
                        && (slot.SlotFlags &&& SlotBits.InDormantRing) = 0
                    then
                        this.PushDormant slot)

            this.TrimDormant ()

    /// <summary>The total number of live slots (resident + payload-evicted), read untracked.</summary>
    member _.SlotCount = if disposed then 0 else slots.Count

    /// <summary>The number of slots currently holding a resident <c>'V</c> in the LRU ring, read untracked.</summary>
    member _.ResidentCount = residentCount

    /// <summary>The untracked sum of resident payload weights, capped at <c>Int64.MaxValue</c>.</summary>
    member _.TotalWeight =
        if not hasWeigh then
            int64 residentCount
        else if
#if FABLE_COMPILER
            Platform.bigGt totalWeight Int64.MaxValue
        then
            Int64.MaxValue
        else
            totalWeight
#else
            weightHi <> 0 || weightLo > uint64 Int64.MaxValue
        then
            Int64.MaxValue
        else
            int64 weightLo
#endif

    /// <summary>
    /// Maximum total weight of resident payloads. Lowering <c>MaxWeight</c> immediately trims unpinned LRU tail entries.
    /// </summary>
    member this.MaxWeight
        with get () = maxWeight
        and set (v: int64) =
            if v < 0L then
                invalidArg "MaxWeight" "MaxWeight must be non-negative."

            maxWeight <- v

            maxEntries <-
#if FABLE_COMPILER
                if Platform.bigGt v 2147483647L then 2147483647 else int v
#else
                if v > 2147483647L then 2147483647 else int v
#endif

            if not disposed && this.ExceedsMaxWeight () then
                this.TrimLru ()

    /// <summary>
    /// Maximum number of unobserved (<c>ObserverCount = 0</c>) slots retained before passive retirement.
    /// Lowering <c>MaxDormantNodes</c> immediately trims unpinned dormant slots.
    /// </summary>
    member this.MaxDormantNodes
        with get () = maxDormantNodes
        and set (v: int) =
            if v < 0 then
                invalidArg "MaxDormantNodes" "MaxDormantNodes must be non-negative."

            maxDormantNodes <- v

            if not disposed then
                this.Trim ()

    /// <summary>True once <c>Dispose</c> has been called or the enclosing owner has been disposed.</summary>
    member _.IsDisposed = disposed

    /// <summary>
    /// Passively disposes the table, releasing all cached payloads, slots, and upstream subscriptions without queuing reentrant
    /// effect flushes. Idempotent.
    /// </summary>
    /// <remarks>Runs in <c>O(SlotCount + resident sources)</c> across live slots and their upstream edges.</remarks>
    member _.Dispose() =
        if not disposed then
            disposed <- true

            if not (Platform.isNull link) then
                link.Detach ()
                link <- null

            slots.Iterate (fun _ slot ->
                let n = slot.Node
                slot.Value <- Unchecked.defaultof<'V>
                slot.ClearStampField ()
                slot.Weight <- 0L
                slot.LruPrev <- Unchecked.defaultof<_>
                slot.LruNext <- Unchecked.defaultof<_>
                slot.DormantPrev <- Unchecked.defaultof<_>
                slot.DormantNext <- Unchecked.defaultof<_>
                slot.SlotFlags <- slot.SlotFlags &&& ~~~SlotBits.LowFlagsMask

                if not n.IsDisposed then
                    n.SetDisposed ()
                    Tracer.NodeDispose (graph, n.NodeId)
                    n.Detach ()
                    n.SourcesField.Clear (n :> IComputation))

            slots.Clear ()
            lruHead <- Unchecked.defaultof<_>
            lruTail <- Unchecked.defaultof<_>
            residentCount <- 0
#if FABLE_COMPILER
            totalWeight <- 0L
#else
            weightHi <- 0
            weightLo <- 0UL
#endif
            dormantHead <- Unchecked.defaultof<_>
            dormantTail <- Unchecked.defaultof<_>
            dormantCount <- 0
#if RANVIER_TRACE
            Tracer.NodeDispose (graph, tableTraceId)
#endif
            scope.Dispose ()

    interface IDisposable with
        member this.Dispose() =
            this.Dispose ()

    interface IOwned with
        member this.Release() =
            link <- null
            this.Dispose ()

    interface IScopeHost with
        member _.CanOwn = false

        member _.Scope =
            cycleViolated <- true
            raise (InvalidOperationException (ScopeMessages.forMode ScopeMode.Pure))

/// <summary>Shared execution helpers for <c>ValueTableSlot</c> and <c>StampTableSlot</c>.</summary>
module internal TableSlotExec =
    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    let inline clearFreshAndUnannounced (n: MemoNode) =
#if !RANVIER_TRACE
        n.Flags <-
            n.Flags
            &&& ~~~(NodeFlags.FreshMask ||| NodeFlags.Unannounced)
#else
#if FABLE_COMPILER
        n.Freshness <- Freshness.Clean
        n.Unannounced <- false
#else
        n.FreshnessField <- Freshness.Clean
        n.UnannouncedField <- false
#endif
#endif

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    let inline setActiveBody (n: MemoNode) =
#if !RANVIER_TRACE
        n.Flags <-
            (n.Flags &&& ~~~NodeFlags.ActiveMask)
            ||| NodeFlags.ActiveBody
#else
#if FABLE_COMPILER
        n.Active <- 1uy
#else
        n.ActiveField <- 1uy
#endif
#endif

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    let inline clearActive (n: MemoNode) =
#if !RANVIER_TRACE
        n.Flags <- n.Flags &&& ~~~NodeFlags.ActiveMask
#else
#if FABLE_COMPILER
        n.Active <- 0uy
#else
        n.ActiveField <- 0uy
#endif
#endif

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    let inline isViolated (n: MemoNode) =
#if !RANVIER_TRACE
        (n.Flags &&& NodeFlags.Violated) <> 0
#else
#if FABLE_COMPILER
        n.Violated
#else
        n.ViolatedField
#endif
#endif

    [<MethodImpl(MethodImplOptions.AggressiveInlining)>]
    let inline clearViolated (n: MemoNode) =
#if !RANVIER_TRACE
        n.Flags <- n.Flags &&& ~~~NodeFlags.Violated
#else
#if FABLE_COMPILER
        n.Violated <- false
#else
        n.ViolatedField <- false
#endif
#endif

#if FABLE_COMPILER
    let runHostedCompute (n: MemoNode) compute key =
#if !RANVIER_TRACE
        let result = n.Graph.RunHostedNode (n, compute, key)
#else
        let result = n.Graph.RunHosted (n :> IComputation, compute, key)
#endif
        if isViolated n then
            raise (InvalidOperationException (ScopeMessages.forMode ScopeMode.Pure))

        result
#else
    let runHostedCompute<'K, 'V> (n: MemoNode) (compute: 'K -> 'V) (key: 'K) (outVal: byref<'V>) : exn =
        let g = n.Graph
        let saved = g.EnterHostedNode n
        let mutable computed = Unchecked.defaultof<'V>

        let err =
            try
                computed <- compute key

                if g.RaisedPending || isViolated n then
                    g.CheckRaised ()

                    if isViolated n then
                        raise (InvalidOperationException (ScopeMessages.forMode ScopeMode.Pure))

                null
            with ex ->
                ex

        g.LeaveHosted saved
        outVal <- computed
        err
#endif

    let finishSources (n: MemoNode) =
        if n.IsDisposed then
            n.SourcesField.Clear (n :> IComputation)
        else
            n.SourcesField.EndRun (n :> IComputation)

    let recordBodyException<'K, 'V when 'K: equality>
        (table: MemoTable<'K, 'V>)
        (slot: TableSlot<'K, 'V>)
        (n: MemoNode)
        (ex: exn)
        (previousFailure: Failure)
        =
        let g = n.Graph
        table.UnlinkLru slot
        slot.Value <- Unchecked.defaultof<'V>
        slot.ClearStampField ()
        slot.Weight <- 0L

        slot.SlotFlags <-
            slot.SlotFlags
            &&& ~~~(SlotBits.TagMask ||| SlotBits.HasStamp)

#if RANVIER_TRACE
        Tracer.SlotState (g, n.NodeId, table.TableTraceId, int TraceSlotState.Empty, false, null)
#endif

        if isViolated n then
            clearViolated n
            n.FailureField <- g.FailureOf (ScopeMessages.failure ScopeMode.Pure ex, slot :> INode, previousFailure)
            n.SetStatusError ()
        else
            match ex with
            | NotReadyException source ->
                n.PendingSourceField <- source
                n.SetStatusPending ()
            | _ ->
                n.FailureField <- g.FailureOf (ex, slot :> INode, previousFailure)
                n.SetStatusError ()

    let statusMoved (n: MemoNode) (previousStatus: Status) (previousFailure: Failure) =
        n.Status <> previousStatus
        || (not (obj.ReferenceEquals (n.FailureField, previousFailure))
            && Failure.Moved (n.FailureField, previousFailure))

    let finishPublish (n: MemoNode) (g: Graph) (moved: bool) (payloadBoxed: obj) =
        if moved then
            Tracer.Moved (g, n.NodeId, Failure.Payload (n.FailureField, payloadBoxed))
            NodeOps.NotifyMoved n
            Tracer.Notified g
            Tracer.RunEnd (g, n.NodeId, n.Status)

            if g.QueuePending then
                g.OweFlush ()
        else
            Tracer.RunEnd (g, n.NodeId, n.Status)

        let becameStale =
#if !RANVIER_TRACE
            (n.Flags &&& NodeFlags.FreshMask) <> 0
#else
#if FABLE_COMPILER
            n.Freshness <> Freshness.Clean
#else
            n.FreshnessField <> Freshness.Clean
#endif
#endif

        if becameStale then
#if !RANVIER_TRACE
            n.Flags <- n.Flags ||| NodeFlags.Unannounced
#else
#if FABLE_COMPILER
            n.Unannounced <- true
#else
            n.UnannouncedField <- true
#endif
#endif
            g.NoteStaleTransition ()

/// <summary>Slot subtype for <c>ValueMemoTable</c> (<c>IEqualityComparer&lt;'V&gt;</c> cutoff).</summary>
[<Sealed>]
type internal ValueTableSlot<'K, 'V when 'K: equality>(table: ValueMemoTable<'K, 'V>, key: 'K, node: MemoNode) =
    inherit TableSlot<'K, 'V>(key, node)

    override _.ClearStampField() = ()
#if RANVIER_TRACE
    override _.BoxedStamp = null
#endif

    override this.RunDirtyFromNode(n: MemoNode) =
        table.ExecuteDirtyValueSlot (this, n, true)
        |> ignore

#if FABLE_COMPILER && !RANVIER_TRACE
    override this.ExecuteFableBody(_origin, n, previousStatus, previousFailure) =
        table.ExecuteFableValueBody (this, n, previousStatus, previousFailure)
#endif

/// <summary>
/// <c>MemoTable</c> specialization using <c>IEqualityComparer&lt;'V&gt;</c> cutoff: resident slots suppress equal recomputations
/// while evicted slots conservatively propagate moves when dirtied.
/// </summary>
and [<Sealed>] internal ValueMemoTable<'K, 'V when 'K: equality>
    (
        graph: Graph,
        compute: 'K -> 'V,
        valueEqual: IEqualityComparer<'V>,
        weighOpt: ('V -> int64) voption,
        maxWeight: int64,
        maxDormantNodes: int,
        keyComparer: IEqualityComparer<'K> voption,
        onCycle: ('K -> 'V) voption
    ) =
    inherit MemoTable<'K, 'V>(graph, compute, weighOpt, maxWeight, maxDormantNodes, keyComparer, onCycle)

    let hasWeigh = weighOpt.IsSome
    let safeValueEq = SafeEquality.isSafe valueEqual

    interface IMemoTableOps<'K, 'V> with
        member _.KeepStampOnPayloadEvict = false

        member this.CreateTypedSlot(key, node) =
            ValueTableSlot<'K, 'V>(this, key, node) :> TableSlot<'K, 'V>

        member this.RefillCleanSlot(baseSlot) =
            this.RefillCleanValueSlot baseSlot

    member private this.AdmitComputedValue(slot: ValueTableSlot<'K, 'V>, nextVal: 'V, w: int64, hasOuterReaderPin: bool) =
        if not hasWeigh then
            this.AdmitUnit (
                slot,
                nextVal,
                ~~~(SlotBits.TagMask ||| SlotBits.HasStamp),
                0,
                hasOuterReaderPin
#if RANVIER_TRACE
                ,
                int TraceSlotState.Evicted,
                null
#endif
            )
        elif w > this.MaxWeight then
            // Ruling R5 (Theorem T22): oversized value bypasses LRU without evicting warm entries!
            this.UnlinkLru slot

            slot.SlotFlags <-
                (slot.SlotFlags
                 &&& ~~~(SlotBits.TagMask ||| SlotBits.HasStamp))
                ||| SlotBits.TagEvicted

            if hasOuterReaderPin then
                slot.Value <- nextVal
                slot.Weight <- -1L
            else
                slot.Value <- Unchecked.defaultof<'V>
                slot.Weight <- 0L
#if RANVIER_TRACE
            Tracer.SlotState (slot.Node.Graph, slot.Node.NodeId, this.TableTraceId, int TraceSlotState.Evicted, true, null)
#endif
        else
            slot.Value <- nextVal

            slot.SlotFlags <-
                (slot.SlotFlags
                 &&& ~~~(SlotBits.TagMask ||| SlotBits.HasStamp))
                ||| SlotBits.TagResident

            this.PushOrUpdateLru (slot, w)
#if RANVIER_TRACE
            Tracer.SlotState (slot.Node.Graph, slot.Node.NodeId, this.TableTraceId, int TraceSlotState.Resident, false, null)
#endif
            this.TrimLru ()

    member internal this.ExecuteDirtyValueSlot(slot: ValueTableSlot<'K, 'V>, n: MemoNode, fullWrapper: bool) : bool =
        let g = n.Graph
        // Pin slot across its own recompute so reentrant fan-out cannot evict or retire it (T13, T14, W3).
        slot.SlotFlags <- slot.SlotFlags + SlotBits.PinStep

        try
            let prevTag = slot.SlotFlags &&& SlotBits.TagMask
            let prevVal = slot.Value
            let prevStatus = n.Status
            let prevFailure = n.FailureField

            if fullWrapper then
                TableSlotExec.clearFreshAndUnannounced n

                if not (Platform.isNull (box n.PendingSourceField)) then
                    n.PendingSourceField <- Platform.nil ()

                n.SetStatusNone ()
                n.FailureField <- Platform.nil ()
                n.RunsField <- n.RunsField + 1
#if RANVIER_COUNTERS
                Counters.MemoRecomputed ()
#endif
                Tracer.RunStart (g, n.NodeId, n.RunsField)
                TableSlotExec.setActiveBody n

            n.SourcesField.BeginRun ()
            let mutable nextVal = Unchecked.defaultof<'V>
#if FABLE_COMPILER
            let bodyEx =
                try
                    nextVal <- TableSlotExec.runHostedCompute n this.ComputeFn slot.Key
                    null
                with ex ->
                    ex
#else
            let bodyEx = TableSlotExec.runHostedCompute n this.ComputeFn slot.Key &nextVal
#endif
            TableSlotExec.clearActive n
            TableSlotExec.finishSources n

            if n.IsDisposed then
                if fullWrapper then
                    Tracer.RunEnd (g, n.NodeId, n.Status)

                false
            elif not (Platform.isNull bodyEx) then
                TableSlotExec.recordBodyException this slot n bodyEx prevFailure
                let moved = TableSlotExec.statusMoved n prevStatus prevFailure

                if fullWrapper then
                    TableSlotExec.finishPublish n g moved null

                moved
            else
                let mutable w = 1L
                let mutable moved = true
                let mutable postEx: exn = null

                try
                    if
                        prevStatus = Status.None
                        && prevTag = SlotBits.TagResident
                    then
                        moved <- not (ComparerSentinel.equals valueEqual prevVal nextVal)
                    else
                        // Conservative wakeup on NonValue, unready, or Evicted without stamp (R2, T9b, W4).
                        moved <- true

                    if hasWeigh && not n.IsDisposed then
                        w <- this.EvalWeight nextVal
                with ex ->
                    postEx <- ex

                if n.IsDisposed then
                    if fullWrapper then
                        Tracer.RunEnd (g, n.NodeId, n.Status)

                    false
                elif not (Platform.isNull postEx) then
                    TableSlotExec.recordBodyException this slot n postEx prevFailure
                    let errMoved = TableSlotExec.statusMoved n prevStatus prevFailure

                    if fullWrapper then
                        TableSlotExec.finishPublish n g errMoved null

                    errMoved
                else
                    // Outer reader holds at least 1 pin in addition to our own +1 pin => SlotFlags >= 2 * PinStep.
                    let hasOuterPin = slot.SlotFlags >= (SlotBits.PinStep * 2)
                    this.AdmitComputedValue (slot, nextVal, w, hasOuterPin)

                    if fullWrapper then
#if RANVIER_TRACE
                        TableSlotExec.finishPublish n g moved (if moved then box nextVal else null)
#else
                        TableSlotExec.finishPublish n g moved null
#endif

                    moved
        finally
            slot.SlotFlags <- slot.SlotFlags - SlotBits.PinStep

#if FABLE_COMPILER && !RANVIER_TRACE
    member internal this.ExecuteFableValueBody(slot: ValueTableSlot<'K, 'V>, n: MemoNode, prevStatus: Status, prevFailure: Failure) : bool =
        slot.SlotFlags <- slot.SlotFlags + SlotBits.PinStep

        try
            let prevTag = slot.SlotFlags &&& SlotBits.TagMask
            let prevVal = slot.Value
            n.SourcesField.BeginRun ()
            let mutable nextVal = Unchecked.defaultof<'V>
#if FABLE_COMPILER
            let bodyEx =
                try
                    nextVal <- TableSlotExec.runHostedCompute n this.ComputeFn slot.Key
                    null
                with ex ->
                    ex
#else
#endif
            TableSlotExec.clearActive n
            TableSlotExec.finishSources n

            if n.IsDisposed then
                false
            elif not (Platform.isNull bodyEx) then
                TableSlotExec.recordBodyException this slot n bodyEx prevFailure
                TableSlotExec.statusMoved n prevStatus prevFailure
            else
                let mutable w = 1L
                let mutable moved = true
                let mutable postEx: exn = null

                try
                    if
                        prevStatus = Status.None
                        && prevTag = SlotBits.TagResident
                    then
                        moved <- not (ComparerSentinel.equals valueEqual prevVal nextVal)
                    else
                        moved <- true

                    if hasWeigh && not n.IsDisposed then
                        w <- this.EvalWeight nextVal
                with ex ->
                    postEx <- ex

                if n.IsDisposed then
                    false
                elif not (Platform.isNull postEx) then
                    TableSlotExec.recordBodyException this slot n postEx prevFailure
                    TableSlotExec.statusMoved n prevStatus prevFailure
                else
                    let hasOuterPin = slot.SlotFlags >= (SlotBits.PinStep * 2)
                    this.AdmitComputedValue (slot, nextVal, w, hasOuterPin)
                    moved
        finally
            slot.SlotFlags <- slot.SlotFlags - SlotBits.PinStep
#endif

    member internal this.RefillCleanValueSlot(baseSlot: TableSlot<'K, 'V>) : 'V =
        let slot = Platform.fastCast<ValueTableSlot<'K, 'V>> baseSlot
        let n = slot.Node
        let g = n.Graph
        let prevFailure = n.FailureField
        let prevStatus = n.Status

        // Preserve Unannounced across Clean refill (#302, Theorem T7, Witness W7)!
        slot.SlotFlags <- slot.SlotFlags ||| SlotBits.Refilling
#if RANVIER_COUNTERS
        Counters.MemoRecomputed ()
#endif
        Tracer.RunStart (g, n.NodeId, 0)
        n.SourcesField.BeginRun ()
        let mutable nextVal = Unchecked.defaultof<'V>
#if FABLE_COMPILER
        let bodyEx =
            try
                nextVal <- TableSlotExec.runHostedCompute n this.ComputeFn slot.Key
                null
            with ex ->
                ex
#else
        let bodyEx = TableSlotExec.runHostedCompute n this.ComputeFn slot.Key &nextVal
#endif
        slot.SlotFlags <- slot.SlotFlags &&& ~~~SlotBits.Refilling
        TableSlotExec.finishSources n

        if n.IsDisposed then
            Tracer.RunEnd (g, n.NodeId, n.Status)
            Unchecked.defaultof<'V>
        elif not (Platform.isNull bodyEx) then
            TableSlotExec.recordBodyException this slot n bodyEx prevFailure
            let moved = TableSlotExec.statusMoved n prevStatus prevFailure
            TableSlotExec.finishPublish n g moved null
            Unchecked.defaultof<'V>
        elif not hasWeigh then
            this.AdmitUnit (
                slot,
                nextVal,
                ~~~(SlotBits.TagMask ||| SlotBits.HasStamp),
                0,
                false
#if RANVIER_TRACE
                ,
                int TraceSlotState.Evicted,
                null
#endif
            )

            Tracer.RunEnd (g, n.NodeId, n.Status)
            nextVal
        else
            let mutable w = 1L
            let mutable weighEx: exn = null

            try
                w <- this.EvalWeight nextVal
            with ex ->
                weighEx <- ex

            if n.IsDisposed then
                Tracer.RunEnd (g, n.NodeId, n.Status)
                Unchecked.defaultof<'V>
            elif not (Platform.isNull weighEx) then
                TableSlotExec.recordBodyException this slot n weighEx prevFailure
                let moved = TableSlotExec.statusMoved n prevStatus prevFailure
                TableSlotExec.finishPublish n g moved null
                Unchecked.defaultof<'V>
            else
                // Admit without passing hasOuterReaderPin=true because RefillCleanSlot returns nextVal directly!
                this.AdmitComputedValue (slot, nextVal, w, false)
                Tracer.RunEnd (g, n.NodeId, n.Status)
                nextVal

/// <summary>Slot subtype for <c>StampMemoTable</c> (<c>'V -&gt; 'Stamp</c> cutoff retained across eviction).</summary>
[<Sealed>]
type internal StampTableSlot<'K, 'V, 'Stamp when 'K: equality>(table: StampMemoTable<'K, 'V, 'Stamp>, key: 'K, node: MemoNode) =
    inherit TableSlot<'K, 'V>(key, node)

    [<DefaultValue>]
    val mutable Stamp: 'Stamp

    override this.ClearStampField() =
        this.Stamp <- Unchecked.defaultof<'Stamp>

#if RANVIER_TRACE
    override this.BoxedStamp =
        if (this.SlotFlags &&& SlotBits.HasStamp) <> 0 then
            box this.Stamp
        else
            null
#endif

    override this.RunDirtyFromNode(n: MemoNode) =
        table.ExecuteDirtyStampSlot (this, n, true)
        |> ignore

#if FABLE_COMPILER && !RANVIER_TRACE
    override this.ExecuteFableBody(_origin, n, previousStatus, previousFailure) =
        table.ExecuteFableStampBody (this, n, previousStatus, previousFailure)
#endif

/// <summary>
/// <c>MemoTable</c> specialization using <c>'V -&gt; 'Stamp</c> cutoff, retaining <c>'Stamp</c> across payload eviction so
/// downstream <c>Effect</c> run counts remain invariant to eviction.
/// </summary>
and [<Sealed>] internal StampMemoTable<'K, 'V, 'Stamp when 'K: equality>
    (
        graph: Graph,
        compute: 'K -> 'V,
        stampOf: 'V -> 'Stamp,
        stampEqual: IEqualityComparer<'Stamp>,
        weighOpt: ('V -> int64) voption,
        maxWeight: int64,
        maxDormantNodes: int,
        keyComparer: IEqualityComparer<'K> voption,
        onCycle: ('K -> 'V) voption
    ) =
    inherit MemoTable<'K, 'V>(graph, compute, weighOpt, maxWeight, maxDormantNodes, keyComparer, onCycle)

    let hasWeigh = weighOpt.IsSome
    let safeStampEq = SafeEquality.isSafe stampEqual

    interface IMemoTableOps<'K, 'V> with
        member _.KeepStampOnPayloadEvict = true

        member this.CreateTypedSlot(key, node) =
            StampTableSlot<'K, 'V, 'Stamp>(this, key, node) :> TableSlot<'K, 'V>

        member this.RefillCleanSlot(baseSlot) =
            this.RefillCleanStampSlot baseSlot

    member private this.AdmitComputedStampValue
        (slot: StampTableSlot<'K, 'V, 'Stamp>, nextVal: 'V, nextStamp: 'Stamp, w: int64, hasOuterReaderPin: bool)
        =
        slot.Stamp <- nextStamp

        if not hasWeigh then
            this.AdmitUnit (
                slot,
                nextVal,
                ~~~SlotBits.TagMask,
                SlotBits.HasStamp,
                hasOuterReaderPin
#if RANVIER_TRACE
                ,
                int TraceSlotState.StampEvicted,
                box nextStamp
#endif
            )
        elif w > this.MaxWeight then
            // Ruling R5 (Theorem T22): oversized value bypasses LRU while retaining Stamp!
            this.UnlinkLru slot

            slot.SlotFlags <-
                (slot.SlotFlags &&& ~~~SlotBits.TagMask)
                ||| SlotBits.TagEvicted
                ||| SlotBits.HasStamp

            if hasOuterReaderPin then
                slot.Value <- nextVal
                slot.Weight <- -1L
            else
                slot.Value <- Unchecked.defaultof<'V>
                slot.Weight <- 0L
#if RANVIER_TRACE
            Tracer.SlotState (slot.Node.Graph, slot.Node.NodeId, this.TableTraceId, int TraceSlotState.StampEvicted, true, box nextStamp)
#endif
        else
            slot.Value <- nextVal

            slot.SlotFlags <-
                (slot.SlotFlags &&& ~~~SlotBits.TagMask)
                ||| SlotBits.TagResident
                ||| SlotBits.HasStamp

            this.PushOrUpdateLru (slot, w)
#if RANVIER_TRACE
            Tracer.SlotState (slot.Node.Graph, slot.Node.NodeId, this.TableTraceId, int TraceSlotState.Resident, false, box nextStamp)
#endif
            this.TrimLru ()

    member internal this.ExecuteDirtyStampSlot(slot: StampTableSlot<'K, 'V, 'Stamp>, n: MemoNode, fullWrapper: bool) : bool =
        let g = n.Graph
        slot.SlotFlags <- slot.SlotFlags + SlotBits.PinStep

        try
            let prevHasStamp = (slot.SlotFlags &&& SlotBits.HasStamp) <> 0
            let prevStamp = slot.Stamp
            let prevStatus = n.Status
            let prevFailure = n.FailureField

            if fullWrapper then
                TableSlotExec.clearFreshAndUnannounced n

                if not (Platform.isNull (box n.PendingSourceField)) then
                    n.PendingSourceField <- Platform.nil ()

                n.SetStatusNone ()
                n.FailureField <- Platform.nil ()
                n.RunsField <- n.RunsField + 1
#if RANVIER_COUNTERS
                Counters.MemoRecomputed ()
#endif
                Tracer.RunStart (g, n.NodeId, n.RunsField)
                TableSlotExec.setActiveBody n

            n.SourcesField.BeginRun ()
            let mutable nextVal = Unchecked.defaultof<'V>
#if FABLE_COMPILER
            let bodyEx =
                try
                    nextVal <- TableSlotExec.runHostedCompute n this.ComputeFn slot.Key
                    null
                with ex ->
                    ex
#else
            let bodyEx = TableSlotExec.runHostedCompute n this.ComputeFn slot.Key &nextVal
#endif
            TableSlotExec.clearActive n
            TableSlotExec.finishSources n

            if n.IsDisposed then
                if fullWrapper then
                    Tracer.RunEnd (g, n.NodeId, n.Status)

                false
            elif not (Platform.isNull bodyEx) then
                TableSlotExec.recordBodyException this slot n bodyEx prevFailure
                let moved = TableSlotExec.statusMoved n prevStatus prevFailure

                if fullWrapper then
                    TableSlotExec.finishPublish n g moved null

                moved
            else
                let mutable nextStamp = Unchecked.defaultof<'Stamp>
                let mutable w = 1L
                let mutable moved = true
                let mutable postEx: exn = null

                try
                    nextStamp <- stampOf nextVal

                    if
                        prevStatus = Status.None
                        && prevHasStamp
                        && (safeStampEq || not n.IsDisposed)
                    then
                        // Exact cutoff even when payload was evicted (Theorem T8, Theorem T9a)!
                        moved <- not (ComparerSentinel.equals stampEqual prevStamp nextStamp)
                    else
                        moved <- true

                    if hasWeigh && not n.IsDisposed then
                        w <- this.EvalWeight nextVal
                with ex ->
                    postEx <- ex

                if n.IsDisposed then
                    if fullWrapper then
                        Tracer.RunEnd (g, n.NodeId, n.Status)

                    false
                elif not (Platform.isNull postEx) then
                    TableSlotExec.recordBodyException this slot n postEx prevFailure
                    let errMoved = TableSlotExec.statusMoved n prevStatus prevFailure

                    if fullWrapper then
                        TableSlotExec.finishPublish n g errMoved null

                    errMoved
                else
                    let hasOuterPin = slot.SlotFlags >= (SlotBits.PinStep * 2)
                    this.AdmitComputedStampValue (slot, nextVal, nextStamp, w, hasOuterPin)

                    if fullWrapper then
#if RANVIER_TRACE
                        TableSlotExec.finishPublish n g moved (if moved then box nextVal else null)
#else
                        TableSlotExec.finishPublish n g moved null
#endif

                    moved
        finally
            slot.SlotFlags <- slot.SlotFlags - SlotBits.PinStep

#if FABLE_COMPILER && !RANVIER_TRACE
    member internal this.ExecuteFableStampBody(slot: StampTableSlot<'K, 'V, 'Stamp>, n: MemoNode, prevStatus: Status, prevFailure: Failure) : bool =
        slot.SlotFlags <- slot.SlotFlags + SlotBits.PinStep

        try
            let prevHasStamp = (slot.SlotFlags &&& SlotBits.HasStamp) <> 0
            let prevStamp = slot.Stamp
            n.SourcesField.BeginRun ()
            let mutable nextVal = Unchecked.defaultof<'V>
#if FABLE_COMPILER
            let bodyEx =
                try
                    nextVal <- TableSlotExec.runHostedCompute n this.ComputeFn slot.Key
                    null
                with ex ->
                    ex
#else
#endif
            TableSlotExec.clearActive n
            TableSlotExec.finishSources n

            if n.IsDisposed then
                false
            elif not (Platform.isNull bodyEx) then
                TableSlotExec.recordBodyException this slot n bodyEx prevFailure
                TableSlotExec.statusMoved n prevStatus prevFailure
            else
                let mutable nextStamp = Unchecked.defaultof<'Stamp>
                let mutable w = 1L
                let mutable moved = true
                let mutable postEx: exn = null

                try
                    nextStamp <- stampOf nextVal

                    if
                        prevStatus = Status.None
                        && prevHasStamp
                        && (safeStampEq || not n.IsDisposed)
                    then
                        moved <- not (ComparerSentinel.equals stampEqual prevStamp nextStamp)
                    else
                        moved <- true

                    if hasWeigh && not n.IsDisposed then
                        w <- this.EvalWeight nextVal
                with ex ->
                    postEx <- ex

                if n.IsDisposed then
                    false
                elif not (Platform.isNull postEx) then
                    TableSlotExec.recordBodyException this slot n postEx prevFailure
                    TableSlotExec.statusMoved n prevStatus prevFailure
                else
                    let hasOuterPin = slot.SlotFlags >= (SlotBits.PinStep * 2)
                    this.AdmitComputedStampValue (slot, nextVal, nextStamp, w, hasOuterPin)
                    moved
        finally
            slot.SlotFlags <- slot.SlotFlags - SlotBits.PinStep
#endif

    member internal this.RefillCleanStampSlot(baseSlot: TableSlot<'K, 'V>) : 'V =
        let slot = Platform.fastCast<StampTableSlot<'K, 'V, 'Stamp>> baseSlot
        let n = slot.Node
        let g = n.Graph
        let prevFailure = n.FailureField
        let prevStatus = n.Status
        let prevHasStamp = (slot.SlotFlags &&& SlotBits.HasStamp) <> 0
        let prevStamp = slot.Stamp

        slot.SlotFlags <- slot.SlotFlags ||| SlotBits.Refilling
#if RANVIER_COUNTERS
        Counters.MemoRecomputed ()
#endif
        Tracer.RunStart (g, n.NodeId, 0)
        n.SourcesField.BeginRun ()
        let mutable nextVal = Unchecked.defaultof<'V>
#if FABLE_COMPILER
        let bodyEx =
            try
                nextVal <- TableSlotExec.runHostedCompute n this.ComputeFn slot.Key
                null
            with ex ->
                ex
#else
        let bodyEx = TableSlotExec.runHostedCompute n this.ComputeFn slot.Key &nextVal
#endif
        slot.SlotFlags <- slot.SlotFlags &&& ~~~SlotBits.Refilling
        TableSlotExec.finishSources n

        if n.IsDisposed then
            Tracer.RunEnd (g, n.NodeId, n.Status)
            Unchecked.defaultof<'V>
        elif not (Platform.isNull bodyEx) then
            TableSlotExec.recordBodyException this slot n bodyEx prevFailure
            let moved = TableSlotExec.statusMoved n prevStatus prevFailure
            TableSlotExec.finishPublish n g moved null
            Unchecked.defaultof<'V>
        else
            let mutable nextStamp = Unchecked.defaultof<'Stamp>
            let mutable w = 1L
            let mutable stampDrift = false
            let mutable postEx: exn = null

            try
                nextStamp <- stampOf nextVal

                if prevHasStamp && (safeStampEq || not n.IsDisposed) then
                    stampDrift <- not (ComparerSentinel.equals stampEqual prevStamp nextStamp)

                if hasWeigh && not n.IsDisposed then
                    w <- this.EvalWeight nextVal
            with ex ->
                postEx <- ex

            if n.IsDisposed then
                Tracer.RunEnd (g, n.NodeId, n.Status)
                Unchecked.defaultof<'V>
            elif not (Platform.isNull postEx) then
                TableSlotExec.recordBodyException this slot n postEx prevFailure
                let moved = TableSlotExec.statusMoved n prevStatus prevFailure
                TableSlotExec.finishPublish n g moved null
                Unchecked.defaultof<'V>
            else
                this.AdmitComputedStampValue (slot, nextVal, nextStamp, w, false)

                if stampDrift then
#if RANVIER_TRACE
                    TableSlotExec.finishPublish n g true (box nextVal)
#else
                    TableSlotExec.finishPublish n g true null
#endif
                else
                    Tracer.RunEnd (g, n.NodeId, n.Status)

                nextVal
