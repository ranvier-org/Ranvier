module Ranvier.Build.Workload

open System
open System.Diagnostics
open System.Globalization
open System.IO
open System.Runtime.InteropServices
open System.Security.Cryptography
open System.Text.Json
open System.Text.Json.Nodes

let private read path =
    JsonNode.Parse(File.ReadAllBytes (path)).AsObject()

let private elements (name: string) (node: JsonObject) =
    node[name].AsArray()
    |> Seq.map (fun n -> n.AsObject ())

let private field (name: string) (node: JsonObject) =
    node[name].ToString()

let private number (name: string) (node: JsonObject) =
    node[name].GetValue<float>()

let private integer (name: string) (node: JsonObject) =
    node[name].GetValue<int64>()

let private writeJson path (node: JsonObject) =
    use buffer = new MemoryStream ()

    use writer =
        new Utf8JsonWriter (buffer, JsonWriterOptions (Indented = true, NewLine = Environment.NewLine))

    node.WriteTo (writer)
    writer.Flush ()
    File.WriteAllBytes (path, buffer.ToArray ())

let private command root program args =
    let info =
        ProcessStartInfo (program, WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true)

    for arg in args do
        info.ArgumentList.Add (arg)

    use child = Process.Start (info)
    let output = child.StandardOutput.ReadToEnd ()
    child.WaitForExit ()

    if child.ExitCode <> 0 then
        failwith $"{program} exited with code {child.ExitCode}"

    output.ReplaceLineEndings("\n").Trim()

let metadata root =
    let root = Path.GetFullPath (root)
    let funcui = Path.GetFullPath ("../Avalonia.FuncUI", root)
    let example = Path.Combine (root, "examples/Ranvier.FuncUI.Workload")

    let rec files folder recursive patterns =
        seq {
            if Directory.Exists (folder) then
                for pattern in patterns do
                    yield! Directory.EnumerateFiles (folder, pattern)

                if recursive then
                    for directory in DirectoryInfo(folder).EnumerateDirectories() do
                        if
                            directory.Name <> "bin"
                            && directory.Name <> "obj"
                            && not (directory.Attributes.HasFlag (FileAttributes.ReparsePoint))
                        then
                            yield! files directory.FullName true patterns
        }

    let manifests = [ "*.props"; "*.targets"; "global.json" ]
    let hashes = JsonObject ()

    let inputs =
        Seq.concat
            [
                files (Path.Combine (root, "src")) true [ "*.fs"; "*.fsproj"; "*.props" ]
                files root false manifests
                files example false [ "*.fs"; "*.fsproj"; "*.props" ]
                files (Path.Combine (funcui, "src/Avalonia.FuncUI")) true [ "*.fs" ]
                files (Path.Combine (funcui, "src/Avalonia.FuncUI")) false [ "*.fsproj" ]
                files funcui false manifests
            ]

    for file in inputs |> Seq.sort do
        if
            file.Split (Path.DirectorySeparatorChar)
            |> Array.exists (fun p -> p = "bin" || p = "obj")
            |> not
        then
            use stream = File.OpenRead (file)
            hashes[Path.GetRelativePath (root, file)] <- JsonValue.Create (Convert.ToHexStringLower (SHA256.HashData (stream)))

    let result = JsonObject ()

    for name, folder in [ "Ranvier", root; "FuncUI", funcui ] do
        result[name + "Head"] <- JsonValue.Create (command folder "git" [ "rev-parse"; "HEAD" ])
        result[name + "Status"] <- JsonValue.Create (command folder "git" [ "status"; "--porcelain" ])

    result["Sdk"] <- JsonValue.Create (command root "dotnet" [ "--version" ])
    result["Cpu"] <- JsonValue.Create (command root "pwsh" [ "-NoProfile"; "-Command"; "(Get-CimInstance Win32_Processor).Name" ])

    let architecture =
        match RuntimeInformation.OSArchitecture with
        | Architecture.X64 -> if OperatingSystem.IsWindows () then "AMD64" else "x86_64"
        | Architecture.Arm64 ->
            if OperatingSystem.IsWindows () then "ARM64"
            elif OperatingSystem.IsMacOS () then "arm64"
            else "aarch64"
        | arch -> arch.ToString ()

    result["Architecture"] <- JsonValue.Create (architecture)
    let deps = JsonObject ()

    for name, version in
        [
            "Elmish", "5.0.2"
            "Avalonia", "12.1.0"
            "Avalonia.FuncUI", "local checkout"
            "Ranvier.Elmish", "local project, RanvierTrace=false"
        ] do
        deps[name] <- JsonValue.Create (version)

    result["Dependencies"] <- deps
    result["SourceSha256"] <- hashes

    let measure =
        " -- --measure --output examples/Ranvier.FuncUI.Workload/results/raw.json"

    let run =
        "dotnet run --project examples/Ranvier.FuncUI.Workload/Workload.fsproj -c Release"

    result["Command"] <- JsonValue.Create (run + " -p:RanvierTrace=false" + measure)
    result["RecordedInvocation"] <- JsonValue.Create ("rtk proxy " + run + " --no-build" + measure)
    let directory = Directory.CreateDirectory (Path.Combine (example, "results"))
    let path = Path.Combine (directory.FullName, "source.json")
    writeJson path result
    Console.WriteLine ($"Recorded {hashes.Count} source hashes in {path}")

let private divide a b =
    if b = 0.0 then
        invalidOp "Division by zero"

    a / b

let private perMessage trial =
    divide (number "ElapsedMilliseconds" trial * 1000.) (number "Messages" trial)

let private median values =
    let data = Array.sort values
    let count = data.Length

    if count = 0 then
        invalidOp "No measurements for median"

    if count % 2 = 0 then
        (data[count / 2 - 1] + data[count / 2]) / 2.
    else
        data[count / 2]

let private workloads = [ "background"; "selected-edit"; "search-page"; "mixed" ]

let private scenario tasks workload row =
    integer "Tasks" row = tasks
    && field "Workload" row = workload

let private summarize raw tasks workload variant =
    let matches row =
        scenario tasks workload row
        && field "Variant" row = variant

    let trials =
        elements "Trials" raw
        |> Seq.filter matches
        |> Seq.toArray

    if trials.Length <> 8 then
        failwith $"Expected eight trials: {tasks}/{workload}/{variant}"

    let means = Array.map perMessage trials

    let samples =
        trials
        |> Array.collect (fun row ->
            row["MessageMicroseconds"].AsArray()
            |> Seq.map (fun n -> n.GetValue<float>())
            |> Seq.toArray)
        |> Array.sort

    let percentile fraction =
        samples[int (float (samples.Length - 1) * fraction)]

    let row = (elements "Counters" raw |> Seq.find matches).DeepClone().AsObject()

    let allocations =
        trials
        |> Array.map (fun trial -> divide (number "AllocatedBytes" trial) (number "Messages" trial))

    for name, value in
        [
            "MeanMicroseconds", median means
            "MinMeanMicroseconds", Array.min means
            "MaxMeanMicroseconds", Array.max means
            "P50Microseconds", percentile 0.5
            "P95Microseconds", percentile 0.95
            "BytesPerMessage", median allocations
        ] do
        row[name] <- JsonValue.Create (value)

    for name in [ "Gen0"; "Gen1"; "Gen2" ] do
        row[name] <- JsonValue.Create (trials |> Array.sumBy (integer name))

    row

let private format spec (value: float) =
    value.ToString ((spec: string), CultureInfo.InvariantCulture)

let private ratio a b =
    divide (number "MeanMicroseconds" a) (number "MeanMicroseconds" b)
    |> format "F2"

let report (source: string) =
    let beside name =
        Path.Combine (Path.GetDirectoryName (Path.GetFullPath (source)), name)

    let raw = read source
    let identity = read (beside "source.json")
    let sizes = [ 100L; 1000L ]
    let rows = JsonArray ()

    for tasks in sizes do
        for workload in workloads do
            for variant in [ "elmish"; "elmish-cached"; "ranvier" ] do
                rows.Add (summarize raw tasks workload variant)

    let summary = JsonObject ()

    for name in [ "TimestampUtc"; "Runtime"; "OS" ] do
        summary[name] <- raw[name].DeepClone()

    summary["Rows"] <- rows
    writeJson (beside "summary.json") summary

    let group tasks workload =
        elements "Rows" summary
        |> Seq.filter (scenario tasks workload)
        |> Seq.toArray

    let lines = ResizeArray<string>()

    let add line =
        lines.Add (line)

    add "# Elmish and Ranvier.Elmish: task dashboard measurements"
    add ""

    add
        $"""Measured {field "TimestampUtc" raw} on {field "OS" raw}, {field "Runtime" raw}; {field "ProcessorCount" raw} logical processors; {field "Cpu" identity}."""

    add ""

    add
        $"""SDK {field "Sdk" identity}. Elmish 5.0.2; Avalonia 12.1.0; FuncUI checkout {field "FuncUIHead" identity}; local Ranvier HEAD {field "RanvierHead" identity} with tracing disabled. Both checkouts can contain uncommitted changes; source.json records status and SHA-256 hashes of the measured sources."""

    add ""

    add
        "Eight rotated trials of 600 messages after two warmups per scenario. The figures below are the median of trial mean microseconds per message; ranges are the minimum and maximum trial means. P95 pools per-message samples. Allocations cover the UI thread only. Counters are from a separate replay."

    add ""

    add
        "These are headless Avalonia dispatch-and-drain timings, including real controls/templates; they do not measure GPU presentation, desktop frame rate or human input latency. Construction is excluded. See README.md for reproduction and interpretation."

    add ""

    for tasks in sizes do
        add $"""## {format "N0" (float tasks)} tasks (50 visible rows)"""
        add ""

        for workload in workloads do
            let rows = group tasks workload
            let baseline, cached, ranvier = rows[0], rows[1], rows[2]
            add $"""### {workload}"""
            add ""

            for r in rows do
                add
                    $"""- **{field "Variant" r}**: {format "F1" (number "MeanMicroseconds" r)} µs/message (trial means {format "F1" (number "MinMeanMicroseconds" r)}–{format "F1" (number "MaxMeanMicroseconds" r)}); pooled p95 {format "F1" (number "P95Microseconds" r)} µs; {format "F0" (number "BytesPerMessage" r)} bytes/message; GC totals {field "Gen0" r}/{field "Gen1" r}/{field "Gen2" r}. View builds: root {field "RootViews" r}, section {field "SectionViews" r}, row {field "RowViews" r}; host patches {field "HostUpdates" r}; selector evaluations {field "SelectorEvaluations" r}."""

            add ""

            add
                $"""Ranvier's median trial mean is {ratio baseline ranvier}× faster than uncached Elmish and {ratio cached ranvier}× faster than cached Elmish (a ratio below 1 means slower)."""

            add ""

    let background = group 1000L "background"
    let cached, ranvier = background[1], background[2]
    add "## What the counters explain"
    add ""

    add
        $"""For 1,000-task background updates, cached Elmish and Ranvier both construct only {field "RowViews" ranvier} row views. Cached Elmish still patches its root {field "HostUpdates" cached} times; Ranvier performs {field "HostUpdates" ranvier} targeted host patches with no root rebuilds. Ranvier evaluates {format "N0" (number "SelectorEvaluations" ranvier)} selectors, so it does not avoid all propagation work. Its median trial mean is {ratio cached ranvier}× faster than cached Elmish and its UI-thread allocation is {format
                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     "F1"
                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     (100.
                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      * (1.
                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         - divide (number "BytesPerMessage" ranvier) (number "BytesPerMessage" cached)))}%% lower in this scenario."""

    add ""

    add
        "Selected edits update both a visible row and the detail section. Cached Elmish already reuses the other views, and Ranvier performs several independent host patches per message. Search/paging changes membership and builds many controls in every runner. In the mixed trace, a small number of topology changes contributes much of the measured UI work. The counters show equivalent row construction between cached Elmish and Ranvier; the differences include patch scope, selector overhead and each integration's model equality guard, rather than only the message-loop engine."

    add ""

    add
        "Ranvier has slightly higher observed median times than cached Elmish for selected edits, search/paging and mixed work at both sizes. Several trial ranges overlap, so small median differences are not evidence of a statistically established advantage. The strong background result applies to mostly offscreen edits in this paged dashboard; the uncached baseline spends much more time and allocation rebuilding views."

    add ""
    add "## Shared update function"
    add ""
    add "The pure pass excludes every runner and all UI work; it is reported separately and is not subtracted from dispatch timings."
    add ""

    for tasks in sizes do
        for workload in workloads do
            let mean =
                elements "PureUpdates" raw
                |> Seq.filter (scenario tasks workload)
                |> Seq.map perMessage
                |> Seq.toArray
                |> median

            add $"""- {tasks} tasks, {workload}: {format "F2" mean} µs/message."""

    add ""
    add "## Scope"
    add ""

    add
        "All variants share the same immutable update and control topology. Cached Elmish is a deliberate stronger baseline than rebuilding every view. Ranvier trades root rebuilding for selector and ownership costs; search/paging changes row membership, while surviving row owners and cached views remain. FuncUI can replace native hosts when a row moves position, requiring cached views to be remounted. Both Elmish runners use FuncUI's conventional structural model guard; Ranvier uses its graph equality policy. This single-machine synthetic workload is not evidence that every Elmish application becomes faster. Raw trials and message samples are preserved in raw.json."

    add ""
    File.WriteAllText (beside "report.md", String.concat Environment.NewLine lines)
    Console.WriteLine ($"Wrote {rows.Count} summaries and report beside {source}")
