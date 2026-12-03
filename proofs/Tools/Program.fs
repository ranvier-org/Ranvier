module ProofTools

open System

[<EntryPoint>]
let main argv =
    try
        match List.ofArray argv with
        | "scenarios" :: args -> Scenarios.run args
        | args -> Generate.run args

        0
    with ex ->
        Console.Error.WriteLine (ex.Message)
        1
