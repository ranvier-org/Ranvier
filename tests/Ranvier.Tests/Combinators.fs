module Ranvier.Tests.Combinators

open System
open Expecto
open Ranvier

type private Item = { Id: int; N: int }

[<Struct>]
type Amount =
    | Amount of int

    static member Zero = Amount 0

    static member (+)(Amount a, Amount b) =
        Amount (a + b)

    static member (-)(Amount a, Amount b) =
        Amount (a - b)

    static member DivideByInt(Amount total, count) =
        Amount (total / count)

let private items (pairs: (int * int) list) =
    [ for id, n in pairs -> { Id = id; N = n } ]

let private setN id n (xs: Item list) =
    xs
    |> List.map (fun x -> if x.Id = id then { x with N = n } else x)

let private rows (source: Signal<Item list>) =
    createProjection (fun x -> x.Id) (fun x -> x.N) (fun () -> source.Value)

/// <summary>An effect reading <c>Keys</c> and then <c>Get</c> for each key, and the count of its runs.</summary>
let private keysAndRows (view: Projection<int, 'V>) =
    let runs = ref 0

    createEffect (fun () ->
        runs.Value <- runs.Value + 1

        for key in view.Keys do
            view.Get key |> ignore)

    runs

/// <summary>Writes <c>next</c> and expects exactly one more run in <c>runs</c>.</summary>
let private once (runs: int ref) (source: Signal<Item list>) (name: string) (next: Item list -> Item list) =
    let before = runs.Value
    source.Value <- next source.Value
    Expect.equal runs.Value (before + 1) name

[<Tests>]
let filterTests =
    testList
        "Projection.filter"
        [
            test "excluded appends preserve the dirty prefix range for filter and choose" {
                for choose in [ false; true ] do
                    use g = new Graph ()
                    use _ = g.Activate ()
                    let initial = items [ for i in 1..48 -> i, 2 ]
                    let source = createSignal initial
                    let upstream = rows source

                    let view =
                        if choose then
                            upstream
                            |> Projection.choose (fun n -> if n = 2 then Some n else None)
                        else
                            upstream |> Projection.filter ((=) 2)

                    use reader = view.NewKeyReader ()
                    let first = reader.Read ()
                    let version = view.PublishedVersion
                    source.Value <- setN 10 1 initial @ items [ 49, 1 ]
                    let changed = reader.Read ()
                    Expect.isTrue changed.OrderChanged "prefix row disappeared"
                    Expect.sequenceEqual changed.Keys (first.Keys |> Array.filter ((<>) 10)) "excluded tail"
                    let r = view.Range
                    Expect.equal (r.From, r.Start, r.PreviousEnd, r.End) (version, 9, 9, 8) "only the splice changed"
                    source.Value <- source.Peek @ items [ 50, 1 ]
                    Expect.isFalse (reader.Read ()).OrderChanged "excluded append reuses the published keys"
            }

            test "200 single edits at N=1000 make 200 predicate calls" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..1000 -> i, 2 * i ])
                let calls = ref 0

                let view =
                    rows source
                    |> Projection.filter (fun n ->
                        calls.Value <- calls.Value + 1
                        n % 4 = 0)

                keysAndRows view |> ignore
                calls.Value <- 0

                for i in 1..200 do
                    source.Value <- setN i (2 * i + 2) source.Value

                Expect.equal calls.Value 200 "one predicate call per edit"
            }

            test "a Keys reader wakes only when membership flips" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 4; 2, 8; 3, 3 ])

                let view =
                    rows source
                    |> Projection.filter (fun n -> n % 4 = 0)

                let runs = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    runs.Value <- runs.Value + 1)

                source.Value <- setN 1 12 source.Value
                Expect.equal runs.Value 1 "an edit that keeps membership"

                source.Value <- setN 1 6 source.Value
                Expect.equal runs.Value 2 "an edit that flips membership"

                source.Value <- setN 3 16 source.Value
                Expect.equal runs.Value 3 "an edit that flips a key in"
                Expect.sequenceEqual view.Keys [ 2; 3 ] "the new membership"
            }

            test "an effect reading Keys and Get runs exactly once per write" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..5 -> i, i ])

                let view =
                    rows source
                    |> Projection.filter (fun n -> n % 2 = 0)

                let runs = keysAndRows view

                once runs source "edit a member's value" (setN 2 6)
                once runs source "flip a member out" (setN 4 5)
                once runs source "flip a key in" (setN 1 8)
                once runs source "remove a member" (List.filter (fun x -> x.Id <> 2))
                once runs source "add a member" (fun xs -> xs @ items [ 6, 10 ])
                once runs source "reorder" List.rev
                Expect.sequenceEqual view.Keys [ 6; 1 ] "the final membership, in upstream order"
            }

            test "an unread view leaves an unread upstream idle" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 3 ])
                let up = rows source
                let view = up |> Projection.filter (fun n -> n % 2 = 0)

                for i in 1..10 do
                    source.Value <- setN 1 (2 * i) source.Value

                Expect.equal up.Runs 0 "no upstream pass"
                Expect.equal view.Runs 0 "no view pass"
            }

            test "a key removed and re-added while unread follows the new upstream row" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 4; 3, 5 ])

                let view =
                    rows source
                    |> Projection.filter (fun n -> n % 2 = 0)

                Expect.sequenceEqual view.Keys [ 1; 2 ] "initial membership"
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 2)
                source.Value <- source.Value @ items [ 2, 6 ]
                Expect.sequenceEqual view.Keys [ 1; 2 ] "key 2 re-added even"

                source.Value <- setN 2 7 source.Value
                Expect.sequenceEqual view.Keys [ 1 ] "key 2 made odd"
            }

            test "a pending predicate keeps membership; a never-settled key is only in PendingKeys" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 10; 11; 30 ] -> n, createAsyncSource<bool>() ]
                flights[10].Settle true
                let source = createSignal (items [ 1, 10; 3, 30 ])

                let view =
                    rows source
                    |> Projection.filter (fun n -> flights[n].Value)

                Expect.sequenceEqual view.Keys [ 1 ] "key 3 has never settled"
                Expect.sequenceEqual view.PendingKeys [ 3 ] "key 3 is pending"

                source.Value <- setN 1 11 source.Value
                Expect.sequenceEqual view.Keys [ 1 ] "key 1 keeps its last membership"

                flights[30].Settle true
                Expect.sequenceEqual view.Keys [ 1; 3 ] "key 3 joins once settled"
                Expect.isFalse (Array.contains 3 view.PendingKeys) "key 3 is no longer pending"

                flights[11].Settle false
                Expect.sequenceEqual view.Keys [ 3 ] "key 1 leaves once its predicate settles false"
            }

            test "a PendingKeys reader wakes when a never-settled key settles excluded" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flight = createAsyncSource<bool>()
                let source = createSignal (items [ 1, 1 ])

                let view =
                    rows source
                    |> Projection.filter (fun _ -> flight.Value)

                let seen = ResizeArray<int[]>()

                createEffect (fun () -> seen.Add view.PendingKeys)
                flight.Settle false

                Expect.sequenceEqual seen [ [| 1 |]; [||] ] "pending, then settled"
                Expect.isEmpty view.Keys "the key settled excluded"
            }

            test "a throwing predicate excludes the key, and Get and TryGet raise its error" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 4 ])

                let view =
                    rows source
                    |> Projection.filter (fun n -> if n = 13 then invalidOp "boom 13" else n % 2 = 0)

                let keysRuns = ref 0
                let getRuns = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    keysRuns.Value <- keysRuns.Value + 1)

                createEffect (fun () ->
                    getRuns.Value <- getRuns.Value + 1

                    try
                        view.Get 2 |> ignore
                    with _ ->
                        ())

                source.Value <- setN 2 13 source.Value

                Expect.sequenceEqual view.Keys [ 1 ] "key 2 is excluded"
                Expect.equal keysRuns.Value 2 "the Keys reader woke"
                Expect.equal getRuns.Value 2 "the Get reader woke"

                Expect.throwsC (fun () -> view.Get 2 |> ignore) (fun ex -> Expect.equal ex.Message "boom 13" "Get raises the predicate's error")

                Expect.throwsC (fun () -> view.TryGet 2 |> ignore) (fun ex -> Expect.equal ex.Message "boom 13" "TryGet raises the predicate's error")

                Expect.equal view.Status Status.None "the pass itself succeeded"

                source.Value <- setN 2 4 source.Value
                Expect.sequenceEqual view.Keys [ 1; 2 ] "key 2 returns once the predicate succeeds"
                Expect.equal (view.Get 2) 4 "and reads its value"
            }

            test "Get outside Keys raises KeyNotFoundException" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 3 ])

                let view =
                    rows source
                    |> Projection.filter (fun n -> n % 2 = 0)

                Expect.equal (view.Get 1) 2 "a member reads its value"

                Expect.throwsT<Collections.Generic.KeyNotFoundException> (fun () -> view.Get 2 |> ignore) "an excluded key"

                Expect.equal (view.TryGet 2) ValueNone "TryGet of an excluded key"
            }

            test "removing a key disposes the key's memo" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10; 2, 20; 3, 30 ])
                let threshold = createSignal 0
                let calls = ResizeArray<int>()

                let view =
                    rows source
                    |> Projection.filter (fun n ->
                        calls.Add n
                        n > threshold.Value)

                keysAndRows view |> ignore
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 2)
                calls.Clear ()
                threshold.Value <- 15

                Expect.sequenceEqual (Seq.sort calls) [ 10; 30 ] "the removed key's predicate never runs again"
                Expect.sequenceEqual view.Keys [ 3 ] "the survivors re-evaluated"
            }

            test "disposing the view detaches it from the upstream" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 4 ])
                let calls = ref 0

                let view =
                    rows source
                    |> Projection.filter (fun n ->
                        calls.Value <- calls.Value + 1
                        n % 2 = 0)

                keysAndRows view |> ignore
                view.Dispose ()
                calls.Value <- 0
                source.Value <- setN 1 6 source.Value

                Expect.equal calls.Value 0 "no predicate runs after disposal"
                Expect.isEmpty view.Keys "a disposed view is empty"
            }

            test "check cutoff leaves filter Runs unchanged when predicate booleans stay equal" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun x -> x.Id)
                col.AddOrUpdate { Id = 1; N = 1 }
                col.AddOrUpdate { Id = 2; N = 2 }
                let calls = ref 0

                let view =
                    col.Rows
                    |> Projection.filter (fun x ->
                        calls.Value <- calls.Value + 1
                        x.N % 2 = 0)

                let keysRuns = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    keysRuns.Value <- keysRuns.Value + 1)

                let kr = view.NewKeyReader ()
                kr.Read () |> ignore
                let baseRuns = view.Runs
                let baseKeysRuns = keysRuns.Value
                calls.Value <- 0

                col.AddOrUpdate { Id = 2; N = 4 }
                col.AddOrUpdate { Id = 1; N = 3 }

                Expect.equal calls.Value 2 "only the two edited keys ran"
                Expect.equal view.Runs baseRuns "no view pass ran when booleans stayed equal"
                Expect.equal keysRuns.Value baseKeysRuns "Keys reader stayed asleep"
                Expect.equal (kr.Read ()).Changes.Count 0 "no key delta emitted"
                Expect.equal (view.Get 2).N 4 "upstream value still updated"
            }

            test "N=1000 single-key and 3-key flips over KeyedCollection update in O(Delta) calls and exact deltas" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun x -> x.Id)

                col.Edit (fun edit ->
                    for i in 1..1000 do
                        edit.AddOrUpdate { Id = i; N = i })

                let calls = ref 0

                let view =
                    col.Rows
                    |> Projection.filter (fun x ->
                        calls.Value <- calls.Value + 1
                        x.N % 2 = 0)

                keysAndRows view |> ignore
                let kr = view.NewKeyReader ()
                let initial = kr.Read ()
                Expect.equal initial.Keys.Length 500 "500 initial even keys"
                calls.Value <- 0

                col.AddOrUpdate { Id = 501; N = 502 }
                Expect.equal calls.Value 1 "single edit calls predicate once"
                let d1 = kr.Read ()
                Expect.isFalse d1.IsReset "single flip is incremental"
                Expect.equal [ for c in d1.Changes -> c.Key, c.Value ] [ 501, KeyChange.Added ] "key 501 added"
                Expect.equal d1.Keys.Length 501 "501 included keys"
                Expect.equal d1.Keys[249] 500 "predecessor in output"
                Expect.equal d1.Keys[250] 501 "inserted at Fenwick rank"
                Expect.equal d1.Keys[251] 502 "successor in output"

                calls.Value <- 0
                col.AddOrUpdate { Id = 501; N = 501 }
                Expect.equal calls.Value 1 "single revert calls predicate once"
                let d2 = kr.Read ()
                Expect.isFalse d2.IsReset "single removal flip is incremental"
                Expect.equal [ for c in d2.Changes -> c.Key, c.Value ] [ 501, KeyChange.Removed ] "key 501 removed"
                Expect.equal d2.Keys.Length 500 "back to 500 keys"

                calls.Value <- 0

                col.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 1; N = 2 }
                    edit.AddOrUpdate { Id = 2; N = 3 }
                    edit.AddOrUpdate { Id = 1000; N = 1001 })

                Expect.equal calls.Value 3 "3-key batch calls predicate 3 times"
                let d3 = kr.Read ()
                Expect.isFalse d3.IsReset "3-key batch is incremental"
                Expect.equal d3.Changes.Count 3 "three changes"

                let changes =
                    [ for c in d3.Changes -> c.Key, c.Value ]
                    |> List.sortBy fst

                Expect.equal changes [ 1, KeyChange.Added; 2, KeyChange.Removed; 1000, KeyChange.Removed ] "exact 3-key change set"

                Expect.equal d3.Keys.Length 499 "499 included keys"
                Expect.equal d3.Keys[0] 1 "key 1 first"
                Expect.equal d3.Keys[1] 4 "key 4 second"
                Expect.equal (Array.last d3.Keys) 998 "key 998 last"
            }

            test "simultaneous multi-slot Check batch drains remaining checkSlots inside Enumerate" {
                use g = new Graph ()
                use _ = g.Activate ()
                let s1 = createSignal 1
                let s2 = createSignal 2
                let s3 = createSignal 4

                let upstream =
                    createProjection
                        id
                        (fun k ->
                            if k = 1 then s1.Value
                            elif k = 2 then s2.Value
                            else s3.Value)
                        (fun () -> [ 1; 2; 3 ])

                let view = upstream |> Projection.filter (fun n -> n % 2 = 0)
                keysAndRows view |> ignore
                let kr = view.NewKeyReader ()
                Expect.sequenceEqual (kr.Read ()).Keys [ 2; 3 ] "initial keys"

                batch (fun () ->
                    s1.Value <- 2
                    s2.Value <- 1)

                Expect.sequenceEqual view.Keys [ 1; 3 ] "both flips applied in one batch"
                let d1 = kr.Read ()

                let changes1 =
                    [ for c in d1.Changes -> c.Key, c.Value ]
                    |> List.sortBy fst

                Expect.equal changes1 [ 1, KeyChange.Added; 2, KeyChange.Removed ] "both Check-queued flips in delta"

                batch (fun () ->
                    s2.Value <- 2
                    s1.Value <- 1)

                Expect.sequenceEqual view.Keys [ 2; 3 ] "reverse queued order also drains both"
                let d2 = kr.Read ()

                let changes2 =
                    [ for c in d2.Changes -> c.Key, c.Value ]
                    |> List.sortBy fst

                Expect.equal changes2 [ 1, KeyChange.Removed; 2, KeyChange.Added ] "reverse delta matches"
            }

            test "filter Failed state machine suppresses Excluded<->Failed deltas while keeping throwing rows" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun x -> x.Id)
                col.AddOrUpdate { Id = 1; N = 1 }
                col.AddOrUpdate { Id = 2; N = 2 }
                col.AddOrUpdate { Id = 3; N = 1 }

                let view =
                    col.Rows
                    |> Projection.filter (fun x -> if x.N < 0 then failwith "neg" else x.N % 2 = 0)

                createEffect (fun () -> view.Keys |> ignore)
                let kr = view.NewKeyReader ()
                kr.Read () |> ignore

                col.AddOrUpdate { Id = 1; N = -1 }
                Expect.sequenceEqual view.Keys [ 2 ] "Excluded -> Failed leaves Keys alone"
                Expect.equal (kr.Read ()).Changes.Count 0 "Excluded -> Failed emits no key delta"

                let err1 = ref ""
                Expect.throwsC (fun () -> view.Get 1 |> ignore) (fun e -> err1.Value <- e.Message)
                Expect.equal err1.Value "neg" "Failed row still raises"

                col.AddOrUpdate { Id = 3; N = 4 }
                Expect.sequenceEqual view.Keys [ 2; 3 ] "unrelated flip adds key 3"
                let d2 = kr.Read ()
                Expect.equal [ for c in d2.Changes -> c.Key, c.Value ] [ 3, KeyChange.Added ] "only key 3 reported while key 1 remains Failed"
                Expect.throwsC (fun () -> view.Get 1 |> ignore) (fun e -> err1.Value <- e.Message)
                Expect.equal err1.Value "neg" "key 1 still Failed"

                col.AddOrUpdate { Id = 1; N = 2 }
                Expect.sequenceEqual view.Keys [ 1; 2; 3 ] "Failed -> Included joins in upstream order"
                let d3 = kr.Read ()
                Expect.equal [ for c in d3.Changes -> c.Key, c.Value ] [ 1, KeyChange.Added ] "Failed -> Included emits Added"
                Expect.equal (view.Get 1).N 2 "key 1 readable"

                col.AddOrUpdate { Id = 1; N = -2 }
                Expect.sequenceEqual view.Keys [ 2; 3 ] "Included -> Failed removes from Keys"
                let d4 = kr.Read ()
                Expect.equal [ for c in d4.Changes -> c.Key, c.Value ] [ 1, KeyChange.Removed ] "Included -> Failed emits Removed"
                Expect.throwsC (fun () -> view.Get 1 |> ignore) (fun e -> err1.Value <- e.Message)

                col.AddOrUpdate { Id = 1; N = 1 }
                Expect.sequenceEqual view.Keys [ 2; 3 ] "Failed -> Excluded stays out of Keys"
                Expect.equal (kr.Read ()).Changes.Count 0 "Failed -> Excluded emits no delta"
                Expect.throwsT<System.Collections.Generic.KeyNotFoundException> (fun () -> view.Get 1 |> ignore) "excluded row retired"
            }

            test "async HeldOut / PendingKeys and KeyedCollection tail append, removal, and >64 reset" {
                use g = new Graph ()
                use _ = g.Activate ()
                let a1 = createAsyncSource<int>()
                let a2 = createAsyncSource<int>()

                let u =
                    createProjection
                        id
                        (fun k ->
                            if k = 1 then a1.Value
                            elif k = 2 then a2.Value
                            else 4)
                        (fun () -> [ 1; 2; 3 ])

                let v = u |> Projection.filter (fun n -> n % 2 = 0)
                let downstream = v |> Projection.map (fun n -> n * 10)

                Expect.sequenceEqual v.Keys [ 3 ] "only settled included key in Keys"
                Expect.sequenceEqual v.PendingKeys [ 1; 2 ] "unsettled keys held out in PendingKeys"
                Expect.sequenceEqual downstream.PendingKeys [ 1; 2 ] "downstream inherits PendingKeys"
                Expect.isFalse v.AnyPending "unsettled held-out rows do not mark AnyPending"

                a1.Settle 1
                Expect.sequenceEqual v.Keys [ 3 ] "excluded settle leaves Keys alone"
                Expect.sequenceEqual v.PendingKeys [ 2 ] "key 1 leaves PendingKeys"
                Expect.sequenceEqual downstream.PendingKeys [ 2 ] "downstream PendingKeys updates"

                a2.Settle 2
                Expect.sequenceEqual v.Keys [ 2; 3 ] "included settle inserts in upstream order"
                Expect.isEmpty v.PendingKeys "PendingKeys empty"
                Expect.isEmpty downstream.PendingKeys "downstream PendingKeys empty"

                let col = createKeyedCollection (fun x -> x.Id)

                col.Edit (fun edit ->
                    for i in 1..50 do
                        edit.AddOrUpdate { Id = i; N = i })

                let fv =
                    col.Rows
                    |> Projection.filter (fun x -> x.N % 2 = 0)

                createEffect (fun () -> fv.Keys |> ignore)
                let kr = fv.NewKeyReader ()
                kr.Read () |> ignore

                col.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 51; N = 51 }
                    edit.AddOrUpdate { Id = 52; N = 52 }
                    edit.AddOrUpdate { Id = 53; N = 53 })

                let tailDelta = kr.Read ()
                Expect.isFalse tailDelta.IsReset "tail append is incremental"
                Expect.equal [ for c in tailDelta.Changes -> c.Key, c.Value ] [ 52, KeyChange.Added ] "one included key added"
                Expect.equal (Array.last fv.Keys) 52 "tail key 52 at end"

                col.Edit (fun edit ->
                    edit.Remove 20 |> ignore
                    edit.Remove 21 |> ignore)

                let remDelta = kr.Read ()
                Expect.isFalse remDelta.IsReset "middle removal is incremental"
                Expect.equal [ for c in remDelta.Changes -> c.Key, c.Value ] [ 20, KeyChange.Removed ] "only included removed key reported"

                col.Edit (fun edit ->
                    for i in 54..140 do
                        edit.AddOrUpdate { Id = i; N = i })

                Expect.equal (kr.Read ()).Keys fv.Keys "reader matches keys after >64 reset rebuild"

                let expected =
                    [|
                        for i in 1..53 do
                            if i <> 20 && i <> 21 && i % 2 = 0 then
                                yield i
                        for i in 54..140 do
                            if i % 2 = 0 then
                                yield i
                    |]

                Expect.sequenceEqual fv.Keys expected "Keys exact after reset rebuild"
            }
        ]

[<Tests>]
let chooseTests =
    let halves (n: int) =
        if n % 2 = 0 then Some (n / 2) else None

    testList
        "Projection.choose"
        [
            test "choose keeps the Some keys in upstream order with their values" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 4; 2, 3; 3, 8; 4, 6 ])
                let view = rows source |> Projection.choose halves

                Expect.sequenceEqual view.Keys [ 1; 3; 4 ] "the Some keys, in upstream order"
                Expect.sequenceEqual [ for key in view.Keys -> view.Get key ] [ 2; 4; 3 ] "the Some values"
                Expect.equal (view.TryGet 2) ValueNone "TryGet of a None key"

                Expect.throwsT<Collections.Generic.KeyNotFoundException> (fun () -> view.Get 2 |> ignore) "Get of a None key"
            }

            test "200 single edits at N=1000 make 200 chooser calls" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..1000 -> i, i ])
                let calls = ref 0

                let view =
                    rows source
                    |> Projection.choose (fun n ->
                        calls.Value <- calls.Value + 1
                        halves n)

                keysAndRows view |> ignore
                calls.Value <- 0

                for i in 1..200 do
                    source.Value <- setN i (i + 1) source.Value

                Expect.equal calls.Value 200 "one chooser call per edit"
            }

            test "a Keys reader wakes only when membership flips, and a Get reader when the value changes" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 4; 2, 8; 3, 3 ])
                let view = rows source |> Projection.choose halves
                let keysRuns = ref 0
                let getRuns = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    keysRuns.Value <- keysRuns.Value + 1)

                createEffect (fun () ->
                    view.TryGet 1 |> ignore
                    getRuns.Value <- getRuns.Value + 1)

                let passes = view.Runs
                source.Value <- setN 1 12 source.Value
                Expect.equal view.Runs passes "a Some to Some edit runs no view pass"
                Expect.equal keysRuns.Value 1 "and keeps membership"
                Expect.equal getRuns.Value 2 "and wakes the key's reader"
                Expect.equal (view.Get 1) 6 "with the new value"

                source.Value <- setN 2 16 source.Value
                Expect.equal getRuns.Value 2 "another key's edit leaves the reader asleep"

                source.Value <- setN 1 5 source.Value
                Expect.equal keysRuns.Value 2 "a Some to None edit flips membership"

                source.Value <- setN 3 10 source.Value
                Expect.equal keysRuns.Value 3 "a None to Some edit flips a key in"
                Expect.sequenceEqual view.Keys [ 2; 3 ] "the new membership"
                Expect.equal (view.Get 3) 5 "the new member's value"
            }

            test "an effect reading Keys and Get runs exactly once per write" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..5 -> i, i ])
                let view = rows source |> Projection.choose halves
                let runs = keysAndRows view

                once runs source "edit a member's value" (setN 2 6)
                once runs source "flip a member out" (setN 4 5)
                once runs source "flip a key in" (setN 1 8)
                once runs source "remove a member" (List.filter (fun x -> x.Id <> 2))
                once runs source "add a member" (fun xs -> xs @ items [ 6, 10 ])
                once runs source "reorder" List.rev
                Expect.sequenceEqual view.Keys [ 6; 1 ] "the final membership, in upstream order"
                Expect.sequenceEqual [ view.Get 6; view.Get 1 ] [ 5; 4 ] "the final values"
            }

            test "a chooser reading a signal re-runs when the signal changes" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10; 2, 20; 3, 30 ])
                let threshold = createSignal 15
                let calls = ref 0

                let view =
                    rows source
                    |> Projection.choose (fun n ->
                        calls.Value <- calls.Value + 1

                        if n > threshold.Value then
                            Some (n - threshold.Value)
                        else
                            None)

                keysAndRows view |> ignore
                Expect.sequenceEqual view.Keys [ 2; 3 ] "initial membership"
                calls.Value <- 0
                threshold.Value <- 5

                Expect.equal calls.Value 3 "one chooser call per key"
                Expect.sequenceEqual view.Keys [ 1; 2; 3 ] "the new membership"
                Expect.sequenceEqual [ for key in view.Keys -> view.Get key ] [ 5; 15; 25 ] "the new values"
            }

            test "a pending chooser keeps membership; a never-settled key is only in PendingKeys" {
                use g = new Graph ()
                use _ = g.Activate ()

                let flights =
                    dict [ for n in [ 10; 11; 12; 30 ] -> n, createAsyncSource<int option>() ]

                flights[10].Settle(Some 1)
                let source = createSignal (items [ 1, 10; 3, 30 ])

                let view =
                    rows source
                    |> Projection.choose (fun n -> flights[n].Value)

                Expect.sequenceEqual view.Keys [ 1 ] "key 3 has never settled"
                Expect.sequenceEqual view.PendingKeys [ 3 ] "key 3 is pending"
                Expect.isFalse view.AnyPending "AnyPending counts rows of keys in Keys"

                source.Value <- setN 1 11 source.Value
                Expect.sequenceEqual view.Keys [ 1 ] "key 1 keeps its last membership"
                Expect.throwsT<NotReadyException> (fun () -> view.Get 1 |> ignore) "key 1's row is pending"
                Expect.isTrue view.AnyPending "key 1's row counts as pending"

                flights[30].Settle(Some 3)
                Expect.sequenceEqual view.Keys [ 1; 3 ] "key 3 joins once settled"
                Expect.equal (view.Get 3) 3 "with its value"
                Expect.isFalse (Array.contains 3 view.PendingKeys) "key 3 is no longer pending"

                flights[11].Settle None
                Expect.sequenceEqual view.Keys [ 3 ] "key 1 leaves once its chooser settles None"

                source.Value <- setN 1 12 source.Value
                Expect.sequenceEqual view.Keys [ 3 ] "a pending chooser keeps key 1 out"
                Expect.isEmpty view.PendingKeys "a key kept out after settling is not pending"
            }

            test "a throwing chooser excludes the key, and Get and TryGet raise its error" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 4 ])

                let view =
                    rows source
                    |> Projection.choose (fun n -> if n = 13 then invalidOp "boom 13" else halves n)

                let keysRuns = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    keysRuns.Value <- keysRuns.Value + 1)

                source.Value <- setN 2 13 source.Value

                Expect.sequenceEqual view.Keys [ 1 ] "key 2 is excluded"
                Expect.equal keysRuns.Value 2 "the Keys reader woke"

                Expect.throwsC (fun () -> view.Get 2 |> ignore) (fun ex -> Expect.equal ex.Message "boom 13" "Get raises the chooser's error")

                Expect.throwsC (fun () -> view.TryGet 2 |> ignore) (fun ex -> Expect.equal ex.Message "boom 13" "TryGet raises the chooser's error")

                Expect.equal view.Status Status.None "the pass itself succeeded"

                source.Value <- setN 2 4 source.Value
                Expect.sequenceEqual view.Keys [ 1; 2 ] "key 2 returns once the chooser succeeds"
                Expect.equal (view.Get 2) 2 "and reads its value"
            }

            test "disposing the view detaches it from the upstream" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 4 ])
                let calls = ref 0

                let view =
                    rows source
                    |> Projection.choose (fun n ->
                        calls.Value <- calls.Value + 1
                        halves n)

                keysAndRows view |> ignore
                view.Dispose ()
                calls.Value <- 0
                source.Value <- setN 1 6 source.Value

                Expect.equal calls.Value 0 "no chooser runs after disposal"
                Expect.isEmpty view.Keys "a disposed view is empty"
            }

            test "removing a key disposes its chooser and gate" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10; 2, 20; 3, 30 ])
                let threshold = createSignal 15
                let calls = ResizeArray<int>()

                let view =
                    rows source
                    |> Projection.choose (fun n ->
                        calls.Add n

                        if n > threshold.Value then
                            Some (n - threshold.Value)
                        else
                            None)

                keysAndRows view |> ignore
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 2)
                calls.Clear ()
                threshold.Value <- 25

                Expect.sequenceEqual (Seq.sort calls) [ 10; 30 ] "the removed key's chooser never runs again"
                Expect.sequenceEqual view.Keys [ 3 ] "the remaining chosen key"
            }

            test "choose composes with filter and sortBy" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 8; 2, 3; 3, 4; 4, 12; 5, 20 ])

                let view =
                    rows source
                    |> Projection.filter (fun n -> n < 20)
                    |> Projection.choose halves
                    |> Projection.sortBy (fun n -> -n)

                let runs = keysAndRows view
                Expect.sequenceEqual view.Keys [ 4; 1; 3 ] "filtered, chosen, then sorted descending"
                Expect.sequenceEqual [ for key in view.Keys -> view.Get key ] [ 6; 4; 2 ] "the chosen values"

                once runs source "flip a key in" (setN 2 18)
                Expect.sequenceEqual view.Keys [ 2; 4; 1; 3 ] "key 2 joins at its rank"
                once runs source "filter a key out" (setN 4 24)
                Expect.sequenceEqual view.Keys [ 2; 1; 3 ] "key 4 leaves"

                let chosenFirst =
                    rows source
                    |> Projection.choose halves
                    |> Projection.filter (fun n -> n > 2)

                Expect.sequenceEqual chosenFirst.Keys [ 1; 2; 4; 5 ] "filter over the chosen values"
            }

            test "choose composes with choose, and keeps a Some None value" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 8; 2, 3; 3, 4 ])

                let nested =
                    rows source
                    |> Projection.choose (fun n -> Some (if n % 2 = 0 then Some n else None))

                Expect.sequenceEqual nested.Keys [ 1; 2; 3 ] "every key, Some None included"
                Expect.equal (nested.Get 2) None "the inner None is the value"

                let twice = nested |> Projection.choose id
                Expect.sequenceEqual twice.Keys [ 1; 3 ] "the second choose drops the inner None"

                source.Value <- items [ 1, 8; 2, 6; 3, 4 ]
                Expect.sequenceEqual twice.Keys [ 1; 2; 3 ] "key 2 joins once its value is even"
                Expect.equal (twice.Get 2) 6 "the unwrapped value"
            }

            test "choose Check cutoff leaves Runs unchanged on Some->Some and N=1000 delta flips match" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun x -> x.Id)

                col.Edit (fun edit ->
                    for i in 1..1000 do
                        edit.AddOrUpdate { Id = i; N = i })

                let calls = ref 0

                let view =
                    col.Rows
                    |> Projection.choose (fun x ->
                        calls.Value <- calls.Value + 1
                        if x.N % 2 = 0 then Some (x.N * 10) else None)

                let keysRuns = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    keysRuns.Value <- keysRuns.Value + 1)

                let kr = view.NewKeyReader ()
                Expect.equal (kr.Read ()).Keys.Length 500 "initial 500 Some keys"
                let baseRuns = view.Runs
                let baseKeysRuns = keysRuns.Value
                calls.Value <- 0

                col.AddOrUpdate { Id = 2; N = 4 }
                Expect.equal calls.Value 1 "single edit calls chooser once"
                Expect.equal view.Runs baseRuns "Some -> Some gate cutoff skips view pass"
                Expect.equal keysRuns.Value baseKeysRuns "Keys reader stayed asleep"
                Expect.equal (view.Get 2) 40 "value updated inside row"
                Expect.equal (kr.Read ()).Changes.Count 0 "no membership delta"

                calls.Value <- 0

                col.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 1; N = 10 }
                    edit.AddOrUpdate { Id = 2; N = 3 }
                    edit.AddOrUpdate { Id = 999; N = 1000 })

                Expect.equal calls.Value 3 "3-key edit runs chooser 3 times"
                let d1 = kr.Read ()
                Expect.isFalse d1.IsReset "3-key choose batch is incremental"

                let changes =
                    [ for c in d1.Changes -> c.Key, c.Value ]
                    |> List.sortBy fst

                Expect.equal changes [ 1, KeyChange.Added; 2, KeyChange.Removed; 999, KeyChange.Added ] "exact choose membership delta"

                Expect.equal (view.Get 1) 100 "newly added chosen value"
                Expect.equal (view.Get 999) 10000 "second newly added chosen value"
            }

            test "choose handles Failed transitions and async PendingKeys" {
                use g = new Graph ()
                use _ = g.Activate ()
                let a3 = createAsyncSource<int option>()
                let a4 = createAsyncSource<int option>()
                let col = createKeyedCollection (fun x -> x.Id)
                col.AddOrUpdate { Id = 1; N = 1 }
                col.AddOrUpdate { Id = 2; N = 2 }
                col.AddOrUpdate { Id = 3; N = 0 }
                col.AddOrUpdate { Id = 4; N = 0 }

                let view =
                    col.Rows
                    |> Projection.choose (fun x ->
                        if x.Id = 3 then a3.Value
                        elif x.Id = 4 then a4.Value
                        elif x.N < 0 then failwith "bad"
                        elif x.N % 2 = 0 then Some (x.N * 10)
                        else None)

                createEffect (fun () -> view.Keys |> ignore)
                let kr = view.NewKeyReader ()
                kr.Read () |> ignore
                Expect.sequenceEqual view.Keys [ 2 ] "pending keys 3 and 4 held out, key 1 None"
                Expect.sequenceEqual view.PendingKeys [ 3; 4 ] "pending keys in PendingKeys"

                col.AddOrUpdate { Id = 1; N = -1 }
                Expect.sequenceEqual view.Keys [ 2 ] "None -> Failed leaves Keys alone"
                Expect.equal (kr.Read ()).Changes.Count 0 "None -> Failed emits no delta"
                let msg = ref ""
                Expect.throwsC (fun () -> view.Get 1 |> ignore) (fun e -> msg.Value <- e.Message)
                Expect.equal msg.Value "bad" "Failed key raises"

                a4.Settle None
                Expect.sequenceEqual view.Keys [ 2 ] "settling None clears PendingKeys without joining Keys"
                Expect.sequenceEqual view.PendingKeys [ 3 ] "key 4 leaves PendingKeys"

                a3.Settle (Some 60)
                Expect.sequenceEqual view.Keys [ 2; 3 ] "settling Some adds key 3"
                Expect.equal (view.Get 3) 60 "settled value"
                Expect.isEmpty view.PendingKeys "PendingKeys cleared"
                Expect.equal (kr.Read ()).Changes.Count 1 "key 3 added"

                col.AddOrUpdate { Id = 1; N = 4 }
                Expect.sequenceEqual view.Keys [ 1; 2; 3 ] "Failed -> Some joins in order"
                Expect.equal (view.Get 1) 40 "value ready"
                let d3 = kr.Read ()
                Expect.equal [ for c in d3.Changes -> c.Key, c.Value ] [ 1, KeyChange.Added ] "Added"

                col.AddOrUpdate { Id = 1; N = -2 }
                Expect.sequenceEqual view.Keys [ 2; 3 ] "Some -> Failed removes from Keys"
                let d4 = kr.Read ()
                Expect.equal [ for c in d4.Changes -> c.Key, c.Value ] [ 1, KeyChange.Removed ] "Removed"

                col.AddOrUpdate { Id = 1; N = 3 }
                Expect.equal (kr.Read ()).Changes.Count 0 "Failed -> None emits no delta"
                Expect.throwsT<System.Collections.Generic.KeyNotFoundException> (fun () -> view.Get 1 |> ignore) "retired"
            }
        ]

[<Tests>]
let mapTests =
    testList
        "Projection.map"
        [
            test "map follows upstream keys and order, and re-runs one mapping per edit" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3 ])
                let calls = ref 0

                let view =
                    rows source
                    |> Projection.map (fun n ->
                        calls.Value <- calls.Value + 1
                        n * 10)

                keysAndRows view |> ignore
                calls.Value <- 0
                source.Value <- setN 2 5 source.Value

                Expect.equal calls.Value 1 "one mapping call"
                Expect.equal (view.Get 2) 50 "the new value"

                source.Value <- List.rev source.Value
                Expect.sequenceEqual view.Keys [ 3; 2; 1 ] "upstream order"
            }

            test "an effect reading Keys and Get runs exactly once per write" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..4 -> i, i ])
                let view = rows source |> Projection.map (fun n -> n + 1)
                let runs = keysAndRows view

                once runs source "edit a value" (setN 2 6)
                once runs source "remove a key" (List.filter (fun x -> x.Id <> 2))
                once runs source "add a key" (fun xs -> xs @ items [ 5, 5 ])
                once runs source "reorder" List.rev
            }

            test "a throwing mapping keeps the key, and Get raises its error" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])

                let view =
                    rows source
                    |> Projection.map (fun n -> if n = 13 then invalidOp "boom 13" else n)

                keysAndRows view |> ignore
                source.Value <- setN 2 13 source.Value

                Expect.sequenceEqual view.Keys [ 1; 2 ] "the key stays"

                Expect.throwsC (fun () -> view.Get 2 |> ignore) (fun ex -> Expect.equal ex.Message "boom 13" "Get raises the mapping's error")
            }

            test "removing a key disposes the key's memo" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10; 2, 20 ])
                let offset = createSignal 0
                let calls = ResizeArray<int>()

                let view =
                    rows source
                    |> Projection.map (fun n ->
                        calls.Add n
                        n + offset.Value)

                keysAndRows view |> ignore
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 2)
                calls.Clear ()
                offset.Value <- 1

                Expect.sequenceEqual calls [ 10 ] "the removed key's mapping never runs again"
            }

            test "mapWith re-runs the factory for a replaced key across a reset burst" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun (x: Item) -> x.Id)
                col.AddOrUpdate { Id = 1; N = 10 }
                let created = ref 0
                let cleaned = ref 0

                let view =
                    col.Rows
                    |> Projection.mapWith (fun id read ->
                        if id = 1 then
                            created.Value <- created.Value + 1
                            onCleanup (fun () -> cleaned.Value <- cleaned.Value + 1)

                        fun () -> (read ()).N * 2)

                Expect.equal (view.Get 1) 20 "initial value"
                Expect.equal created.Value 1 "initial factory run"

                col.Edit (fun c ->
                    c.Remove 1 |> ignore
                    c.AddOrUpdate { Id = 1; N = 35 }

                    for i in 2..80 do
                        c.AddOrUpdate { Id = i; N = i })

                Expect.equal (view.Get 1) 70 "replaced row value after reset burst"
                Expect.equal cleaned.Value 1 "previous factory scope disposed on replacement"
                Expect.equal created.Value 2 "factory re-ran for the replaced key"
            }
        ]

let private comparisons = ref 0

/// <summary>A sort key whose comparisons are counted in <c>comparisons</c>.</summary>
[<CustomEquality; CustomComparison>]
type private Counted =
    | Counted of int

    override this.Equals other =
        match other with
        | :? Counted as o -> compare this o = 0
        | _ -> false

    override this.GetHashCode() =
        let (Counted n) = this in n

    interface IComparable with
        member this.CompareTo other =
            comparisons.Value <- comparisons.Value + 1
            let (Counted a) = this
            let (Counted b) = other :?> Counted
            compare a b

/// <summary>A sort key whose comparison raises when either operand is 666.</summary>
[<CustomEquality; CustomComparison>]
type private Boom =
    | Boom of int

    override this.Equals other =
        match other with
        | :? Boom as o -> compare this o = 0
        | _ -> false

    override this.GetHashCode() =
        let (Boom n) = this in n

    interface IComparable with
        member this.CompareTo other =
            let (Boom a) = this
            let (Boom b) = other :?> Boom

            if a = 666 || b = 666 then
                invalidOp "boom 666"

            compare a b

[<Tests>]
let sortByTests =
    testList
        "Projection.sortBy"
        [
            test "sorts ascending, and equal sort keys keep upstream order" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 5; 2, 3; 3, 5; 4, 1 ])
                let view = rows source |> Projection.sortBy id

                Expect.sequenceEqual view.Keys [ 4; 2; 1; 3 ] "ascending, ties in upstream order"
                Expect.equal (view.Get 3) 5 "a row reads its own value"

                source.Value <- List.rev source.Value
                Expect.sequenceEqual view.Keys [ 4; 2; 3; 1 ] "the tie follows the upstream reorder"

                source.Value <- setN 2 5 source.Value
                Expect.sequenceEqual view.Keys [ 4; 3; 2; 1 ] "a key joining a tie takes its upstream position"
            }

            test "ties keep upstream order at 40 keys, across reorder and removal" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..40 -> i, i % 3 ])
                let view = rows source |> Projection.sortBy id

                let expected () =
                    source.Value
                    |> List.sortBy (fun x -> x.N)
                    |> List.map (fun x -> x.Id)

                Expect.sequenceEqual view.Keys (expected ()) "initial ties in upstream order"

                source.Value <- List.rev source.Value
                Expect.sequenceEqual view.Keys (expected ()) "ties follow the upstream reorder"

                source.Value <-
                    source.Value
                    |> List.filter (fun x -> x.Id % 7 <> 0)

                Expect.sequenceEqual view.Keys (expected ()) "ties keep upstream order after removals"
            }

            test "NaN sort keys sort after every other key, across updates" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, -1; 2, 3; 3, -1; 4, 1 ])

                let view =
                    rows source
                    |> Projection.sortBy (fun n -> if n < 0 then nan else float n)

                Expect.sequenceEqual view.Keys [ 4; 2; 1; 3 ] "NaN last, in upstream order"

                source.Value <- setN 4 -1 source.Value
                Expect.sequenceEqual view.Keys [ 2; 1; 3; 4 ] "a key turned NaN moves last"

                source.Value <- setN 1 0 source.Value
                Expect.sequenceEqual view.Keys [ 1; 2; 3; 4 ] "a key leaving NaN takes its sorted slot"

                source.Value <- List.rev source.Value
                Expect.sequenceEqual view.Keys [ 1; 2; 4; 3 ] "NaN ties follow the upstream reorder"
            }

            test "None sorts before Some, across updates" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, -1; 3, 1; 4, -1 ])

                let view =
                    rows source
                    |> Projection.sortBy (fun n -> if n < 0 then None else Some n)

                Expect.sequenceEqual view.Keys [ 2; 4; 3; 1 ] "None first, in upstream order"

                source.Value <- setN 1 -1 source.Value
                Expect.sequenceEqual view.Keys [ 1; 2; 4; 3 ] "a key turned None moves first"

                source.Value <- setN 2 0 source.Value
                Expect.sequenceEqual view.Keys [ 1; 4; 2; 3 ] "a key leaving None takes its sorted slot"
            }

            test "200 single edits at N=1000 make 200 sort-key calls" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..1000 -> i, i ])
                let calls = ref 0

                let view =
                    rows source
                    |> Projection.sortBy (fun n ->
                        calls.Value <- calls.Value + 1
                        -n)

                keysAndRows view |> ignore
                calls.Value <- 0

                for i in 1..200 do
                    source.Value <- setN i (i + 2000) source.Value

                Expect.equal calls.Value 200 "one sort-key call per edit"
                Expect.equal view.Keys[0] 200 "the last edit sorts first"
            }

            test "a Keys reader wakes only when the order changes" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10; 2, 20; 3, 30 ])
                let view = rows source |> Projection.sortBy (fun n -> n / 10)
                let runs = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    runs.Value <- runs.Value + 1)

                source.Value <- setN 1 11 source.Value
                Expect.equal runs.Value 1 "an edit that keeps the sort key"

                source.Value <- setN 1 15 source.Value
                Expect.equal runs.Value 1 "an edit that keeps the order"

                source.Value <- setN 1 45 source.Value
                Expect.equal runs.Value 2 "an edit that moves a key"
                Expect.sequenceEqual view.Keys [ 2; 3; 1 ] "the new order"

                source.Value <- List.rev source.Value
                Expect.equal runs.Value 2 "an upstream reorder that keeps the sorted order"
            }

            testSequenced (
                testList
                    "tests reading the shared comparison counter"
                    [
                        test "a pass whose sort keys and upstream order are unchanged does not re-sort" {
                            use g = new Graph ()
                            use _ = g.Activate ()
                            let flight = createAsyncSource<Counted>()
                            let source = createSignal (items [ for i in 1..1000 -> i, i ])

                            let view =
                                rows source
                                |> Projection.sortBy (fun n -> if n < 0 then flight.Value else Counted n)

                            keysAndRows view |> ignore
                            comparisons.Value <- 0

                            source.Value <- setN 1 -1 source.Value
                            flight.Settle (Counted 1)

                            Expect.isLessThan comparisons.Value 3000 "O(N) comparisons over two passes, no sort"
                            Expect.equal view.Keys[0] 1 "key 1 keeps its slot"

                            comparisons.Value <- 0
                            source.Value <- setN 2 5000 source.Value
                            Expect.isGreaterThan comparisons.Value 0 "a changed sort key re-sorts"
                            Expect.equal (Array.last view.Keys) 2 "key 2 sorts last"
                        }

                        test "a sortByDescending pass whose sort keys and upstream order are unchanged does not re-sort" {
                            use g = new Graph ()
                            use _ = g.Activate ()
                            let flight = createAsyncSource<Counted>()
                            let source = createSignal (items [ for i in 1..1000 -> i, i ])

                            let view =
                                rows source
                                |> Projection.sortByDescending (fun n -> if n < 0 then flight.Value else Counted n)

                            keysAndRows view |> ignore
                            let keysRuns = ref 0

                            createEffect (fun () ->
                                keysRuns.Value <- keysRuns.Value + 1
                                view.Keys |> ignore)

                            comparisons.Value <- 0
                            source.Value <- setN 1 -1 source.Value
                            flight.Settle (Counted 1)

                            Expect.isLessThan comparisons.Value 3000 "O(N) comparisons over two passes, no sort"
                            Expect.equal (Array.last view.Keys) 1 "key 1 keeps its slot"
                            Expect.equal keysRuns.Value 1 "no Keys write"

                            comparisons.Value <- 0
                            source.Value <- setN 2 5000 source.Value
                            Expect.isGreaterThan comparisons.Value 0 "a changed sort key re-sorts"
                            Expect.equal view.Keys[0] 2 "key 2 sorts first"
                        }

                        test "removing or editing rows in tryMinBy updates the tournament in O(log N) comparisons" {
                            use g = new Graph ()
                            use _ = g.Activate ()
                            let source = createSignal (items [ for i in 1..1000 -> i, i ])
                            let least = rows source |> Projection.tryMinBy Counted

                            createEffect (fun () -> least.Value |> ignore)
                            comparisons.Value <- 0
                            source.Value <- source.Value |> List.filter (fun x -> x.Id <> 500)
                            Expect.equal comparisons.Value 0 "a non-extreme right-leaf removal needs no comparison"
                            Expect.equal least.Value (Some 1) "key 1 holds"

                            source.Value <- source.Value |> List.filter (fun x -> x.Id <> 1)
                            Expect.isGreaterThan comparisons.Value 0 "removing the extreme sifts the winner tree"
                            Expect.isLessThanOrEqual comparisons.Value 12 "removing the extreme sifts in O(log N)"
                            Expect.equal least.Value (Some 2) "key 2 holds"

                            comparisons.Value <- 0
                            source.Value <- setN 2 5000 source.Value
                            Expect.isGreaterThan comparisons.Value 0 "editing the holder sifts the winner tree"
                            Expect.isLessThanOrEqual comparisons.Value 15 "editing the holder sifts in O(log N)"
                            Expect.equal least.Value (Some 3) "key 3 holds"

                            comparisons.Value <- 0
                            source.Value <- setN 10 5000 source.Value
                            Expect.isLessThan comparisons.Value 10 "an edit of a non-holder costs O(1) comparisons"
                        }

                        test "a single changed sort key reinserts in O(log N) search comparisons across moves and ties" {
                            use g = new Graph ()
                            use _ = g.Activate ()
                            let source = createSignal (items [ for i in 1..1000 -> i, i * 2 ])
                            let asc = rows source |> Projection.sortBy Counted
                            let desc = rows source |> Projection.sortByDescending Counted

                            keysAndRows asc |> ignore
                            keysAndRows desc |> ignore

                            let check label key nextVal =
                                comparisons.Value <- 0
                                source.Value <- setN key nextVal source.Value
                                // Per view: 1000 rank-diff checks + at most ceil(log2 999) = 10 binary-search comparisons (+ 1 memo cutoff).
                                Expect.isLessThan comparisons.Value 2050 $"{label}: O(N + log N) comparisons across both views, not O(N log N)"

                                let expectedAsc =
                                    source.Value
                                    |> List.sortBy (fun x -> x.N)
                                    |> List.map (fun x -> x.Id)

                                let expectedDesc =
                                    source.Value
                                    |> List.sortByDescending (fun x -> x.N)
                                    |> List.map (fun x -> x.Id)

                                Expect.sequenceEqual asc.Keys expectedAsc $"{label}: sortBy matches full sort"
                                Expect.sequenceEqual desc.Keys expectedDesc $"{label}: sortByDescending matches full sort"

                            check "first to last" 1 5000
                            check "last to first" 1 0
                            check "middle forward into tie" 500 1500
                            check "middle backward into tie" 500 500
                            check "in-place rank change keeping slot" 500 501
                        }
                    ]
            )

            test "an effect reading Keys and Get runs exactly once per write" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..5 -> i, 10 * i ])
                let up = rows source
                let view = up |> Projection.sortBy (fun n -> -(n / 10))
                let runs = keysAndRows view

                // An edit in place that keeps the sort key runs no view pass.
                let passes viewPasses name next =
                    let upRuns, viewRuns = up.Runs, view.Runs
                    once runs source name next
                    Expect.equal up.Runs (upRuns + 1) $"{name}: one upstream pass"
                    Expect.equal view.Runs (viewRuns + viewPasses) $"{name}: view passes"

                passes 0 "edit a value in place" (setN 2 21)
                passes 1 "move a key" (setN 4 0)
                passes 1 "remove a key" (List.filter (fun x -> x.Id <> 2))
                passes 1 "add a key" (fun xs -> xs @ items [ 6, 30 ])
                passes 1 "reorder" List.rev
                Expect.sequenceEqual view.Keys [ 5; 6; 3; 1; 4 ] "the final order, the tie in upstream order"
            }

            test "an unread view leaves an unread upstream idle" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 3 ])
                let up = rows source
                let view = up |> Projection.sortBy id

                for i in 1..10 do
                    source.Value <- setN 1 (2 * i) source.Value

                Expect.equal up.Runs 0 "no upstream pass"
                Expect.equal view.Runs 0 "no view pass"
            }

            test "a key removed and re-added while unread sorts by the new upstream row" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3 ])
                let view = rows source |> Projection.sortBy id

                Expect.sequenceEqual view.Keys [ 1; 2; 3 ] "initial order"
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 2)
                source.Value <- source.Value @ items [ 2, 0 ]
                Expect.sequenceEqual view.Keys [ 2; 1; 3 ] "key 2 re-added with a lower sort key"

                source.Value <- setN 2 9 source.Value
                Expect.sequenceEqual view.Keys [ 1; 3; 2 ] "key 2 follows its new row"
            }

            test "a pending sort key keeps its last settled sort key; a never-settled key is only in PendingKeys" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 10; 11; 20; 30 ] -> n, createAsyncSource<int>() ]
                flights[10].Settle 3
                flights[20].Settle 1
                let source = createSignal (items [ 1, 10; 2, 20; 3, 30 ])

                let view =
                    rows source
                    |> Projection.sortBy (fun n -> flights[n].Value)

                Expect.sequenceEqual view.Keys [ 2; 1 ] "key 3 has never settled"
                Expect.sequenceEqual view.PendingKeys [ 3 ] "key 3 is pending"

                source.Value <- setN 1 11 source.Value
                Expect.sequenceEqual view.Keys [ 2; 1 ] "key 1 keeps its last settled sort key"

                flights[30].Settle 2
                Expect.sequenceEqual view.Keys [ 2; 3; 1 ] "key 3 joins once settled"
                Expect.isFalse (Array.contains 3 view.PendingKeys) "key 3 is no longer pending"

                flights[11].Settle 0
                Expect.sequenceEqual view.Keys [ 1; 2; 3 ] "key 1 moves once its sort key settles"
            }

            test "a PendingKeys reader wakes when a never-settled key settles" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flight = createAsyncSource<int>()
                let source = createSignal (items [ 1, 1 ])

                let view =
                    rows source
                    |> Projection.sortBy (fun _ -> flight.Value)

                let seen = ResizeArray<int[]>()

                createEffect (fun () -> seen.Add view.PendingKeys)
                flight.Settle 0

                Expect.sequenceEqual seen [ [| 1 |]; [||] ] "pending, then settled"
                Expect.sequenceEqual view.Keys [ 1 ] "the key joined"
            }

            test "a throwing sort key excludes the key, and Get and TryGet raise its error" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 4 ])

                let view =
                    rows source
                    |> Projection.sortBy (fun n -> if n = 13 then invalidOp "boom 13" else -n)

                let keysRuns = ref 0
                let getRuns = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    keysRuns.Value <- keysRuns.Value + 1)

                createEffect (fun () ->
                    getRuns.Value <- getRuns.Value + 1

                    try
                        view.Get 2 |> ignore
                    with _ ->
                        ())

                source.Value <- setN 2 13 source.Value

                Expect.sequenceEqual view.Keys [ 1 ] "key 2 is excluded"
                Expect.equal keysRuns.Value 2 "the Keys reader woke"
                Expect.equal getRuns.Value 2 "the Get reader woke"

                Expect.throwsC (fun () -> view.Get 2 |> ignore) (fun ex -> Expect.equal ex.Message "boom 13" "Get raises the sort key's error")

                Expect.throwsC (fun () -> view.TryGet 2 |> ignore) (fun ex -> Expect.equal ex.Message "boom 13" "TryGet raises the sort key's error")

                Expect.equal view.Status Status.None "the pass itself succeeded"

                source.Value <- setN 2 4 source.Value
                Expect.sequenceEqual view.Keys [ 2; 1 ] "key 2 returns once the sort key succeeds"
                Expect.equal (view.Get 2) 4 "and reads its value"
            }

            test "a pass after a failed comparison re-sorts" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..20 -> i, 21 - i ])
                let view = rows source |> Projection.sortBy Boom
                let before = source.Value

                Expect.sequenceEqual view.Keys [ 20..-1..1 ] "initial order"

                source.Value <- before |> setN 1 100 |> setN 12 666
                Expect.throws (fun () -> view.Keys |> ignore) "the comparison raises"

                source.Value <- before
                Expect.sequenceEqual view.Keys [ 20..-1..1 ] "the restored rows sort as before"
            }

            test "Get outside Keys raises KeyNotFoundException" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2 ])
                let view = rows source |> Projection.sortBy id

                Expect.throwsT<Collections.Generic.KeyNotFoundException> (fun () -> view.Get 2 |> ignore) "an absent key"

                Expect.equal (view.TryGet 2) ValueNone "TryGet of an absent key"
            }

            test "removing a key disposes the key's memo" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10; 2, 20; 3, 30 ])
                let offset = createSignal 0
                let calls = ResizeArray<int>()

                let view =
                    rows source
                    |> Projection.sortBy (fun n ->
                        calls.Add n
                        n + offset.Value)

                keysAndRows view |> ignore
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 2)
                calls.Clear ()
                offset.Value <- 1

                Expect.sequenceEqual (Seq.sort calls) [ 10; 30 ] "the removed key's sort key never runs again"
            }

            test "disposing the view detaches it from the upstream" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 4 ])
                let calls = ref 0

                let view =
                    rows source
                    |> Projection.sortBy (fun n ->
                        calls.Value <- calls.Value + 1
                        n)

                keysAndRows view |> ignore
                view.Dispose ()
                calls.Value <- 0
                source.Value <- setN 1 6 source.Value

                Expect.equal calls.Value 0 "no sort-key runs after disposal"
                Expect.isEmpty view.Keys "a disposed view is empty"
            }

            test "sortByDescending sorts largest first, and equal sort keys keep upstream order" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 3; 3, 2; 4, 1 ])
                let view = rows source |> Projection.sortByDescending id

                Expect.sequenceEqual view.Keys [ 2; 1; 3; 4 ] "descending, ties in upstream order"
                source.Value <- List.rev source.Value
                Expect.sequenceEqual view.Keys [ 2; 3; 1; 4 ] "the tie follows the upstream reorder"
            }

            test "sortByDescending orders NaN last, across updates" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, -1; 2, 3; 3, -1; 4, 1 ])

                let view =
                    rows source
                    |> Projection.sortByDescending (fun n -> if n < 0 then nan else float n)

                Expect.sequenceEqual view.Keys [ 2; 4; 1; 3 ] "NaN last, in upstream order"
                source.Value <- setN 4 -1 source.Value
                Expect.sequenceEqual view.Keys [ 2; 1; 3; 4 ] "a key turned NaN moves last"
                source.Value <- setN 1 5 source.Value
                Expect.sequenceEqual view.Keys [ 1; 2; 3; 4 ] "a key leaving NaN takes its sorted slot"
                source.Value <- List.rev source.Value
                Expect.sequenceEqual view.Keys [ 1; 2; 4; 3 ] "NaN ties follow the upstream reorder"
            }

            test "sortByDescending orders None after Some" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, -1; 3, 1; 4, -1 ])

                let view =
                    rows source
                    |> Projection.sortByDescending (fun n -> if n < 0 then None else Some n)

                Expect.sequenceEqual view.Keys [ 1; 3; 2; 4 ] "None last, in upstream order"
                source.Value <- setN 1 -1 source.Value
                Expect.sequenceEqual view.Keys [ 3; 1; 2; 4 ] "a key turned None moves among the Nones in upstream order"
            }

            test "disposing a sortByDescending view detaches it from the upstream" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 4 ])
                let calls = ref 0

                let view =
                    rows source
                    |> Projection.sortByDescending (fun n ->
                        calls.Value <- calls.Value + 1
                        n)

                keysAndRows view |> ignore
                view.Dispose ()
                calls.Value <- 0
                source.Value <- setN 1 6 source.Value

                Expect.equal calls.Value 0 "no sort-key runs after disposal"
                Expect.isEmpty view.Keys "a disposed view is empty"
            }

            test "incremental sortBy and sortByDescending resolve Check cutoff without running a pass" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..20 -> i, i * 10 ])
                let gateRuns = ref 0

                let asc =
                    rows source
                    |> Projection.sortBy (fun n ->
                        gateRuns.Value <- gateRuns.Value + 1
                        n / 100)

                let desc =
                    rows source
                    |> Projection.sortByDescending (fun n -> n / 100)

                let ascEffects = ref 0
                let descEffects = ref 0

                createEffect (fun () ->
                    asc.Keys |> ignore
                    ascEffects.Value <- ascEffects.Value + 1)

                createEffect (fun () ->
                    desc.Keys |> ignore
                    descEffects.Value <- descEffects.Value + 1)

                let initialAscKeys = asc.Keys
                let initialDescKeys = desc.Keys
                let ascPasses = asc.Runs
                let descPasses = desc.Runs
                gateRuns.Value <- 0

                source.Value <- setN 3 35 source.Value

                Expect.equal gateRuns.Value 1 "only the edited row's sort-key memo ran"
                Expect.equal asc.Runs ascPasses "sortBy resolved Check without running a pass"
                Expect.equal desc.Runs descPasses "sortByDescending resolved Check without running a pass"
                Expect.equal ascEffects.Value 1 "sortBy Keys observer stayed asleep"
                Expect.equal descEffects.Value 1 "sortByDescending Keys observer stayed asleep"
                Expect.isTrue (obj.ReferenceEquals (asc.Keys, initialAscKeys)) "sortBy kept same Keys array reference"
                Expect.isTrue (obj.ReferenceEquals (desc.Keys, initialDescKeys)) "sortByDescending kept same Keys array reference"
            }

            test
                "incremental sortBy and sortByDescending splice sparse single and multi-row edits on N=1000 matching List.sortWith with IsReset = false" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun (x: Item) -> x.Id)

                let pairs = [ for i in 1..1000 -> i, (i * 7919) % 251 ]

                col.Edit (fun edit ->
                    for id, n in pairs do
                        edit.AddOrUpdate { Id = id; N = n })

                let current = Collections.Generic.Dictionary<int, int>()

                for id, n in pairs do
                    current[id] <- n

                let orderedIds = ResizeArray<int>(pairs |> List.map fst)

                let expected (desc: bool) =
                    orderedIds
                    |> Seq.map (fun id -> id, current[id])
                    |> Seq.toList
                    |> (if desc then List.sortByDescending snd else List.sortBy snd)
                    |> List.map fst

                let asc = col.Rows |> Projection.sortBy (fun x -> x.N)

                let desc =
                    col.Rows
                    |> Projection.sortByDescending (fun x -> x.N)

                let ascCalls = ref 0
                let descCalls = ref 0

                createEffect (fun () ->
                    asc.Keys |> ignore
                    ascCalls.Value <- ascCalls.Value + 1)

                createEffect (fun () ->
                    desc.Keys |> ignore
                    descCalls.Value <- descCalls.Value + 1)

                let ascReader = asc.NewKeyReader ()
                let descReader = desc.NewKeyReader ()
                ascReader.Read () |> ignore
                descReader.Read () |> ignore

                // Single-row edit
                col.AddOrUpdate { Id = 17; N = 500 }
                current[17] <- 500
                let d1Asc = ascReader.Read ()
                let d1Desc = descReader.Read ()
                Expect.isFalse d1Asc.IsReset "single edit sortBy is incremental"
                Expect.isFalse d1Desc.IsReset "single edit sortByDescending is incremental"
                Expect.sequenceEqual asc.Keys (expected false) "single edit sortBy matches List.sortWith"
                Expect.sequenceEqual desc.Keys (expected true) "single edit sortByDescending matches List.sortWith"

                // Multi-row sparse batch (Delta = 5)
                col.Edit (fun edit ->
                    for k, v in [ 5, -10; 120, 999; 450, 0; 777, 125; 999, 125 ] do
                        edit.AddOrUpdate { Id = k; N = v }
                        current[k] <- v)

                let d2Asc = ascReader.Read ()
                let d2Desc = descReader.Read ()
                Expect.isFalse d2Asc.IsReset "multi-row sparse sortBy is incremental"
                Expect.isFalse d2Desc.IsReset "multi-row sparse sortByDescending is incremental"
                Expect.sequenceEqual asc.Keys (expected false) "multi-row sparse sortBy matches List.sortWith"
                Expect.sequenceEqual desc.Keys (expected true) "multi-row sparse sortByDescending matches List.sortWith"
            }

            test "incremental sortBy preserves upstream tie-breaking across equal-rank collisions, swap-removals, and tail appends" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun (x: Item) -> x.Id)

                let initial = [ for i in 1..40 -> i, (i % 5) ]

                col.Edit (fun edit ->
                    for id, n in initial do
                        edit.AddOrUpdate { Id = id; N = n })

                let listOrder = ResizeArray<int>(initial |> List.map fst)
                let ranks = Collections.Generic.Dictionary<int, int>()

                for id, n in initial do
                    ranks[id] <- n

                let expected () =
                    [ for id in listOrder -> id, ranks[id] ]
                    |> List.sortBy snd
                    |> List.map fst

                let view = col.Rows |> Projection.sortBy (fun x -> x.N)
                let kr = view.NewKeyReader ()
                kr.Read () |> ignore

                // Equal-rank collision edits
                col.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 2; N = 2 }
                    ranks[2] <- 2
                    edit.AddOrUpdate { Id = 37; N = 2 }
                    ranks[37] <- 2)

                let dCol = kr.Read ()
                Expect.isFalse dCol.IsReset "collision update is incremental"
                Expect.sequenceEqual view.Keys (expected ()) "tie-break preserves upstream order after collisions"

                // Remove middle key and test swap-removal in placedSlots
                col.Edit (fun edit ->
                    edit.Remove 12 |> ignore
                    edit.Remove 13 |> ignore)

                listOrder.Remove 12 |> ignore
                listOrder.Remove 13 |> ignore
                ranks.Remove 12 |> ignore
                ranks.Remove 13 |> ignore
                let dRem = kr.Read ()
                Expect.isFalse dRem.IsReset "middle removal is incremental"
                Expect.sequenceEqual view.Keys (expected ()) "tie-break preserves upstream order after middle removals"

                // Tail append with ties matching earlier elements
                col.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 41; N = 2 }
                    listOrder.Add 41
                    ranks[41] <- 2
                    edit.AddOrUpdate { Id = 42; N = 0 }
                    listOrder.Add 42
                    ranks[42] <- 0)

                let dTail = kr.Read ()
                Expect.isFalse dTail.IsReset "tail append is incremental"
                Expect.sequenceEqual view.Keys (expected ()) "tie-break places tail appends after earlier equal ranks"

                // Another collision edit after swap-removals and tail append
                col.AddOrUpdate { Id = 42; N = 2 }
                ranks[42] <- 2
                Expect.sequenceEqual view.Keys (expected ()) "post-tail reinsert preserves exact tie order"
            }

            test "incremental sortBy and sortByDescending handle NaN transitions (NaN <-> finite and NaN -> NaN no-op)" {
                use g = new Graph ()
                use _ = g.Activate ()
                let ranks64 = [| 2.0; nan; -1.0; nan; 0.0 |]
                let ranks32 = [| 2.0f; nanf; -1.0f; nanf; 0.0f |]
                let s64 = createSignal [ for i in 0 .. ranks64.Length - 1 -> i, ranks64[i] ]
                let s32 = createSignal [ for i in 0 .. ranks32.Length - 1 -> i, ranks32[i] ]
                let up64 = createProjection fst snd (fun () -> s64.Value)
                let up32 = createProjection fst snd (fun () -> s32.Value)

                let v64Asc = up64 |> Projection.sortBy id
                let v64Desc = up64 |> Projection.sortByDescending id
                let v32Asc = up32 |> Projection.sortBy id

                let ascRuns = ref 0

                createEffect (fun () ->
                    v64Asc.Keys |> ignore
                    ascRuns.Value <- ascRuns.Value + 1)

                let kBefore = v64Asc.Keys
                let passesBefore = v64Asc.Runs

                // NaN -> NaN edit cuts off (compareRanks = 0)
                s64.Value <- [ for i in 0 .. ranks64.Length - 1 -> i, (if i = 1 then -nan else ranks64[i]) ]
                Expect.isTrue (obj.ReferenceEquals (v64Asc.Keys, kBefore)) "NaN -> NaN keeps exact Keys array"
                Expect.equal ascRuns.Value 1 "NaN -> NaN does not wake Keys reader"
                ignore passesBefore

                let sortNan64 (desc: bool) (xs: (int * float) list) =
                    xs
                    |> List.mapi (fun i (k, v) -> i, k, v)
                    |> List.sortWith (fun (i1, _, v1) (i2, _, v2) ->
                        match Double.IsNaN v1, Double.IsNaN v2 with
                        | true, true -> compare i1 i2
                        | true, false -> 1
                        | false, true -> -1
                        | false, false ->
                            let c = if desc then compare v2 v1 else compare v1 v2
                            if c <> 0 then c else compare i1 i2)
                    |> List.map (fun (_, k, _) -> k)

                let sortNan32 (xs: (int * float32) list) =
                    xs
                    |> List.mapi (fun i (k, v) -> i, k, v)
                    |> List.sortWith (fun (i1, _, v1) (i2, _, v2) ->
                        match Single.IsNaN v1, Single.IsNaN v2 with
                        | true, true -> compare i1 i2
                        | true, false -> 1
                        | false, true -> -1
                        | false, false ->
                            let c = compare v1 v2
                            if c <> 0 then c else compare i1 i2)
                    |> List.map (fun (_, k, _) -> k)

                // finite -> NaN -> finite in asc/desc
                let next1 = [| nan; nan; -1.0; 10.0; 0.0 |]
                s64.Value <- [ for i in 0 .. next1.Length - 1 -> i, next1[i] ]

                Expect.sequenceEqual v64Asc.Keys (sortNan64 false [ for i in 0 .. next1.Length - 1 -> i, next1[i] ]) "float64 NaN <-> finite asc"

                Expect.sequenceEqual v64Desc.Keys (sortNan64 true [ for i in 0 .. next1.Length - 1 -> i, next1[i] ]) "float64 NaN <-> finite desc"

                let next32 = [| nanf; 3.0f; -1.0f; nanf; 0.0f |]
                s32.Value <- [ for i in 0 .. next32.Length - 1 -> i, next32[i] ]

                Expect.sequenceEqual v32Asc.Keys (sortNan32 [ for i in 0 .. next32.Length - 1 -> i, next32[i] ]) "float32 NaN <-> finite asc"
            }

            test "incremental sortBy handles Pending and Failed transitions in sparse batches" {
                use g = new Graph ()
                use _ = g.Activate ()

                let flights =
                    dict
                        [
                            for i in 1..200 do
                                let src = createAsyncSource<int>()

                                if i <> 10 then
                                    src.Settle (200 - i)

                                yield i, src
                        ]

                let col = createKeyedCollection (fun (x: Item) -> x.Id)

                col.Edit (fun edit ->
                    for i in 1..200 do
                        edit.AddOrUpdate { Id = i; N = i })

                let failKey15 = createSignal false

                let view =
                    col.Rows
                    |> Projection.sortBy (fun x ->
                        if x.Id = 15 && failKey15.Value then
                            invalidOp "rank boom 15"
                        elif x.Id = 10 then
                            flights[10].Value
                        else
                            x.N * -1)

                Expect.sequenceEqual view.PendingKeys [ 10 ] "initial unsettled key 10 held out"
                Expect.isFalse (Array.contains 10 view.Keys) "unsettled key 10 excluded from Keys"
                Expect.equal view.Keys.Length 199 "199 settled keys sorted"

                // Settle key 10 to rank -1000 (first!)
                flights[10].Settle -1000
                Expect.isEmpty view.PendingKeys "key 10 settled"
                Expect.equal view.Keys[0] 10 "key 10 promoted to first position"

                // Sparse transition to Failed and recovery
                failKey15.Value <- true
                Expect.isFalse (Array.contains 15 view.Keys) "failed key 15 removed from Keys"
                Expect.equal view.Keys.Length 199 "199 remaining included keys"
                Expect.throwsT<InvalidOperationException> (fun () -> view.Get 15 |> ignore) "failed key row raises"

                failKey15.Value <- false
                Expect.isTrue (Array.contains 15 view.Keys) "recovered key 15 back in Keys"
                Expect.equal view.Keys.Length 200 "all 200 keys included"
                Expect.equal (view.Get 15).N 15 "recovered row readable"
            }
        ]

type private Ranked = { Name: string; Rank: int }

type private Shape =
    | Circle of float
    | Square of string
    | Dot

/// <summary>An <c>IComparable</c> ordering its values from greatest to least.</summary>
[<CustomEquality; CustomComparison>]
type private Reversed =
    {
        Value: int
    }

    override this.Equals other =
        match other with
        | :? Reversed as other -> this.Value = other.Value
        | _ -> false

    override this.GetHashCode() =
        this.Value

    interface IComparable with
        member this.CompareTo other =
            match other with
            | :? Reversed as other -> compare other.Value this.Value
            | _ -> invalidArg "other" "not a Reversed"

let private isNaNRank (rank: 'S) =
    match box rank with
    | :? float as f -> Double.IsNaN f
    | :? float32 as f -> Single.IsNaN f
    | _ -> false

/// <summary>The order of <c>sortBy</c>: <c>compare</c>, with a NaN equal to NaN and after every other rank.</summary>
let private ascendingRank (a: 'S) (b: 'S) =
    match isNaNRank a, isNaNRank b with
    | true, true -> 0
    | true, false -> 1
    | false, true -> -1
    | false, false -> compare a b

/// <summary>The order of <c>sortByDescending</c>: <c>compare</c> reversed, with a NaN after every other rank.</summary>
let private descendingRank (a: 'S) (b: 'S) =
    match isNaNRank a, isNaNRank b with
    | true, true -> 0
    | true, false -> 1
    | false, true -> -1
    | false, false -> compare b a

/// <summary>The keys of <c>rows</c> under <c>order</c>, ties in upstream order, by <c>List.sortWith</c>.</summary>
let private sortedWith (order: 'S -> 'S -> int) (rows: (int * 'S) list) =
    rows
    |> List.indexed
    |> List.sortWith (fun (i, (_, a)) (j, (_, b)) ->
        match order a b with
        | 0 -> compare i j
        | c -> c)
    |> List.map (fun (_, (key, _)) -> key)

/// <summary>
/// Checks <c>sortBy</c>, <c>sortByDescending</c>, <c>tryMinBy</c> and <c>tryMaxBy</c> over <c>ranks</c> against
/// <c>List.sortWith compare</c>, before and after reversing the upstream.
/// </summary>
let private keyOrderCase (name: string) (ranks: 'S list) =
    test name {
        use g = new Graph ()
        use _ = g.Activate ()
        let source = createSignal (List.indexed ranks)
        let up = createProjection fst id (fun () -> source.Value)
        let ascending = up |> Projection.sortBy snd
        let descending = up |> Projection.sortByDescending snd
        let least = up |> Projection.tryMinBy snd
        let most = up |> Projection.tryMaxBy snd

        let check (stage: string) =
            let rows = source.Value
            let ranks = List.map snd rows

            let leastRank =
                ranks
                |> List.reduce (fun best r -> if ascendingRank r best < 0 then r else best)

            let mostRank =
                ranks
                |> List.reduce (fun best r -> if ascendingRank r best > 0 then r else best)

            Expect.sequenceEqual ascending.Keys (sortedWith ascendingRank rows) $"%s{stage}: sortBy orders as compare"
            Expect.sequenceEqual descending.Keys (sortedWith descendingRank rows) $"%s{stage}: sortByDescending orders as compare"

            Expect.isTrue
                (least.Value
                 |> Option.exists (fun (_, r) -> ascendingRank r leastRank = 0))
                $"%s{stage}: tryMinBy holds the least rank under compare"

            Expect.isTrue
                (most.Value
                 |> Option.exists (fun (_, r) -> ascendingRank r mostRank = 0))
                $"%s{stage}: tryMaxBy holds the greatest rank under compare"

        check "initial"
        source.Value <- List.rev source.Value
        check "reversed upstream"
    }

[<Tests>]
let sortKeyOrderTests =
    testList
        "sort key order"
        [
            keyOrderCase "string, ordinal" [ "b"; "B"; "a"; "A"; "é"; "e"; "-a"; "a-"; ""; "Z"; "z"; "ä"; "a" ]
            keyOrderCase "float with NaN" [ 3.0; nan; -0.0; 0.0; infinity; -infinity; nan; 1.5; -2.0; Double.Epsilon ]
            keyOrderCase "float32 with NaN" [ 3.0f; nanf; -0.0f; 0.0f; infinityf; -infinityf; nanf; 1.5f; -2.0f ]
            keyOrderCase "int64" [ Int64.MaxValue; Int64.MinValue; 0L; -1L; 1L; 42L; 0L ]
            keyOrderCase "tuple" [ 1, "b"; 0, "z"; 1, "B"; 1, "a"; 0, "A"; 1, "b" ]
            keyOrderCase
                "record"
                [
                    { Name = "b"; Rank = 1 }
                    { Name = "B"; Rank = 2 }
                    { Name = "a"; Rank = 3 }
                    { Name = "b"; Rank = 0 }
                    { Name = "A"; Rank = 1 }
                ]
            keyOrderCase "option" [ Some "b"; None; Some "B"; Some "a"; None; Some "" ]
            keyOrderCase "tuple with NaN" [ 0.0, 1; nan, 1; -1.0, 2; nan, 0; infinity, 0; nan, 1 ]
            keyOrderCase "option with NaN" [ Some 0.0; Some nan; None; Some -infinity; Some nan; Some 1.0 ]
            keyOrderCase "union" [ Square "b"; Dot; Circle 2.0; Square "B"; Circle -1.0; Dot; Square "a" ]
            keyOrderCase "decimal" [ 1.10M; 1.1M; -0.5M; 0M; Decimal.MaxValue; Decimal.MinValue; 0.001M ]
            keyOrderCase "char" [ 'b'; 'B'; 'a'; 'é'; 'A'; '-'; 'ä' ]
            keyOrderCase
                "DateTime"
                [
                    DateTime (2020, 1, 1)
                    DateTime.MinValue
                    DateTime.MaxValue
                    DateTime (2019, 12, 31, 23, 59, 59)
                    DateTime (2020, 1, 1)
                ]
            keyOrderCase "custom IComparable" [ { Value = 1 }; { Value = 3 }; { Value = 2 }; { Value = 3 } ]
            keyOrderCase "string list" [ [ "b" ]; [ "B"; "a" ]; []; [ "a" ]; [ "B" ] ]

#if !FABLE_COMPILER
            // .NET only: JavaScript exposes no allocation counter.
            untracedOnly
            <| test "a sort pass over int keys allocates no box per comparison" {
                // A Debug build of Ranvier allocates in its sort path at every JIT tier.
                match Attribute.GetCustomAttribute (typeof<Graph>.Assembly, typeof<Diagnostics.DebuggableAttribute>) with
                | :? Diagnostics.DebuggableAttribute as debuggable when debuggable.IsJITOptimizerDisabled ->
                    skiptest "Ranvier is built without optimisation"
                | _ -> ()

                let rowCount = 1000

                // Bytes per pass of `shape` over an upstream alternating between two orders of the same rows.
                let bytesPerPass (shape: Projection<int, int> -> Projection<int, int>) =
                    use g = new Graph ()
                    use _ = g.Activate ()
                    let forward = [ for i in 0 .. rowCount - 1 -> i, (i * 7919) % rowCount ]
                    let backward = List.rev forward
                    let source = createSignal forward

                    let view =
                        createProjection fst snd (fun () -> source.Value)
                        |> shape

                    let passes count =
                        for i in 1..count do
                            source.Value <- if i % 2 = 0 then backward else forward
                            view.Keys |> ignore

                    // The first passes compile the code and size the buffers.
                    passes 4
                    let before = GC.GetAllocatedBytesForCurrentThread ()
                    passes 20

                    (GC.GetAllocatedBytesForCurrentThread () - before)
                    / 20L

                // A filter pass reconciles the same upstream rows without comparing ranks. The difference is the sort's
                // own allocation, at any JIT tier: unoptimised code boxes in the reconciliation, in both views alike.
                let sorted = bytesPerPass (Projection.sortBy id)
                let filtered = bytesPerPass (Projection.filter (fun _ -> true))

                // A boxing comparer allocates 48 bytes per comparison, about 500,000 bytes per pass here.
                Expect.isLessThan
                    (sorted - filtered)
                    (int64 (32 * rowCount))
                    $"a sort pass over %d{rowCount} rows allocated %d{sorted} bytes, a filter pass %d{filtered}"
            }
#endif

            test "mutating a returned Keys array cannot corrupt a subsequent single-row rank move" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal [ 1, 10; 2, 20; 3, 30 ]

                let view =
                    createProjection fst snd (fun () -> source.Value)
                    |> Projection.sortBy id

                let keys0 = view.Keys
                Expect.sequenceEqual keys0 [| 1; 2; 3 |] "initial sorted keys"
                keys0[2] <- 99
                source.Value <- [ 1, 25; 2, 20; 3, 30 ]
                Expect.sequenceEqual view.Keys [| 2; 1; 3 |] "caller mutation of previous Keys array did not leak into sort move"
            }
        ]

[<Tests>]
let sliceTests =
    testList
        "Projection.take, skip and sub"
        [
            test "take, skip and sub select positions and clamp counts as List.truncate and a clamped skip do" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..5 -> i, 10 * i ])
                let up = rows source

                let keysOf (view: Projection<int, int>) =
                    List.ofArray view.Keys

                Expect.equal (keysOf (up |> Projection.take (fun () -> 2))) [ 1; 2 ] "take 2"
                Expect.equal (keysOf (up |> Projection.take (fun () -> 9))) [ 1; 2; 3; 4; 5 ] "take past the end"
                Expect.equal (keysOf (up |> Projection.take (fun () -> -1))) [] "take a negative count"
                Expect.equal (keysOf (up |> Projection.skip (fun () -> 3))) [ 4; 5 ] "skip 3"
                Expect.equal (keysOf (up |> Projection.skip (fun () -> 9))) [] "skip past the end"
                Expect.equal (keysOf (up |> Projection.skip (fun () -> -2))) [ 1; 2; 3; 4; 5 ] "skip a negative count"
                Expect.equal (keysOf (up |> Projection.sub (fun () -> 1) (fun () -> 3))) [ 2; 3; 4 ] "sub 1 3"
                Expect.equal (keysOf (up |> Projection.sub (fun () -> 4) (fun () -> 3))) [ 5 ] "sub past the end"
                Expect.equal (keysOf (up |> Projection.sub (fun () -> -1) (fun () -> 2))) [ 1; 2 ] "sub at a negative offset"
                Expect.equal (keysOf (up |> Projection.sub (fun () -> 2) (fun () -> -1))) [] "sub of a negative count"

                Expect.equal
                    (keysOf (
                        up
                        |> Projection.sub (fun () -> 1) (fun () -> Int32.MaxValue)
                    ))
                    [ 2; 3; 4; 5 ]
                    "sub of Int32.MaxValue"

                Expect.equal ((up |> Projection.sub (fun () -> 1) (fun () -> 3)).Get 3) 30 "a row reads the upstream value"

                Expect.throwsT<Collections.Generic.KeyNotFoundException>
                    (fun () ->
                        (up |> Projection.take (fun () -> 2)).Get 3
                        |> ignore)
                    "Get outside the window"
            }

            test "the window follows signals read by offset and count, and a reader runs once per change" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..6 -> i, i ])
                let offset = createSignal 0
                let size = createSignal 2

                let view =
                    rows source
                    |> Projection.sub (fun () -> offset.Value) (fun () -> size.Value)

                let runs = keysAndRows view

                size.Value <- 3
                Expect.equal runs.Value 2 "a larger count"
                Expect.sequenceEqual view.Keys [ 1; 2; 3 ] "three keys"

                offset.Value <- 2
                Expect.equal runs.Value 3 "a shifted offset"
                Expect.sequenceEqual view.Keys [ 3; 4; 5 ] "the shifted window"

                size.Value <- 3
                Expect.equal runs.Value 3 "an unchanged count"
            }

            test "a key that stays in a shifted window keeps its row" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..6 -> i, i ])
                let offset = createSignal 0

                let view =
                    rows source
                    |> Projection.sub (fun () -> offset.Value) (fun () -> 3)

                let wakes = Array.zeroCreate<int> 7

                for key in 1..3 do
                    createEffect (fun () ->
                        wakes[key] <- wakes[key] + 1

                        try
                            view.Get key |> ignore
                        with _ ->
                            ())

                offset.Value <- 1
                Expect.sequenceEqual view.Keys [ 2; 3; 4 ] "the shifted window"
                Expect.equal wakes[1] 2 "the reader of the key that left wakes"
                Expect.equal wakes[2] 1 "the reader of a surviving key stays asleep"
                Expect.equal wakes[3] 1 "the reader of a surviving key stays asleep"
            }

            test "membership and order changes upstream move keys through the window" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..5 -> i, i ])
                let view = rows source |> Projection.take (fun () -> 3)
                let keysRuns = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    keysRuns.Value <- keysRuns.Value + 1)

                source.Value <- setN 2 20 source.Value
                Expect.equal keysRuns.Value 1 "a value edit leaves a Keys reader asleep"
                Expect.equal (view.Get 2) 20 "and reaches the row"

                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 2)
                Expect.sequenceEqual view.Keys [ 1; 3; 4 ] "the next key slides in"

                source.Value <- items [ 0, 0 ] @ source.Value
                Expect.sequenceEqual view.Keys [ 0; 1; 3 ] "a key added in front pushes the last out"

                source.Value <- List.rev source.Value
                Expect.sequenceEqual view.Keys [ 5; 4; 3 ] "upstream order"

                source.Value <- source.Value |> List.filter (fun x -> x.Id = 5)
                Expect.sequenceEqual view.Keys [ 5 ] "fewer keys than the count"
                Expect.equal keysRuns.Value 5 "one Keys run per membership change"
            }

            test "a pending row keeps its key, and a key held out upstream is in PendingKeys" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for k in 1..3 -> k, createAsyncSource<int>() ]
                flights[1].Settle 1
                let up = createProjection id (fun k -> flights[k].Value) (fun () -> [ 1; 2; 3 ])
                let view = up |> Projection.take (fun () -> 2)
                keysAndRows view |> ignore

                Expect.sequenceEqual view.Keys [ 1; 2 ] "a pending row keeps its position"
                Expect.isTrue view.AnyPending "key 2's row is pending"
                Expect.sequenceEqual view.PendingKeys [ 2 ] "key 3 is outside the window"

                flights[2].Settle 2
                Expect.isFalse view.AnyPending "settled"
                Expect.equal (view.Get 2) 2 "the settled value"

                let flight = createAsyncSource<bool>()

                let filtered =
                    createProjection id id (fun () -> [ 1; 2; 3 ])
                    |> Projection.filter (fun n -> n <> 2 || flight.Value)

                let sliced = filtered |> Projection.take (fun () -> 5)

                Expect.sequenceEqual sliced.Keys [ 1; 3 ] "key 2 is held out upstream"
                Expect.sequenceEqual sliced.PendingKeys [ 2 ] "and pending in the slice"
                Expect.isFalse sliced.AnyPending "AnyPending counts rows of keys in Keys"

                flight.Settle true
                Expect.sequenceEqual sliced.Keys [ 1; 2; 3 ] "key 2 joins once settled"
                Expect.isEmpty sliced.PendingKeys "and leaves PendingKeys"
            }

            test "a throwing count fails the pass, and a failed upstream row stays in the window" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3 ])
                let size = createSignal 2

                let up =
                    rows source
                    |> Projection.map (fun n -> if n = 13 then invalidOp "boom 13" else n)

                let view =
                    up
                    |> Projection.take (fun () -> if size.Value < 0 then invalidOp "bad count" else size.Value)

                keysAndRows view |> ignore
                size.Value <- -1
                Expect.equal view.Status Status.Error "the pass failed"

                Expect.throwsC (fun () -> view.Keys |> ignore) (fun ex -> Expect.equal ex.Message "bad count" "Keys raises the count's error")

                size.Value <- 2
                Expect.sequenceEqual view.Keys [ 1; 2 ] "the recovered window"
                Expect.equal view.Status Status.None "the pass recovered"

                source.Value <- setN 2 13 source.Value
                Expect.sequenceEqual view.Keys [ 1; 2 ] "the failed row keeps its key"

                Expect.throwsC (fun () -> view.Get 2 |> ignore) (fun ex -> Expect.equal ex.Message "boom 13" "Get raises the upstream error")
            }

            test "disposing the view detaches it from the upstream and its count" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3 ])
                let size = createSignal 2
                let calls = ref 0

                let view =
                    rows source
                    |> Projection.take (fun () ->
                        calls.Value <- calls.Value + 1
                        size.Value)

                keysAndRows view |> ignore
                view.Dispose ()
                calls.Value <- 0
                size.Value <- 3
                source.Value <- List.rev source.Value

                Expect.equal calls.Value 0 "count never runs after disposal"
                Expect.isEmpty view.Keys "a disposed view is empty"
            }

            test "a write outside the window wakes no reader" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..6 -> i, i ])

                let view =
                    rows source
                    |> Projection.sub (fun () -> 1) (fun () -> 2)

                let runs = keysAndRows view

                source.Value <- setN 5 50 source.Value
                source.Value <- source.Value @ items [ 7, 7 ]
                Expect.equal runs.Value 1 "an edit and an append past the window"
                Expect.sequenceEqual view.Keys [ 2; 3 ] "the window is unchanged"

                source.Value <- setN 3 30 source.Value
                Expect.equal runs.Value 2 "an edit inside the window"
                Expect.equal (view.Get 3) 30 "the edited value"
            }

            test "take composes with filter and sortBy" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..8 -> i, (i * 5) % 8 ])
                let size = createSignal 3

                let view =
                    rows source
                    |> Projection.filter (fun n -> n % 2 = 1)
                    |> Projection.sortBy id
                    |> Projection.take (fun () -> size.Value)

                Expect.sequenceEqual [ for k in view.Keys -> view.Get k ] [ 1; 3; 5 ] "the three smallest odd values"

                size.Value <- 1
                Expect.sequenceEqual [ for k in view.Keys -> view.Get k ] [ 1 ] "the smallest odd value"

                let over =
                    rows source
                    |> Projection.take (fun () -> 4)
                    |> Projection.filter (fun n -> n % 2 = 0)

                Expect.sequenceEqual [ for k in over.Keys -> over.Get k ] [ 2; 4 ] "even values among the first four keys"
            }
        ]

[<Tests>]
let chainTests =
    let chains: (string * (Projection<int, int> -> Projection<int, int>)) list =
        [
            "filter then map",
            Projection.filter (fun n -> n % 2 = 0)
            >> Projection.map (fun n -> n * 3)
            "map then map",
            Projection.map (fun n -> n + 1)
            >> Projection.map (fun n -> n * 3)
            "map three times",
            Projection.map (fun n -> n + 1)
            >> Projection.map (fun n -> n * 3)
            >> Projection.map id
            "sortBy", Projection.sortBy (fun n -> n / 4)
            "filter, sortBy, then map",
            Projection.filter (fun n -> n % 2 = 0)
            >> Projection.sortBy (fun n -> n / 4)
            >> Projection.map (fun n -> n * 3)
            "sortBy then filter",
            Projection.sortBy (fun n -> n / 4)
            >> Projection.filter (fun n -> n % 2 = 0)
            "filter then mapWith",
            Projection.filter (fun n -> n % 2 = 0)
            >> Projection.mapWith (fun _ v -> fun () -> v () + 1)
            "choose then sortBy",
            Projection.choose (fun n -> if n % 2 = 0 then Some (n + 1) else None)
            >> Projection.sortBy (fun n -> n / 4)
            "sortBy then take",
            Projection.sortBy (fun n -> n / 4)
            >> Projection.take (fun () -> 10)
            "sortByDescending then take",
            Projection.sortByDescending (fun n -> n / 4)
            >> Projection.take (fun () -> 10)
            "distinctBy then sortBy",
            Projection.distinctBy (fun n -> n % 5)
            >> Projection.sortBy (fun n -> -n)
            "sub then map",
            Projection.sub (fun () -> 0) (fun () -> 10)
            >> Projection.map (fun n -> n * 3)
        ]

    testList
        "chained views"
        [
            for name, chain in chains ->
                test $"an effect reading Keys and Get of {name} runs exactly once per write" {
                    use g = new Graph ()
                    use _ = g.Activate ()
                    let source = createSignal (items [ for i in 1..6 -> i, 2 * i ])
                    let view = rows source |> chain
                    let runs = keysAndRows view

                    once runs source "remove the first key" (List.filter (fun x -> x.Id <> 1))
                    once runs source "remove a middle key" (List.filter (fun x -> x.Id <> 4))
                    once runs source "edit a value" (setN 2 8)
                    once runs source "flip a key's parity" (setN 3 7)
                    once runs source "add a key" (fun xs -> xs @ items [ 7, 14 ])
                    once runs source "reorder" List.rev
                }
        ]

[<Tests>]
let mapWithTests =
    testList
        "Projection.mapWith"
        [
            test "mapping runs once per key and its reader re-runs on an edit" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3 ])
                let factories = ref 0
                let readers = ref 0

                let view =
                    rows source
                    |> Projection.mapWith (fun key value ->
                        factories.Value <- factories.Value + 1

                        fun () ->
                            readers.Value <- readers.Value + 1
                            key * 100 + value ())

                keysAndRows view |> ignore
                Expect.equal factories.Value 3 "one factory call per key"
                readers.Value <- 0
                source.Value <- setN 2 5 source.Value

                Expect.equal factories.Value 3 "an edit runs no factory"
                Expect.equal readers.Value 1 "an edit re-runs one reader"
                Expect.equal (view.Get 2) 205 "the new value"

                source.Value <- List.rev source.Value
                Expect.sequenceEqual view.Keys [ 3; 2; 1 ] "upstream order"
            }

            test "a node the mapping creates is disposed with its key" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let disposed = ResizeArray<int>()

                let view =
                    rows source
                    |> Projection.mapWith (fun key value ->
                        let doubled = createMemo (fun _ -> value () * 2)
                        onCleanup (fun () -> disposed.Add key)
                        fun () -> doubled.Value)

                keysAndRows view |> ignore
                Expect.equal (view.Get 2) 4 "the memo the mapping created"

                source.Value <- List.filter (fun x -> x.Id <> 2) source.Value
                Expect.sequenceEqual disposed [ 2 ] "the removed key's scope"
            }

            test "an effect reading Keys and Get runs exactly once per write" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..4 -> i, i ])

                let view =
                    rows source
                    |> Projection.mapWith (fun _ value -> fun () -> value () + 1)

                let runs = keysAndRows view

                once runs source "edit a value" (setN 2 9)
                once runs source "remove a key" (List.filter (fun x -> x.Id <> 3))
                once runs source "add a key" (fun xs -> xs @ items [ 5, 5 ])
                once runs source "reorder" List.rev
            }
        ]

/// <summary>The keys of each group of <c>view</c>, in group order.</summary>
let private groupsOf (view: Projection<'G, Projection<'K, 'V>>) =
    [ for key in view.Keys -> key, List.ofArray (view.Get key).Keys ]

[<Tests>]
let groupByTests =
    testList
        "Projection.groupBy"
        [
            test "groups follow each group's first member, and members keep upstream order" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 3; 2, 2; 3, 5; 4, 4; 5, 1 ])
                let view = rows source |> Projection.groupBy (fun n -> n % 2)

                Expect.equal (groupsOf view) [ 1, [ 1; 3; 5 ]; 0, [ 2; 4 ] ] "odd first"
                Expect.equal ((view.Get 0).Get 4) 4 "an inner view reads the upstream value"

                source.Value <- List.rev source.Value
                Expect.equal (groupsOf view) [ 1, [ 5; 3; 1 ]; 0, [ 4; 2 ] ] "after a reorder"

                source.Value <- setN 5 2 source.Value
                Expect.equal (groupsOf view) [ 0, [ 5; 4; 2 ]; 1, [ 3; 1 ] ] "a group's first member moved"
            }

            test "PendingKeys and UngroupedKeys readers attached while empty wake when a key suspends and settles" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flight = createAsyncSource<int>()
                let source = createSignal (items [ 1, 2; 2, 4 ])

                let filtered =
                    rows source
                    |> Projection.filter (fun n -> (if n = 99 then flight.Value else n) % 2 = 0)

                let grouped =
                    rows source
                    |> Projection.groupBy (fun n -> (if n = 99 then flight.Value else n) % 2)

                let pendingLog = ResizeArray<int list>()
                let ungroupedLog = ResizeArray<int list>()

                createEffect (fun () -> pendingLog.Add (List.ofArray filtered.PendingKeys))
                createEffect (fun () -> ungroupedLog.Add (List.ofArray grouped.UngroupedKeys))

                Expect.sequenceEqual pendingLog [ [] ] "filtered PendingKeys starts empty"
                Expect.sequenceEqual ungroupedLog [ [] ] "UngroupedKeys starts empty"

                source.Value <- source.Value @ items [ 3, 99 ]
                Expect.sequenceEqual pendingLog [ []; [ 3 ] ] "filtered PendingKeys wakes when key 3 suspends"
                Expect.sequenceEqual ungroupedLog [ []; [ 3 ] ] "UngroupedKeys wakes when key 3 suspends"

                flight.Settle 6
                Expect.sequenceEqual pendingLog [ []; [ 3 ]; [] ] "filtered PendingKeys clears when key 3 settles"
                Expect.sequenceEqual ungroupedLog [ []; [ 3 ]; [] ] "UngroupedKeys clears when key 3 settles"
            }

            test "moving a key between groups publishes the outer Keys once and both inner views are current" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3; 4, 4 ])
                let view = rows source |> Projection.groupBy (fun n -> n % 2)
                let seen = ResizeArray ()
                let outer = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    outer.Value <- outer.Value + 1)

                createEffect (fun () -> seen.Add (groupsOf view))
                seen.Clear ()
                source.Value <- setN 3 6 source.Value

                Expect.equal outer.Value 1 "the group order is unchanged"
                Expect.equal (List.ofSeq seen) [ [ 1, [ 1 ]; 0, [ 2; 3; 4 ] ] ] "one run, both groups current"

                source.Value <- setN 1 8 source.Value
                Expect.equal outer.Value 2 "the emptied group leaves the outer Keys"
                Expect.equal (List.last (List.ofSeq seen)) [ 0, [ 1; 2; 3; 4 ] ] "one group"
            }

            test "an edit that keeps a key's group wakes no Keys reader" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let view = rows source |> Projection.groupBy (fun n -> n % 2)
                let inner = view.Get 0
                let runs = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    inner.Keys |> ignore
                    runs.Value <- runs.Value + 1)

                source.Value <- setN 2 4 source.Value
                Expect.equal runs.Value 1 "no Keys changed"
                Expect.equal (inner.Get 2) 4 "the inner row is current"
            }

            test "a held inner view of an emptied group is disposed" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let view = rows source |> Projection.groupBy (fun n -> n % 2)
                let odd = view.Get 1
                let keys = ResizeArray ()
                createEffect (fun () -> keys.Add (List.ofArray odd.Keys))

                source.Value <- setN 1 4 source.Value

                Expect.equal (List.ofSeq keys) [ [ 1 ]; [] ] "a Keys reader wakes to the empty key set"
                Expect.isEmpty odd.Keys "empty Keys"
                Expect.isFalse odd.AnyPending "nothing pending"
                Expect.throwsT<ObjectDisposedException> (fun () -> odd.Get 1 |> ignore) "Get raises"
                Expect.equal (odd.TryGet 1) ValueNone "TryGet reports absent"

                source.Value <- setN 1 5 source.Value
                Expect.isFalse (obj.ReferenceEquals (view.Get 1, odd)) "a group that returns has a new inner view"
                Expect.sequenceEqual (view.Get 1).Keys [ 1 ] "with its members"
            }

            test "a reader of an inner view alone follows upstream edits and runs once per write" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3; 4, 4 ])
                let view = rows source |> Projection.groupBy (fun n -> n % 2)
                let even = view.Get 0
                let runs = keysAndRows even

                once runs source "remove a member" (List.filter (fun x -> x.Id <> 2))
                Expect.sequenceEqual even.Keys [ 4 ] "the removed member left"
                once runs source "move a key in" (setN 1 6)
                Expect.sequenceEqual even.Keys [ 1; 4 ] "the moved key joined"
                once runs source "edit a member" (setN 4 8)
                Expect.equal (even.Get 4) 8 "the edited row"
            }

            test "an effect reading every group and row runs exactly once per write" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..6 -> i, i ])
                let view = rows source |> Projection.groupBy (fun n -> n % 3)
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1

                    for key in view.Keys do
                        let inner = view.Get key

                        for member' in inner.Keys do
                            inner.Get member' |> ignore)

                once runs source "edit a value within its group" (setN 2 5)
                once runs source "move a key" (setN 1 3)
                once runs source "empty a group" (List.filter (fun x -> x.N % 3 <> 2))
                once runs source "add a key" (fun xs -> xs @ items [ 7, 7 ])
                once runs source "reorder" List.rev
            }

            test "an effect reading the Keys and folds over two groups runs once per write" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..6 -> i, i ])
                let view = rows source |> Projection.groupBy (fun n -> n % 2)
                let odd = Projection.sumBy id (view.Get 1)
                let even = Projection.sumBy id (view.Get 0)
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    view.Keys |> ignore
                    odd.Value |> ignore
                    even.Value |> ignore)

                once runs source "move a key across" (setN 3 4)
                Expect.equal (odd.Value, even.Value) (6, 16) "both totals follow the move"
                once runs source "edit a value" (setN 2 8)
                once runs source "remove a key" (List.filter (fun x -> x.Id <> 1))
                once runs source "add a key" (fun xs -> xs @ items [ 7, 7 ])
            }

            test "a pending group key keeps the key's group; a never-settled key is in no group" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 10; 11; 30 ] -> n, createAsyncSource<int>() ]
                flights[10].Settle 1
                let source = createSignal (items [ 1, 10; 2, 30 ])

                let view =
                    rows source
                    |> Projection.groupBy (fun n -> flights[n].Value)

                Expect.equal (groupsOf view) [ 1, [ 1 ] ] "key 2 has never settled"

                source.Value <- setN 1 11 source.Value
                Expect.equal (groupsOf view) [ 1, [ 1 ] ] "key 1 keeps its group while pending"

                flights[30].Settle 1
                flights[11].Settle 2
                Expect.equal (groupsOf view) [ 2, [ 1 ]; 1, [ 2 ] ] "both settled, key 1's group first"
            }

            test "a throwing group key leaves the key in no group" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])

                let view =
                    rows source
                    |> Projection.groupBy (fun n -> if n < 0 then failwith "boom" else n % 2)

                Expect.equal (groupsOf view) [ 1, [ 1 ]; 0, [ 2 ] ] "precondition"
                source.Value <- setN 1 -1 source.Value
                Expect.equal (groupsOf view) [ 0, [ 2 ] ] "key 1 is in no group"
                Expect.equal view.Status Status.None "the pass succeeds"
            }

            test "disposing the view disposes its inner views" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let view = rows source |> Projection.groupBy (fun n -> n % 2)
                let odd = view.Get 1

                view.Dispose ()
                Expect.isEmpty view.Keys "the outer view is empty"
                Expect.isEmpty odd.Keys "the inner view is empty"
                Expect.throwsT<ObjectDisposedException> (fun () -> odd.Get 1 |> ignore) "and raises on Get"
            }

            test "a never-settled key is in UngroupedKeys, in upstream order, until it settles and joins its group" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 10; 30; 31 ] -> n, createAsyncSource<int>() ]
                flights[10].Settle 1
                let source = createSignal (items [ 1, 10; 2, 30; 3, 31 ])

                let view: Grouping<int, int, int> =
                    rows source
                    |> Projection.groupBy (fun n -> flights[n].Value)

                Expect.sequenceEqual view.UngroupedKeys [ 2; 3 ] "keys 2 and 3 have never settled"
                source.Value <- List.rev source.Value
                Expect.sequenceEqual view.UngroupedKeys [ 3; 2 ] "after a reorder"

                flights[30].Settle 0
                Expect.sequenceEqual view.UngroupedKeys [ 3 ] "key 2 left"
                Expect.equal (groupsOf view) [ 0, [ 2 ]; 1, [ 1 ] ] "and joined its group"

                flights[31].Settle 1
                Expect.isEmpty view.UngroupedKeys "every key is grouped"
                Expect.equal (groupsOf view) [ 1, [ 3; 1 ]; 0, [ 2 ] ] "key 3 joined its group"
            }

            test "a raising key is in UngroupedKeys and GroupOf raises its error until it recovers" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])

                let view =
                    rows source
                    |> Projection.groupBy (fun n -> if n < 0 then raise (TimeoutException "boom") else n % 2)

                Expect.isEmpty view.UngroupedKeys "precondition"
                source.Value <- setN 1 -1 source.Value

                Expect.sequenceEqual view.UngroupedKeys [ 1 ] "the raising key is ungrouped"
                Expect.throwsT<TimeoutException> (fun () -> view.GroupOf 1 |> ignore) "GroupOf raises the key's error, not its last group"
                Expect.equal view.Status Status.None "the pass succeeds"

                source.Value <- setN 1 3 source.Value
                Expect.isEmpty view.UngroupedKeys "the recovered key left"
                Expect.equal (view.GroupOf 1) 1 "GroupOf returns its group"
                Expect.equal (groupsOf view) [ 1, [ 1 ]; 0, [ 2 ] ] "and it is in its group"
            }

            test "a reader of UngroupedKeys runs once per settle" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 30; 31 ] -> n, createAsyncSource<int>() ]
                let source = createSignal (items [ 1, 1; 2, 30; 3, 31 ])

                let view =
                    rows source
                    |> Projection.groupBy (fun n -> if n >= 30 then flights[n].Value else n % 2)

                let seen = ResizeArray<int list>()
                createEffect (fun () -> seen.Add (List.ofArray view.UngroupedKeys))

                Expect.equal (List.ofSeq seen) [ [ 2; 3 ] ] "precondition"
                flights[30].Settle 0
                Expect.equal (List.ofSeq seen) [ [ 2; 3 ]; [ 3 ] ] "one run for the first settle"
                flights[31].Settle 1
                Expect.equal (List.ofSeq seen) [ [ 2; 3 ]; [ 3 ]; [] ] "one run for the second settle"
            }

            test "a reader of UngroupedKeys wakes on a settle after a pass that leaves it unchanged" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flight = createAsyncSource<int>()
                let source = createSignal (items [ 1, 1; 2, 30 ])

                let view =
                    rows source
                    |> Projection.groupBy (fun n -> if n >= 30 then flight.Value else n % 2)

                let seen = ResizeArray<int list>()
                createEffect (fun () -> seen.Add (List.ofArray view.UngroupedKeys))

                source.Value <- setN 1 2 source.Value
                Expect.equal (List.ofSeq seen) [ [ 2 ] ] "the move leaves the list unchanged"
                flight.Settle 0
                Expect.equal (List.ofSeq seen) [ [ 2 ]; [] ] "the settle wakes the reader"
            }

            test "filter then groupBy lists the keys the filter holds out in UngroupedKeys" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for k in 1..3 -> k, createAsyncSource<int>() ]
                let gate = createAsyncSource<int>()
                flights[1].Settle 2
                flights[3].Settle 7
                let rows = createProjection id (fun k -> flights[k].Value) (fun () -> [ 1; 2; 3 ])

                let view =
                    rows
                    |> Projection.filter (fun n -> n > 0)
                    |> Projection.groupBy (fun n -> if n = 7 then gate.Value else n % 2)

                Expect.sequenceEqual view.UngroupedKeys [ 3; 2 ] "the never-settled key, then the key the filter holds out"

                Expect.throwsT<Collections.Generic.KeyNotFoundException>
                    (fun () -> view.GroupOf 2 |> ignore)
                    "a key the filter holds out is absent, as in the filter's Get"

                Expect.equal (groupsOf view) [ 0, [ 1 ] ] "the settled key only"

                gate.Settle 1
                Expect.sequenceEqual view.UngroupedKeys [ 2 ] "the key the filter holds out"

                flights[2].Settle 5
                Expect.isEmpty view.UngroupedKeys "the held-out key settled"
                Expect.equal (groupsOf view) [ 0, [ 1 ]; 1, [ 2; 3 ] ] "and joined its group"
            }

            test "GroupOf returns a grouped key's group, and a pending key's last settled group" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 10; 11; 12 ] -> n, createAsyncSource<int>() ]
                flights[10].Settle 1
                let source = createSignal (items [ 1, 10; 2, 2; 3, 12 ])

                let view =
                    rows source
                    |> Projection.groupBy (fun n -> if n >= 10 then flights[n].Value else n % 2)

                Expect.equal (view.GroupOf 1) 1 "key 1's group"
                Expect.equal (view.GroupOf 2) 0 "key 2's group"
                Expect.throwsT<NotReadyException> (fun () -> view.GroupOf 3 |> ignore) "key 3 has never settled"

                source.Value <- setN 1 11 source.Value
                Expect.equal (view.GroupOf 1) 1 "a pending key keeps its last group"
                Expect.sequenceEqual view.UngroupedKeys [ 3 ] "and is not ungrouped"

                flights[11].Settle 2
                Expect.equal (view.GroupOf 1) 2 "the settled group"
            }

            test "incremental groupBy resolves Check cutoff without running outer or inner passes" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..20 -> i, i * 10 ])
                let gateRuns = ref 0

                let view =
                    rows source
                    |> Projection.groupBy (fun n ->
                        gateRuns.Value <- gateRuns.Value + 1
                        n / 100)

                let g0 = view.Get 0
                let g1 = view.Get 1
                let outerEffects = ref 0
                let innerEffects = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    outerEffects.Value <- outerEffects.Value + 1)

                createEffect (fun () ->
                    g0.Keys |> ignore
                    g1.Keys |> ignore
                    innerEffects.Value <- innerEffects.Value + 1)

                let initialOuter = view.Keys
                let initialG0 = g0.Keys
                let outerPasses = view.Runs
                let g0Passes = g0.Runs
                let g1Passes = g1.Runs
                gateRuns.Value <- 0

                source.Value <- setN 3 35 source.Value

                Expect.equal gateRuns.Value 1 "only the edited row's group-key memo ran"
                Expect.equal view.Runs outerPasses "Grouping resolved Check without running an outer pass"
                Expect.equal g0.Runs g0Passes "group 0 inner view stayed asleep"
                Expect.equal g1.Runs g1Passes "group 1 inner view stayed asleep"
                Expect.equal outerEffects.Value 1 "outer Keys effect stayed asleep"
                Expect.equal innerEffects.Value 1 "inner Keys effect stayed asleep"
                Expect.isTrue (obj.ReferenceEquals (view.Keys, initialOuter)) "outer kept same Keys array reference"
                Expect.isTrue (obj.ReferenceEquals (g0.Keys, initialG0)) "group 0 kept same Keys array reference"
            }

            test "incremental groupBy on N=1000, G=20 isolates untouched inner views on sparse move and matches List.groupBy" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun (x: Item) -> x.Id)
                let pairs = [ for i in 1..1000 -> i, (i - 1) % 20 ]

                col.Edit (fun edit ->
                    for id, grp in pairs do
                        edit.AddOrUpdate { Id = id; N = grp })

                let current = Collections.Generic.Dictionary<int, int>()

                for id, grp in pairs do
                    current[id] <- grp

                let orderedIds = ResizeArray<int>(pairs |> List.map fst)

                let expected () =
                    [ for id in orderedIds -> id, current[id] ]
                    |> List.groupBy snd
                    |> List.map (fun (gk, xs) -> gk, xs |> List.map fst)

                let view = col.Rows |> Projection.groupBy (fun x -> x.N)
                let outerEffects = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    outerEffects.Value <- outerEffects.Value + 1)

                let inners = [| for gk in 0..19 -> view.Get gk |]
                let innerEffects = Array.zeroCreate<int> 20

                for gk in 0..19 do
                    let idx = gk

                    createEffect (fun () ->
                        inners[idx].Keys |> ignore
                        innerEffects[idx] <- innerEffects[idx] + 1)

                let outerReader = view.NewKeyReader ()
                outerReader.Read () |> ignore
                let outerKeys0 = view.Keys
                let outerEffects0 = outerEffects.Value
                let runsBefore = Array.init 20 (fun gk -> inners[gk].Runs)
                let effectsBefore = Array.copy innerEffects

                // Move non-first key 101 from group 0 to group 1; first members 1 and 2 stay put.
                col.AddOrUpdate { Id = 101; N = 1 }
                current[101] <- 1

                Expect.equal outerEffects.Value outerEffects0 "outer Keys observer stayed asleep"
                Expect.isTrue (obj.ReferenceEquals (view.Keys, outerKeys0)) "outer Keys array reference preserved"
                Expect.isTrue ((outerReader.Read ()).IsEmpty) "outer KeyReader saw no changes"
                Expect.equal inners[0].Runs (runsBefore[0] + 1) "source group 0 ran once"
                Expect.equal inners[1].Runs (runsBefore[1] + 1) "target group 1 ran once"
                Expect.equal innerEffects[0] (effectsBefore[0] + 1) "group 0 observer woke"
                Expect.equal innerEffects[1] (effectsBefore[1] + 1) "group 1 observer woke"

                for gk in 2..19 do
                    Expect.equal inners[gk].Runs runsBefore[gk] $"untouched group {gk} did not re-run"
                    Expect.equal innerEffects[gk] effectsBefore[gk] $"untouched group {gk} observer stayed asleep"

                Expect.equal (groupsOf view) (expected ()) "groups match List.groupBy"

                // Tail append an item into group 5 and move first member 1 from group 0 to group 19 (reordering outer keys)
                col.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 1001; N = 5 }
                    edit.AddOrUpdate { Id = 1; N = 19 })

                orderedIds.Add 1001
                current[1001] <- 5
                current[1] <- 19
                let dOuter = outerReader.Read ()
                Expect.isFalse dOuter.IsReset "outer reorder delta stays incremental"
                Expect.equal (groupsOf view) (expected ()) "groups match List.groupBy after FirstIdx reorder and tail append"
            }

            test "incremental groupBy handles same-pass new-group creation before emptying and emptied-group refill on tail append" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun (x: Item) -> x.Id)

                col.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 1; N = 10 }
                    edit.AddOrUpdate { Id = 2; N = 20 }
                    edit.AddOrUpdate { Id = 3; N = 20 })

                let view = col.Rows |> Projection.groupBy (fun x -> x.N)
                let g20 = view.Get 20
                Expect.equal (groupsOf view) [ 10, [ 1 ]; 20, [ 2; 3 ] ] "initial two groups"

                // Create new group 99 (via Id=2) before emptying existing group 10 (via Id=1) in one batch.
                col.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 2; N = 99 }
                    edit.AddOrUpdate { Id = 1; N = 20 })

                Expect.equal (groupsOf view) [ 20, [ 1; 3 ]; 99, [ 2 ] ] "emptied 10 and inserted 99 in upstream FirstIdx order"

                // Emptying 99 while creating 50 in one batch also disposes 99's inner view.
                let g99 = view.Get 99

                col.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 1; N = 50 }
                    edit.AddOrUpdate { Id = 2; N = 20 })

                Expect.isEmpty g99.Keys "emptied group's inner view reads empty"

                Expect.throwsT<ObjectDisposedException>
                    (fun () -> g99.Get 2 |> ignore)
                    "emptied group's inner view rejects Get with ObjectDisposedException"

                Expect.equal (groupsOf view) [ 50, [ 1 ]; 20, [ 2; 3 ] ] "50 before 20 by FirstIdx"
                Expect.isFalse (Array.isEmpty g20.Keys) "live group 20 remains intact"

                // Dirty-slot emptying group 10 (Id=1 becomes ungrouped) followed by tail append re-filling group 10 in one pull.
                let col2 = createKeyedCollection (fun (x: Item) -> x.Id)

                col2.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 1; N = 10 }
                    edit.AddOrUpdate { Id = 2; N = 20 })

                let externalGate = createSignal false

                let view2 =
                    col2.Rows
                    |> Projection.groupBy (fun x ->
                        if x.Id = 1 && externalGate.Value then
                            invalidOp "ungroup 1"

                        x.N)

                Expect.equal (groupsOf view2) [ 10, [ 1 ]; 20, [ 2 ] ] "initial view2 groups"
                let kr2 = view2.NewKeyReader ()
                kr2.Read () |> ignore
                externalGate.Value <- true
                col2.AddOrUpdate { Id = 3; N = 10 }
                let d2 = kr2.Read ()
                Expect.isFalse d2.IsReset "dirty-slot empty + tail-append refill stays incremental"

                Expect.equal
                    (groupsOf view2)
                    [ 20, [ 2 ]; 10, [ 3 ] ]
                    "group 10 moved after 20 when emptied by dirty slot and refilled by tail append"

                Expect.sequenceEqual view2.UngroupedKeys [ 1 ] "failed key 1 moved to UngroupedKeys"
            }

            test "observing only an inner group view keeps Grouping live and wakes on enters and leaves" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun (x: Item) -> x.Id)

                col.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 1; N = 0 }
                    edit.AddOrUpdate { Id = 2; N = 1 }
                    edit.AddOrUpdate { Id = 3; N = 2 })

                let grouping = col.Rows |> Projection.groupBy (fun x -> x.N)
                let inner0 = g.RunUntracked (fun () -> grouping.Get 0)
                let seen0 = ResizeArray<int list>()

                createEffect (fun () -> seen0.Add (List.ofArray inner0.Keys))
                Expect.equal (List.ofSeq seen0) [ [ 1 ] ] "initial inner group 0"

                // Unrelated move from group 1 -> group 2 must not wake inner0's effect.
                col.AddOrUpdate { Id = 2; N = 2 }
                Expect.equal (List.ofSeq seen0) [ [ 1 ] ] "unrelated group move leaves inner0 effect asleep"

                // Key 3 enters group 0
                col.AddOrUpdate { Id = 3; N = 0 }
                Expect.equal (List.ofSeq seen0) [ [ 1 ]; [ 1; 3 ] ] "key 3 enters group 0 via ExtraObserved"

                // Key 1 leaves group 0 for group 1
                col.AddOrUpdate { Id = 1; N = 1 }
                Expect.equal (List.ofSeq seen0) [ [ 1 ]; [ 1; 3 ]; [ 3 ] ] "key 1 leaves group 0"
            }
        ]

/// <summary>
/// A projection of keys 1 and 2 whose rows await one flight each, with key 1 settled to 2 and key 2 in flight.
/// </summary>
let private halfSettled () =
    let flights = dict [ 1, createAsyncSource<int>(); 2, createAsyncSource<int>() ]
    flights[1].Settle 2
    let rows = createProjection id (fun k -> flights[k].Value) (fun () -> [ 1; 2 ])
    flights, rows

[<Tests>]
let chainPendingTests =
    let chains: (string * (Projection<int, int> -> Projection<int, int>) * (Projection<int, int> -> Projection<int, int>)) list =
        [
            "filter then map", Projection.filter (fun n -> n > 0), Projection.map (fun n -> n * 10)
            "sortBy then map", Projection.sortBy (fun n -> -n), Projection.map (fun n -> n * 10)
            "filter then filter", Projection.filter (fun n -> n > 0), Projection.filter (fun n -> n < 100)
            "filter then sortBy", Projection.filter (fun n -> n > 0), Projection.sortBy (fun n -> -n)
            "filter, map, then map",
            Projection.filter (fun n -> n > 0),
            Projection.map (fun n -> n * 10)
            >> Projection.map id
            "filter then mapWith", Projection.filter (fun n -> n > 0), Projection.mapWith (fun _ v -> fun () -> v () * 10)
            "choose then map", Projection.choose (fun n -> if n > 0 then Some n else None), Projection.map (fun n -> n * 10)
            "filter then choose", Projection.filter (fun n -> n > 0), Projection.choose (fun n -> Some (n * 10))
            "filter then take", Projection.filter (fun n -> n > 0), Projection.take (fun () -> 5)
            "filter, skip, then map",
            Projection.filter (fun n -> n > 0),
            Projection.skip (fun () -> 0)
            >> Projection.map (fun n -> n * 10)
        ]

    testList
        "chained pending"
        [
            for name, first, rest in chains do
                test $"the end of {name} lists a never-settled upstream key in PendingKeys, and not in AnyPending" {
                    use g = new Graph ()
                    use _ = g.Activate ()
                    let _, rows = halfSettled ()
                    let view = rows |> first |> rest

                    Expect.sequenceEqual view.Keys [ 1 ] "the settled key only"
                    Expect.sequenceEqual view.PendingKeys [ 2 ] "the key an upstream stage holds out of Keys"
                    Expect.isFalse view.AnyPending "AnyPending counts rows of keys in Keys"
                }

                test $"an effect reading PendingKeys and Keys at the end of {name} runs once when the upstream key settles" {
                    use g = new Graph ()
                    use _ = g.Activate ()
                    let flights, rows = halfSettled ()
                    let view = rows |> first |> rest
                    let seen = ResizeArray<int list * (int * int) list>()

                    createEffect (fun () ->
                        let pending = List.ofArray view.PendingKeys

                        let values =
                            [ for key in view.Keys -> key, view.Get key ]
                            |> List.sort

                        seen.Add (pending, values))

                    let before = seen.Count
                    Expect.equal (fst seen[before - 1]) [ 2 ] "precondition"
                    flights[2].Settle 5
                    let added = List.ofSeq seen |> List.skip before
                    Expect.equal (List.map fst added) [ [] ] "one run, with the key no longer pending"
                    Expect.equal (List.map (snd >> List.map fst) added) [ [ 1; 2 ] ] "and the key in Keys"
                }

                test $"a key the first stage of {name} excludes on failure moves from PendingKeys to absent" {
                    use g = new Graph ()
                    use _ = g.Activate ()
                    let flights, rows = halfSettled ()
                    let excluding = rows |> first
                    let view = excluding |> rest

                    Expect.sequenceEqual view.PendingKeys [ 2 ] "precondition"
                    flights[2].Fail(TimeoutException "boom")

                    Expect.throwsT<TimeoutException> (fun () -> excluding.Get 2 |> ignore) "the excluding stage raises the error"
                    Expect.sequenceEqual view.Keys [ 1 ] "the failed key is out of Keys"
                    Expect.isEmpty view.PendingKeys "and out of PendingKeys"
                    Expect.throwsT<Collections.Generic.KeyNotFoundException> (fun () -> view.Get 2 |> ignore) "and absent"
                    Expect.equal view.Status Status.None "Status describes the pass"
                }
        ]

/// <summary>A reading of <c>memo</c> as text: <c>show</c> of the value, the exception message, or <c>pending</c>.</summary>
let private describeWith (show: 'T -> string) (memo: Memo<'T>) =
    match memo.TryValue with
    | Ready v -> show v
    | Failed ex -> ex.Message
    | Pending -> "pending"

/// <summary>A reading of <c>memo</c> as text: the value, the exception message, or <c>pending</c>.</summary>
let private describe (memo: Memo<'T>) =
    describeWith string memo

/// <summary>A reading of an option memo as text: the value, <c>none</c>, the exception message, or <c>pending</c>.</summary>
let private describeOption (memo: Memo<'T option>) =
    memo
    |> describeWith (Option.map string >> Option.defaultValue "none")

[<Tests>]
let foldTests =
    testList
        "Projection.foldGroup"
        [
            test "the sum follows edits, removals and additions" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..5 -> i, i ])
                let total = rows source |> Projection.foldGroup (+) (-) 0
                let seen = ResizeArray<int>()

                createEffect (fun () -> seen.Add total.Value)
                source.Value <- setN 2 20 source.Value
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 3)
                source.Value <- source.Value @ items [ 9, 100 ]

                Expect.sequenceEqual seen [ 15; 33; 30; 130 ] "one result per write"
            }

            test "an edit at N=1000 makes one add and one subtract" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..1000 -> i, i ])
                let adds = ref 0
                let subtracts = ref 0

                let total =
                    rows source
                    |> Projection.foldGroup
                        (fun s n ->
                            adds.Value <- adds.Value + 1
                            s + n)
                        (fun s n ->
                            subtracts.Value <- subtracts.Value + 1
                            s - n)
                        0

                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    total.Value |> ignore)

                Expect.equal adds.Value 1000 "one add per key on the first read"
                adds.Value <- 0

                for i in 1..100 do
                    source.Value <- setN i (i + 1) source.Value

                Expect.equal (adds.Value, subtracts.Value) (100, 100) "one add and one subtract per edit"
                Expect.equal runs.Value 101 "one reader run per edit"
                Expect.equal total.Value (500500 + 100) "the sum"
            }

            test "an edit that leaves the row value equal leaves the reader asleep" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 3; 2, 4 ])

                let parity =
                    createProjection (fun x -> x.Id) (fun x -> x.N % 2) (fun () -> source.Value)

                let odd = parity |> Projection.foldGroup (+) (-) 0
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    odd.Value |> ignore)

                source.Value <- setN 1 5 source.Value
                Expect.equal runs.Value 1 "the row value is still odd"
                Expect.equal odd.Value 1 "one odd row"
            }

            test "a value read by add re-folds on change" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let weight = createSignal 1

                let total =
                    rows source
                    |> Projection.foldGroup (fun s n -> s + n * weight.Value) (fun s n -> s - n * weight.Value) 0

                Expect.equal total.Value 3 "weight 1"
                weight.Value <- 10
                Expect.equal total.Value 30 "weight 10"
                source.Value <- setN 1 5 source.Value
                Expect.equal total.Value 70 "an edit under weight 10"
            }

            test "a key removed and re-added counts once, with its new value" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let total = rows source |> Projection.foldGroup (+) (-) 0

                Expect.equal total.Value 3 "initial"
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 2)
                source.Value <- source.Value @ items [ 2, 7 ]
                Expect.equal total.Value 8 "key 2 re-added unread"
            }

            test "a change to the second memo read by add re-folds" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let scale = createSignal 1
                let offset = createSignal 0
                let scaleMemo = createMemo (fun _ -> scale.Value)
                let offsetMemo = createMemo (fun _ -> offset.Value)

                let total =
                    rows source
                    |> Projection.foldGroup
                        (fun s n -> s + n * scaleMemo.Value + offsetMemo.Value)
                        (fun s n -> s - n * scaleMemo.Value - offsetMemo.Value)
                        0

                Expect.equal total.Value 3 "scale 1, offset 0"
                offset.Value <- 100
                Expect.equal total.Value 203 "offset 100"
                scale.Value <- 10
                Expect.equal total.Value 230 "scale 10"
            }

            test "a pending row keeps its last settled value; a never-settled row adds nothing" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 10; 11; 20 ] -> n, createAsyncSource<int>() ]
                flights[10].Settle 5
                let source = createSignal (items [ 1, 10; 2, 20 ])

                let view =
                    createProjection (fun x -> x.Id) (fun x -> flights[x.N].Value) (fun () -> source.Value)

                let total = view |> Projection.foldGroup (+) (-) 0
                let seen = ResizeArray<string>()

                createEffect (fun () -> seen.Add $"%d{total.Value} %b{view.AnyPending}")

                source.Value <- setN 1 11 source.Value
                Expect.equal total.Value 5 "key 1 keeps its last settled value"

                flights[20].Settle 7
                flights[11].Settle 9
                Expect.equal total.Value 16 "both settled"
                Expect.equal seen[0] "5 true" "the first run counts only the settled row"
                Expect.equal (Seq.last seen) "16 false" "the reader sees the settled sum"
            }

            test "a failed row raises its error until it recovers" {
                use g = new Graph ()
                use _ = g.Activate ()
                let bad = createSignal false

                let view =
                    createProjection id (fun k -> if k = 2 && bad.Value then invalidOp "boom 2" else k) (fun () -> [ 1; 2; 3 ])

                let total = view |> Projection.foldGroup (+) (-) 0
                let seen = ResizeArray<string>()

                createEffect (fun () -> seen.Add (describe total))
                bad.Value <- true
                bad.Value <- false

                Expect.sequenceEqual seen [ "6"; "boom 2"; "6" ] "value, failure, value"
            }

            test "a removed failed row stops raising" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal [ 1; 2; 3 ]

                let view =
                    createProjection id (fun k -> if k = 2 then invalidOp "boom 2" else k) (fun () -> source.Value)

                let total = view |> Projection.foldGroup (+) (-) 0

                Expect.equal (describe total) "boom 2" "precondition"
                source.Value <- [ 1; 3 ]
                Expect.equal total.Value 4 "key 2 is gone"
            }

            test "disposing the calling scope stops the fold" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let up = rows source
                let adds = ref 0
                let scope = ref Unchecked.defaultof<Owner>

                let total =
                    createRoot (fun owner ->
                        scope.Value <- owner

                        up
                        |> Projection.foldGroup
                            (fun s n ->
                                adds.Value <- adds.Value + 1
                                s + n)
                            (-)
                            0)

                Expect.equal total.Value 3 "precondition"
                scope.Value.Dispose ()
                adds.Value <- 0
                source.Value <- setN 1 50 source.Value
                total.Value |> ignore

                Expect.equal adds.Value 0 "no add runs after disposal"
                Expect.equal (up.Get 1) 50 "the upstream still follows its source"
            }

            test "a fold over filter then sortBy follows membership and values" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..6 -> i, i ])

                let total =
                    rows source
                    |> Projection.filter (fun n -> n % 2 = 0)
                    |> Projection.sortBy (fun n -> -n)
                    |> Projection.foldGroup (+) (-) 0

                Expect.equal total.Value 12 "2 + 4 + 6"
                source.Value <- setN 1 8 source.Value
                Expect.equal total.Value 20 "key 1 joins"
                source.Value <- setN 2 3 source.Value
                Expect.equal total.Value 18 "key 2 leaves"
                source.Value <- setN 4 10 source.Value
                Expect.equal total.Value 24 "key 4 changes"
            }

            test "fold visits settled values in Keys order and re-folds on change" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 3; 2, 1; 3, 2 ])
                let calls = ref 0

                let order =
                    rows source
                    |> Projection.sortBy id
                    |> Projection.fold
                        (fun acc n ->
                            calls.Value <- calls.Value + 1
                            acc @ [ n ])
                        []

                Expect.equal order.Value [ 1; 2; 3 ] "ascending"
                calls.Value <- 0
                source.Value <- setN 1 0 source.Value
                Expect.equal order.Value [ 0; 1; 2 ] "key 1 moves first"
                Expect.equal calls.Value 3 "one folder call per row"
            }

            test "sumBy, countBy, exists and forall follow edits" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3 ])
                let view = rows source
                let sum = view |> Projection.sumBy float
                let big = view |> Projection.countBy (fun n -> n > 1)
                let any = view |> Projection.exists (fun n -> n > 2)
                let all = view |> Projection.forall (fun n -> n > 0)

                Expect.equal (sum.Value, big.Value, any.Value, all.Value) (6.0, 2, true, true) "initial"
                source.Value <- setN 3 0 source.Value
                Expect.equal (sum.Value, big.Value, any.Value, all.Value) (3.0, 1, false, false) "key 3 set to 0"
                source.Value <- []
                Expect.equal (sum.Value, big.Value, any.Value, all.Value) (0.0, 0, false, true) "empty"
            }

            test "a throwing countBy predicate fails the count" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])

                let count =
                    rows source
                    |> Projection.countBy (fun n -> if n = 13 then invalidOp "boom 13" else n > 1)

                Expect.equal count.Value 1 "precondition"
                source.Value <- setN 1 13 source.Value
                Expect.equal (describe count) "boom 13" "the predicate's error"
                source.Value <- setN 1 5 source.Value
                Expect.equal count.Value 2 "recovered"
            }

            test "sum and means preserve custom numeric operators (#437)" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal [ 1, 4; 2, 8 ]
                let view = createProjection fst snd (fun () -> source.Value)
                let sum = Projection.sumBy Amount view
                let mean = Projection.averageBy Amount view
                let optional = Projection.tryAverageBy Amount view
                let wide = Projection.sumBy int64 view

                Expect.equal (sum.Value, mean.Value, optional.Value, wide.Value) (Amount 12, Amount 6, Some (Amount 6), 12L) "initial"
                source.Value <- [ 2, 8 ]
                Expect.equal (sum.Value, mean.Value, optional.Value, wide.Value) (Amount 8, Amount 8, Some (Amount 8), 8L) "after removal"
            }

            test "generic sum and means recover rounding error during addition (#437)" {
                let inline aggregates projection view =
                    Projection.sumBy projection view, Projection.averageBy projection view, Projection.tryAverageBy projection view

                use g = new Graph ()
                use _ = g.Activate ()
                let big = 2. ** 53.
                let view = createProjection fst snd (fun () -> [ 0, big; 1, 1.; 2, -big ])
                let sum, mean, optional = aggregates id view
                Expect.equal (sum.Value, mean.Value, optional.Value) (1., 1. / 3., Some (1. / 3.)) "the low word survives cancellation"
            }

            test "sum and means preserve the small row when large float rows leave or change (#437)" {
                let big = 2. ** 53.

                for largeRows in [ [ big ]; [ 0.45 * big; 0.45 * big; 0.2 * big ] ] do
                    use g = new Graph ()
                    use _ = g.Activate ()
                    let large = largeRows |> List.indexed
                    let survivor = large.Length, 1.
                    let source = createSignal (large @ [ survivor ])
                    let view = createProjection fst snd (fun () -> source.Value)
                    let sum = Projection.sumBy id view
                    let mean = Projection.averageBy id view
                    let optional = Projection.tryAverageBy id view

                    let read () =
                        sum.Value, mean.Value, optional.Value

                    read () |> ignore

                    for key, _ in large do
                        source.Value <-
                            source.Value
                            |> List.filter (fun (k, _) -> k <> key)

                        let expected = source.Value |> List.sumBy snd
                        let average = expected / float source.Value.Length
                        Expect.equal (read ()) (expected, average, Some average) $"after removing row {key}"

                    source.Value <- large @ [ survivor ]
                    read () |> ignore

                    for key, _ in large do
                        source.Value <-
                            source.Value
                            |> List.map (fun (k, n) -> k, if k = key then 0. else n)

                        read () |> ignore

                    let average = 1. / float (large.Length + 1)
                    Expect.equal (read ()) (1., average, Some average) "editing large rows to zero preserves the small row"
            }

            test "sum and means preserve the small row when a large float32 row changes or leaves (#437)" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal [ 0, 16777216.f; 1, 1.f ]
                let view = createProjection fst snd (fun () -> source.Value)
                let sum = Projection.sumBy id view
                let mean = Projection.averageBy id view
                let optional = Projection.tryAverageBy id view

                let read () =
                    sum.Value, mean.Value, optional.Value

                read () |> ignore
                source.Value <- [ 0, 2.f; 1, 1.f ]
                Expect.equal (read ()) (3.f, 1.5f, Some 1.5f) "the edit keeps the small contribution"
                source.Value <- [ 0, 16777216.f; 1, 1.f ]
                read () |> ignore
                source.Value <- [ 1, 1.f ]
                Expect.equal (read ()) (1.f, 1.f, Some 1.f) "the small row survives removal"
            }

            test "sumBy over floats recovers from infinity and NaN" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal [ 1, infinity; 2, 1.0 ]

                let sum =
                    createProjection fst snd (fun () -> source.Value)
                    |> Projection.sumBy id

                Expect.equal sum.Value infinity "an infinite row"
                source.Value <- [ 1, 2.0; 2, 1.0 ]
                Expect.equal sum.Value 3.0 "the infinite row edited"
                source.Value <- [ 1, nan; 2, 1.0 ]
                Expect.isTrue (Double.IsNaN sum.Value) "a NaN row"
                source.Value <- [ 2, 1.0 ]
                Expect.equal sum.Value 1.0 "the NaN row removed"
            }

            test "sumBy over floats reads zero once every row leaves" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal [ for i in 1..10 -> i, 0.1 * float i ]

                let sum =
                    createProjection fst snd (fun () -> source.Value)
                    |> Projection.sumBy id

                sum.Value |> ignore

                for i in 1..10 do
                    source.Value <-
                        source.Value
                        |> List.filter (fun (id, _) -> id <> i)

                    sum.Value |> ignore

                Expect.equal sum.Value 0.0 "exactly zero"
            }

#if !FABLE_COMPILER
            // .NET only: Fable wraps a null function argument in a closure, so it is never null.
            test "foldGroup rejects a null subtract" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1 ])

                Expect.throwsT<ArgumentNullException>
                    (fun () ->
                        rows source
                        |> Projection.foldGroup (+) Unchecked.defaultof<_> 0
                        |> ignore)
                    "nullArg"
            }
#endif

            test "a throwing add recomputes from the cached values on the next read" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let throwOn = ref -1

                let total =
                    rows source
                    |> Projection.foldGroup (fun s n -> if n = throwOn.Value then invalidOp "boom" else s + n) (-) 0

                Expect.equal total.Value 3 "precondition"
                throwOn.Value <- 7
                source.Value <- setN 1 7 source.Value
                Expect.throwsT<InvalidOperationException> (fun () -> total.Value |> ignore) "the recompute raises"
                throwOn.Value <- -1
                source.Value <- setN 2 5 source.Value
                Expect.equal total.Value 12 "7 + 5"
            }

            test "a batch of edits reads the combined result" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..4 -> i, i ])
                let total = rows source |> Projection.foldGroup (+) (-) 0
                let seen = ResizeArray<int>()

                createEffect (fun () -> seen.Add total.Value)

                batch (fun () ->
                    source.Value <- setN 1 10 source.Value
                    source.Value <- source.Value |> List.filter (fun x -> x.Id <> 4)
                    source.Value <- source.Value @ items [ 5, 50 ])

                Expect.sequenceEqual seen [ 10; 65 ] "one run for the batch"
            }

            test "fold re-folds on a pure upstream reorder and head insertion" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10; 2, 20; 3, 30 ])

                let ordered =
                    rows source
                    |> Projection.fold (fun acc n -> acc @ [ n ]) []

                Expect.equal ordered.Value [ 10; 20; 30 ] "initial order"
                source.Value <- List.rev source.Value
                Expect.equal ordered.Value [ 30; 20; 10 ] "pure reorder without value edits"
                source.Value <- items [ 0, 99 ] @ source.Value
                Expect.equal ordered.Value [ 99; 30; 20; 10 ] "head insertion folds in Keys order"
                source.Value <- setN 2 200 source.Value
                Expect.equal ordered.Value [ 99; 30; 200; 10 ] "value edit preserves Keys order"
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 3)
                Expect.equal ordered.Value [ 99; 200; 10 ] "removal re-folds remaining Keys"

                source.Value <- items [ for i in 1..80 -> i, i ]
                Expect.equal ordered.Value [ 1..80 ] "after a reset-sized burst"
                source.Value <- List.rev source.Value
                Expect.equal ordered.Value [ 80..-1..1 ] "pure reorder after a reset-sized burst"
            }

            test "foldGroup applies incremental deltas, skips pure reorders, and falls back on reset bursts" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection fst

                for i in 1..10 do
                    col.AddOrUpdate (i, i * 10)

                let adds = ref 0
                let subtracts = ref 0

                let total =
                    col.Rows
                    |> Projection.map snd
                    |> Projection.foldGroup
                        (fun s n ->
                            adds.Value <- adds.Value + 1
                            s + n)
                        (fun s n ->
                            subtracts.Value <- subtracts.Value + 1
                            s - n)
                        0

                Expect.equal total.Value 550 "initial sum"
                adds.Value <- 0
                subtracts.Value <- 0

                col.AddOrUpdate (11, 110)
                Expect.equal total.Value 660 "incremental add"
                Expect.equal (adds.Value, subtracts.Value) (1, 0) "one add, zero subtracts"

                batch (fun () ->
                    col.Remove 5 |> ignore
                    col.AddOrUpdate (5, 500))

                Expect.equal total.Value 1110 "same-batch replace"
                Expect.equal (adds.Value, subtracts.Value) (2, 1) "replace subtracts old and adds fresh"

                for i in 12..90 do
                    col.AddOrUpdate (i, i)

                Expect.equal total.Value (1110 + ([ 12..90 ] |> List.sum)) "burst exceeding 64 changes"

                let reorderSrc = createSignal (items [ 1, 10; 2, 20; 3, 30 ])
                let reorderAdds = ref 0
                let reorderSubs = ref 0

                let reorderTotal =
                    rows reorderSrc
                    |> Projection.foldGroup
                        (fun s n ->
                            reorderAdds.Value <- reorderAdds.Value + 1
                            s + n)
                        (fun s n ->
                            reorderSubs.Value <- reorderSubs.Value + 1
                            s - n)
                        0

                Expect.equal reorderTotal.Value 60 "initial"
                reorderAdds.Value <- 0
                reorderSubs.Value <- 0
                reorderSrc.Value <- List.rev reorderSrc.Value
                Expect.equal reorderTotal.Value 60 "unchanged sum on pure reorder"
                Expect.equal (reorderAdds.Value, reorderSubs.Value) (0, 0) "zero fold steps on pure reorder"
            }
        ]

/// <summary>How many nodes read the row of <c>key</c> in <c>view</c>.</summary>
let private readersOf (view: Projection<int, 'V>) (key: int) =
    (view.Entries.Find key).Row.ObserverCount

/// <summary>Each aggregate over an int projection, as a read and a disposal of its memo.</summary>
let private aggregateHandles: (string * (Projection<int, int> -> (unit -> unit) * (unit -> unit))) list =
    let handle (memo: Memo<'T>) =
        (fun () -> memo.Value |> ignore), (fun () -> memo.Dispose ())

    [
        "foldGroup", (fun up -> handle (Projection.foldGroup (+) (-) 0 up))
        "fold", (fun up -> handle (Projection.fold (+) 0 up))
        "foldGroupBy", (fun up -> handle (Projection.foldGroupBy id (+) (-) 0 string up))
        "sumBy", (fun up -> handle (Projection.sumBy id up))
        "countBy", (fun up -> handle (Projection.countBy (fun n -> n > 1) up))
        "exists", (fun up -> handle (Projection.exists (fun n -> n > 1) up))
        "forall", (fun up -> handle (Projection.forall (fun n -> n > 0) up))
    ]

[<Tests>]
let ownershipTests =
    testList
        "Projection aggregate ownership"
        [
            for name, create in aggregateHandles do
                test $"disposing the {name} memo releases the upstream rows" {
                    use g = new Graph ()
                    use _ = g.Activate ()
                    let source = createSignal (items [ 1, 1; 2, 2 ])
                    let up = rows source
                    up.Get 1 |> ignore
                    Expect.equal (readersOf up 1) 0 "precondition: nothing reads row 1"

                    let read, dispose = create up
                    read ()
                    Expect.isGreaterThan (readersOf up 1) 0 "the aggregate reads row 1"

                    dispose ()
                    Expect.equal (readersOf up 1) 0 "disposing the memo disposed its view and fold"
                }

                test $"disposing the {name} memo twice, then its scope, records no error" {
                    use g = new Graph ()
                    use _ = g.Activate ()
                    let source = createSignal (items [ 1, 1; 2, 2 ])
                    let up = rows source
                    let scope = ref Unchecked.defaultof<Owner>

                    let read, dispose =
                        createRoot (fun owner ->
                            scope.Value <- owner
                            create up)

                    read ()
                    dispose ()
                    dispose ()
                    scope.Value.Dispose ()

                    Expect.equal scope.Value.ErrorCount 0 "the scope recorded no teardown error"
                    Expect.equal g.Root.ErrorCount 0 "the graph recorded no teardown error"
                    Expect.equal (readersOf up 1) 0 "the rows are released"
                }

            test "creating an aggregate inside a pure memo body fails that memo and attaches nothing" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let up = rows source
                up.Get 1 |> ignore
                // fsharpanalyzer: ignore-line-next RAN010
                let inner = createMemo (fun _ -> (up |> Projection.exists (fun n -> n > 1)).Value)

                match inner.TryValue with
                | Failed ex -> Expect.isTrue (ex :? InvalidOperationException) "the purity error"
                | other -> failtestf "expected Failed, got %A" other

                Expect.equal (readersOf up 1) 0 "no half-built aggregate reads the upstream"
            }

            test "a disposed aggregate reads its last value" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let any = rows source |> Projection.exists (fun n -> n > 1)

                Expect.isTrue any.Value "precondition"
                any.Dispose ()
                source.Value <- items [ 1, 1 ]
                Expect.isTrue any.Value "the last value"
            }

            test "disposing only the calling scope of a foldGroupBy memo stops its fold steps" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let up = rows source
                let steps = ref 0

                let count step =
                    fun s n ->
                        steps.Value <- steps.Value + 1
                        step s n

                let total, scope =
                    createRoot (fun owner ->
                        (up
                         |> Projection.foldGroupBy id (count (+)) (count (-)) 0 id),
                        owner)

                Expect.equal total.Value 3 "precondition"
                scope.Dispose ()
                steps.Value <- 0

                source.Value <- setN 1 5 source.Value
                Expect.equal total.Value 3 "the last value"
                Expect.equal steps.Value 0 "the read after the write runs no fold step"
                Expect.equal scope.ErrorCount 0 "the scope recorded no teardown error"
                Expect.equal g.Root.ErrorCount 0 "the graph recorded no teardown error"
                Expect.equal (readersOf up 1) 0 "the rows are released"
            }

            test "Memo.Adopt disposes a replaced companion and the last companion once" {
                use g = new Graph ()
                use _ = g.Activate ()
                let memo = createMemo (fun _ -> 1)
                let firstDisposals = ref 0
                let secondDisposals = ref 0

                let companion (disposals: int ref) =
                    { new IDisposable with
                        member _.Dispose() =
                            disposals.Value <- disposals.Value + 1
                    }

                let first = companion firstDisposals
                let second = companion secondDisposals

                memo.Adopt first
                memo.Adopt second
                Expect.equal firstDisposals.Value 1 "adopting a second companion disposes the first"
                Expect.equal secondDisposals.Value 0 "the second companion is live"

                memo.Adopt second
                Expect.equal secondDisposals.Value 0 "re-adopting the same companion keeps it"

                memo.Dispose ()
                memo.Dispose ()
                Expect.equal firstDisposals.Value 1 "the first companion is disposed once"
                Expect.equal secondDisposals.Value 1 "disposing the memo disposes the current companion once"
            }
        ]

[<Tests>]
let sizeTests =
    testList
        "Projection.length and isEmpty"
        [
            test "length and isEmpty follow membership" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let up = rows source
                let count = Projection.length up
                let empty = Projection.isEmpty up
                let seen = ResizeArray<int * bool>()

                createEffect (fun () -> seen.Add (count.Value, empty.Value))
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 1)
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 2)
                source.Value <- source.Value @ items [ 3, 3 ]

                Expect.sequenceEqual seen [ (2, false); (1, false); (0, true); (1, false) ] "one result per membership change"
            }

            test "a row edit wakes no reader" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let rowCalls = ref 0

                let up =
                    createProjection
                        (fun x -> x.Id)
                        (fun x ->
                            rowCalls.Value <- rowCalls.Value + 1
                            x.N)
                        (fun () -> source.Value)

                let count = Projection.length up
                let empty = Projection.isEmpty up
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    count.Value |> ignore
                    empty.Value |> ignore)

                let callsBefore = rowCalls.Value
                source.Value <- setN 1 5 source.Value
                Expect.equal count.Value 2 "the count"
                Expect.isFalse empty.Value "not empty"
                Expect.equal runs.Value 1 "an edit keeps the key count"
                Expect.equal rowCalls.Value callsBefore "neither memo reads a row"
            }

            test "isEmpty wakes its readers only when emptiness changes" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3 ])
                let empty = rows source |> Projection.isEmpty
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    empty.Value |> ignore)

                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 3)
                Expect.equal runs.Value 1 "a removal that leaves keys"
                source.Value <- []
                Expect.equal runs.Value 2 "the last removal"
            }

            test "length over a filter follows the filter's membership" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3 ])

                let count =
                    rows source
                    |> Projection.filter (fun n -> n % 2 = 0)
                    |> Projection.length

                Expect.equal count.Value 1 "key 2"
                source.Value <- setN 1 4 source.Value
                Expect.equal count.Value 2 "key 1 joins"
            }

            test "a pending pass makes length pending until it settles" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createAsyncSource<int list>()

                let count =
                    createProjection id id (fun () -> source.Value)
                    |> Projection.length

                Expect.throwsT<NotReadyException> (fun () -> count.Value |> ignore) "pending"
                source.Settle [ 1; 2 ]
                Expect.equal count.Value 2 "settled"
            }

            test "a pending pass makes isEmpty pending until it settles" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createAsyncSource<int list>()

                let empty =
                    createProjection id id (fun () -> source.Value)
                    |> Projection.isEmpty

                Expect.throwsT<NotReadyException> (fun () -> empty.Value |> ignore) "pending"
                source.Settle [ 1; 2 ]
                Expect.isFalse empty.Value "settled"
            }

            test "a failed pass makes length and isEmpty fail" {
                use g = new Graph ()
                use _ = g.Activate ()
                let up = createProjection id id (fun () -> failwith "boom")
                let count = Projection.length up
                let empty = Projection.isEmpty up

                Expect.throws (fun () -> count.Value |> ignore) "length fails"
                Expect.throws (fun () -> empty.Value |> ignore) "isEmpty fails"
            }

            test "disposing the calling scope stops length" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let up = rows source
                let runs = ref 0
                let scope = ref Unchecked.defaultof<Owner>

                let count =
                    createRoot (fun owner ->
                        scope.Value <- owner
                        let count = Projection.length up

                        createEffect (fun () ->
                            runs.Value <- runs.Value + 1
                            count.Value |> ignore)

                        count)

                scope.Value.Dispose ()
                source.Value <- items [ 1, 1 ]

                Expect.equal runs.Value 1 "the effect is disposed"
                Expect.equal count.Value 2 "the memo reads its last value"
            }
        ]

/// <summary>Expects <c>memo</c> to raise <c>KeyNotFoundException</c> with <c>message</c>, originating in the memo.</summary>
let private expectEmpty (memo: Memo<'T>) (message: string) =
    Expect.throwsC (fun () -> memo.Value |> ignore) (fun ex ->
        Expect.isTrue (ex :? Collections.Generic.KeyNotFoundException) "a KeyNotFoundException"
        Expect.equal ex.Message message "the message")

    Expect.isTrue (obj.ReferenceEquals (memo.ErrorOrigin, memo)) "the failure originates in the memo"

[<Tests>]
let positionTests =
    testList
        "Projection.tryHead, tryLast and tryItem"
        [
            test "tryHead and tryLast follow order and values" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10; 2, 20; 3, 30 ])
                let up = rows source
                let first = Projection.tryHead up
                let final = Projection.tryLast up

                Expect.equal (first.Value, final.Value) (Some (1, 10), Some (3, 30)) "initial"
                source.Value <- setN 1 11 source.Value
                Expect.equal first.Value (Some (1, 11)) "an edit of the head"
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 1)
                Expect.equal (first.Value, final.Value) (Some (2, 20), Some (3, 30)) "the head removed"
                source.Value <- List.rev source.Value
                Expect.equal (first.Value, final.Value) (Some (3, 30), Some (2, 20)) "reversed"
                source.Value <- []
                Expect.equal (first.Value, final.Value) (None, None) "empty"
            }

            test "an edit off the head and the last key wakes no reader" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10; 2, 20; 3, 30 ])
                let up = rows source
                let first = Projection.tryHead up
                let final = Projection.tryLast up
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    first.Value |> ignore
                    final.Value |> ignore)

                source.Value <- setN 2 99 source.Value
                Expect.equal runs.Value 1 "a middle edit"
            }

            test "appending a key after the head wakes no tryHead reader" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10; 2, 20 ])
                let first = rows source |> Projection.tryHead
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    first.Value |> ignore)

                source.Value <- items [ 1, 10; 2, 20; 3, 30 ]
                Expect.equal runs.Value 1 "an append"
                source.Value <- items [ 1, 10; 3, 30 ]
                Expect.equal runs.Value 1 "a removal after the head"
                source.Value <- items [ 1, 11; 3, 30 ]
                Expect.equal runs.Value 2 "an edit of the head"
            }

            test "tryHead, tryLast and tryItem read only the row at their position" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for n in 1..50 -> n, n * 10 ])
                let rowCalls = ref 0

                let up =
                    createProjection
                        (fun x -> x.Id)
                        (fun x ->
                            rowCalls.Value <- rowCalls.Value + 1
                            x.N)
                        (fun () -> source.Value)

                let first = Projection.tryHead up
                let final = Projection.tryLast up
                let at = Projection.tryItem (fun () -> 24) up

                Expect.equal (first.Value, final.Value, at.Value) (Some (1, 10), Some (50, 500), Some (25, 250)) "initial"
                let callsBefore = rowCalls.Value

                source.Value <- setN 10 7 source.Value
                Expect.equal (first.Value, final.Value, at.Value) (Some (1, 10), Some (50, 500), Some (25, 250)) "a middle edit"
                Expect.equal rowCalls.Value callsBefore "no row function call for an edit off the positions"

                source.Value <- source.Value @ items [ 51, 510 ]
                Expect.equal final.Value (Some (51, 510)) "an append moves the last key"
                Expect.equal (first.Value, at.Value) (Some (1, 10), Some (25, 250)) "the other positions"
                Expect.isLessThanOrEqual (rowCalls.Value - callsBefore) 1 "at most the new last row is evaluated"
            }

            test "tryItem follows its index signal, and a position outside Keys reads None" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10; 2, 20; 3, 30 ])
                let index = createSignal 1

                let at =
                    rows source
                    |> Projection.tryItem (fun () -> index.Value)

                let seen = ResizeArray<(int * int) option>()

                createEffect (fun () -> seen.Add at.Value)
                index.Value <- 5
                index.Value <- -1
                index.Value <- 0

                Expect.sequenceEqual seen [ Some (2, 20); None; Some (1, 10) ] "one run per change of result"
            }

            test "a pending head row makes tryHead pending, and a failed head row raises its error" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flight = createAsyncSource<int>()
                let bad = createSignal false

                let up =
                    createProjection
                        id
                        (fun k ->
                            if k = 1 && bad.Value then invalidOp "boom 1"
                            elif k = 1 then flight.Value
                            else k * 10)
                        (fun () -> [ 1; 2 ])

                let first = Projection.tryHead up

                Expect.throwsT<NotReadyException> (fun () -> first.Value |> ignore) "the head row is pending"
                flight.Settle 10
                Expect.equal first.Value (Some (1, 10)) "settled"
                bad.Value <- true
                Expect.equal (describe first) "boom 1" "the head row's error"
                bad.Value <- false
                Expect.equal first.Value (Some (1, 10)) "recovered"
            }

            test "tryHead over sortBy follows the minimum" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 5; 2, 3; 3, 8 ])

                let least =
                    rows source
                    |> Projection.sortBy id
                    |> Projection.tryHead

                Expect.equal least.Value (Some (2, 3)) "key 2"
                source.Value <- setN 3 1 source.Value
                Expect.equal least.Value (Some (3, 1)) "key 3 moves first"
                source.Value <- setN 3 9 source.Value
                Expect.equal least.Value (Some (2, 3)) "key 2 again"
            }

            test "a throwing index fails tryItem until it recovers" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10 ])
                let index = createSignal 0

                let at =
                    rows source
                    |> Projection.tryItem (fun () ->
                        if index.Value < -5 then
                            invalidOp "bad index"
                        else
                            index.Value)

                Expect.equal at.Value (Some (1, 10)) "precondition"
                index.Value <- -10
                Expect.equal (describe at) "bad index" "the index's error"
                index.Value <- 0
                Expect.equal at.Value (Some (1, 10)) "recovered"
            }

            test "tryHead over a disposed view reads None" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10 ])
                let view = rows source |> Projection.filter (fun _ -> true)
                let first = Projection.tryHead view

                Expect.equal first.Value (Some (1, 10)) "precondition"
                view.Dispose ()
                Expect.equal first.Value None "a disposed view is empty"
            }

            test "head, last and item raise KeyNotFoundException while empty and recover" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [])
                let up = rows source
                let first = Projection.head up
                let final = Projection.last up
                let second = Projection.item (fun () -> 1) up

                expectEmpty first "Projection.head: the projection has no keys."
                expectEmpty final "Projection.last: the projection has no keys."
                expectEmpty second "Projection.item: the projection has no key at the index."

                source.Value <- items [ 1, 10; 2, 20 ]
                Expect.equal (first.Value, final.Value, second.Value) ((1, 10), (2, 20), (2, 20)) "recovered"

                source.Value <- items [ 3, 30 ]
                Expect.equal first.Value (3, 30) "one key"
                expectEmpty second "Projection.item: the projection has no key at the index."
            }

            test "head raises one exception instance per memo, and a reader runs once per transition" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10 ])
                let first = rows source |> Projection.head
                let runs = ref 0
                let errors = ResizeArray<exn>()

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1

                    try
                        first.Value |> ignore
                    with ex ->
                        errors.Add ex)

                source.Value <- []
                source.Value <- items [ 2, 20 ]
                source.Value <- []

                Expect.equal runs.Value 4 "value, empty, value, empty"
                Expect.equal errors.Count 2 "two empty periods"
                Expect.isTrue (obj.ReferenceEquals (errors[0], errors[1])) "the same exception instance"
            }

            test "disposing the calling scope stops tryHead" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10 ])
                let up = rows source
                let runs = ref 0
                let scope = ref Unchecked.defaultof<Owner>

                let first =
                    createRoot (fun owner ->
                        scope.Value <- owner
                        let first = Projection.tryHead up

                        createEffect (fun () ->
                            runs.Value <- runs.Value + 1
                            first.Value |> ignore)

                        first)

                scope.Value.Dispose ()
                source.Value <- items [ 2, 20 ]

                Expect.equal runs.Value 1 "the effect is disposed"
                Expect.equal first.Value (Some (1, 10)) "the memo reads its last value"
            }
        ]

[<Tests>]
let findTests =
    let even (n: int) = n % 2 = 0

    testList
        "Projection.tryFind, tryFindKey and tryPick"
        [
            test "the first match in upstream order" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 4; 3, 6 ])
                let up = rows source
                let value = Projection.tryFind even up
                let key = Projection.tryFindKey even up

                Expect.equal (value.Value, key.Value) (Some 4, Some 2) "key 2 is the first even"
                source.Value <- setN 1 2 source.Value
                Expect.equal (value.Value, key.Value) (Some 2, Some 1) "key 1 turns even"
                source.Value <- setN 1 3 source.Value
                Expect.equal (value.Value, key.Value) (Some 4, Some 2) "key 1 turns odd"
                source.Value <- items [ 1, 1; 2, 3 ]
                Expect.equal (value.Value, key.Value) (None, None) "no even value"
            }

            test "200 single edits at N=1000 make 200 predicate calls" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..1000 -> i, 2 * i ])
                let calls = ref 0

                let value =
                    rows source
                    |> Projection.tryFind (fun n ->
                        calls.Value <- calls.Value + 1
                        n % 4 = 0)

                createEffect (fun () -> value.Value |> ignore)
                calls.Value <- 0

                for i in 1..200 do
                    source.Value <- setN i (2 * i + 2) source.Value

                Expect.equal calls.Value 200 "one predicate call per edit"
            }

            test "tryPick returns the first chosen value" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 4; 3, 6 ])

                let picked =
                    rows source
                    |> Projection.tryPick (fun n -> if n > 3 then Some (n * 10) else None)

                Expect.equal picked.Value (Some 40) "key 2"
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 2)
                Expect.equal picked.Value (Some 60) "key 3"
            }

            test "an edit outside the first match wakes no tryFind reader" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 4; 3, 6 ])
                let value = rows source |> Projection.tryFind even
                let key = rows source |> Projection.tryFindKey even
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    value.Value |> ignore
                    key.Value |> ignore)

                Expect.equal runs.Value 1 "precondition"
                source.Value <- source.Value @ items [ 4, 8 ]
                Expect.equal runs.Value 1 "a match appended after the first"
                source.Value <- setN 3 10 source.Value
                Expect.equal runs.Value 1 "a later match edited"
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 3)
                Expect.equal runs.Value 1 "a later match removed"
                source.Value <- setN 2 6 source.Value
                Expect.equal runs.Value 2 "the first match changes"
            }

            test "editing the matching row's value with its key unchanged wakes no tryFindKey reader" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 4; 3, 6 ])
                let key = rows source |> Projection.tryFindKey even
                let required = rows source |> Projection.findKey even
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    key.Value |> ignore
                    required.Value |> ignore)

                Expect.equal runs.Value 1 "precondition"
                source.Value <- setN 2 8 source.Value
                Expect.equal runs.Value 1 "the value changes, the key stays"
                Expect.equal (key.Value, required.Value) (Some 2, 2) "the key"
            }

            test "a non-matching row past the first match costs one predicate call and wakes no reader" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 4; 3, 6; 4, 3 ])
                let calls = ref 0

                let value =
                    rows source
                    |> Projection.tryFind (fun n ->
                        calls.Value <- calls.Value + 1
                        even n)

                let key = rows source |> Projection.tryFindKey even
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    value.Value |> ignore
                    key.Value |> ignore)

                calls.Value <- 0
                source.Value <- setN 4 5 source.Value
                Expect.equal calls.Value 1 "one predicate call"
                Expect.equal runs.Value 1 "no reader wakes"
            }

            test "a throwing predicate excludes its key from the search" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 4 ])

                let value =
                    rows source
                    |> Projection.tryFind (fun n -> if n = 13 then invalidOp "boom 13" else n % 2 = 0)

                Expect.equal value.Value (Some 2) "key 1"
                source.Value <- setN 2 13 source.Value
                Expect.equal value.Value (Some 2) "a throwing key after the match"
                source.Value <- setN 2 4 source.Value
                source.Value <- setN 1 13 source.Value
                Expect.equal value.Value (Some 4) "the throwing head is skipped"
                source.Value <- setN 1 2 source.Value
                Expect.equal value.Value (Some 2) "recovered"
            }

            test "a pending predicate on the head makes the search pending; elsewhere it keeps membership" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 10; 11; 20; 21 ] -> n, createAsyncSource<bool>() ]
                flights[10].Settle true
                flights[20].Settle true
                let source = createSignal (items [ 1, 10; 2, 20 ])

                let key =
                    rows source
                    |> Projection.tryFindKey (fun n -> flights[n].Value)

                Expect.equal key.Value (Some 1) "key 1"
                source.Value <- setN 2 21 source.Value
                Expect.equal key.Value (Some 1) "a pending key after the head"
                source.Value <- setN 1 11 source.Value
                Expect.throwsT<NotReadyException> (fun () -> key.Value |> ignore) "the head's predicate is pending"
                flights[11].Settle false
                Expect.throwsT<NotReadyException> (fun () -> key.Value |> ignore) "the next head's predicate is pending"
                flights[21].Settle true
                Expect.equal key.Value (Some 2) "key 2"
            }

            test "find, findKey and pick raise KeyNotFoundException while nothing matches and recover" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1 ])
                let up = rows source
                let value = Projection.find even up
                let key = Projection.findKey even up
                let picked = Projection.pick (fun n -> if n > 3 then Some n else None) up

                expectEmpty value "Projection.find: no value satisfies the predicate."
                expectEmpty key "Projection.findKey: no value satisfies the predicate."
                expectEmpty picked "Projection.pick: the chooser returns None for every value."

                source.Value <- setN 1 4 source.Value
                Expect.equal (value.Value, key.Value, picked.Value) (4, 1, 4) "recovered"
            }

            test "disposing the calling scope stops the search" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let up = rows source
                let calls = ref 0
                let scope = ref Unchecked.defaultof<Owner>

                let value =
                    createRoot (fun owner ->
                        scope.Value <- owner

                        up
                        |> Projection.tryFind (fun n ->
                            calls.Value <- calls.Value + 1
                            even n))

                Expect.equal value.Value (Some 2) "precondition"
                scope.Value.Dispose ()
                calls.Value <- 0
                source.Value <- setN 1 8 source.Value
                value.Value |> ignore

                Expect.equal calls.Value 0 "no predicate runs after disposal"
                Expect.equal value.Value (Some 2) "the last value"
            }

            test "disposing the tryFind memo releases the upstream rows" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let up = rows source
                up.Get 1 |> ignore
                let value = Projection.tryFind even up

                value.Value |> ignore
                Expect.isGreaterThan (readersOf up 1) 0 "the filter reads row 1"
                value.Dispose ()
                Expect.equal (readersOf up 1) 0 "disposing the memo disposed the filter"
            }
        ]

let private additions = ref 0

/// <summary>A number whose additions are counted in <c>additions</c>.</summary>
type Meter =
    {
        Amount: float
    }

    static member (+)(a: Meter, b: Meter) =
        additions.Value <- additions.Value + 1
        { Amount = a.Amount + b.Amount }

    static member (-)(a: Meter, b: Meter) =
        { Amount = a.Amount - b.Amount }

    static member Zero = { Amount = 0.0 }

    static member DivideByInt(a: Meter, n: int) =
        { Amount = a.Amount / float n }

[<Tests>]
let averageTests =
    testList
        "Projection.tryAverageBy and averageBy"
        [
            test "tryAverageBy averages float32 and decimal" {
                use g = new Graph ()
                use _ = g.Activate ()
                let up = rows (createSignal (items [ 1, 1; 2, 2 ]))

                Expect.equal (Projection.tryAverageBy float32 up).Value (Some 1.5f) "float32"
                Expect.equal (Projection.tryAverageBy decimal up).Value (Some 1.5m) "decimal"
            }

            test "tryAverageBy follows edits, removals and additions" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 4 ])
                let mean = rows source |> Projection.tryAverageBy float
                let seen = ResizeArray<float option>()

                createEffect (fun () -> seen.Add mean.Value)
                source.Value <- setN 1 6 source.Value
                source.Value <- []
                source.Value <- items [ 3, 9 ]

                Expect.sequenceEqual seen [ Some 3.0; Some 5.0; None; Some 9.0 ] "one result per write"
            }

            test "an equal mean after a key change wakes no reader" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 2; 2, 4 ])
                let mean = rows source |> Projection.tryAverageBy float
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    mean.Value |> ignore)

                source.Value <- items [ 1, 2; 2, 4; 3, 3 ]

                Expect.equal mean.Value (Some 3.0) "the mean"
                Expect.equal runs.Value 1 "the mean is unchanged"
            }

#if !FABLE_COMPILER
            // .NET only: the policy is an object expression over a generic interface member.
            test "a read through a memo of another graph publishes the current mean under a custom policy" {
                let always =
                    { new IEqualityPolicy with
                        member _.Comparer<'T>() =
                            { new Collections.Generic.IEqualityComparer<'T> with
                                member _.Equals(_, _) = true
                                member _.GetHashCode _ = 0
                            }
                    }

                use a =
                    new Graph (
                        { GraphOptions.Default with
                            Equality = always
                        }
                    )

                use b = new Graph ()
                use _ = b.Activate ()
                let source = createSignal (items [ 1, 3 ])
                let mean = rows source |> Projection.tryAverageBy float
                let seen = ResizeArray<float option>()

                createEffect (fun () ->
                    source.Value |> ignore
                    let viaA = a.Run (fun () -> createMemo (fun _ -> mean.Value))
                    seen.Add viaA.Value)

                source.Value <- items [ 1, 5 ]

                Expect.equal (Seq.last seen) (Some 5.0) "the read sees the current mean"
            }
#endif

            test "an edit at N=1000 makes one addition" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..1000 -> i, i ])
                additions.Value <- 0

                let mean =
                    rows source
                    |> Projection.tryAverageBy (fun n -> { Amount = float n })

                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    mean.Value |> ignore)

                Expect.equal additions.Value 1000 "one addition per key on the first read"
                additions.Value <- 0

                for i in 1..100 do
                    source.Value <- setN i (i + 1) source.Value

                Expect.equal additions.Value 100 "one addition per edit"
                Expect.equal runs.Value 101 "one reader run per edit"
                Expect.equal (mean.Value |> Option.map _.Amount) (Some (500600.0 / 1000.0)) "the mean"
            }

            test "tryAverageBy over floats recovers from infinity and NaN" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal [ 1, infinity; 2, 1.0 ]

                let mean =
                    createProjection fst snd (fun () -> source.Value)
                    |> Projection.tryAverageBy id

                Expect.equal mean.Value (Some infinity) "an infinite row"
                source.Value <- [ 1, 3.0; 2, 1.0 ]
                Expect.equal mean.Value (Some 2.0) "the infinite row edited"
                source.Value <- [ 1, nan; 2, 1.0 ]
                Expect.isTrue (mean.Value |> Option.exists Double.IsNaN) "a NaN row"
                source.Value <- [ 2, 1.0 ]
                Expect.equal mean.Value (Some 1.0) "the NaN row removed"
            }

            test "a pending row keeps its last settled value; a never-settled row adds nothing" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 10; 11; 20 ] -> n, createAsyncSource<int>() ]
                flights[10].Settle 4
                let source = createSignal (items [ 1, 10; 2, 20 ])

                let mean =
                    createProjection (fun x -> x.Id) (fun x -> flights[x.N].Value) (fun () -> source.Value)
                    |> Projection.tryAverageBy float

                Expect.equal mean.Value (Some 4.0) "the never-settled row is not counted"
                source.Value <- setN 1 11 source.Value
                Expect.equal mean.Value (Some 4.0) "key 1 keeps its last settled value"
                flights[20].Settle 8
                Expect.equal mean.Value (Some 6.0) "key 2 settles"
                flights[11].Settle 2
                Expect.equal mean.Value (Some 5.0) "key 1 settles"
            }

            test "averageBy raises KeyNotFoundException while empty and recovers" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [])
                let mean = rows source |> Projection.averageBy float

                expectEmpty mean "Projection.averageBy: the projection has no settled values."
                source.Value <- items [ 1, 2; 2, 4 ]
                Expect.equal mean.Value 3.0 "recovered"
                source.Value <- []
                expectEmpty mean "Projection.averageBy: the projection has no settled values."
            }

            test "disposing the tryAverageBy memo releases the upstream rows" {
                use g = new Graph ()
                use _ = g.Activate ()
                let up = rows (createSignal (items [ 1, 1; 2, 2 ]))
                up.Get 1 |> ignore
                let mean = up |> Projection.tryAverageBy float

                mean.Value |> ignore
                Expect.isGreaterThan (readersOf up 1) 0 "the mean reads row 1"
                mean.Dispose ()
                Expect.equal (readersOf up 1) 0 "disposing the memo disposed its view and fold"
            }
        ]

let private rankFloat (v: float) = v

let private stepStickyModel (isMax: bool) (prevKey: int option) (rowsList: (int * float) list) =
    let better a b =
        let ord = ascendingRank (rankFloat a) (rankFloat b)
        if isMax then ord > 0 else ord < 0

    let mutable hasBest = false
    let mutable bestK = 0
    let mutable bestV = 0.0

    for k, v in rowsList do
        let take =
            if not hasBest then
                true
            elif better v bestV then
                true
            else
                match prevKey with
                | Some pk when pk = k && not (better bestV v) -> true
                | _ -> false

        if take then
            hasBest <- true
            bestK <- k
            bestV <- v

    if hasBest then Some (bestK, bestV) else None

let private floatEq (a: float) (b: float) =
    (Double.IsNaN a && Double.IsNaN b) || a = b

let private optFloatEq (a: float option) (b: float option) =
    match a, b with
    | None, None -> true
    | Some x, Some y -> floatEq x y
    | _ -> false

let private runExtremeStickySeed (checkWakeups: bool) (values: float[]) (seed: int) =
    use g = new Graph ()
    use _ = g.Activate ()
    let mutable state = uint32 seed * 747796405u + 2891336453u

    let nextInt bound =
        state <- state * 1664525u + 1013904223u
        int (state % uint32 bound)

    let mutable cur = [ for k in 1..6 -> k, values[nextInt values.Length] ]
    let source = createSignal [ for k, v in cur -> k, v ]
    let up = createProjection fst snd (fun () -> source.Value)

    let least =
        up
        |> Projection.tryMinBy (fun v -> if Double.IsNaN v then nan else v)

    let most =
        up
        |> Projection.tryMaxBy (fun v -> if Double.IsNaN v then nan else v)

    let minWakeups = ref 0
    let maxWakeups = ref 0

    createEffect (fun () ->
        minWakeups.Value <- minWakeups.Value + 1
        least.Value |> ignore)

    createEffect (fun () ->
        maxWakeups.Value <- maxWakeups.Value + 1
        most.Value |> ignore)

    let mutable stickyMin = stepStickyModel false None cur
    let mutable stickyMax = stepStickyModel true None cur
    let mutable expectedMinWakeups = 1
    let mutable expectedMaxWakeups = 1
    let mutable nextKeyId = 7

    for step in 1..30 do
        let op = nextInt 6

        cur <-
            if op = 0 && cur.Length > 0 then
                // Edit an existing row (possibly keeping equal rank or turning NaN).
                let idx = nextInt cur.Length
                let vNew = values[nextInt values.Length]

                cur
                |> List.mapi (fun i (k, v) -> if i = idx then k, vNew else k, v)
            elif op = 1 && cur.Length > 0 then
                // Remove an arbitrary row.
                let idx = nextInt cur.Length

                cur
                |> List.mapi (fun i x -> i, x)
                |> List.filter (fun (i, _) -> i <> idx)
                |> List.map snd
            elif op = 2 then
                // Tail append.
                let k = nextKeyId
                nextKeyId <- nextKeyId + 1
                cur @ [ k, values[nextInt values.Length] ]
            elif op = 3 then
                // Prepend / middle insert.
                let k = nextKeyId
                nextKeyId <- nextKeyId + 1
                let idx = if cur.Length = 0 then 0 else nextInt (cur.Length + 1)
                let before, after = List.splitAt idx cur

                before
                @ [ k, values[nextInt values.Length] ]
                @ after
            elif op = 4 then
                // Pure reorder.
                List.rev cur
            else if
                // Reset to empty or fresh batch.
                cur.Length = 0
            then
                let k1 = nextKeyId
                let k2 = nextKeyId + 1
                nextKeyId <- nextKeyId + 2
                [ k1, values[nextInt values.Length]; k2, values[nextInt values.Length] ]
            else
                []

        source.Value <- cur

        let nextStickyMin = stepStickyModel false (Option.map fst stickyMin) cur
        let nextStickyMax = stepStickyModel true (Option.map fst stickyMax) cur

        if not (optFloatEq (Option.map snd stickyMin) (Option.map snd nextStickyMin)) then
            expectedMinWakeups <- expectedMinWakeups + 1

        if not (optFloatEq (Option.map snd stickyMax) (Option.map snd nextStickyMax)) then
            expectedMaxWakeups <- expectedMaxWakeups + 1

        stickyMin <- nextStickyMin
        stickyMax <- nextStickyMax

        Expect.isTrue (optFloatEq least.Value (Option.map snd stickyMin)) $"seed {seed} step {step}: tryMinBy value"

        Expect.isTrue (optFloatEq most.Value (Option.map snd stickyMax)) $"seed {seed} step {step}: tryMaxBy value"

        if checkWakeups then
            Expect.equal minWakeups.Value expectedMinWakeups $"seed {seed} step {step}: min wakeups"
            Expect.equal maxWakeups.Value expectedMaxWakeups $"seed {seed} step {step}: max wakeups"

[<Tests>]
let extremeTests =
    testList
        "Projection.tryMinBy and tryMaxBy"
        [
            test "tryMinBy and tryMaxBy follow edits and removals" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 5; 2, 3; 3, 8 ])
                let up = rows source
                let least = Projection.tryMinBy id up
                let most = Projection.tryMaxBy id up

                Expect.equal (least.Value, most.Value) (Some 3, Some 8) "initial"
                source.Value <- setN 3 1 source.Value
                Expect.equal (least.Value, most.Value) (Some 1, Some 5) "key 3 drops to 1"
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 3)
                Expect.equal (least.Value, most.Value) (Some 3, Some 5) "key 3 removed"
                source.Value <- []
                Expect.equal (least.Value, most.Value) (None, None) "empty"
            }

            test "among equal ranks the current result stays until its holder's row is removed or edited" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 21; 2, 22 ])

                let least =
                    rows source
                    |> Projection.tryMinBy (fun n -> n / 10)

                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    least.Value |> ignore)

                Expect.equal least.Value (Some 21) "key 1 holds the tie"
                source.Value <- setN 2 23 source.Value
                Expect.equal (least.Value, runs.Value) (Some 21, 1) "an edit of the other tie wakes no reader"
                source.Value <- List.rev source.Value
                Expect.equal (least.Value, runs.Value) (Some 21, 1) "a reorder keeps the holder and wakes no reader"
                source.Value <- setN 1 24 source.Value
                Expect.equal least.Value (Some 24) "an edit of the holder to an equal rank keeps the holder"
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 1)
                Expect.equal least.Value (Some 23) "the next holder"
            }

            test "NaN orders last: tryMaxBy holds NaN, tryMinBy skips it" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal [ 1, nan; 2, 1.0 ]
                let up = createProjection fst snd (fun () -> source.Value)
                let least = Projection.tryMinBy id up
                let most = Projection.tryMaxBy id up

                Expect.equal least.Value (Some 1.0) "the least non-NaN value"
                Expect.isTrue (most.Value |> Option.exists Double.IsNaN) "NaN is the greatest rank"
                source.Value <- [ 1, nan ]
                Expect.isTrue (least.Value |> Option.exists Double.IsNaN) "every rank is NaN"
            }

            test "a failed rank raises until it recovers" {
                use g = new Graph ()
                use _ = g.Activate ()
                let bad = createSignal false

                let up =
                    createProjection id (fun k -> if k = 2 && bad.Value then invalidOp "boom 2" else k) (fun () -> [ 1; 2; 3 ])

                let most = up |> Projection.tryMaxBy id
                let seen = ResizeArray<string>()

                createEffect (fun () -> seen.Add (describeOption most))
                bad.Value <- true
                bad.Value <- false

                Expect.sequenceEqual seen [ "3"; "boom 2"; "3" ] "value, failure, value"
            }

            test "a pending rank keeps its last settled rank" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 10; 11 ] -> n, createAsyncSource<int>() ]
                flights[10].Settle 10
                let source = createSignal (items [ 1, 10; 2, 5 ])

                let most =
                    createProjection (fun x -> x.Id) (fun x -> if x.N > 9 then flights[x.N].Value else x.N) (fun () -> source.Value)
                    |> Projection.tryMaxBy id

                Expect.equal most.Value (Some 10) "key 1"
                source.Value <- setN 1 11 source.Value
                Expect.equal most.Value (Some 10) "key 1 keeps its last settled rank"
                flights[11].Settle 11
                Expect.equal most.Value (Some 11) "key 1 settles"
            }

            test "a batch of edits reads the combined result" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..4 -> i, i ])
                let least = rows source |> Projection.tryMinBy id
                let seen = ResizeArray<int option>()

                createEffect (fun () -> seen.Add least.Value)

                batch (fun () ->
                    source.Value <- setN 1 10 source.Value
                    source.Value <- source.Value |> List.filter (fun x -> x.Id <> 2)
                    source.Value <- source.Value @ items [ 5, 0 ])

                Expect.sequenceEqual seen [ Some 1; Some 0 ] "one run for the batch"
            }

            test "a key removed and re-added while unread follows its new rank" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let least = rows source |> Projection.tryMinBy id

                Expect.equal least.Value (Some 1) "precondition"
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 1)
                source.Value <- source.Value @ items [ 1, 9 ]
                Expect.equal least.Value (Some 2) "key 1 re-added with rank 9"
            }

            test "minBy and maxBy raise KeyNotFoundException while empty and recover" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [])
                let up = rows source
                let least = Projection.minBy id up
                let most = Projection.maxBy id up

                expectEmpty least "Projection.minBy: the projection has no settled values."
                expectEmpty most "Projection.maxBy: the projection has no settled values."
                source.Value <- items [ 1, 4; 2, 7 ]
                Expect.equal (least.Value, most.Value) (4, 7) "recovered"
            }

            test "minBy stays asleep while it stays empty" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flight = createAsyncSource<int>()
                let source = createSignal [ 1 ]
                let up = createProjection id (fun _ -> flight.Value) (fun () -> source.Value)
                let least = Projection.minBy id up
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1

                    try
                        least.Value |> ignore
                    with _ ->
                        ())

                source.Value <- [ 1; 2 ]
                Expect.equal runs.Value 1 "a Keys write that leaves the result empty wakes no reader"
                expectEmpty least "Projection.minBy: the projection has no settled values."
                flight.Settle 5
                Expect.equal least.Value 5 "settled"
            }

            test "disposing the calling scope stops the rank calls" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let up = rows source
                let calls = ref 0
                let scope = ref Unchecked.defaultof<Owner>

                let least =
                    createRoot (fun owner ->
                        scope.Value <- owner

                        up
                        |> Projection.tryMinBy (fun n ->
                            calls.Value <- calls.Value + 1
                            n))

                Expect.equal least.Value (Some 1) "precondition"
                scope.Value.Dispose ()
                calls.Value <- 0
                source.Value <- setN 1 0 source.Value
                least.Value |> ignore

                Expect.equal calls.Value 0 "no rank runs after disposal"
            }

            test "disposing the tryMinBy memo releases the upstream rows" {
                use g = new Graph ()
                use _ = g.Activate ()
                let up = rows (createSignal (items [ 1, 1; 2, 2 ]))
                up.Get 1 |> ignore
                let least = up |> Projection.tryMinBy id

                least.Value |> ignore
                Expect.isGreaterThan (readersOf up 1) 0 "the rank view reads row 1"
                least.Dispose ()
                Expect.equal (readersOf up 1) 0 "disposing the memo disposed its view and fold"
            }

            test "worsening holder that still beats its sibling promotes a better cousin" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 10; 2, 100; 3, 20; 4, 200 ])
                let least = rows source |> Projection.tryMinBy id

                Expect.equal least.Value (Some 10) "initial holder is key 1"
                source.Value <- setN 1 50 source.Value
                Expect.equal least.Value (Some 20) "key 1 still beats sibling key 2 (50 < 100) yet promotes cousin key 3"
                source.Value <- setN 3 150 source.Value
                Expect.equal least.Value (Some 50) "key 1 reclaims from key 3 when key 3 worsens past 50"
            }

            test "tail-appending rows across capacity doublings keeps tournament results and O(log N) cost" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1000 ])
                let up = rows source
                let least = up |> Projection.tryMinBy (fun n -> Counted n)
                let most = up |> Projection.tryMaxBy (fun n -> Counted n)

                Expect.equal least.Value (Some 1000) "initial min"
                Expect.equal most.Value (Some 1000) "initial max"

                for i in 2..100 do
                    let rank = if i % 7 = 0 then 1000 + i else 1000 - i
                    source.Value <- source.Value @ items [ i, rank ]

                Expect.equal least.Value (Some (1000 - 100)) "min after 100 tail appends across doublings"
                Expect.equal most.Value (Some (1000 + 98)) "max after 100 tail appends across doublings"
            }

            test "tryMinBy and tryMaxBy agree with sequential sticky-extreme scan across randomized 40-seed histories" {
                let finiteValues = [| 0.0; 1.0; 1.0; 2.0; -3.5; 5.0; 5.0 |]
                let nanValues = [| 0.0; 1.0; 1.0; 2.0; -3.5; nan; 5.0 |]

                for seed in 1..40 do
                    runExtremeStickySeed true finiteValues seed
                    runExtremeStickySeed false nanValues seed
            }
        ]

[<Tests>]
let partitionTests =
    let even (n: int) = n % 2 = 0

    testList
        "Projection.partition"
        [
            test "the halves are complementary, in upstream order" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3; 4, 4 ])
                let evens, odds = rows source |> Projection.partition even

                Expect.equal (evens.Keys, odds.Keys) ([| 2; 4 |], [| 1; 3 |]) "initial"
                source.Value <- setN 1 6 source.Value
                Expect.equal (evens.Keys, odds.Keys) ([| 1; 2; 4 |], [| 3 |]) "key 1 moves across"
            }

            test "200 single edits at N=1000 make 200 predicate calls across both halves" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..1000 -> i, 2 * i ])
                let calls = ref 0

                let fours, rest =
                    rows source
                    |> Projection.partition (fun n ->
                        calls.Value <- calls.Value + 1
                        n % 4 = 0)

                keysAndRows fours |> ignore
                keysAndRows rest |> ignore
                calls.Value <- 0

                for i in 1..200 do
                    source.Value <- setN i (2 * i + 2) source.Value

                Expect.equal calls.Value 200 "one predicate call per edit"
            }

            test "a throwing predicate excludes the key from both halves" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3; 4, 4 ])

                let evens, odds =
                    rows source
                    |> Projection.partition (fun n -> if n = 13 then invalidOp "boom 13" else even n)

                keysAndRows evens |> ignore
                keysAndRows odds |> ignore
                source.Value <- setN 2 13 source.Value

                Expect.equal (evens.Keys, odds.Keys) ([| 4 |], [| 1; 3 |]) "key 2 is in neither half"
                Expect.throwsC (fun () -> evens.Get 2 |> ignore) (fun ex -> Expect.equal ex.Message "boom 13" "evens.Get")
                Expect.throwsC (fun () -> odds.Get 2 |> ignore) (fun ex -> Expect.equal ex.Message "boom 13" "odds.Get")
                source.Value <- setN 2 2 source.Value
                Expect.equal evens.Keys [| 2; 4 |] "recovered"
            }

            test "a pending predicate keeps the last side; a never-settled key is pending in both" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 10; 11; 30 ] -> n, createAsyncSource<bool>() ]
                flights[10].Settle true
                let source = createSignal (items [ 1, 10; 3, 30 ])

                let yes, no =
                    rows source
                    |> Projection.partition (fun n -> flights[n].Value)

                Expect.equal (yes.Keys, no.Keys) ([| 1 |], [||]) "key 3 has never settled"
                Expect.sequenceEqual yes.PendingKeys [ 3 ] "pending in the first half"
                Expect.sequenceEqual no.PendingKeys [ 3 ] "pending in the second half"

                source.Value <- setN 1 11 source.Value
                Expect.equal yes.Keys [| 1 |] "key 1 keeps its side"
                flights[11].Settle false
                Expect.equal (yes.Keys, no.Keys) ([||], [| 1 |]) "key 1 moves once settled"
                flights[30].Settle true
                Expect.equal yes.Keys [| 3 |] "key 3 joins"
            }

            test "an effect reading both halves runs once per write" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..6 -> i, i ])
                let evens, odds = rows source |> Projection.partition even
                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1

                    for key in evens.Keys do
                        evens.Get key |> ignore

                    for key in odds.Keys do
                        odds.Get key |> ignore)

                once runs source "move a key across" (setN 1 2)
                once runs source "edit within a half" (setN 2 4)
                once runs source "remove a key" (List.filter (fun x -> x.Id <> 3))
                once runs source "add a key" (fun xs -> xs @ items [ 7, 7 ])
                once runs source "reorder" List.rev
            }

            test "disposing one half leaves the other following edits" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3 ])
                let evens, odds = rows source |> Projection.partition even

                keysAndRows odds |> ignore
                evens.Dispose ()
                source.Value <- setN 1 6 source.Value

                Expect.isEmpty evens.Keys "a disposed half is empty"
                Expect.equal odds.Keys [| 3 |] "the other half follows"
            }

            test "disposing the calling scope stops every predicate call" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let up = rows source
                let calls = ref 0
                let scope = ref Unchecked.defaultof<Owner>

                let evens, odds =
                    createRoot (fun owner ->
                        scope.Value <- owner

                        up
                        |> Projection.partition (fun n ->
                            calls.Value <- calls.Value + 1
                            even n))

                up.Get 1 |> ignore
                evens.Keys |> ignore
                odds.Keys |> ignore
                Expect.isGreaterThan (readersOf up 1) 0 "the predicate view reads row 1"
                scope.Value.Dispose ()
                calls.Value <- 0
                source.Value <- setN 1 8 source.Value

                Expect.isEmpty evens.Keys "the first half is disposed"
                Expect.isEmpty odds.Keys "the second half is disposed"
                Expect.equal (readersOf up 1) 0 "the shared predicate view released the upstream row"
                Expect.equal calls.Value 0 "no predicate runs after disposal"
            }
        ]

[<Tests>]
let distinctByTests =
    testList
        "Projection.distinctBy"
        [
            test "the first holder per value, in upstream order" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 1; 4, 3 ])

                let view =
                    rows source
                    |> Projection.distinctBy (fun n -> n % 3)

                Expect.sequenceEqual view.Keys [ 1; 2; 4 ] "keys 1, 2 and 4 hold 1, 2 and 0"
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 1)
                Expect.sequenceEqual view.Keys [ 2; 3; 4 ] "key 3 takes over value 1"
                source.Value <- List.rev source.Value
                Expect.sequenceEqual view.Keys [ 4; 3; 2 ] "upstream order"
            }

            test "distinctBy republishes Keys only when the holder set changes" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 1 ])

                let view =
                    rows source
                    |> Projection.distinctBy (fun n -> n % 3)

                let runs = ref 0

                createEffect (fun () ->
                    runs.Value <- runs.Value + 1
                    view.Keys |> ignore)

                source.Value <- setN 1 4 source.Value
                Expect.equal runs.Value 1 "key 1 still holds value 1"
            }

            test "a key reader sees a hand-over as Removed and Added" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 1 ])

                let view =
                    rows source
                    |> Projection.distinctBy (fun n -> n % 3)

                createEffect (fun () -> view.Keys |> ignore)
                let reader = view.NewKeyReader ()
                reader.Read () |> ignore
                source.Value <- source.Value |> List.filter (fun x -> x.Id <> 1)
                let delta = reader.Read ()

                Expect.sequenceEqual delta.Keys [ 2; 3 ] "key 3 holds value 1"

                Expect.equal
                    (delta.Changes
                     |> Seq.map (fun pair -> pair.Key, pair.Value)
                     |> Set.ofSeq)
                    (set [ 1, KeyChange.Removed; 3, KeyChange.Added ])
                    "the hand-over"
            }

            test "a pending value keeps the key's last settled value; a never-settled key is only in PendingKeys" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 10; 11; 30 ] -> n, createAsyncSource<int>() ]
                flights[10].Settle 1
                let source = createSignal (items [ 1, 10; 3, 30 ])

                let view =
                    rows source
                    |> Projection.distinctBy (fun n -> flights[n].Value)

                Expect.sequenceEqual view.Keys [ 1 ] "key 3 has never settled"
                Expect.sequenceEqual view.PendingKeys [ 3 ] "key 3 is pending"
                source.Value <- setN 1 11 source.Value
                Expect.sequenceEqual view.Keys [ 1 ] "key 1 keeps its last value"
                flights[30].Settle 1
                Expect.sequenceEqual view.Keys [ 1 ] "key 3 settles to key 1's value"
                flights[11].Settle 2
                Expect.sequenceEqual view.Keys [ 1; 3 ] "key 1 moves to value 2, and key 3 holds value 1"
            }

            test "a pending key whose last settled value repeats an earlier holder stays out of Keys" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flights = dict [ for n in [ 10; 20; 21 ] -> n, createAsyncSource<int>() ]
                flights[10].Settle 1
                flights[20].Settle 1
                let source = createSignal (items [ 1, 10; 2, 20 ])

                let view =
                    rows source
                    |> Projection.distinctBy (fun n -> flights[n].Value)

                Expect.sequenceEqual view.Keys [ 1 ] "key 2 repeats value 1"
                source.Value <- setN 2 21 source.Value
                Expect.sequenceEqual view.Keys [ 1 ] "pending key 2 still repeats value 1"
                flights[21].Settle 2
                Expect.sequenceEqual view.Keys [ 1; 2 ] "key 2 settles to value 2"
            }

            test "a throwing value excludes the key, and Get and TryGet raise its error" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 4 ])

                let view =
                    rows source
                    |> Projection.distinctBy (fun n -> if n = 13 then invalidOp "boom 13" else n % 3)

                Expect.sequenceEqual view.Keys [ 1 ] "key 2 repeats value 1"
                source.Value <- setN 1 13 source.Value
                Expect.sequenceEqual view.Keys [ 2 ] "key 2 takes over"
                Expect.throwsC (fun () -> view.Get 1 |> ignore) (fun ex -> Expect.equal ex.Message "boom 13" "Get raises")
                Expect.throwsC (fun () -> view.TryGet 1 |> ignore) (fun ex -> Expect.equal ex.Message "boom 13" "TryGet raises")
                source.Value <- setN 1 1 source.Value
                Expect.sequenceEqual view.Keys [ 1 ] "recovered"
            }

            test "disposing the view detaches it from the upstream" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let up = rows source
                let calls = ref 0

                let view =
                    up
                    |> Projection.distinctBy (fun n ->
                        calls.Value <- calls.Value + 1
                        n % 3)

                keysAndRows view |> ignore
                Expect.isGreaterThan (readersOf up 1) 0 "the value view reads row 1"
                view.Dispose ()
                Expect.equal (readersOf up 1) 0 "the value view released the upstream row"
                calls.Value <- 0
                source.Value <- setN 1 6 source.Value

                Expect.equal calls.Value 0 "no projection runs after disposal"
                Expect.isEmpty view.Keys "a disposed view is empty"
            }

            test "incremental distinctBy resolves Check cutoff without running a pass" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..20 -> i, i * 10 ])
                let gateRuns = ref 0

                let view =
                    rows source
                    |> Projection.distinctBy (fun n ->
                        gateRuns.Value <- gateRuns.Value + 1
                        n / 100)

                let effects = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    effects.Value <- effects.Value + 1)

                let initialKeys = view.Keys
                let passes = view.Runs
                gateRuns.Value <- 0

                source.Value <- setN 3 35 source.Value

                Expect.equal gateRuns.Value 1 "only the edited row's distinct-key memo ran"
                Expect.equal view.Runs passes "distinctBy resolved Check without running a pass"
                Expect.equal effects.Value 1 "Keys observer stayed asleep"
                Expect.isTrue (obj.ReferenceEquals (view.Keys, initialKeys)) "same Keys array reference preserved"
            }

            test "incremental distinctBy keeps Keys unchanged when a non-winner moves to another already-held value" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun (x: Item) -> x.Id)

                col.Edit (fun edit ->
                    for i in 1..20 do
                        edit.AddOrUpdate { Id = i; N = i % 5 })

                let view = col.Rows |> Projection.distinctBy (fun x -> x.N)
                let effects = ref 0

                createEffect (fun () ->
                    view.Keys |> ignore
                    effects.Value <- effects.Value + 1)

                let kr = view.NewKeyReader ()
                kr.Read () |> ignore
                let initialKeys = view.Keys

                // Key 12 has distinct key 2 (held by key 2); changing to 4 (held by key 4) changes neither winner.
                col.AddOrUpdate { Id = 12; N = 4 }

                Expect.isTrue (obj.ReferenceEquals (view.Keys, initialKeys)) "non-winner move kept same Keys array reference"
                Expect.equal effects.Value 1 "Keys observer stayed asleep"
                Expect.isTrue ((kr.Read ()).IsEmpty) "KeyReader saw no changes"
            }

            test "incremental distinctBy splices N=1000 winner promotion, displacement, tail append, and multi-row edits matching List.distinctBy" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun (x: Item) -> x.Id)
                let pairs = [ for i in 1..1000 -> i, (i * 37) % 100 ]

                col.Edit (fun edit ->
                    for id, n in pairs do
                        edit.AddOrUpdate { Id = id; N = n })

                let current = Collections.Generic.Dictionary<int, int>()

                for id, n in pairs do
                    current[id] <- n

                let orderedIds = ResizeArray<int>(pairs |> List.map fst)

                let expected () =
                    [ for id in orderedIds -> id, current[id] ]
                    |> List.distinctBy snd
                    |> List.map fst

                let view = col.Rows |> Projection.distinctBy (fun x -> x.N)
                createEffect (fun () -> view.Keys |> ignore)
                let kr = view.NewKeyReader ()
                kr.Read () |> ignore

                Expect.sequenceEqual view.Keys (expected ()) "initial N=1000 distinctBy matches List.distinctBy"

                // Winner departure + displacement in one batch: key 1 (winner for 37) moves to 9999; key 50 moves to 1111;
                // key 10 displaces winner 100 (at index 99) by claiming current[100] = 0; key 200 joins key 6's value.
                let displaceTarget = current[100]
                let key200Target = current[orderedIds[5]]

                col.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 1; N = 9999 }
                    edit.AddOrUpdate { Id = 10; N = displaceTarget }
                    edit.AddOrUpdate { Id = 50; N = 1111 }
                    edit.AddOrUpdate { Id = 200; N = key200Target })

                current[1] <- 9999
                current[10] <- displaceTarget
                current[50] <- 1111
                current[200] <- key200Target
                let d1 = kr.Read ()
                Expect.isFalse d1.IsReset "sparse winner swap is incremental"
                Expect.sequenceEqual view.Keys (expected ()) "sparse winner promotion/displacement matches List.distinctBy"

                // Tail append: one duplicate distinct value and one new distinct value
                col.Edit (fun edit ->
                    edit.AddOrUpdate { Id = 1001; N = 9999 }
                    edit.AddOrUpdate { Id = 1002; N = 10001 })

                orderedIds.Add 1001
                orderedIds.Add 1002
                current[1001] <- 9999
                current[1002] <- 10001
                let d2 = kr.Read ()
                Expect.isFalse d2.IsReset "tail append distinctBy is incremental"
                Expect.sequenceEqual view.Keys (expected ()) "tail append matches List.distinctBy"

                // Removals + edits in general sparse delta
                col.Edit (fun edit ->
                    edit.Remove 2 |> ignore
                    edit.Remove 3 |> ignore
                    edit.AddOrUpdate { Id = 4; N = 12345 }
                    edit.AddOrUpdate { Id = 600; N = 37 })

                orderedIds.Remove 2 |> ignore
                orderedIds.Remove 3 |> ignore
                current.Remove 2 |> ignore
                current.Remove 3 |> ignore
                current[4] <- 12345
                current[600] <- 37
                let d3 = kr.Read ()
                Expect.isFalse d3.IsReset "multi-row sparse distinctBy delta is incremental"
                Expect.sequenceEqual view.Keys (expected ()) "multi-row removal and edit matches List.distinctBy"
            }

            test "incremental distinctBy splices recovery of an earlier failed holder displacing a later holder" {
                use g = new Graph ()
                use _ = g.Activate ()
                let failing = createSignal (set [ 1 ])

                let view =
                    createProjection id id (fun () -> [ 10; 1; 6; 2 ])
                    |> Projection.distinctBy (fun n ->
                        if failing.Value.Contains n then
                            invalidOp $"boom {n}"

                        n % 5)

                createEffect (fun () -> view.Keys |> ignore)
                let kr = view.NewKeyReader ()
                let d0 = kr.Read ()
                Expect.isTrue d0.IsReset "initial read is reset"
                Expect.sequenceEqual view.Keys [ 10; 6; 2 ] "initial holders skip failed key 1"

                failing.Value <- Set.empty
                let d1 = kr.Read ()
                Expect.isFalse d1.IsReset "recovery splice is incremental"
                Expect.sequenceEqual view.Keys [ 10; 1; 2 ] "recovered key 1 displaces 6 while preserving trailing holder 2"
                Expect.sequenceEqual d1.Keys [ 10; 1; 2 ] "delta Keys matches view Keys"

                let changes =
                    d1.Changes
                    |> Seq.map (fun kv -> kv.Key, kv.Value)
                    |> Set.ofSeq

                Expect.equal changes (set [ 6, KeyChange.Removed; 1, KeyChange.Added ]) "delta records 6 removed and 1 added"
            }
        ]

/// <summary>The keys of <c>view</c> with their values, in <c>Keys</c> order.</summary>
let private pairsOf (view: Projection<'G, 'S>) =
    [ for key in view.Keys -> key, view.Get key ]

[<Tests>]
let groupingAggregateTests =
    let parity (n: int) = n % 2

    testList
        "Grouping.aggregate"
        [
            test "totals per group follow edits, moves and emptying" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3; 4, 4 ])

                let totals =
                    rows source
                    |> Projection.groupBy parity
                    |> Grouping.aggregate (Projection.sumBy id)

                Expect.equal (pairsOf totals) [ 1, 4; 0, 6 ] "initial"
                source.Value <- setN 3 6 source.Value
                Expect.equal (pairsOf totals) [ 1, 1; 0, 12 ] "key 3 moves to the even group"
                source.Value <- setN 1 8 source.Value
                Expect.equal (pairsOf totals) [ 0, 20 ] "the odd group empties"
                source.Value <- setN 1 9 source.Value
                Expect.equal (pairsOf totals) [ 1, 9; 0, 12 ] "the odd group returns"
            }

            test "an edit within a group runs only that group's aggregate" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3; 4, 4 ])
                let adds = ref 0

                let totals =
                    rows source
                    |> Projection.groupBy parity
                    |> Grouping.aggregate (
                        Projection.foldGroup
                            (fun s n ->
                                adds.Value <- adds.Value + 1
                                s + n)
                            (-)
                            0
                    )

                keysAndRows totals |> ignore
                adds.Value <- 0
                source.Value <- setN 2 20 source.Value

                Expect.equal adds.Value 1 "one add in the even group"
                Expect.equal (pairsOf totals) [ 1, 4; 0, 24 ] "the totals"
            }

            test "an emptied group's aggregate is disposed, and a returning group gets a new one" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3 ])
                let created = ResizeArray<Memo<int>>()

                let totals =
                    rows source
                    |> Projection.groupBy parity
                    |> Grouping.aggregate (fun inner ->
                        let total = Projection.sumBy id inner
                        created.Add total
                        total)

                keysAndRows totals |> ignore
                let odd = created[0]
                source.Value <- setN 1 2 source.Value
                Expect.equal odd.Value 3 "key 3 alone in the odd group"
                source.Value <- setN 3 4 source.Value

                Expect.equal odd.Value 3 "a disposed aggregate reads its last total"
                source.Value <- setN 1 5 source.Value
                Expect.equal created.Count 3 "the returning odd group created a new aggregate"
                Expect.equal (pairsOf totals) [ 1, 5; 0, 6 ] "the totals"
            }

            test "an effect reading every group's total runs once per write" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..6 -> i, i ])

                let totals =
                    rows source
                    |> Projection.groupBy parity
                    |> Grouping.aggregate (Projection.sumBy id)

                let runs = keysAndRows totals

                once runs source "edit a value" (setN 2 8)
                once runs source "move a key across" (setN 3 4)
                once runs source "remove a key" (List.filter (fun x -> x.Id <> 4))
                once runs source "add a key" (fun xs -> xs @ items [ 7, 7 ])
            }

            test "emptying a group and creating one each run the reader once" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3 ])

                let totals =
                    rows source
                    |> Projection.groupBy parity
                    |> Grouping.aggregate (Projection.sumBy id)

                let runs = keysAndRows totals

                once runs source "empty a group" (List.filter (fun x -> x.Id <> 2))
                Expect.equal (Array.toList totals.Keys) [ 1 ] "only the odd group"
                once runs source "create a group" (fun xs -> xs @ items [ 4, 4 ])
                Expect.equal (Array.toList totals.Keys) [ 1; 0 ] "the even group returns"
            }

            test "a pending or failed group memo makes its row pending or failed" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2; 3, 3 ])

                let found =
                    rows source
                    |> Projection.groupBy parity
                    |> Grouping.aggregate (Projection.find (fun n -> n > 2))

                Expect.equal (found.Get 1) 3 "the odd group has a match"

                Expect.throwsT<Collections.Generic.KeyNotFoundException> (fun () -> found.Get 0 |> ignore) "the even group has none"

                let flight = createAsyncSource<int>()

                let pending =
                    rows source
                    |> Projection.groupBy parity
                    |> Grouping.aggregate (fun inner -> createMemo (fun _ -> inner.Keys.Length + flight.Value))

                Expect.throwsT<NotReadyException> (fun () -> pending.Get 1 |> ignore) "the memo is pending"
                flight.Settle 10
                Expect.equal (pending.Get 1) 12 "the memo settled"
            }

            test "a reorder that keeps group order and totals wakes no reader" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ for i in 1..5 -> i, i ])

                let totals =
                    rows source
                    |> Projection.groupBy parity
                    |> Grouping.aggregate (Projection.sumBy id)

                let runs = keysAndRows totals
                source.Value <- List.rev source.Value

                Expect.equal runs.Value 1 "the reader ran only on creation"
                Expect.equal (pairsOf totals) [ 1, 9; 0, 6 ] "the totals"
            }

            test "a never-settled group key contributes to no total" {
                use g = new Graph ()
                use _ = g.Activate ()
                let flight = createAsyncSource<int>()
                let source = createSignal (items [ 1, 1; 2, -2; 3, 3 ])

                let grouping =
                    rows source
                    |> Projection.groupBy (fun n -> if n < 0 then flight.Value else parity n)

                let totals =
                    grouping
                    |> Grouping.aggregate (Projection.sumBy id)

                Expect.equal (pairsOf totals) [ 1, 4 ] "key 2 has no group"
                Expect.sequenceEqual grouping.UngroupedKeys [ 2 ] "key 2 is ungrouped"
                flight.Settle 0
                Expect.equal (pairsOf totals) [ 1, 4; 0, -2 ] "key 2 joins the even group"
            }

            test "disposing the result disposes every aggregate; disposing the grouping empties the result" {
                use g = new Graph ()
                use _ = g.Activate ()
                let source = createSignal (items [ 1, 1; 2, 2 ])
                let created = ResizeArray<Memo<int>>()
                let grouping = rows source |> Projection.groupBy parity

                let totals =
                    grouping
                    |> Grouping.aggregate (fun inner ->
                        let total = Projection.sumBy id inner
                        created.Add total
                        total)

                keysAndRows totals |> ignore
                totals.Dispose ()
                source.Value <- items [ 1, 11; 2, 12 ]
                Expect.equal [ for total in created -> total.Value ] [ 1; 2 ] "the aggregates read their last totals"

                let again =
                    grouping
                    |> Grouping.aggregate (Projection.sumBy id)

                Expect.equal (pairsOf again) [ 1, 11; 0, 12 ] "a new result"
                grouping.Dispose ()
                Expect.isEmpty again.Keys "the result of a disposed grouping is empty"
            }

            test "Grouping.aggregate on G=20 groups recomputes only touched groups on a sparse move" {
                use g = new Graph ()
                use _ = g.Activate ()
                let col = createKeyedCollection (fun (x: Item) -> x.Id)

                // Group = N / 100 (0..19), Amount = N % 100
                col.Edit (fun edit ->
                    for i in 1..200 do
                        let grp = (i - 1) % 20
                        let amt = (i % 17) + 1
                        edit.AddOrUpdate { Id = i; N = grp * 100 + amt })

                let agg =
                    col.Rows
                    |> Projection.groupBy (fun x -> x.N / 100)
                    |> Grouping.aggregate (Projection.sumBy (fun x -> x.N % 100))

                let outerEffects = ref 0

                createEffect (fun () ->
                    agg.Keys |> ignore
                    outerEffects.Value <- outerEffects.Value + 1)

                let groupEffects = Array.zeroCreate<int> 20
                let groupTotals = Array.zeroCreate<int> 20

                for gk in 0..19 do
                    let idx = gk

                    createEffect (fun () ->
                        groupTotals[idx] <- agg.Get idx
                        groupEffects[idx] <- groupEffects[idx] + 1)

                let outerEffects0 = outerEffects.Value
                let effectsBefore = Array.copy groupEffects
                let total0Before = groupTotals[0]
                let total1Before = groupTotals[1]

                // Move non-first item 101: amount (101 % 17) + 1 = 17, from group 0 to group 1
                col.AddOrUpdate { Id = 101; N = 1 * 100 + 17 }

                Expect.equal outerEffects.Value outerEffects0 "outer aggregate Keys observer stayed asleep"
                Expect.equal groupEffects[0] (effectsBefore[0] + 1) "source group 0 aggregate updated once"
                Expect.equal groupEffects[1] (effectsBefore[1] + 1) "target group 1 aggregate updated once"
                Expect.equal groupTotals[0] (total0Before - 17) "group 0 sum decreased by 17"
                Expect.equal groupTotals[1] (total1Before + 17) "group 1 sum increased by 17"

                for gk in 2..19 do
                    Expect.equal groupEffects[gk] effectsBefore[gk] $"untouched group {gk} aggregate stayed asleep"
            }
        ]
