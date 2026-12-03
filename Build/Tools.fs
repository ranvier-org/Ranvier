module Ranvier.Build.Tools

open System
open System.Diagnostics
open System.IO
open System.Text.Json

/// Restore root-manifest pins separately so the SDK resolves each tool's own RID and assets.
let restore (root: string) (names: string list) =
    use manifest =
        JsonDocument.Parse (File.ReadAllBytes (Path.Combine (root, ".config", "dotnet-tools.json")))

    let tools = manifest.RootElement.GetProperty "tools"
    let scratch = Directory.CreateTempSubdirectory "ranvier-tool-restore-"

    try
        for entry in tools.EnumerateObject () do
            if
                List.isEmpty names
                || List.contains entry.Name names
            then
                let path = Path.Combine (scratch.FullName, "dotnet-tools.json")

                do
                    use stream = File.Create path
                    use writer = new Utf8JsonWriter (stream)
                    writer.WriteStartObject ()
                    writer.WriteNumber ("version", 1)
                    writer.WriteBoolean ("isRoot", true)
                    writer.WriteStartObject "tools"
                    entry.WriteTo writer
                    writer.WriteEndObject ()
                    writer.WriteEndObject ()
                    writer.Flush ()

                let info =
                    ProcessStartInfo ("dotnet", WorkingDirectory = root, UseShellExecute = false)

                for arg in
                    [
                        "tool"
                        "restore"
                        "--tool-manifest"
                        path
                        "--configfile"
                        Path.Combine (root, "nuget.config")
                    ] do
                    info.ArgumentList.Add arg

                use child = Process.Start info
                child.WaitForExit ()

                if child.ExitCode <> 0 then
                    invalidOp (
                        "Could not restore "
                        + entry.Name
                        + " from the repository tool manifest."
                    )
    finally
        scratch.Delete true
