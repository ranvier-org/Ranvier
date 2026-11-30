namespace Ranvier

open System
open System.Collections.Generic

/// <summary>What happened to a key between two reads by one <c>ProjectionReader</c>.</summary>
type KeyChange =
    /// <summary>Live at this read, absent at the previous one.</summary>
    | Added = 0
    /// <summary>Absent at this read, live at the previous one.</summary>
    | Removed = 1
    /// <summary>Live at both reads, removed and re-added between them: a new row, and a new scope in the factory form.</summary>
    | Replaced = 2
    /// <summary>The row's settled value changed. A key reader does not report this change.</summary>
    | Changed = 3

/// <summary>
/// The changes recorded for one reader, one pair per key, merged as they arrive. Enumerates in an unspecified order.
/// </summary>
#if FABLE_COMPILER
[<Sealed; Fable.Core.AttachMembers>]
#else
[<Sealed>]
#endif
type internal KeyChanges<'K when 'K: equality>() =
    let pairs = ResizeArray<KeyValuePair<'K, KeyChange>>()

    /// <summary>One past each key's index in <c>pairs</c>, and 0 for an absent key.</summary>
    let mutable slots =
#if FABLE_COMPILER
        Platform.nil<Platform.KeyMap<'K, int>>()
#else
        if Platform.DefaultKeyTrait<'K>.UseDefault then
            Platform.nil ()
        else
            Platform.KeyMap<'K, int>()
#endif

    member private _.Promote() =
        slots <- Platform.KeyMap<'K, int>()

        for i in 0 .. pairs.Count - 1 do
            slots.Set ((Platform.entryAt i pairs).Key, i + 1)

    member _.Size = pairs.Count

    member internal _.EntryAt(index: int) =
        Platform.entryAt index pairs

    /// <summary>
    /// Merges <c>change</c> into the key's pending change: <c>Added</c> then <c>Removed</c> drops the key, and <c>Removed</c>
    /// then <c>Added</c> gives <c>Replaced</c>.
    /// </summary>
    member this.Record(key: 'K, change: KeyChange) =
        let slot =
            if not (Platform.isNull (box slots)) then
                slots.Find key
#if FABLE_COMPILER
            elif not (Platform.primitiveKey key) then
                this.Promote ()
                slots.Find key
#endif
            elif
                pairs.Count > 0
                && Platform.primitiveKeyEquals (Platform.entryAt 0 pairs).Key key
            then
                1
            elif
                pairs.Count > 1
                && Platform.primitiveKeyEquals (Platform.entryAt 1 pairs).Key key
            then
                2
            else
                0

        if slot > 0 then
            let previous = (Platform.entryAt (slot - 1) pairs).Value

            if
                change = KeyChange.Removed
                && previous = KeyChange.Added
            then
                let last = pairs.Count - 1

                if slot - 1 < last then
                    let moved = Platform.entryAt last pairs
                    Platform.setEntryAt (slot - 1) pairs moved

                    if not (Platform.isNull (box slots)) then
                        slots.Set (moved.Key, slot)

                pairs.RemoveAt last

                if not (Platform.isNull (box slots)) then
                    slots.Remove key
            elif
                change = KeyChange.Added
                && previous = KeyChange.Removed
            then
                Platform.setEntryAt (slot - 1) pairs (KeyValuePair (key, KeyChange.Replaced))
            elif change <> KeyChange.Changed then
                Platform.setEntryAt (slot - 1) pairs (KeyValuePair (key, change))
        else
            if pairs.Count = 2 && Platform.isNull (box slots) then
                this.Promote ()

            pairs.Add (KeyValuePair (key, change))

            if not (Platform.isNull (box slots)) then
                slots.Set (key, pairs.Count)

    member _.Clear() =
        if pairs.Count > 0 then
            pairs.Clear ()

            if not (Platform.isNull (box slots)) then
                slots.Clear ()

    interface IReadOnlyCollection<KeyValuePair<'K, KeyChange>> with
        member _.Count = pairs.Count

        member _.GetEnumerator() : IEnumerator<KeyValuePair<'K, KeyChange>> =
            (pairs :> seq<_>).GetEnumerator()

        member _.GetEnumerator() : Collections.IEnumerator =
            (pairs :> Collections.IEnumerable).GetEnumerator()

#if !FABLE_COMPILER
type internal EmptyKeyChangesCache<'K when 'K: equality>() =
    static member val Value = KeyChanges<'K>()
#endif

module internal KeyChanges =
#if FABLE_COMPILER
    let emptyBoxed: obj = box (KeyChanges<int>())

    let inline empty<'K when 'K: equality> () : KeyChanges<'K> =
        unbox<KeyChanges<'K>> emptyBoxed
#else
    let inline empty<'K when 'K: equality> () =
        EmptyKeyChangesCache<'K>.Value
#endif

/// <summary>The membership, order and optional settled-value changes between two reads by a projection reader.</summary>
#if FABLE_COMPILER
[<Sealed; Fable.Core.AttachMembers>]
#else
[<Sealed>]
#endif
type ProjectionDelta<'K when 'K: equality> internal (changes: KeyChanges<'K>, keys: 'K[], previousKeys: 'K[], isReset: bool) =
    let mutable positional: IReadOnlyList<PositionalChange<'K>> = null

    /// <summary>One entry per changed key, in an unspecified order. Empty on a reset.</summary>
    member _.Changes: IReadOnlyCollection<KeyValuePair<'K, KeyChange>> = changes

    member internal _.ChangeCount = changes.Size

    member internal _.ChangeAt(index: int) =
        changes.EntryAt index

    /// <summary>The key order at this read: the array the projection's <c>Keys</c> returned. Empty after the projection is disposed.</summary>
    member _.Keys = keys

    /// <summary>The key order at the previous read, and empty on the reader's first read.</summary>
    member _.PreviousKeys = previousKeys

    /// <summary>
    /// True whenever the order or membership of <c>Keys</c> differs from <c>PreviousKeys</c>. Also true after an order that moved
    /// and moved back between the reads; <c>Positional</c> is then empty.
    /// </summary>
    member _.OrderChanged =
        not (obj.ReferenceEquals (keys, previousKeys))
        && (keys.Length > 0 || previousKeys.Length > 0)

    /// <summary>
    /// True on the reader's first read, after the reader fell behind, and after the projection is disposed. <c>Changes</c> is
    /// then empty, and the consumer rebuilds from <c>Keys</c>.
    /// </summary>
    member _.IsReset = isReset

    /// <summary>True when the delta reports no reset, no change and the same key order.</summary>
    member this.IsEmpty =
        not isReset
        && changes.Size = 0
        && not this.OrderChanged

    /// <summary>
    /// The edits that turn <c>PreviousKeys</c> into <c>Keys</c> when applied in sequence: removals from back to front, then the
    /// moves and inserts in key order. Empty while <c>OrderChanged</c> is false.
    /// </summary>
    /// <remarks>
    /// Computed on first read and cached: <c>O(N)</c> shared prefix/suffix trim plus <c>O(M log M)</c> longest-increasing-subsequence
    /// diff over the changed middle slice of length <c>M</c>, using <c>O(M)</c> auxiliary space.
    /// </remarks>
    member this.Positional: IReadOnlyList<PositionalChange<'K>> =
        if Platform.isNull positional then
            positional <-
                if this.OrderChanged then
                    Positional.diff previousKeys keys
                else
                    ResizeArray<PositionalChange<'K>>()

        positional

/// <summary>The projection behind a <c>ProjectionReader</c>.</summary>
type internal IKeyLogHost<'K when 'K: equality> =
    /// <summary>The projection's <c>Keys</c>, as a tracked read.</summary>
    abstract ReadKeys: unit -> 'K[]

    /// <summary>How many keys are live.</summary>
    abstract LiveCount: int

    /// <summary>Stops recording into <c>reader</c>.</summary>
    abstract Detach: reader: ProjectionReader<'K> -> unit

/// <summary>A cursor over projection changes. Disposed with the scope that created it.</summary>
/// <remarks>
/// Buffers at most <c>max(64, N)</c> coalesced key changes (<c>O(max(64, N))</c> space for live key count <c>N</c>); exceeding
/// the cap clears the buffer and reports <c>IsReset = true</c> on the next read. Created by <c>Projection.NewKeyReader</c> or
/// <c>Projection.NewValueReader</c> (which also records settled value changes).
/// </remarks>
and
#if FABLE_COMPILER
    [<Sealed; Fable.Core.AttachMembers>]
#else
    [<Sealed>]
#endif
    ProjectionReader<'K when 'K: equality> internal (host: IKeyLogHost<'K>, ?values: bool) =
    let empty = KeyChanges.empty<'K>()
    let mutable changes = KeyChanges<'K>()

    /// <summary>The keys the previous read returned.</summary>
    let mutable cursor: 'K[] = Array.empty

    /// <summary>
    /// Set until the first read, after the reader falls behind and after the projection is disposed. Recording resumes at the
    /// read that clears it.
    /// </summary>
    let mutable reset = true

    /// <summary>The delta a read returns while nothing changed since the previous read, or null.</summary>
    let mutable idle: ProjectionDelta<'K> = Unchecked.defaultof<ProjectionDelta<'K>>
    let readsValues = defaultArg values false
    let mutable disposed = false
    let mutable link: OwnerLink = null

    member internal _.ReadsValues = readsValues

    /// <summary>The owner link, kept only while the reader runs.</summary>
    member internal _.Link
        with set (value: OwnerLink) =
            if not disposed then
                link <- value

    /// <summary>Records <c>change</c> to <c>key</c>, or flags a reset once the pending changes exceed the cap.</summary>
    member internal _.Record(key: 'K, change: KeyChange) =
        if not reset then
            changes.Record (key, change)

            if changes.Size > max 64 host.LiveCount then
                changes.Clear ()
                reset <- true

    member internal _.MarkReset() =
        changes.Clear ()
        reset <- true

    /// <summary>
    /// True when the reader is live, has consumed its initial/overflow reset, holds no recorded key changes, and its
    /// cursor already points at <c>current</c>.
    /// </summary>
    [<System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)>]
    member internal _.IsIdleAt(current: 'K[]) : bool =
        not disposed
        && not reset
        && changes.Size = 0
        && obj.ReferenceEquals (current, cursor)

    /// <summary>
    /// The changes since this reader's previous read, as a tracked read of the projection's <c>Keys</c>. Advances the cursor.
    /// </summary>
    /// <remarks>
    /// Coalesces key changes in <c>O(Δ)</c> up to <c>max(64, N)</c> with <c>O(N)</c> reset fallback and <c>O(max(64, N))</c>
    /// space; consecutive idle reads return one cached delta in <c>O(1)</c>. While the projection pass is pending or failed, raises
    /// as <c>Keys</c> does and retains buffered changes for the next read.
    /// </remarks>
    /// <exception cref="T:System.ObjectDisposedException">The reader was disposed.</exception>
    member _.Read() : ProjectionDelta<'K> =
        if disposed then
            raise (ObjectDisposedException "The projection reader was disposed.")

        let current = host.ReadKeys ()

        if reset then
            reset <- false
            changes.Clear ()
            let delta = ProjectionDelta (empty, current, cursor, true)
            cursor <- current
            idle <- Unchecked.defaultof<ProjectionDelta<'K>>
            delta
        elif changes.Size > 0 then
            let delta = ProjectionDelta (changes, current, cursor, false)
            changes <- KeyChanges<'K>()
            cursor <- current
            idle <- Unchecked.defaultof<ProjectionDelta<'K>>
            delta
        elif obj.ReferenceEquals (current, cursor) then
            if Platform.isNull (box idle) then
                idle <- ProjectionDelta (empty, cursor, cursor, false)

            idle
        else
            let delta = ProjectionDelta (empty, current, cursor, false)
            cursor <- current
            idle <- Unchecked.defaultof<ProjectionDelta<'K>>
            delta

    member internal this.Stop() =
        if not disposed then
            disposed <- true

            if not (Platform.isNull link) then
                link.Detach ()
                link <- null

            host.Detach this
            changes.Clear ()
            cursor <- Array.empty
            idle <- Unchecked.defaultof<ProjectionDelta<'K>>

#if !FABLE_COMPILER
    // Under Fable the interface member below is the attached `Dispose`.
    /// <summary>Stops the reader and releases its changes. Idempotent.</summary>
    member this.Dispose() =
        this.Stop ()
#endif

    interface IDisposable with
        member this.Dispose() =
            this.Stop ()

    interface IOwned with
        member this.Release() =
            link <- null
            this.Stop ()

/// <summary>The readers of one projection, each recording every membership change.</summary>
[<Sealed; AllowNullLiteral>]
type internal KeyLog<'K when 'K: equality>() =
    let readers = ResizeArray<ProjectionReader<'K>>()

    member _.Count = readers.Count

    member _.ValueCount =
        let mutable count = 0

        for i in 0 .. readers.Count - 1 do
            if (Platform.entryAt i readers).ReadsValues then
                count <- count + 1

        count

    member _.Add(reader: ProjectionReader<'K>) =
        readers.Add reader

    member _.Remove(reader: ProjectionReader<'K>) =
        readers.Remove reader |> ignore

    member _.Record(key: 'K, change: KeyChange) =
        for i in 0 .. readers.Count - 1 do
            (Platform.entryAt i readers).Record(key, change)

    member _.RecordValue(key: 'K) =
        for i in 0 .. readers.Count - 1 do
            let reader = Platform.entryAt i readers

            if reader.ReadsValues then
                reader.Record (key, KeyChange.Changed)

    /// <summary>Flags every reader for a reset.</summary>
    member _.Reset() =
        for i in 0 .. readers.Count - 1 do
            (Platform.entryAt i readers).MarkReset()
