module Build.Proofs

open System
open System.IO
open Ranvier.Build
open Ranvier.ProofToolchain

let private root = Directory.GetCurrentDirectory ()
let private directory = Path.Combine (root, "proofs")
let private runner = Runner directory

let private wsl args =
    let inherited = Environment.GetEnvironmentVariable "WSLENV"
    let distro = Environment.GetEnvironmentVariable "RANVIER_WSL_DISTRO"

    Cmd.exec
        "wsl.exe"
        ([
            "-d"
            (if String.IsNullOrEmpty distro then "Ubuntu" else distro)
            "--cd"
            root
            "--exec"
            "bash"
            "-lc"
            "exec ./build.sh proofs \"$@\""
            "run-proofs"
         ]
         @ args)
    |> Cmd.env
        "WSLENV"
        ([
            inherited
            "PROOFS_BASE_URL"
            "RANVIER_DOTNET"
            "RANVIER_DIFF_FUEL"
            "RANVIER_SKIP_MODE"
         ]
         |> List.filter (String.IsNullOrEmpty >> not)
         |> String.concat ":")

let private linux args action =
    proc {
        if OperatingSystem.IsWindows () then
            do! wsl args |> Proc.run
        else
            action ()
    }

let commands =
    command "proofs" {
        command "build" {
            stage "build Rocq theories" {
                let! targets = Arg.strings "targets"
                linux ("build" :: targets) (fun () -> runner.Build (Array.ofList targets))
            }
        }

        command "exec" {
            stage "run a proof tool" {
                let! program = Arg.string "program"
                and! args = Arg.strings "args"
                workdir directory

                if OperatingSystem.IsWindows () then
                    wsl ("exec" :: program :: "--" :: args)
                else
                    let local =
                        Path.Combine (Environment.GetFolderPath (Environment.SpecialFolder.UserProfile), ".local/bin/opam")

                    let exe = if File.Exists local then local else "opam"

                    let tool =
                        Cmd.exec
                            exe
                            ([ "exec"; "--switch=ranvier-proofs"; "--"; program ]
                             @ args)

                    let gmp =
                        Path.Combine (Environment.GetFolderPath (Environment.SpecialFolder.UserProfile), ".local/gmp")

                    if Directory.Exists (Path.Combine (gmp, "lib")) then
                        [ "CPATH", "include"; "LIBRARY_PATH", "lib"; "LD_LIBRARY_PATH", "lib" ]
                        |> List.fold
                            (fun command (name, subdir) ->
                                let prior = Environment.GetEnvironmentVariable name

                                let paths =
                                    Path.Combine (gmp, subdir)
                                    + (if String.IsNullOrEmpty prior then "" else ":" + prior)

                                Cmd.env name paths command)
                            tool
                    else
                        tool
            }
        }

        command "check" {
            stage "audit proofs and conformance" {
                let! part =
                    Opt.choices "--part" [ "all", "all"; "rocq", "rocq"; "conformance", "conformance" ]
                    |> Opt.def "all"

                linux [ "check"; "--part"; part ] (fun () -> runner.Check part)
            }
        }

        command "differential" {
            stage "compare F# and extracted interpreters" {
                let! count = Opt.int "--count" |> Opt.def 200
                and! seed = Opt.int "--seed" |> Opt.def 1
                linux [ "differential"; "--count"; string count; "--seed"; string seed ] (fun () -> runner.Differential (count, seed))
            }
        }

        command "site" { stage "build Navigator site" { linux [ "site" ] runner.Site } }
        command "docs" { stage "build rocqnavi documentation" { linux [ "docs" ] runner.Docs } }
        command "comments" { stage "check theorem comments" { proc { runner.Comments () } } }

        command "overview" {
            stage "write guarantees overview" {
                let! output = Arg.string "directory"
                proc { runner.Overview output }
            }
        }

        command "outline" {
            stage "check theorem outlines" {
                let! output = Arg.string "directory"
                proc { runner.Outline output }
            }
        }

        command "scenarios" {
            stage "generate conformance expectations" {
                let! args = Arg.strings "args"
                proc { runner.Scenarios (Array.ofList args) }
            }
        }

        command "generate" {
            stage "run F# differential generator" {
                let! args = Arg.strings "args"
                proc { runner.Generate (Array.ofList args) }
            }
        }
    }
