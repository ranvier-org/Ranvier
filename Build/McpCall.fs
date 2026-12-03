module Ranvier.Build.McpCall

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Text.Json.Nodes

let private call (argv: string array) =
    let app = Path.GetFullPath argv[0]

    let info =
        ProcessStartInfo (
            "dotnet",
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = UTF8Encoding false
        )

    info.ArgumentList.Add app
    let proc = Process.Start info
    proc.StandardInput.AutoFlush <- true

    /// Sends a request and returns the response with the same id; notifications from the application are skipped.
    let request (id: int) (method: string) (parameters: JsonNode) =
        let message = JsonObject ()
        message["jsonrpc"] <- JsonValue.Create "2.0"
        message["id"] <- JsonValue.Create id
        message["method"] <- JsonValue.Create method
        message["params"] <- parameters
        proc.StandardInput.WriteLine (message.ToJsonString ())
        let mutable response = null

        while isNull response do
            match proc.StandardOutput.ReadLine () with
            | null -> failwith "the application closed its output"
            | line ->
                let node = JsonNode.Parse line

                match node["id"] with
                | null -> ()
                | received when received.ToJsonString () = string id -> response <- node
                | _ -> ()

        response

    let initialize =
        JsonNode.Parse """{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"mcp-call","version":"0.1.0"}}"""

    let hello = request 1 "initialize" initialize
    proc.StandardInput.WriteLine """{"jsonrpc":"2.0","method":"notifications/initialized"}"""

    let textOf (body: JsonNode) =
        match body["content"] with
        | :? JsonArray as content ->
            String.Join (
                "\n",
                content
                |> Seq.choose (fun block ->
                    match block["text"] with
                    | null -> None
                    | text -> Some (text.GetValue<string>()))
            )
        | _ -> body.ToJsonString ()

    let code =
        if argv[1] = "--list" then
            match hello["result"]["instructions"] with
            | null -> ()
            | text -> Console.WriteLine (text.GetValue<string>() + "\n")

            let tools = request 2 "tools/list" (JsonObject ())

            for tool in tools["result"].["tools"].AsArray() do
                let names =
                    match tool["inputSchema"]["properties"] with
                    | :? JsonObject as properties -> String.Join (", ", properties |> Seq.map _.Key)
                    | _ -> ""

                Console.WriteLine (
                    tool["name"].GetValue<string>()
                    + " {"
                    + names
                    + "}: "
                    + tool["description"].GetValue<string>()
                    + "\n"
                )

            0
        else
            let parameters = JsonObject ()
            parameters["name"] <- JsonValue.Create argv[1]

            parameters["arguments"] <-
                (if argv.Length > 2 then
                     JsonNode.Parse argv[2]
                 else
                     JsonObject ())

            let response = request 2 "tools/call" parameters

            match response["result"] with
            | null ->
                Console.WriteLine (response["error"].ToJsonString())
                1
            | body ->
                Console.WriteLine (textOf body)

                match body["isError"] with
                | null -> 0
                | e when e.GetValue<bool>() -> 1
                | _ -> 0

    proc.StandardInput.Close ()

    if not (proc.WaitForExit 3000) then
        proc.Kill true

    code

let run (app: string) list tool arguments =
    if not (File.Exists app) then
        Console.Error.WriteLine (
            "No build output at "
            + app
            + "; run the build command first."
        )

        2
    elif list then
        call [| app; "--list" |]
    else
        match tool with
        | None ->
            Console.Error.WriteLine ("Provide a tool name or --list.")
            2
        | Some name ->
            call (
                [ app; name ] @ Option.toList arguments
                |> Array.ofList
            )
