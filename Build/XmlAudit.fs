module Build.XmlAudit

open Ranvier.Build

let commandGroup =
    command "xml-doc-audit" {
        stage "audit XML documentation" {
            let! files = Arg.strings "paths"

            and! selected =
                [ "--compiler"; "--check"; "--include-generated"; "--docs" ]
                |> Input.traverse (fun flag ->
                    Opt.flag flag
                    |> Input.map (fun enabled -> if enabled then Some flag else None))

            and! against = Opt.stringOption "--against"
            let options = List.choose id selected

            let baseline =
                against
                |> Option.map (fun value -> [ "--against"; value ])
                |> Option.defaultValue []

            cmd $"dotnet run -c Release --project tools/XmlDocAudit -- {options} {baseline} {files}"
        }
    }
