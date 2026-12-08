module Ranvier.BuildCli

open System
open System.IO
open System.Xml.Linq
open Ranvier.Build
open Ranvier.Build.Recipes
open Ranvier.Build.Tui

let root =
    let rec find (dir: DirectoryInfo) =
        if File.Exists (Path.Combine (dir.FullName, "Ranvier.slnx")) then
            dir.FullName
        elif isNull dir.Parent then
            failwith "Could not locate Ranvier.slnx."
        else
            find dir.Parent

    find (DirectoryInfo AppContext.BaseDirectory)

type Project =
    {
        Name: string
        Path: string
        RelativePath: string
    }

let perform action =
    Proc.ofAsync (async { return action () })

let nodeTool name arguments =
    if OperatingSystem.IsWindows () then
        Cmd.exec "cmd.exe" ("/d" :: "/c" :: (name + ".cmd") :: arguments)
    else
        Cmd.exec name arguments

module Spec =
    let projects =
        XDocument.Load(Path.Combine (root, "Ranvier.slnx")).Descendants(XName.Get "Project")
        |> Seq.map (fun project ->
            let path = project.Attribute(XName.Get "Path").Value

            {
                Name = Path.GetFileNameWithoutExtension path
                Path = Path.Combine (root, path)
                RelativePath = path
            })
        |> List.ofSeq

    let sourceProjects =
        projects
        |> List.filter _.RelativePath.StartsWith("src")

    /// The source projects in build order. Each tier references source projects of earlier tiers only; the first holds
    /// the projects that reference none.
    let sourceTiers =
        let fullPath (path: string) =
            System.IO.Path.GetFullPath (System.IO.Path.Combine (root, path))

        let sources =
            sourceProjects
            |> List.map (fun project -> fullPath project.Path)
            |> Set.ofList

        let references (project: string) =
            let directory = System.IO.Path.GetDirectoryName project

            System.Text.RegularExpressions.Regex.Matches (System.IO.File.ReadAllText project, "<ProjectReference Include=\"([^\"]+)\"")
            |> Seq.map (fun found -> fullPath (System.IO.Path.Combine (directory, found.Groups[1].Value.Replace('\\', '/'))))
            |> Seq.filter sources.Contains
            |> List.ofSeq

        let rec depth (project: string) : int =
            match references project with
            | [] -> 0
            | referenced -> 1 + (referenced |> List.map depth |> List.max)

        sourceProjects
        |> List.groupBy (fun project -> depth (fullPath project.Path))
        |> List.sortBy fst
        |> List.map snd

    /// The source projects that pack: every one except those with `<IsPackable>false</IsPackable>`.
    let packableProjects =
        sourceProjects
        |> List.filter (fun project -> not ((System.IO.File.ReadAllText project.Path).Contains "<IsPackable>false</IsPackable>"))

    let testProjects =
        projects
        |> List.filter _.RelativePath.StartsWith("tests")
        |> List.filter (fun project ->
            not ((System.IO.File.ReadAllText project.Path).Contains "<RanvierIntegrationTest>true</RanvierIntegrationTest>"))

    /// The signal map model reads the trace log, so its tests compile only in a traced build.
    let mapsTests = "docs/maps/tests"

    /// The projects `analyze` checks, by group; each type-checks under the analyzers CLI. Fable-only projects are left
    /// out, and so is examples/Ranvier.FuncUI.Workload/Workload.fsproj, which references a FuncUI checkout through
    /// $(FuncUIRoot). The `library` group also runs the traced pass over src/Ranvier.
    let analyzedGroups =
        [
            "library",
            [
                "src/Ranvier/Ranvier.fsproj"
                "src/Ranvier.Query/Ranvier.Query.fsproj"
                "src/Ranvier.Elmish/Ranvier.Elmish.fsproj"
                "src/Ranvier.Wire/Ranvier.Wire.fsproj"
                "src/Ranvier.Dom/Ranvier.Dom.fsproj"
                "tests/MutationObservation/Shared.fsproj"
                "tests/Ranvier.Tests/Ranvier.Tests.fsproj"
                "tests/Ranvier.Wire.Tests/Ranvier.Wire.Tests.fsproj"
            ]
            "examples",
            [
                "examples/Ranvier.Query.Dictionary/Ranvier.Query.Dictionary.fsproj"
                "examples/Ranvier.FuncUI.Workload/Workload.Model.fsproj"
            ]
        ]

    /// The ranvier-org/Ranvier.View.NET checkout: `RanvierViewRoot` when set, else a sibling of this repository.
    let viewsRoot =
        match System.Environment.GetEnvironmentVariable "RanvierViewRoot" with
        | null
        | "" -> System.IO.Path.Combine (root, "../Ranvier.View")
        | root -> root
        |> System.IO.Path.GetFullPath

    /// The analyzers built in the Ranvier.View checkout, which `analyze` runs.
    let analyzersProject =
        System.IO.Path.Combine (viewsRoot, "tools/Ranvier.Analyzers/Ranvier.Analyzers.fsproj")

    let analyzersDirectory =
        System.IO.Path.Combine (System.IO.Path.GetDirectoryName analyzersProject, "bin/Release/net10.0")

    /// The Playground of the Ranvier.View checkout, which runs the trace report's Chromium rows.
    let playground =
        System.IO.Path.Combine (viewsRoot, "examples/Fable.Ranvier.Playground")

    let packageDir = Path.Combine (root, "bin")

    let sourceProjectsMap =
        sourceProjects
        |> List.map (fun p -> p.Name.Replace('.', '-').ToLowerInvariant(), p)
        |> Map.ofList

module Options =
    let config = Dotnet.Opts.configuration

    let quick =
        Opt.flag "--quick"
        |> Opt.alias "-q"
        |> Opt.description "Skips installs and restores"

    let format =
        Opt.flag "--format"
        |> Opt.alias "-f"
        |> Opt.description "Formats the source files prior to building/testing/publishing"

    let dryFormat =
        Opt.flag "--dry-format"
        |> Opt.description "Checks if the source files require formatting"

    let skipTests =
        Opt.flag "--skip-tests"
        |> Opt.description "Skips running the test suite"

    let watch =
        Opt.flag "--watch"
        |> Opt.description "Runs the operation in watch mode"

    let npmCleanInstall =
        Opt.flag "--clean-install"
        |> Opt.alias "--ci"
        |> Opt.description "Runs npm install with --ci"

    let dryPublish =
        Opt.flag "--dry-publish"
        |> Opt.description "Lists the packages publish would push, and pushes none"

    let apiKey =
        Cohort.Opts.nugetApiKey
        |> Opt.alias "--api-key"
        |> Opt.alias "-k"

    let analyzeGroups =
        Opt.strings "--group"
        |> Opt.validate (fun names ->
            if
                names
                |> List.forall (fun name ->
                    Spec.analyzedGroups
                    |> List.exists (fst >> (=) name))
            then
                Ok ()
            else
                Error "Unknown analyzer group")
        |> Opt.description "The analyzed project groups; every group when omitted"

    let analyzeBuild =
        Opt.flag "--build"
        |> Opt.description "Builds the analyzed projects first"

    let projects =
        Opt.strings "--project"
        |> Opt.alias "-p"
        |> Opt.validate (fun names ->
            if
                names
                |> List.forall (fun name -> Map.containsKey name Spec.sourceProjectsMap)
            then
                Ok ()
            else
                Error "Unknown source project")
        |> Input.map (List.map (fun name -> Spec.sourceProjectsMap[name].Path))

module Stages =
    let restoreTools names =
        input {
            let! quick = Options.quick

            return
                stage "restore tools" {
                    when' (not quick)
                    perform (fun () -> Tools.restore root names)
                }
        }

    let restore =
        input {
            let! quick = Options.quick

            return
                stage "restore" {
                    workdir root
                    when' (not quick)
                    // A fresh SDK creates the NuGet migration mutex on its first invocation.
                    stage "restore solution" { cmd $"dotnet restore Ranvier.slnx" }
                    stage "restore tools" { perform (fun () -> Tools.restore root []) }
                }
        }

    let clean =
        input {
            let! quick = Options.quick

            return
                stage "clean" {
                    when' (not quick)

                    perform (fun () ->
                        let rec cleanBins parent =
                            for directory in Directory.EnumerateDirectories parent do
                                let name = Path.GetFileName directory

                                if not ((File.GetAttributes directory).HasFlag FileAttributes.ReparsePoint) then
                                    match name with
                                    | ".git"
                                    | "node_modules"
                                    | ".artifacts" -> ()
                                    | "bin" when parent <> root -> Directory.Delete (directory, true)
                                    | _ -> cleanBins directory

                        cleanBins root
                        let temp = Path.Combine (root, "temp")

                        if
                            Directory.Exists temp
                            && not ((File.GetAttributes temp).HasFlag FileAttributes.ReparsePoint)
                        then
                            Directory.Delete (temp, true))
                }
        }

    let fableClean =
        input {
            let! quick = Options.quick

            return
                stage "fickl clean" {
                    when' (not quick)
                    workdir root
                    cmd $"dotnet fickl clean -e .fs.js --yes"
                }
        }

    let format (formatInput: Input<bool>) (dryRun: Input<bool>) =
        input {
            let! format = formatInput
            and! dryRun = dryRun
            and! tracked = Opt.flag "--tracked"

            return
                stage "format" {
                    when' (format || dryRun)

                    perform (fun () ->
                        let info =
                            Diagnostics.ProcessStartInfo ("git", WorkingDirectory = root, RedirectStandardOutput = true, UseShellExecute = false)

                        let arguments =
                            [ "ls-files"; "-z"; "--cached" ]
                            @ (if tracked then [] else [ "--others"; "--exclude-standard" ])
                            @ [
                                "--"
                                "*.fs"
                                ":(exclude)src/Ranvier.Wire/Vendor/**"
                                ":(exclude).artifacts/**"
                            ]

                        for argument in arguments do
                            info.ArgumentList.Add argument

                        use git = Diagnostics.Process.Start info
                        let files = git.StandardOutput.ReadToEnd ()
                        git.WaitForExit ()

                        if git.ExitCode <> 0 then
                            failwith "Unable to list repository sources for Fantomas."

                        let targets =
                            files.Split (char 0, StringSplitOptions.RemoveEmptyEntries)
                            |> Array.filter (fun path ->
                                File.Exists (Path.Combine (root, path))
                                && (tracked
                                    || Path.GetFileName path <> "AssemblyInfo.fs"))

                        let batches = ResizeArray<ResizeArray<string>>()
                        let mutable size = 0

                        for target in targets do
                            let length = target.Length + 3

                            if
                                batches.Count = 0
                                || size + length > Dotnet.DefaultBatchMaxChars
                            then
                                batches.Add (ResizeArray ())
                                size <- 0

                            batches[batches.Count - 1].Add target
                            size <- size + length

                        for batch in batches do
                            let info =
                                Diagnostics.ProcessStartInfo ("dotnet", WorkingDirectory = root, UseShellExecute = false)

                            for arg in
                                [ "fantomas" ]
                                @ List.ofSeq batch
                                @ (if dryRun then [ "--check" ] else []) do
                                info.ArgumentList.Add arg

                            use child = Diagnostics.Process.Start info
                            child.WaitForExit ()

                            if child.ExitCode <> 0 then
                                failwith "Fantomas failed.")
                }
        }

    let build =
        input {
            let! config = Options.config

            // The core builds once, first; each later tier then builds in parallel against the outputs of the tiers before it.
            let core, packages =
                match Spec.sourceTiers with
                | core :: packages -> core, packages
                | [] -> [], []

            return
                stage "build" {
                    quiet

                    for { Name = name; Path = project } in core do
                        stage $"build {name}" { cmd $"dotnet build {project} -c {config} -v q" }

                    for tier, projects in List.indexed packages do
                        stage ("build packages, tier " + (tier + 1).ToString()) {
                            parallel' Environment.ProcessorCount

                            for { Name = name; Path = project } in projects do
                                stage $"build {name}" { cmd $"dotnet build {project} -c {config} -v q --no-dependencies" }
                        }
                }
        }

    let compile =
        input {
            let! watch = Options.watch
            and! projects = Options.projects
            and! config = Options.config

            let projects =
                if List.isEmpty projects then
                    Spec.sourceProjects |> List.map _.Path
                else
                    projects

            return
                stage "compile" {
                    quiet

                    if watch then
                        for project in projects do
                            stage "watch" { cmd $"dotnet fickl watch {project} -e .fs.js -c {config} -o output -s --optimize" }
                    else
                        for project in projects do
                            stage $"compile {project}" { cmd $"dotnet fickl {project} -e .fs.js -c {config} --noCache -o output" }
                }
        }

    let pack =
        input {
            let! projects = Options.projects
            and! config = Options.config

            return
                stage "pack" {
                    quiet

                    projects
                    |> function
                        | [] -> Spec.packableProjects |> List.map _.Path
                        | projects -> projects
                    |> List.map (fun project ->
                        stage $"pack {project}" { cmd $"dotnet pack {project} -c {config} -v q --no-build --no-restore -o {Spec.packageDir}" })
                }
        }

    /// Packs each source project again as its `.Traced` package: the same assemblies built with RanvierTrace=true.
    /// Runs after `pack`, since both builds share one output directory.
    let packTraced =
        input {
            let! projects = Options.projects
            and! config = Options.config
            and! skipTests = Options.skipTests

            return
                stage "pack traced" {

                    stage "test traced" {
                        when' (not skipTests)

                        for { Name = name; Path = path } in Spec.testProjects do
                            stage $"test traced {name}" { cmd $"dotnet test {path} -c {config} -p:RanvierTrace=true -v q" }

                        stage "test traced Ranvier.Docs.Maps.Tests" { cmd $"dotnet test {Spec.mapsTests} -c {config} -p:RanvierTrace=true -v q" }
                    }

                    projects
                    |> function
                        | [] -> Spec.packableProjects |> List.map _.Path
                        | projects -> projects
                    |> List.map (fun project ->
                        stage $"pack traced {project}" { cmd $"dotnet pack {project} -c {config} -p:RanvierTrace=true -v q -o {Spec.packageDir}" })
                }
        }

    /// Pushes the packages of the output directory whose dependencies all resolve on nuget.org, on a source nuget.config
    /// maps to them, or in the same push, with the key masked
    /// in every printed form of the step, then fails naming each package it held back.
    /// `--dry-publish` lists the packages and what a push would accept or refuse, fails when there are none, and pushes
    /// nothing, whatever key is set. Without a key or `--dry-publish`, the stage is inactive and fails the pipeline.
    let publish =
        input {
            let! apiKey = Options.apiKey
            and! dryPublish = Options.dryPublish

            let directory = Spec.packageDir
            let packages = System.IO.Path.Combine (directory, "*.nupkg")
            // The packages .github/scripts/feed.cjs refuses: a dependency resolves on no applicable feed and not in this push.
            let refused = System.IO.Path.Combine (directory, "refused")

            return
                stage "publish" {
                    quiet
                    failIfSkipped
                    when' (dryPublish || apiKey.IsSome)

                    if dryPublish then
                        stage "dry publish" {
                            perform (fun () ->
                                let files =
                                    System.IO.Directory.GetFiles (directory, "*.nupkg")
                                    |> Array.sort

                                if Array.isEmpty files then
                                    failwith $"No package matches {packages}."

                                for file in files do
                                    Console.WriteLine $"Packed {System.IO.Path.GetFileName file}")

                            cmd $"node .github/scripts/feed.cjs {directory} --dry"
                        }
                    else
                        whenSome apiKey (fun key ->
                            stage "push" {
                                perform (fun () ->
                                    if System.IO.Directory.Exists refused then
                                        System.IO.Directory.Delete (refused, true))

                                cmd $"node .github/scripts/feed.cjs {directory} --refuse {refused}"

                                id (
                                    cmd $"dotnet nuget push {packages} -s https://api.nuget.org/v3/index.json --skip-duplicate"
                                    |> Cmd.secretOpt "-k" (Some key)
                                )

                                perform (fun () ->
                                    let held =
                                        if System.IO.Directory.Exists refused then
                                            System.IO.Directory.GetFiles (refused, "*.nupkg")
                                            |> Array.map System.IO.Path.GetFileName
                                        else
                                            [||]

                                    if not (Array.isEmpty held) then
                                        failwith $"""Not pushed, a dependency is missing from every applicable feed: {String.concat ", " held}""")
                            })
                }
        }

    let runTests =
        input {
            let! config = Options.config
            and! skipTests = Options.skipTests

            return
                stage "run tests" {
                    quiet
                    when' (not skipTests)

                    for { Name = name; Path = path } in Spec.testProjects do
                        stage $"run {name}" { cmd $"dotnet test {path} -c {config} -v q" }

                    stage "run shared mutation observation" { cmd $"dotnet run --project tests/MutationObservation/Shared.fsproj -c {config}" }
                }
        }

    /// Rebuilds Ranvier traced into the output directory the untraced pack reads; it must not run between `build` and `pack`.
    let runMapsTests =
        input {
            let! config = Options.config
            and! skipTests = Options.skipTests

            return
                stage "run Ranvier.Docs.Maps.Tests" {
                    quiet
                    when' (not skipTests)
                    cmd $"dotnet test {Spec.mapsTests} -c {config} -p:RanvierTrace=true -v q"
                }
        }

    let testFable =
        input {
            let! quick = Options.quick
            and! cleanInstall = Options.npmCleanInstall

            return
                stage "test fable" {
                    workdir root

                    stage "npm install" {
                        quiet
                        when' (not quick)

                        if cleanInstall then
                            nodeTool "npm" [ "ci" ]
                        else
                            nodeTool "npm" [ "install" ]
                    }

                    stage "compile tests" { cmd $"dotnet fickl fable/Ranvier.Tests.Fable -e .fs.js -o dist/tests -c Release" }
                    // RanvierTrace compiles the trace log into the Release build.
                    stage "compile traced tests" {
                        env "RanvierTrace" "true"
                        cmd $"dotnet fickl fable/Ranvier.Tests.Fable -e .fs.js -o dist/tests-traced -c Release"
                    }

                    stage "run and report" { cmd $"node fable/Ranvier.Tests.Fable/Report.mjs" }

                    stage "install mutation browser fixture" {
                        when' (not quick)
                        nodeTool "npm" [ "ci"; "--prefix"; "tests/MutationObservation" ]

                        nodeTool
                            "npx"
                            [
                                "--prefix"
                                "tests/MutationObservation"
                                "playwright"
                                "install"
                                "--with-deps"
                                "chromium"
                            ]
                    }

                    stage "compile mutation browser fixture" {
                        cmd $"dotnet fickl tests/MutationObservation/Browser.fsproj -c Release --noCache -o artifacts/mutation-browser"
                    }

                    stage "run mutation browser fixture" { cmd $"node tests/MutationObservation/run-browser.mjs artifacts/mutation-browser" }
                }
        }

    let generateDocs =
        input {
            let! watch = Options.watch

            and! hotReload =
                Opt.flag "--hot-reload"
                |> Opt.description "Runs dotnet in 'watch' mode. Changes to the doc setup will cause the server to restart."

            return
                stage "docs" {
                    stage "literate dependencies" {
                        cmd $"dotnet build docs/maps/Ranvier.Docs.Maps.fsproj -c Debug -p:RanvierTrace=true -v q"
                        cmd $"dotnet fsi --nologo docs/maps/tests/fixtures/literate.fsx"
                    }

                    stage "map expectations" {
                        cmd $"dotnet run --project docs/maps/validation/Generate.fsproj --"
                        env "RanvierTrace" "true"
                        cmd $"dotnet fickl docs/.nacara/map-validation/Checks.fsproj -o docs/.nacara/map-validation/out -e .mjs --noCache"
                        cmd $"node docs/.nacara/map-validation/out/Main.mjs"
                    }

                    stage "perf data" {
                        cmd $"git fetch origin perf-data"
                        cmd $"git worktree add --detach .docs-perf-data origin/perf-data"
                        cmd $"node .github/scripts/perf-site-data.cjs .docs-perf-data/runs docs/static/perf-data/index.json --repository ."
                        cmd $"git worktree remove --force .docs-perf-data"
                    }

                    id (
                        Cmd.exec "dotnet" []
                        |> Cmd.args (
                            if hotReload then
                                [ "watch"; "--no-hot-reload" ]
                            else
                                List.singleton "run"
                        )
                        |> Cmd.args [ "--project"; "docs/docs.fsproj"; "--" ]
                        |> Cmd.arg (if watch then "watch" else "build")
                    )
                }
        }

module private Analyze =
    /// The CLI arguments common to both runs: the built analyzers, every RAN code an error, and a SARIF report.
    let private flags (report: string) =
        [
            "--analyzers-path"
            Spec.analyzersDirectory
            "-c"
            "Release"
            "--fail-on-type-errors"
            "--treat-as-error"
            "RAN*"
            "--code-root"
            "."
            "--report"
            report
        ]

    /// Builds the analyzers, then runs them over the projects of the chosen `Spec.analyzedGroups` with every RAN code an
    /// error, writing a SARIF report per project to artifacts/analyzers. With `--build` the stage builds the analyzed
    /// projects first; without it, the solution must be built already.
    let stage =
        input {
            let! groups = Options.analyzeGroups
            and! build = Options.analyzeBuild

            let chosen =
                Spec.analyzedGroups
                |> List.filter (fun (name, _) -> List.isEmpty groups || List.contains name groups)

            return
                stage "analyze" {
                    stage "build analyzers" { cmd $"dotnet build {Spec.analyzersProject} -c Release -v q" }

                    // The CLI reads a project's references from its build outputs.
                    for name, projects in chosen do
                        // One parallel build of the group, through a solution of its projects.
                        if build then
                            stage $"build the {name} projects" {
                                id (
                                    Cmd.exec
                                        "dotnet"
                                        [
                                            "new"
                                            "sln"
                                            "--format"
                                            "slnx"
                                            "--name"
                                            name
                                            "--output"
                                            "artifacts/analyzers/build"
                                            "--force"
                                        ]
                                )

                                id (
                                    Cmd.exec
                                        "dotnet"
                                        ([ "sln"; $"artifacts/analyzers/build/{name}.slnx"; "add" ]
                                         @ projects)
                                )

                                id (
                                    Cmd.exec
                                        "dotnet"
                                        [
                                            "build"
                                            $"artifacts/analyzers/build/{name}.slnx"
                                            "-c"
                                            "Release"
                                            "-m"
                                            "-v"
                                            "q"
                                        ]
                                )
                            }
                        elif name = "examples" then
                            stage "build projects outside the solution" {
                                cmd $"dotnet build examples/Ranvier.Query.Dictionary/Ranvier.Query.Dictionary.fsproj -c Release -v q"
                            }

                        stage $"run analyzers over the {name} projects" {
                            perform (fun () ->
                                System.IO.Directory.CreateDirectory "artifacts/analyzers"
                                |> ignore)

                            perform (fun () ->
                                System.IO.File.Delete $"artifacts/analyzers/ranvier-{name}.sarif"

                                System.IO.Directory.EnumerateFiles ("artifacts/analyzers", $"ranvier-{name}-*.sarif")
                                |> Seq.iter System.IO.File.Delete)

                            // A shared analyzer process can apply one project's compiler flags to another project.
                            for project in projects do
                                stage $"analyze {project}" {
                                    id (
                                        Cmd.exec
                                            "dotnet"
                                            ([
                                                "fsharp-analyzers"
                                                "--project"
                                                project
                                                "--exclude-files"
                                                "**/Generated/**"
                                             ]
                                             @ flags $"artifacts/analyzers/ranvier-{name}-{System.IO.Path.GetFileNameWithoutExtension project}.sarif")
                                    )
                                }
                        }

                        // Checks the library again with RanvierTrace=true, the configuration of the docs precompile:
                        // the [<Conditional("RANVIER_TRACE")>] Tracer calls are in the typed tree only then.
                        if name = "library" then
                            stage "run analyzers over the traced library" {
                                id (
                                    Cmd.exec
                                        "dotnet"
                                        ([
                                            "fsharp-analyzers"
                                            "--project"
                                            "src/Ranvier/Ranvier.fsproj"
                                            "--property"
                                            "RanvierTrace=true"
                                         ]
                                         @ flags "artifacts/analyzers/ranvier-traced.sarif")
                                )
                            }
                }
        }

module private Perf =
    open System
    open System.IO
    open System.Text.Json

    let private argument name description =
        Arg.string name |> Arg.description description

    let private absolute path =
        Path.GetFullPath (path, root)

    let private combine path leaf =
        Path.Combine (path, leaf)

    let private args files =
        files
        |> List.collect (fun file -> [ "--ab"; absolute file ])

    let private git arguments =
        Cmd.exec "git" arguments

    let private dotnet arguments =
        Cmd.exec "dotnet" arguments

    let private effect action =
        Proc.ofAsync (async { return action () })

    let private require condition message =
        if not condition then
            failwith message

    let private gitOutput (arguments: string list) =
        let info =
            Diagnostics.ProcessStartInfo (
                "git",
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            )

        for argument in arguments do
            info.ArgumentList.Add argument

        use git = Diagnostics.Process.Start info
        let output = git.StandardOutput.ReadToEnd ()
        git.WaitForExit ()
        require (git.ExitCode = 0) ("git " + String.concat " " arguments + " failed")
        output

    /// <summary>The <c>--package Name=Version</c> arguments for each <c>src</c> project that declares a <c>&lt;Version&gt;</c> at the revision.</summary>
    let private packageArguments sha =
        gitOutput [ "ls-tree"; "-r"; "--name-only"; sha; "--"; "src" ]
        |> fun listing ->
            listing.Split (
                '\n',
                StringSplitOptions.RemoveEmptyEntries
                ||| StringSplitOptions.TrimEntries
            )
        |> Array.filter (fun file -> file.EndsWith (".fsproj", StringComparison.Ordinal))
        |> Array.choose (fun file ->
            let version =
                Text.RegularExpressions.Regex.Match (gitOutput [ "show"; sha + ":" + file ], @"<Version>\s*([^<\s]+)\s*</Version>")

            if version.Success then
                Some (
                    Path.GetFileNameWithoutExtension file
                    + "="
                    + version.Groups[1].Value
                )
            else
                None)
        |> Array.toList
        |> List.collect (fun entry -> [ "--package"; entry ])

    let private readJson file =
        JsonDocument.Parse (File.ReadAllText file)

    let private writeVersions output indented (write: Utf8JsonWriter -> unit) =
        use stream = File.Create (combine output "versions.json")
        use writer = new Utf8JsonWriter (stream, JsonWriterOptions (Indented = indented))
        writer.WriteStartObject ()
        write writer
        writer.WriteEndObject ()
        writer.Flush ()

    /// <summary>The libraries the counter bench measures against Ranvier, on .NET and under Fable.</summary>
    let private comparators =
        [
            "FSharp.Data.Adaptive"
            "R3"
            "System.Reactive"
            "SignalsDotnet"
            "DynamicData"
            "Fable.Ripple"
        ]

    /// <summary>The npm packages the Fable counters harness measures, each with the comparator name runs label it by.</summary>
    let private npmComparators = [ "@solidjs/signals", "Solid" ]

    /// <summary>
    /// Writes <c>package.json</c> into <c>fable</c>, the parent of the Fable builds: the harness manifest
    /// <c>fable/Ranvier.Counters/package.json</c> of <c>source</c> when present, otherwise a manifest marking the builds
    /// as ES modules.
    /// </summary>
    let private fablePackage (source: string) (fable: string) =
        let manifest = combine source "fable/Ranvier.Counters/package.json"
        Directory.CreateDirectory fable |> ignore

        if File.Exists manifest then
            File.Copy (manifest, combine fable "package.json", true)
        else
            File.WriteAllText (combine fable "package.json", "{\"type\":\"module\"}")

    /// <summary>Installs the newest release of each npm package the <c>package.json</c> in <c>fable</c> names.</summary>
    let private npmInstall (fable: string) =
        stage "fable packages" {
            workdir fable

            id (
                nodeTool
                    "npm"
                    [
                        "install"
                        "--no-package-lock"
                        "--ignore-scripts"
                        "--no-audit"
                        "--no-fund"
                    ]
            )
        }

    /// <summary>
    /// The restored version of each comparator present in a side's builds: .NET packages from the worker's
    /// <c>deps.json</c>, Fable packages from the <c>fable_modules</c> folders of the plain Fable build, npm packages
    /// from <c>fable/node_modules</c>.
    /// </summary>
    let private comparatorVersions output =
        use deps = readJson (combine output "worker/Ranvier.Counters.deps.json")

        let dotnet =
            deps.RootElement.GetProperty("libraries").EnumerateObject()
            |> Seq.map (fun library -> library.Name.Split ('/', 2))
            |> Seq.choose (function
                | [| name; version |] when List.contains name comparators -> Some (name, version)
                | _ -> None)
            |> Seq.toList

        let modules = combine output "fable/plain/fable_modules"

        let fable =
            if Directory.Exists modules then
                Directory.GetDirectories modules
                |> Array.choose (fun dir ->
                    let m =
                        Text.RegularExpressions.Regex.Match (Path.GetFileName dir, @"^(.+?)\.(\d.*)$")

                    if
                        m.Success
                        && List.contains m.Groups[1].Value comparators
                    then
                        Some (m.Groups[1].Value, m.Groups[2].Value)
                    else
                        None)
                |> Array.toList
            else
                []

        let npm =
            npmComparators
            |> List.choose (fun (package, name) ->
                let manifest = combine output ("fable/node_modules/" + package + "/package.json")

                if File.Exists manifest then
                    use json = readJson manifest
                    Some (name, json.RootElement.GetProperty("version").GetString())
                else
                    None)

        dict (dotnet @ fable @ npm)

    /// <summary>
    /// The F#-to-JavaScript compiler command and version a revision's tool manifest declares: <c>fickl</c> when the
    /// manifest has it, otherwise <c>fable</c> (revisions before the switch to Fickl).
    /// </summary>
    let private compilerTool source =
        use manifest = readJson (combine source ".config/dotnet-tools.json")
        let tools = manifest.RootElement.GetProperty "tools"
        let mutable entry = Unchecked.defaultof<JsonElement>

        let command =
            if tools.TryGetProperty ("fickl", &entry) then
                "fickl"
            else
                entry <- tools.GetProperty "fable"
                "fable"

        command, entry.GetProperty("version").GetString()

    let private tool output =
        combine output "../head/worker/Ranvier.Counters.dll"
        |> Path.GetFullPath

    let build =
        input {
            let! reference = argument "REF" "Git revision to build"
            and! directory = argument "DIR" "Fresh output directory for the worktree and builds"
            let output = absolute directory
            let source = combine output "src"

            return
                stage "perf build" {
                    perform (fun () ->
                        require (not (Directory.Exists source)) "Perf source directory already exists; choose a fresh output directory."
                        Directory.CreateDirectory output |> ignore)

                    id (git [ "worktree"; "add"; "--detach"; source; reference ])

                    stage "side tools" {
                        workdir source
                        id (dotnet [ "tool"; "restore" ])
                    }

                    for counters, folder in [ true, "counters-worker"; false, "worker" ] do
                        stage folder {
                            workdir source

                            id (
                                dotnet
                                    [
                                        "build"
                                        combine source "bench/Ranvier.Counters"
                                        "-c"
                                        "Release"
                                        "-p:RanvierTrace=false"
                                        "-p:RanvierCounters=" + string counters
                                        "-o"
                                        combine output folder
                                    ]
                            )
                        }

                    for counters, folder in [ false, "plain"; true, "counters" ] do
                        stage ("fable " + folder) {
                            workdir source
                            env "RanvierCounters" (string counters)
                            env "RanvierTrace" "false"

                            id (
                                effect (fun () -> compilerTool source)
                                |> Proc.bind (fun (command, _) ->
                                    Proc.run (
                                        dotnet
                                            [
                                                command
                                                "fable/Ranvier.Counters"
                                                "-e"
                                                ".fs.js"
                                                "-o"
                                                combine output ("fable/" + folder)
                                                "--noCache"
                                                "--configuration"
                                                "Release"
                                            ]
                                    ))
                            )
                        }

                    stage "fable manifest" { perform (fun () -> fablePackage source (combine output "fable")) }
                    npmInstall (combine output "fable")

                    stage "portable build metadata" {
                        workdir source

                        id (
                            effect (fun () -> compilerTool source)
                            |> Proc.bind (fun (command, version) ->
                                Proc.raw (dotnet [ command; "--help" ])
                                |> Proc.map (fun help -> version, help))
                            |> Proc.bind (fun (manifestVersion, help) ->
                                effect (fun () ->
                                    let compiler =
                                        help.Stdout.Split ('\n')
                                        |> Array.tryFind (fun line -> line.Contains "F# to JavaScript compiler")
                                        |> Option.map (fun line ->
                                            let plain = Text.RegularExpressions.Regex.Replace (line, "\u001b\\[[0-9;]*m", "")
                                            plain.Substring(0, plain.IndexOf ':').Trim())
                                        |> Option.defaultValue ""

                                    require (compiler.Contains manifestVersion) "Resolved Fable compiler differs from the side's tool manifest."

                                    let libraryVersions =
                                        Directory.GetFiles (combine output "fable/plain", "package.json", SearchOption.AllDirectories)
                                        |> Array.choose (fun file ->
                                            use package = readJson file
                                            let mutable name = Unchecked.defaultof<JsonElement>

                                            if
                                                package.RootElement.TryGetProperty ("name", &name)
                                                && name.GetString () = "@fable-org/fable-library-js"
                                            then
                                                Some (package.RootElement.GetProperty("version").GetString())
                                            else
                                                None)
                                        |> Array.distinct

                                    require (libraryVersions.Length = 1) "Expected one generated fable-library version."
                                    use runtime = readJson (combine output "worker/Ranvier.Counters.runtimeconfig.json")

                                    let framework =
                                        runtime.RootElement.GetProperty("runtimeOptions").GetProperty("framework")

                                    let target = Version.Parse (framework.GetProperty("version").GetString())

                                    require
                                        (framework.GetProperty("name").GetString() = "Microsoft.NETCore.App"
                                         && target.Major = Environment.Version.Major
                                         && target.Minor = Environment.Version.Minor)
                                        "Worker runtime differs from build host; cannot label its actual runtime."

                                    writeVersions output false (fun writer ->
                                        writer.WriteString ("Dotnet", Environment.Version.ToString ())
                                        writer.WriteString ("Fable", compiler)
                                        writer.WriteString ("FableLibrary", libraryVersions[0])
                                        writer.WriteStartObject ("Comparators")

                                        for KeyValue (name, version) in comparatorVersions output do
                                            writer.WriteString (name, version)

                                        writer.WriteEndObject ())))
                        )
                    }
                }
        }

    /// <summary>The first line a process writes to standard output, trimmed.</summary>
    let private firstLine (command: string) (arguments: string list) =
        let info =
            Diagnostics.ProcessStartInfo (
                command,
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            )

        for argument in arguments do
            info.ArgumentList.Add argument

        use child = Diagnostics.Process.Start info
        let output = child.StandardOutput.ReadToEnd ()
        child.WaitForExit ()

        require
            (child.ExitCode = 0)
            (command
             + " "
             + String.concat " " arguments
             + " failed")

        let lines = output.Split '\n'
        lines[0].Trim()

    /// <summary>The processor's model name, or an empty string when the OS reports none.</summary>
    let private cpuName () =
        if OperatingSystem.IsWindows () then
            Environment.GetEnvironmentVariable "PROCESSOR_IDENTIFIER"
        elif OperatingSystem.IsLinux () then
            File.ReadAllLines "/proc/cpuinfo"
            |> Array.tryFind (fun line -> line.StartsWith "model name")
            |> Option.map (fun line -> line.Substring(line.IndexOf ':' + 1).Trim())
            |> Option.defaultValue ""
        elif OperatingSystem.IsMacOS () then
            firstLine "sysctl" [ "-n"; "machdep.cpu.brand_string" ]
        else
            ""

    let private variants = [ false, "untraced"; true, "traced" ]

    /// <summary>
    /// Builds the counter bench and its Fable harness untraced and traced, runs the counter scenarios and the trace
    /// growth probe of both on .NET and Node.js, runs the Playground's keyed-row harness on an untraced and a traced
    /// Chromium bundle, runs the BenchmarkDotNet <c>Trace</c> category, and writes <c>versions.json</c> and
    /// <c>report.md</c> into OUT.
    /// </summary>
    let trace =
        input {
            let! directory =
                argument "OUT" "Fresh output directory for the builds, measurements and report"

            and! short =
                Opt.flag "--short"
                |> Opt.description "Runs BenchmarkDotNet's short job and one Chromium process: a smoke run, not a baseline"

            and! noChromium =
                Opt.flag "--no-chromium"
                |> Opt.description "Skips the Chromium keyed-row runs"

            let output = absolute directory

            let playground = Spec.playground

            let chromiumModes = "--modes=ranvier,ranvier-sugar"

            let chromiumRuns =
                if short then
                    [ "--processes=1"; "--rounds=5" ]
                else
                    [ "--processes=3"; "--rounds=15" ]

            let worker variant =
                combine output ("dotnet/" + variant + "/Ranvier.Counters.dll")

            let fable variant =
                combine output ("fable/" + variant)

            let pmc = if OperatingSystem.IsLinux () then [] else [ "--no-pmc" ]
            let shortJob = if short then [ "--short" ] else []
            let job = if short then "short" else "default"

            return
                stage "perf trace" {
                    workdir root

                    perform (fun () ->
                        require
                            (not (Directory.Exists output)
                             || Array.isEmpty (Directory.GetFileSystemEntries output))
                            "The perf trace output directory is not empty; choose a fresh one."

                        Directory.CreateDirectory output |> ignore)

                    id (dotnet [ "tool"; "restore" ])

                    for traced, variant in variants do
                        stage ("dotnet " + variant) {
                            id (
                                dotnet
                                    [
                                        "build"
                                        "bench/Ranvier.Counters"
                                        "-c"
                                        "Release"
                                        "-p:RanvierTrace="
                                        + (string traced).ToLowerInvariant()
                                        "-p:RanvierCounters=false"
                                        "-o"
                                        combine output ("dotnet/" + variant)
                                    ]
                            )
                        }

                        stage ("fable " + variant) {
                            env "RanvierCounters" "false"
                            env "RanvierTrace" ((string traced).ToLowerInvariant())

                            id (
                                effect (fun () -> compilerTool root)
                                |> Proc.bind (fun (command, _) ->
                                    Proc.run (
                                        dotnet
                                            [
                                                command
                                                "fable/Ranvier.Counters"
                                                "-e"
                                                ".fs.js"
                                                "-o"
                                                combine (fable variant) "plain"
                                                "--noCache"
                                                "--configuration"
                                                "Release"
                                            ]
                                    ))
                            )
                        }

                    stage "fable package" { perform (fun () -> fablePackage root (combine output "fable")) }
                    npmInstall (combine output "fable")

                    for _, variant in variants do
                        stage ("counters " + variant) {
                            id (
                                dotnet (
                                    [
                                        worker variant
                                        "--fable"
                                        fable variant
                                        "--out"
                                        combine output ("counters/" + variant)
                                    ]
                                    @ pmc
                                )
                            )
                        }

                        stage ("growth " + variant) {
                            perform (fun () ->
                                Directory.CreateDirectory (combine output "growth")
                                |> ignore)

                            id (
                                dotnet
                                    [
                                        worker variant
                                        "trace-growth"
                                        "--out"
                                        combine output ("growth/dotnet-" + variant + ".json")
                                    ]
                            )

                            id (
                                Cmd.exec
                                    "node"
                                    [
                                        "--expose-gc"
                                        "--single-threaded"
                                        combine (fable variant) "plain/Main.fs.js"
                                        "--trace-growth"
                                        "--out"
                                        combine output ("growth/node-" + variant + ".json")
                                    ]
                            )
                        }

                    if
                        not noChromium
                        && System.IO.Directory.Exists playground
                    then
                        stage "chromium packages" {
                            workdir playground
                            nodeTool "npm" [ "ci" ]
                        }

                        // Each variant compiles the Playground's Fable output, so the keyed-heap bundle follows the
                        // keyed-rows build of the same variant.
                        for traced, variant in variants do
                            stage ("chromium " + variant) {
                                workdir playground
                                env "RanvierTrace" ((string traced).ToLowerInvariant())

                                id (
                                    Cmd.exec
                                        "node"
                                        ([
                                            "benchmarks/frameworks/keyed-rows.mjs"
                                            "--build"
                                            "--dist=generated-keyed-" + variant
                                            chromiumModes
                                            "--out=" + combine output "chromium"
                                            "--label=rows-" + variant
                                         ]
                                         @ chromiumRuns)
                                )

                                id (
                                    Cmd.exec
                                        "node"
                                        [
                                            "benchmarks/frameworks/keyed-heap.mjs"
                                            chromiumModes
                                            (if short then "--processes=1" else "--processes=2")
                                            "--out=" + combine output "chromium"
                                            "--label=heap-" + variant
                                        ]
                                )
                            }

                    stage "benchmarks" {
                        id (
                            dotnet (
                                [
                                    "run"
                                    "--project"
                                    "bench/Ranvier.Benchmarks"
                                    "-c"
                                    "Release"
                                    "--"
                                    "--anyCategories"
                                    "Trace"
                                    "--filter"
                                    "*"
                                    "--artifacts"
                                    combine output "benchmarks"
                                ]
                                @ shortJob
                            )
                        )
                    }

                    stage "versions" {
                        perform (fun () ->
                            let compiler, compilerVersion = compilerTool root

                            let fableLibrary =
                                Directory.GetFiles (fable "untraced", "package.json", SearchOption.AllDirectories)
                                |> Array.tryPick (fun file ->
                                    use package = readJson file
                                    let mutable name = Unchecked.defaultof<JsonElement>

                                    if
                                        package.RootElement.TryGetProperty ("name", &name)
                                        && name.GetString () = "@fable-org/fable-library-js"
                                    then
                                        Some (package.RootElement.GetProperty("version").GetString())
                                    else
                                        None)
                                |> Option.defaultValue ""

                            let revision = (gitOutput [ "rev-parse"; "HEAD" ]).Trim()

                            let dirty =
                                (gitOutput [ "status"; "--porcelain"; "--untracked-files=no" ]).Trim()
                                <> ""

                            writeVersions output true (fun writer ->
                                writer.WriteString ("Source", (if dirty then revision + "-dirty" else revision))
                                writer.WriteString ("Dotnet", Environment.Version.ToString ())
                                writer.WriteString ("Fable", compiler + " " + compilerVersion)
                                writer.WriteString ("FableLibrary", fableLibrary)
                                writer.WriteString ("Node", firstLine "node" [ "--version" ])
                                writer.WriteString ("OS", Runtime.InteropServices.RuntimeInformation.OSDescription)
                                writer.WriteString ("CPU", cpuName ())
                                writer.WriteNumber ("LogicalProcessors", Environment.ProcessorCount)
                                writer.WriteString ("BenchmarkJob", job)))
                    }

                    stage "report" { id (dotnet [ worker "untraced"; "trace-report"; "--dir"; output ]) }
                }
        }

    type Side = { Revision: string; Directory: string }

    let private side prefix description =
        input {
            let! revision =
                argument (prefix + "_SHA") ("Commit of the " + description + " build")

            and! folder = argument (prefix + "_DIR") ("perf build output of the " + description)

            return
                {
                    Revision = revision
                    Directory = folder
                }
        }

    let ab =
        input {
            let! leg = argument "LEG" "Measurement leg: arm64-counters or x64-timing"
            and! baseline = side "BASE" "base"
            and! head = side "HEAD" "head"
            and! output = argument "OUT" "File to write the measurements to"

            and! runtimes =
                Opt.strings "--runtime"
                |> Opt.validate (fun values ->
                    if List.forall (fun v -> List.contains v [ "node"; "node-jitless"; "dotnet" ]) values then
                        Ok ()
                    else
                        Error "Unknown runtime")
                |> Opt.description "The runtimes of the leg to measure; every runtime of the leg when omitted"

            return
                stage "perf alternating measurements" {
                    id (
                        dotnet (
                            [
                                combine (absolute head.Directory) "worker/Ranvier.Counters.dll"
                                "ab"
                                "--leg"
                                leg
                                "--base"
                                baseline.Revision
                                absolute baseline.Directory
                                "--head"
                                head.Revision
                                absolute head.Directory
                                "--out"
                                absolute output
                            ]
                            @ (runtimes
                               |> List.collect (fun runtime -> [ "--runtime"; runtime ]))
                        )
                    )
                }
        }

    let compare =
        input {
            let! baseSha = argument "BASE_SHA" "Base commit the measurements must name"
            and! headSha = argument "HEAD_SHA" "Head commit the measurements must name"

            and! label =
                argument "LABEL" "Whether the pull request carries the perf-accepted label: true or false"

            and! directory = argument "OUT" "Directory to write verdict.json and comment.md to"

            and! files =
                Arg.strings "AB"
                |> Arg.description "perf ab measurement files, one per leg"

            let output = absolute directory
            let verdictFile = combine output "verdict.json"

            return
                stage "performance verdict" {
                    perform (fun () ->
                        Directory.CreateDirectory output |> ignore

                        for file in [ verdictFile; combine output "comment.md" ] do
                            File.Delete file

                        require (not files.IsEmpty) "At least one AB artifact is required."

                        for file in files do
                            use artifact = readJson (absolute file)

                            require
                                (artifact.RootElement.GetProperty("Base").GetString() = baseSha
                                 && artifact.RootElement.GetProperty("Head").GetString() = headSha)
                                "AB artifact does not match requested immutable revisions.")

                    id (
                        git
                            [
                                "log"
                                "-z"
                                "--format=%B"
                                "--output=" + combine output "messages.bin"
                                baseSha + ".." + headSha
                                "--"
                            ]
                    )

                    id (
                        Proc.attempt (
                            dotnet (
                                [ tool output; "compare" ]
                                @ args files
                                @ [
                                    "--label"
                                    label
                                    "--messages"
                                    combine output "messages.bin"
                                    "--out"
                                    output
                                ]
                            )
                        )
                        |> Proc.bind (fun result ->
                            require (result.ExitCode = 0 || result.ExitCode = 1) ("Compare process failed: " + result.Stderr)

                            require
                                (File.Exists verdictFile
                                 && File.Exists (combine output "comment.md"))
                                ("Compare produced no fresh report: "
                                 + result.Stderr)

                            use report = readJson verdictFile
                            let acceptance = report.RootElement.GetProperty ("Acceptance")

                            let verdicts =
                                report.RootElement.GetProperty("Verdicts").EnumerateArray()
                                |> Seq.toArray

                            require (verdicts.Length = files.Length) "Verdict count differs from the measurement artifacts."

                            let failed =
                                acceptance.GetProperty("Unknown").GetArrayLength() > 0
                                || verdicts
                                   |> Array.exists (fun v -> v.GetProperty("Fails").GetBoolean())

                            require ((result.ExitCode = 1) = failed) "Compare exit code contradicts its fresh verdict."

                            let expectedLegs =
                                files
                                |> List.map (fun f -> use j = readJson (absolute f) in j.RootElement.GetProperty("Leg").GetString())
                                |> Set.ofList

                            require
                                (expectedLegs =
                                    (verdicts
                                     |> Array.map (fun v -> v.GetProperty("Leg").GetString())
                                     |> Set.ofArray))
                                "Unexpected verdict legs."

                            verdicts
                            |> Array.collect (fun v ->
                                v.GetProperty("Warnings").EnumerateArray()
                                |> Seq.map _.GetString()
                                |> Seq.toArray)
                            |> Array.map (fun warning ->
                                Proc.annotate
                                    { Annotation.warning warning with
                                        Title = ValueSome "Performance (x64 timing)"
                                    })
                            |> Array.toList
                            |> List.foldBack (fun next rest -> Proc.bind (fun () -> rest) next)
                            <| Proc.ret ()
                            |> Proc.map (fun _ -> require (not failed) "Performance verdict rejected; see the report artifact."))
                    )
                }
        }

    let record =
        input {
            let! sha = argument "SHA" "Commit to record"

            and! file =
                argument "OUT_FILE" "Run file to write, under the history's runs directory"

            and! files =
                Arg.strings "AB"
                |> Arg.description "perf ab measurement files, one per leg"

            let output = absolute file
            let directory = Path.GetDirectoryName output
            let message = output + ".message"

            return
                stage "record performance history" {
                    perform (fun () -> Directory.CreateDirectory directory |> ignore)
                    id (git [ "log"; "-1"; "--format=%B"; "--output=" + message; sha; "--" ])

                    id (
                        Proc.raw (git [ "rev-parse"; sha + "^1" ])
                        |> Proc.bind (fun parent ->
                            Proc.raw (git [ "log"; "-1"; "--format=%cI"; sha; "--" ])
                            |> Proc.bind (fun date ->
                                Proc.raw (git [ "log"; "-1"; "--format=%s"; sha; "--" ])
                                |> Proc.bind (fun subject ->
                                    Proc.run (
                                        dotnet (
                                            [ combine root "out/head/worker/Ranvier.Counters.dll"; "record" ]
                                            @ args files
                                            @ [
                                                "--commit"
                                                sha
                                                "--parent"
                                                parent.Stdout.Trim ()
                                                "--date"
                                                date.Stdout.Trim ()
                                                "--subject"
                                                subject.Stdout.TrimEnd ('\r', '\n')
                                                "--message"
                                                message
                                                "--out"
                                                output
                                            ]
                                            @ packageArguments sha
                                        )
                                    ))))
                    )

                    perform (fun () -> File.Delete message)

                    id (
                        dotnet
                            [
                                combine root "out/head/worker/Ranvier.Counters.dll"
                                "timeline"
                                "--runs"
                                directory
                                "--out"
                                combine directory "../timeline.md"
                                |> Path.GetFullPath
                            ]
                    )
                }
        }

let versionField (version: string) =
    match Int32.TryParse version with
    | true, n -> n
    | _ -> 0

let nextVersion kind (version: string) =
    let split = (version.Split('+')[0]).Split('-', 2)
    let numbers = split[0].Split('.')

    let field i =
        if i < numbers.Length then versionField numbers[i] else 0

    let major, minor, patch = field 0, field 1, field 2

    let render (a: int) (b: int) (c: int) =
        String.Join (".", [| a.ToString (); b.ToString (); c.ToString () |])

    let suffix = if split.Length > 1 then split[1] else ""
    let lastDot = suffix.LastIndexOf '.'

    let previousLabel, count =
        match Int32.TryParse (suffix.Substring (lastDot + 1)) with
        | true, n when lastDot >= 0 -> suffix.Substring (0, lastDot), n
        | true, n -> "", n
        | _ -> suffix, 0

    let releasePatch = if previousLabel = "" then patch + 1 else patch

    match kind with
    | "major"
    | "Major"
    | "MAJOR"
    | "M" -> render (major + 1) 0 0
    | "minor"
    | "Minor"
    | "MINOR"
    | "m" -> render major (minor + 1) 0
    | "patch"
    | "Patch"
    | "PATCH"
    | "p" -> render major minor releasePatch
    | other ->
        let label =
            match other with
            | "prelease"
            | "Prerelease"
            | "PRERELEASE"
            | "pr"
            | "alpha"
            | "Alpha"
            | "ALPHA"
            | "a" -> "alpha"
            | "beta"
            | "Beta"
            | "BETA"
            | "b" -> "beta"
            | "rc"
            | "RC" -> "rc"
            | "preview"
            | "Preview"
            | "PREVIEW"
            | "pv" -> "preview"
            | _ -> ""

        if label = "" then
            other
        else
            let n = if previousLabel = label then count + 1 else 1

            render major minor releasePatch
            + "-"
            + label
            + "."
            + n.ToString ()

let bump =
    input {
        let! kind = Arg.string "BUMP_TYPE" |> Arg.def "patch"
        and! selected = Options.projects

        and! ci =
            Opt.flag "--ci"
            |> Opt.def (
                [ "CI"; "TRAVIS"; "CIRCLECI"; "BUILD_ID"; "GITLAB_CI"; "GITHUB_ACTIONS" ]
                |> List.exists (
                    Environment.GetEnvironmentVariable
                    >> isNull
                    >> not
                )
            )

        return
            stage "update versions" {
                when' (not ci)

                for path in
                    (if List.isEmpty selected then
                         Spec.sourceProjects |> List.map _.Path
                     else
                         selected) do
                    perform (fun () ->
                        let doc = XDocument.Load (path, LoadOptions.PreserveWhitespace)
                        let group = doc.Root.Element (XName.Get "PropertyGroup")
                        let field = XName.Get "Version"

                        let value =
                            group.Elements field
                            |> Seq.tryHead
                            |> Option.map _.Value
                            |> Option.defaultValue "0.0.0"

                        let next = nextVersion kind value
                        group.SetElementValue (field, next)
                        let versionMajor = versionField (next.Split([| '.'; '-'; '+' |])[0])
                        group.SetElementValue (XName.Get "AssemblyVersion", versionMajor.ToString () + ".0.0.0")
                        doc.Save (path, SaveOptions.DisableFormatting)
                        Console.WriteLine (path + ": " + value + " -> " + next))
            }
    }

let resolve name (source: Input<PlainStage>) =
    stage name {
        let! selected = source
        selected
    }

[<EntryPoint>]
let main argv =
    runCli argv {
        cliName "build"
        tui
        description "Build CLI"
        workdir root

        command "perf" {
            description "CI: counter-bench measurements, verdicts and history"

            command "build" {
                description "Builds the counter bench of a revision in a fresh worktree"
                resolve "build" (Perf.build)
            }

            command "trace" {
                description "Measures traced against untraced builds on .NET and Node.js and writes the report"
                resolve "trace" (Perf.trace)
            }

            command "ab" {
                description "Measures a base and a head build in alternating processes"
                resolve "ab" (Perf.ab)
            }

            command "compare" {
                description "Applies the regression verdict to the measurements and writes the report"
                resolve "compare" (Perf.compare)
            }

            command "record" {
                description "Records a commit's measurements in the performance history and rebuilds its timeline"
                resolve "record" (Perf.record)
            }
        }

        Ranvier.Build.Counters.commandFor (nodeTool "npm")

        command "check-capability-registry" {
            stage "check-capability-registry" { cmd $"dotnet run --project tests/Capabilities/Registry.fsproj -c Release" }
        }

        command "ci-tools" {
            command "restore-solution" { stage "restore solution" { cmd $"dotnet restore Ranvier.slnx" } }
            command "restore-tools" { resolve "restore" (Stages.restoreTools []) }
            command "proof-reference" { stage "build the proof harness reference" { cmd $"dotnet build src/Ranvier -c Release -f net10.0 --nologo" } }
            command "test-counters" { stage "test counters" { cmd $"dotnet test bench/Ranvier.Counters.Tests -c Release" } }

            command "build-timing-worker" {
                stage "build the uninstrumented timing worker" {
                    let! destination = Arg.string "OUTPUT"

                    Cmd.exec
                        "dotnet"
                        [
                            "build"
                            "bench/Ranvier.Counters"
                            "-c"
                            "Release"
                            "-p:RanvierTrace=false"
                            "-p:RanvierCounters=false"
                            "-o"
                            destination
                        ]
                }
            }

            command "install-browser-tests" {
                stage "install browser test dependencies" {
                    workdir (Path.Combine (root, "docs/maps/tests/browser"))
                    nodeTool "npm" [ "ci" ]
                    nodeTool "npx" [ "playwright"; "install"; "--with-deps"; "chromium" ]
                }
            }

            command "test-browser" {
                stage "check the signal maps in a browser" {
                    workdir (Path.Combine (root, "docs/maps/tests/browser"))
                    nodeTool "npx" [ "playwright"; "test" ]
                }
            }
        }

        command "samples" {
            command "dispatch" {
                stage "run asynchronous dispatch sample" { cmd $"dotnet run --project samples/Samples.fsproj -c Release -- dispatch" }
            }

            command "trace" {
                stage "run trace sample" {
                    let! mode = Arg.string "MODE" |> Arg.def "all"

                    Cmd.exec
                        "dotnet"
                        [
                            "run"
                            "--project"
                            "samples/Samples.fsproj"
                            "-c"
                            "Release"
                            "-p:RanvierTrace=true"
                            "--"
                            "trace"
                            mode
                        ]
                }
            }
        }

        command "workload-metadata" { stage "record workload source metadata" { perform (fun () -> Ranvier.Build.Workload.metadata root) } }

        command "workload-report" {
            stage "summarize recorded workload trials" {
                let! raw = Arg.string "RAW"
                perform (fun () -> Ranvier.Build.Workload.report raw)
            }
        }

        command "render-icon" { stage "render package icon" { perform (fun () -> Ranvier.Build.Icon.render root) } }

        Build.XmlAudit.commandGroup
        Build.Proofs.commands

        command "generate-map-checks" {
            stage "generate map replay cases" {
                let! paths = Arg.strings "PATH"

                Cmd.exec
                    "dotnet"
                    ([ "run"; "--project"; "docs/maps/validation/Generate.fsproj"; "--" ]
                     @ paths)
            }
        }

        command "check-doc-metadata" { stage "check live example metadata" { cmd $"dotnet run --project docs/plugin/tests/MetadataTests.fsproj" } }

        command "hooks" {
            command "setup" {
                stage "enable tracked pre-commit hook" {
                    let! repo = Opt.string "--repository" |> Opt.def root
                    perform (fun () -> Ranvier.Build.Hooks.setup (Path.GetFullPath repo))
                }
            }

            command "check" {
                stage "check staged sources" {
                    let! repo = Opt.string "--repository" |> Opt.def root
                    perform (fun () -> Ranvier.Build.Hooks.check (Path.GetFullPath repo))
                }
            }

            command "test" { stage "exercise pre-commit integration" { perform (fun () -> Ranvier.Build.Hooks.test root) } }
        }

        command "review-comments" {
            description "List, reject or remove marked review comments in F# source"

            stage "review source comments" {
                let! target = Arg.string "PATH" |> Arg.def root

                and! exclusion =
                    Opt.string "--exclude"
                    |> Opt.def Ranvier.Build.ReviewComments.defaultExclusions

                and! check = Opt.flag "--check"
                and! strip = Opt.flag "--strip"
                perform (fun () -> Ranvier.Build.ReviewComments.review target exclusion check strip)
            }
        }


        command "trace-fixtures" {
            description "Regenerate trace fixtures and check them against the traced build"
            stage "check trace fixtures" { perform (fun () -> Ranvier.Build.TraceFixtures.verify root) }
        }

        command "verify-trace" {
            description "Verify trace contracts, IL and measurements against the merge base"

            stage "trace verification" {
                let! lint = Opt.flag "--lint"
                and! counters = Opt.flag "--no-counters"
                and! fable = Opt.flag "--no-fable"
                and! baseline = Opt.flag "--baseline"
                and! gitBase = Opt.stringOption "--base"

                let arguments =
                    [
                        if lint then
                            yield "--lint"
                        if counters then
                            yield "--no-counters"
                        if fable then
                            yield "--no-fable"
                        if baseline then
                            yield "--baseline"
                        match gitBase with
                        | Some revision ->
                            yield "--base"
                            yield revision
                        | None -> ()
                    ]

                Cmd.exec
                    "dotnet"
                    ([
                        "run"
                        "--project"
                        "tools/VerifyTrace/VerifyTrace.fsproj"
                        "-c"
                        "Release"
                        "--"
                     ]
                     @ arguments)
            }
        }

        command "mcp-call" {
            description "Call one MCP tool or list an application's tools"
            let! app = Arg.string "APP"
            and! tool = Arg.stringOption "TOOL"
            and! json = Arg.stringOption "JSON"
            and! list = Opt.flag "--list"
            return Ranvier.Build.McpCall.run app list tool json
        }

        command "mcp-supervise" {
            description "Serve a shadow-copied MCP application over stdio and reload it after builds"
            let! app = Arg.string "APP"
            and! arguments = Arg.strings "ARGS"
            return Ranvier.Build.McpSupervise.run (app :: arguments |> Array.ofList)
        }

        command "workflow-scripts" {
            description "Test the CI and release scripts"

            stage "workflow scripts" {
                let scripts =
                    Directory.GetFiles (Path.Combine (root, ".github/scripts"), "*.test.cjs")
                    |> Array.sort
                    |> List.ofArray

                Cmd.exec "node" ("--test" :: scripts)
            }
        }

        command "qualify" {
            description "Run the individual release qualification gates"

            command "dotnet" {
                stage ".NET tests" {
                    let! suite =
                        Opt.choices
                            "--suite"
                            [
                                for name in
                                    [
                                        "all"
                                        "Ranvier.Tests"
                                        "Ranvier.CSharp.Tests"
                                        "Ranvier.Wire.Tests"
                                        "mutation"
                                    ] -> name, name
                            ]
                        |> Opt.def "all"

                    for project in [ "Ranvier.Tests"; "Ranvier.CSharp.Tests"; "Ranvier.Wire.Tests" ] do
                        stage project {
                            when' (suite = "all" || suite = project)
                            Cmd.exec "dotnet" [ "test"; "tests/" + project; "-c"; "Release" ]
                        }

                    stage "shared mutation" {
                        when' (suite = "all" || suite = "mutation")
                        cmd $"dotnet run --project tests/MutationObservation/Shared.fsproj -c Release"
                    }
                }
            }

            command "traced" { stage "traced tests" { cmd $"dotnet test tests/Ranvier.Tests -c Release -p:RanvierTrace=true" } }
            command "maps" { stage "traced documentation map tests" { cmd $"dotnet test docs/maps/tests -c Release -p:RanvierTrace=true" } }
            command "menus" { stage "discover documentation pages" { cmd $"dotnet run --project docs/docs.fsproj -- check-menus" } }

            command "packages" {
                stage "inspect archives" { cmd $"node .github/scripts/packages.cjs bin src" }
                stage "run DOM consumer" { cmd $"node .github/scripts/dom-package-consumer.cjs bin" }
            }

            command "aot" {
                stage "publish and run native smoke test" {
                    let! traced =
                        Opt.choices "--trace" [ "false", "false"; "true", "true" ]
                        |> Opt.def "false"

                    and! runtime =
                        Opt.string "--runtime"
                        |> Opt.def System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier

                    Cmd.exec
                        "dotnet"
                        [
                            "publish"
                            "tests/Ranvier.AotSmoke"
                            "-c"
                            "Release"
                            "-r"
                            runtime
                            "-p:RanvierTrace=" + traced
                            "-o"
                            "artifacts/aot"
                        ]

                    Cmd.exec
                        (Path.Combine (
                            root,
                            "artifacts/aot/Ranvier.AotSmoke"
                            + (if OperatingSystem.IsWindows () then ".exe" else "")
                        ))
                        []
                }
            }
        }

        command "package-compatibility" {
            description "Check .NET consumers and optionally Fable against traced and untraced packages"

            stage "package compatibility" {
                let! fable = Opt.flag "--check-fable"

                stage "restore Fable qualification tools" {
                    when' fable
                    nodeTool "npm" [ "ci" ]
                    perform (fun () -> Tools.restore root [ "fickl" ])
                }

                perform (fun () -> Ranvier.Build.Compatibility.verify root fable)
            }
        }

        command "refresh-thoth" {
            description "Refresh vendored Thoth.Json from its pinned source and patch set"

            stage "refresh Thoth.Json" {
                let! check = Opt.flag "--check"
                perform (fun () -> Ranvier.Build.Vendor.refresh root check)
            }
        }

        command "render-cards" {
            description "Render the brand cards to PNG"

            stage "render cards" {
                let! cards = Arg.strings "CARD"

                Cmd.exec
                    "dotnet"
                    ([ "run"; "--project"; "brand/og/Render.fsproj"; "-c"; "Release"; "--" ]
                     @ cards)
            }
        }

        command "build-solution" {
            description "Build every project in Ranvier.slnx"

            stage "build full solution" {
                let! configuration = Options.config
                Cmd.exec "dotnet" [ "build"; "Ranvier.slnx"; "-c"; configuration ]
            }
        }

        command "build" {
            description "Builds the solution"
            resolve "restore" Stages.restore
            resolve "build" Stages.build
        }

        command "compile" {
            description "Compiles the Fable projects to JavaScript"
            resolve "restore" Stages.restore
            resolve "clean" Stages.clean
            resolve "fableClean" Stages.fableClean
            resolve "format" (Stages.format Options.format Options.dryFormat)
            resolve "compile" Stages.compile
        }

        command "publish" {
            description "Publishes the solution to NuGet"
            resolve "restore" Stages.restore
            resolve "clean" Stages.clean
            resolve "fableClean" Stages.fableClean
            resolve "format" (Stages.format Options.format Options.dryFormat)
            resolve "build" Stages.build
            resolve "runTests" Stages.runTests
            resolve "fableClean" Stages.fableClean
            resolve "pack" Stages.pack
            resolve "packTraced" Stages.packTraced
            resolve "publish" Stages.publish
        }

        command "pack" {
            description "Build and verify traced and untraced packages"
            resolve "restore" Stages.restore
            resolve "build" Stages.build
            resolve "pack" Stages.pack
            resolve "packTraced" Stages.packTraced
            stage "check packages" { cmd $"node .github/scripts/packages.cjs bin src" }
        }

        command "ci" {
            description "Run .NET, Fable, menu, packaging and consumer checks"
            resolve "restore" Stages.restore
            resolve "format" (Stages.format (Input.ret false) (Input.ret true))
            resolve "build" Stages.build
            resolve "tests" Stages.runTests
            resolve "test-fable" Stages.testFable
            resolve "pack" Stages.pack
            resolve "packTraced" Stages.packTraced

            stage "verify packages" {
                cmd $"node .github/scripts/packages.cjs bin src"
                cmd $"node .github/scripts/dom-package-consumer.cjs bin"
            }

            stage "verify menu coverage" { cmd $"dotnet run --project docs/docs.fsproj -- check-menus" }
        }

        command "bump" {
            description "Bumps the version of the project"

            resolve "bump" bump

        }

        command "docs" {
            description "Generates the documentation (--watch to serve it)"
            resolve "restore" Stages.restore
            resolve "generateDocs" Stages.generateDocs
        }

        command "analyze" {
            description "Runs the Ranvier analyzers over the repository's projects, every finding an error; build first, or pass --build"
            resolve "restore" Stages.restore
            resolve "stage" (Analyze.stage)
        }

        command "test" {
            alias "tests"
            description "Runs the test suite"
            resolve "restore" Stages.restore
            resolve "clean" Stages.clean
            resolve "fableClean" Stages.fableClean
            resolve "format" (Stages.format Options.format Options.dryFormat)
            resolve "runTests" Stages.runTests
            resolve "runMapsTests" Stages.runMapsTests
        }

        command "test-fable" {
            description "Runs the test suite under Fable and Node.js, untraced and traced, and writes docs/.ai/fable-compat.md"
            resolve "restore" (Stages.restoreTools [ "fickl" ])
            resolve "testFable" Stages.testFable
        }

        command "format" {
            alias "apply-style"
            description "Formats the source files"
            resolve "restore" (Stages.restoreTools [ "fantomas" ])
            resolve "format" (Stages.format (Input.ret true) Options.dryFormat)
        }
    }
