module Ranvier.Build.Counters

open System
open System.Security.Principal
open Ranvier.Build

let commandFor (npm: string list -> Cmd) =
    let sizes =
        input {
            let! repeat = Opt.int "--repeat" |> Opt.def 5
            and! scale = Opt.int "--scale" |> Opt.def 1
            and! output = Opt.stringOption "--out"
            and! only = Opt.stringOption "--only"
            return repeat, scale, output, only
        }

    command "counters" {
        description "Measure the .NET and Fable counters harnesses"

        stage "counter measurements" {
            let! repeat, scale, output, only = sizes
            and! noPmc = Opt.flag "--no-pmc"
            and! dry = Opt.flag "--pmc-dry-run"
            let pmc = not (noPmc || dry)

            if pmc then
                let elevated =
                    if OperatingSystem.IsWindows () then
                        use identity = WindowsIdentity.GetCurrent ()
                        WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)
                    else
                        false

                if not elevated then
                    invalidOp "Processor counters require elevated Windows ETW access; pass --no-pmc for allocation and library counters."

            let project = "fable/Ranvier.Counters"
            let outputDir = project + "/output"
            let worker = "bench/Ranvier.Counters/bin/counters"
            Proc.ofAsync (async { return Tools.restore (System.IO.Directory.GetCurrentDirectory ()) [ "fickl" ] })

            npm
                [
                    "install"
                    "--prefix"
                    project
                    "--no-package-lock"
                    "--ignore-scripts"
                    "--no-audit"
                    "--no-fund"
                ]

            for label, instrumentation in [ "plain", "false"; "counters", "true" ] do
                stage ("compile Fable " + label) {
                    env "RanvierCounters" instrumentation

                    Cmd.exec
                        "dotnet"
                        [
                            "fickl"
                            project
                            "-e"
                            ".fs.js"
                            "-o"
                            outputDir + "/" + label
                            "--noCache"
                            "--configuration"
                            "Release"
                        ]
                }

            stage "build instrumented counters worker" {
                when' pmc

                Cmd.exec
                    "dotnet"
                    [
                        "build"
                        "bench/Ranvier.Counters"
                        "-c"
                        "Release"
                        "-p:RanvierCounters=true"
                        "-p:RanvierTrace=false"
                        "-o"
                        worker
                    ]
            }

            let options =
                [
                    yield "--repeat"
                    yield repeat.ToString ()
                    yield "--scale"
                    yield scale.ToString ()
                    yield "--fable"
                    yield outputDir
                    if pmc then
                        yield "--counters-worker"
                        yield worker + "/Ranvier.Counters.dll"
                    if dry then
                        yield "--pmc-dry-run"
                    elif noPmc then
                        yield "--no-pmc"
                    match output with
                    | Some path ->
                        yield "--out"
                        yield path
                    | None -> ()
                    match only with
                    | Some prefix ->
                        yield "--only"
                        yield prefix
                    | None -> ()
                ]

            Cmd.exec
                "dotnet"
                ([
                    "run"
                    "--project"
                    "bench/Ranvier.Counters"
                    "-c"
                    "Release"
                    "-p:RanvierTrace=false"
                    "-p:RanvierCounters="
                    + (not pmc).ToString().ToLowerInvariant()
                    "--"
                 ]
                 @ options)
        }
    }
