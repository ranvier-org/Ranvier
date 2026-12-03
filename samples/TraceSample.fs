// Prints the trace dump, the snapshot and two cause chains for a small graph.
// Run: ./build.sh samples trace [jsonl|text|why|all]
// Gate 2 of the verify-trace command runs it 5 times in jsonl mode and requires byte-identical output.

module TraceSample

open Ranvier

/// <summary>The sample graph after its two writes, with the nodes the sections report on.</summary>
type Sample =
    { Graph: Graph; Log: INode; Sum: INode }

/// <summary>Builds the sample graph on a new <c>Graph</c> and writes <c>count</c> and <c>items</c> once each.</summary>
let run () : Sample =
    let graph = new Graph ()
    use _ = graph.Activate ()

    let count, items, log, sum =
        createRoot (fun _ ->
            let count = Trace.named "count" (fun () -> createSignal 1)

            let doubled =
                Trace.named "doubled" (fun () -> createMemo (fun _ -> count.Value * 2))

            let log =
                Trace.named "log" (fun () -> new Effect (graph, (fun () -> ignore doubled.Value)) :> INode)

            let items = Trace.named "items" (fun () -> createSignal [ "a", 1; "b", 2; "c", 3 ])

            let rows =
                Trace.named "rows" (fun () -> createProjection fst (fun (_, v) -> v * 10) (fun () -> items.Value))

            let sum =
                Trace.named "sum" (fun () -> new Effect (graph, (fun () -> rows.Keys |> Array.sumBy rows.Get |> ignore)) :> INode)

            count, items, log, sum)

    count.Value <- 2
    items.Value <- [ "a", 1; "b", 20; "c", 3 ]
    { Graph = graph; Log = log; Sum = sum }

/// <summary>The text for <c>mode</c>: <c>jsonl</c>, <c>text</c>, <c>why</c> or <c>all</c>.</summary>
let sections (sample: Sample) (mode: string) : string =
    let g = sample.Graph
    use _ = g.Activate ()

    let all =
        [
            "jsonl", (fun () -> Trace.dumpText g)
            "text", (fun () -> Trace.render g (Trace.snapshot g))
            "why",
            (fun () ->
                Trace.render g (Trace.whyAt g sample.Log 2)
                + "\n"
                + Trace.render g (Trace.whyAt g sample.Sum 2))
        ]

    match mode with
    | "all" ->
        all
        |> List.map (fun (title, f) -> $"== %s{title} ==\n%s{f ()}")
        |> String.concat "\n"
    | mode ->
        match
            all
            |> List.tryFind (fun (title, _) -> title = mode)
        with
        | Some (_, f) -> f ()
        | None -> failwith $"Unknown mode '%s{mode}'. Use jsonl, text, why or all."
