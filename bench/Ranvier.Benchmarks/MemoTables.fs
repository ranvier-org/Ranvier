module Ranvier.Benchmarks.MemoTables

open BenchmarkDotNet.Attributes
open Ranvier

[<MemoryDiagnoser; BenchmarkCategory "MemoTable">]
type MemoTableBenchmarks() =
    let mutable graph = Unchecked.defaultof<Graph>
    let mutable source = Unchecked.defaultof<Signal<int>>
    let mutable warmTable = Unchecked.defaultof<MemoTable<int, int>>
    let mutable evictCutoffTable = Unchecked.defaultof<MemoTable<int, int>>
    let mutable refillTable = Unchecked.defaultof<MemoTable<int, int>>
    let mutable churnTable = Unchecked.defaultof<MemoTable<int, int>>
    let mutable counter = 1
    let mutable nextKey = 64
    let mutable sink = 0

    [<GlobalSetup>]
    member _.Setup() =
        graph <- new Graph ()
        source <- Signal (graph, 1)

        warmTable <- MemoTable.CreateByStamp (64, id, (fun k -> k + source.Value), graph = graph)

        for k in 0..63 do
            sink <- warmTable.Get k

        evictCutoffTable <- MemoTable.CreateByStamp (8, (fun v -> v >>> 30), (fun k -> k + source.Value), graph = graph)

        for k in 0..63 do
            new Effect (graph, (fun () -> sink <- evictCutoffTable.Get k))
            |> ignore

        refillTable <- MemoTable.CreateByStamp (1, id, (fun k -> k * 3 + source.Value), graph = graph)
        sink <- refillTable.Get 0
        sink <- refillTable.Get 1

        churnTable <- MemoTable.CreateByStamp (16, id, (fun k -> k + source.Value), maxDormantNodes = 16, graph = graph)

        for k in 0..31 do
            sink <- churnTable.Get k

    [<GlobalCleanup>]
    member _.Cleanup() =
        (graph :> System.IDisposable).Dispose()

    [<Benchmark(Baseline = true); BenchmarkCategory "Sentinel">]
    member _.ResidentHit() =
        counter <- (counter + 1) &&& 63
        warmTable.Get counter

    [<Benchmark>]
    member _.CleanEvictedRefill() =
        counter <- counter ^^^ 1
        refillTable.Get counter

    [<Benchmark; BenchmarkCategory "Sentinel">]
    member _.EvictedStampCutoffWrite() =
        counter <- counter + 1
        source.Value <- counter
        sink

    [<Benchmark>]
    member _.SlidingWindowChurn() =
        nextKey <- nextKey + 1
        churnTable.Get nextKey
