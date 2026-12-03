module Ranvier.Build.Hooks

open System
open System.Diagnostics
open System.IO
open System.Text

let private invoke root file args =
    let info =
        ProcessStartInfo (file, WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true)

    for argument in args do
        info.ArgumentList.Add argument

    use child = Process.Start info
    use stdout = new MemoryStream ()
    let errors = child.StandardError.ReadToEndAsync ()
    child.StandardOutput.BaseStream.CopyTo stdout
    child.WaitForExit ()
    child.ExitCode, stdout.ToArray (), errors.Result

let private checkedRun root file args =
    let status, output, error = invoke root file args

    if status <> 0 then
        failwith (
            file
            + " "
            + String.concat " " args
            + ": "
            + Encoding.UTF8.GetString (output)
            + error
        )

    output

let private git root args =
    checkedRun root "git" args
    |> Encoding.UTF8.GetString

let setup root =
    let code, bytes, error = invoke root "git" [ "config"; "--get"; "core.hooksPath" ]

    if not (code = 0 || code = 1) then
        failwith error

    let current = Encoding.UTF8.GetString(bytes).Trim()

    if current <> "" && current <> ".githooks" then
        failwith (
            "core.hooksPath is already '"
            + current
            + "'. Integrate the pre-commit hook there first."
        )

    if current = "" then
        let folder =
            Path.GetFullPath ((git root [ "rev-parse"; "--git-path"; "hooks" ]).Trim(), root)

        if Directory.Exists folder then
            let existing =
                Directory.GetFiles folder
                |> Array.map Path.GetFileName
                |> Array.filter (fun name -> not (name.EndsWith (".sample", StringComparison.OrdinalIgnoreCase)))

            if existing.Length > 0 then
                failwith (
                    "Existing hook files: "
                    + String.concat ", " existing
                )

    checkedRun root "dotnet" [ "tool"; "restore" ]
    |> ignore

    git root [ "config"; "--local"; "core.hooksPath"; ".githooks" ]
    |> ignore

    Console.WriteLine "Enabled the repository pre-commit hook."

let check root =
    try
        git root [ "diff"; "--cached"; "--check" ]
        |> ignore

        let names args =
            (git root args).Split(char 0, StringSplitOptions.RemoveEmptyEntries)

        let files =
            names [ "diff"; "--cached"; "--name-only"; "-z"; "--diff-filter=ACMR" ]
            |> Array.filter (fun path -> List.contains (Path.GetExtension(path).ToLowerInvariant()) [ ".fs"; ".fsi"; ".fsx" ])

        if files.Length > 0 then
            let scratch = Directory.CreateTempSubdirectory ("ranvier-staged-")

            try
                let source = Path.Combine (scratch.FullName, "source")
                let comments = Path.Combine (scratch.FullName, "comments")

                let write parent name (content: byte[]) =
                    let target = Path.GetFullPath (name, parent)

                    if not (target.StartsWith (parent + string Path.DirectorySeparatorChar, StringComparison.Ordinal)) then
                        failwith ("Staged path escapes the snapshot: " + name)

                    Directory.CreateDirectory (Path.GetDirectoryName target)
                    |> ignore

                    File.WriteAllBytes (target, content)
                    target

                let contents name =
                    checkedRun root "git" [ "show"; ":" + name ]

                for name in names [ "ls-files"; "-z" ] do
                    if
                        List.contains (Path.GetFileName name) [ ".editorconfig"; ".fantomasignore" ]
                        || name = ".config/dotnet-tools.json"
                        || name = "global.json"
                    then
                        write source name (contents name) |> ignore

                let paths =
                    files
                    |> Array.map (fun name ->
                        let bytes = contents name
                        write comments (name + ".fs") bytes |> ignore
                        write source name bytes)

                checkedRun source "dotnet" ([ "fantomas"; "check" ] @ Array.toList paths)
                |> ignore

                ReviewComments.review comments "(?!)" true false
            finally
                scratch.Delete true
    with ex ->
        failwith ("Pre-commit failed: " + ex.Message)

let test root =
    let scratch = Directory.CreateTempSubdirectory ("ranvier-hooks-test-")
    let dir = scratch.FullName

    let path name =
        Path.Combine (dir, name)

    let write name (contents: string) =
        File.WriteAllText (path name, contents)

    let local args =
        git dir args |> ignore

    let add name =
        local [ "add"; name ]

    let commit name mustPass failure =
        let code, bytes, error =
            invoke dir "git" [ "-c"; "commit.gpgsign=false"; "commit"; "-m"; name ]

        let output = Encoding.UTF8.GetString bytes + error

        if
            (code = 0) <> mustPass
            || (not mustPass
                && (not (output.Contains ("Pre-commit failed:"))
                    || not (output.Contains (failure: string))))
        then
            failwith (name + ": " + output)

        Console.WriteLine ("PASS " + name)

    let require ok message =
        if not ok then
            failwith message

    let good = "module Sample\r\n\r\nlet value = 1\r\n"
    let bad = "module Sample\r\nlet value=1\r\n"

    try
        for directory in [ ".config"; ".githooks" ] do
            Directory.CreateDirectory (path directory)
            |> ignore

        for file in
            [
                ".editorconfig"
                ".gitattributes"
                ".config/dotnet-tools.json"
                ".githooks/pre-commit"
            ] do
            File.Copy (Path.Combine (root, file), path file)

        let shellQuote (value: string) =
            "'" + value.Replace ("'", "'\"'\"'") + "'"

        write
            "build.sh"
            ("#!/bin/sh\nexec "
             + shellQuote (Path.Combine(root, "build.sh").Replace('\\', '/'))
             + " \"$@\"\n")

        if not (OperatingSystem.IsWindows ()) then
            for file in [ "build.sh"; ".githooks/pre-commit" ] do
                File.SetUnixFileMode (
                    path file,
                    UnixFileMode.UserRead
                    ||| UnixFileMode.UserExecute
                    ||| UnixFileMode.UserWrite
                )

        local [ "init"; "--quiet" ]
        local [ "config"; "user.name"; "Hook Test" ]
        local [ "config"; "user.email"; "hook-test@example.invalid" ]
        write ".git/hooks/pre-push" "#!/bin/sh\nexit 0\n"

        let protectedHook =
            try
                setup dir
                false
            with e ->
                e.Message.Contains ("Existing hook files: pre-push")

        require protectedHook "Setup did not protect the pre-push hook."
        File.Delete (path ".git/hooks/pre-push")
        setup dir
        local [ "add"; ".editorconfig"; ".gitattributes"; ".config/dotnet-tools.json" ]
        commit "non-F# commit passes" true ""
        write "Sample.fs" good
        add "Sample.fs"
        write "Sample.fs" bad
        commit "formatted index passes despite unformatted working tree" true ""
        require (File.ReadAllText (path "Sample.fs") = bad) "Hook modified the working tree."
        add "Sample.fs"
        write "Sample.fs" good
        commit "unformatted index fails despite formatted working tree" false ""
        require ((git dir [ "show"; ":Sample.fs" ]).Contains("let value=1")) "Hook changed the index."
        local [ "restore"; "--staged"; "Sample.fs" ]
        write "Review.fs" "module Review\r\n\r\n//FOR-REVIEW remove me\r\nlet value = 1\r\n"
        add "Review.fs"
        commit "review comment fails" false "FOR-REVIEW"
        write "Review.fs" "module Review\r\n\r\nlet text = \"//FOR-REVIEW literal\"\r\n"
        add "Review.fs"
        commit "review marker in string passes" true ""
        write "whitespace.txt" "trailing  \n"
        add "whitespace.txt"
        commit "staged whitespace fails" false ""
        write "whitespace.txt" "clean\n"
        add "whitespace.txt"
        commit "corrected whitespace passes" true ""
        local [ "mv"; "Sample.fs"; "café name.fs" ]
        commit "renamed Unicode file passes" true ""
        local [ "rm"; "café name.fs" ]
        commit "deleted source passes" true ""
        write "Script.fsx" "//FOR-REVIEW remove me\r\nlet value = 1\r\n"
        add "Script.fsx"
        commit "review comments in scripts fail" false "FOR-REVIEW"
        write "Script.fsx" "let value = 1\r\n"
        add "Script.fsx"
        commit "corrected script passes" true ""
        write "Config.fs" "module Config\r\n\r\nlet answer () =\r\n    if true then\r\n        42\r\n    else\r\n        0\r\n"

        checkedRun dir "dotnet" [ "fantomas"; "Config.fs" ]
        |> ignore

        add "Config.fs"
        let config = File.ReadAllText (path ".editorconfig")
        write ".editorconfig" (config.Replace ("indent_size = 4", "indent_size = 2"))
        commit "formatter reads staged settings" true ""
        write ".editorconfig" config
        let manifest = File.ReadAllText (path ".config/dotnet-tools.json")
        use json = System.Text.Json.JsonDocument.Parse manifest

        let version =
            json.RootElement.GetProperty("tools").GetProperty("fantomas").GetProperty("version").GetString()

        write ".config/dotnet-tools.json" (manifest.Replace (version, "0.0.0"))
        write "Version.fs" "module Version\r\n\r\nlet value = 1\r\n"
        add "Version.fs"
        commit "formatter reads staged manifest" true ""
        write ".config/dotnet-tools.json" manifest
        Directory.CreateDirectory (path "dist") |> ignore
        write "dist/Review.fs" "module Dist\r\n\r\n//FOR-REVIEW remove me\r\nlet value = 1\r\n"
        add "dist/Review.fs"
        commit "staged sources under dist are checked" false "FOR-REVIEW"
    finally
        for file in scratch.EnumerateFiles ("*", SearchOption.AllDirectories) do
            if file.IsReadOnly then
                file.IsReadOnly <- false

        scratch.Delete true
