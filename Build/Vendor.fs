module Ranvier.Build.Vendor

open System
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions

let private packages =
    [
        "Thoth.Json.Core",
        [
            "Types.fs"
            "Decode.fs"
            "Encode.fs"
            "DecoderCE.fs"
            "Codec.fs"
            "Object.fs"
            "Variant.fs"
        ]
        "Thoth.Json.System.Text.Json", [ "Decode.fs"; "Encode.fs" ]
        "Thoth.Json.JavaScript", [ "Decode.fs"; "Encode.fs" ]
    ]

let private normalized path =
    Encoding.Latin1.GetString(File.ReadAllBytes path).Replace("\r\n", "\n")

let private git cwd args =
    let info = ProcessStartInfo ("git", WorkingDirectory = cwd, UseShellExecute = false)

    for arg in args do
        info.ArgumentList.Add (arg)

    use child = Process.Start info
    child.WaitForExit ()

    if child.ExitCode <> 0 then
        failwith ("git " + String.concat " " args + " failed.")

let refresh root check =
    let vendor = Path.Combine (root, "src/Ranvier.Wire/Vendor/Thoth.Json")

    let patches =
        Directory.GetFiles (Path.Combine (vendor, "patches"), "*.patch")
        |> Array.sort

    let recorded =
        File.ReadLines (Path.Combine (vendor, "README.md"))
        |> Seq.choose (fun line ->
            let m = Regex.Match (line, @"^\| (\d{4}) \| `([0-9a-f]{64})` \|$")

            if m.Success then
                Some (m.Groups[1].Value, m.Groups[2].Value)
            else
                None)
        |> Map.ofSeq

    let mutable differences = 0

    let report (message: string) =
        Console.WriteLine message

        if check then
            differences <- differences + 1

    let hashes =
        patches
        |> Array.map (fun patch ->
            let number = Path.GetFileName(patch).Split('-')[0]

            let hash =
                normalized patch
                |> Encoding.Latin1.GetBytes
                |> SHA256.HashData
                |> Convert.ToHexStringLower

            if Map.tryFind number recorded <> Some hash then
                report (
                    "README.md SHA-256 differs for "
                    + patch
                    + ": "
                    + hash
                )

            number)
        |> Set.ofArray

    for KeyValue (number, _) in recorded do
        if not (hashes.Contains number) then
            report ("README.md lists a missing patch: " + number)

    let scratch = Directory.CreateTempSubdirectory ("ranvier-thoth-")
    let pin = "de668a4a6378245d86a96427cc90c5da23d195e2"

    try
        let checkout = git scratch.FullName
        checkout [ "-c"; "init.defaultBranch=main"; "init"; "--quiet" ]

        checkout
            [
                "-c"
                "core.autocrlf=false"
                "fetch"
                "--quiet"
                "--depth"
                "1"
                "https://github.com/thoth-org/Thoth.Json.git"
                pin
            ]

        checkout [ "-c"; "core.autocrlf=false"; "checkout"; "--quiet"; "FETCH_HEAD" ]

        for patch in patches do
            checkout [ "apply"; patch ]

        let sync source dest =
            let path = Path.Combine (vendor, dest)
            let original = Path.Combine (scratch.FullName, source)

            if check then
                if
                    not (File.Exists path)
                    || normalized path <> normalized original
                then
                    report ("Differs from the pin plus patches: " + dest)
            else
                Directory.CreateDirectory (Path.GetDirectoryName path)
                |> ignore

                File.Copy (original, path, true)

        sync "LICENSE.txt" "LICENSE.txt"

        for package, files in packages do
            for file in files do
                sync ("packages/" + package + "/" + file) (package + "/" + file)

            let dir = Path.Combine (vendor, package)

            if Directory.Exists dir then
                let options =
                    EnumerationOptions (RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint)

                for path in Directory.EnumerateFiles (dir, "*", options) do
                    let relative = Path.GetRelativePath(dir, path).Replace('\\', '/')

                    if not (List.contains relative files) then
                        if check then
                            report ("Extra file: " + path)
                        else
                            File.Delete path

        if differences <> 0 then
            failwith (
                differences.ToString ()
                + " vendored files or SHA-256 rows differed."
            )

        Console.WriteLine (
            "Vendored Thoth.Json "
            + (if check then "matches " else "refreshed from ")
            + pin
        )
    finally
        for file in scratch.EnumerateFiles ("*", SearchOption.AllDirectories) do
            if file.IsReadOnly then
                file.IsReadOnly <- false

        scratch.Delete true
