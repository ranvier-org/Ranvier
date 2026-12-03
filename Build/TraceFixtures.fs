module Ranvier.Build.TraceFixtures

open System.Diagnostics
open System.IO

let verify root =
    let project = Path.Combine (root, "tests", "Ranvier.Tests", "Ranvier.Tests.fsproj")

    let run (write: bool) (args: string) =
        let info =
            ProcessStartInfo ("dotnet", args, WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true)

        info.Environment["RanvierTrace"] <- "true"
        info.Environment["RANVIER_WRITE_FIXTURES"] <- if write then "1" else ""
        use p = Process.Start info
        p.WaitForExit ()
        p.ExitCode

    let tests (write: bool) =
        [ "TraceDump"; "Trace fixtures" ]
        |> List.map (fun list -> run write $"run --project \"{project}\" -c Debug --no-build -- --filter-test-list \"{list}\"")
        |> List.max

    let code =
        if
            run false $"build \"{project}\" -c Debug -v q"
            <> 0
        then
            1
        else
            // The write run's parse tests may read a fixture before it is written, so only the check run counts.
            tests true |> ignore
            tests false

    if code <> 0 then
        failwith "Trace fixture tests failed."
