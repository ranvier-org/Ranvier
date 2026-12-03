module Ranvier.Samples.Program

open System

[<EntryPoint>]
let main args =
    match args with
    | [| "dispatch" |] ->
        DispatchAsyncSample.run () |> ignore
        0
#if RANVIER_TRACE
    | [| "trace"; ("jsonl" | "text" | "why" | "all") as mode |] ->
        let sample = TraceSample.run ()
        use graph = sample.Graph :> IDisposable
        stdout.Write (TraceSample.sections sample mode)
        0
#endif
    | _ ->
        Console.Error.WriteLine "Expected dispatch or trace MODE."
        1
