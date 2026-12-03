module Ranvier.Build.ReviewComments

open System
open System.IO
open System.Text.RegularExpressions

let defaultExclusions = @"[\\/](bin|obj|node_modules|dist)[\\/]"

type private Quoting =
    | Code
    | Quoted
    | Verbatim
    | Triple

type private Region =
    {
        First: int
        Start: int
        Last: int
        Finish: int
    }

type private Scan =
    {
        Path: string
        Lines: string[]
        Regions: Region list
        Unclosed: int option
    }

let private find (marker: string) (line: string) initial =
    let mutable quoting = initial
    let mutable found = None
    let mutable i = 0

    let matches (index: int) (text: string) =
        line.AsSpan(index).StartsWith(text.AsSpan (), StringComparison.Ordinal)

    while i < line.Length do
        match quoting with
        | Triple when matches i "\"\"\"" ->
            quoting <- Code
            i <- i + 3
        | Verbatim when matches i "\"\"" -> i <- i + 2
        | Quoted when line[i] = '\\' -> i <- i + 2
        | (Quoted | Verbatim) when line[i] = '"' ->
            quoting <- Code
            i <- i + 1
        | Code when line.AsSpan(i).StartsWith(marker.AsSpan (), StringComparison.OrdinalIgnoreCase) ->
            if found.IsNone then
                found <- Some i

            i <- i + marker.Length
        | Code when matches i "\"\"\"" ->
            quoting <- Triple
            i <- i + 3
        | Code when matches i "@\"" ->
            quoting <- Verbatim
            i <- i + 2
        | Code when line[i] = '"' ->
            quoting <- Quoted
            i <- i + 1
        | _ -> i <- i + 1

    found, quoting

let private blockEnd (line: string) offset initialDepth =
    let mutable depth = initialDepth
    let mutable i = offset

    while i + 1 < line.Length && depth > 0 do
        match line[i], line[i + 1] with
        | '(', '*' ->
            depth <- depth + 1
            i <- i + 2
        | '*', ')' ->
            depth <- depth - 1
            i <- i + 2
        | _ -> i <- i + 1

    depth, i

let private scan path =
    let lines = File.ReadAllLines path
    let regions = ResizeArray<Region>()
    let mutable quoting = Code
    let mutable opened = None
    let mutable depth = 0

    let finish line offset =
        let remaining, endpoint = blockEnd lines[line] offset depth
        depth <- remaining

        match opened with
        | Some (first, start) when remaining = 0 ->
            regions.Add
                {
                    First = first
                    Start = start
                    Last = line
                    Finish = endpoint
                }

            opened <- None
        | _ -> ()

    for number in 0 .. lines.Length - 1 do
        let line = lines[number]

        if opened.IsSome then
            finish number 0
        else
            let marker = "(*FOR-REVIEW"

            match fst (find marker line quoting) with
            | Some col ->
                opened <- Some (number, col)
                depth <- 1
                finish number (col + marker.Length)
                quoting <- Code
            | None ->
                let first, next = find "//FOR-REVIEW" line quoting
                quoting <- next

                match first with
                | Some col ->
                    regions.Add
                        {
                            First = number
                            Start = col
                            Last = number
                            Finish = line.Length
                        }
                | None -> ()

    {
        Path = path
        Lines = lines
        Regions = List.ofSeq regions
        Unclosed = Option.map fst opened
    }

let private strip scan =
    let lines = ResizeArray<string>(scan.Lines)

    for r in List.rev scan.Regions do
        let merged =
            (lines[r.First].Substring(0, r.Start)
             + lines[r.Last].Substring(r.Finish))
                .TrimEnd()

        lines.RemoveRange (r.First + 1, r.Last - r.First)

        if merged.Trim().Length = 0 then
            lines.RemoveAt r.First
        else
            lines[r.First] <- merged

    File.WriteAllLines (scan.Path, lines)

let review path pattern check remove =
    let target = Path.GetFullPath path

    let root, files =
        if File.Exists target then
            Path.GetDirectoryName target, [| target |]
        else
            let excluded = Regex (pattern, RegexOptions.IgnoreCase)

            target,
            Directory.GetFiles (target, "*", SearchOption.AllDirectories)
            |> Array.filter (fun file ->
                List.contains (Path.GetExtension(file).ToLowerInvariant()) [ ".fs"; ".fsi" ]
                && not (excluded.IsMatch file))
            |> Array.sort

    let scans = files |> Array.map scan
    let mutable comments, unclosed, changed = 0, 0, 0

    for file in scans do
        let relative = Path.GetRelativePath (root, file.Path)

        match file.Unclosed with
        | None -> ()
        | Some line ->
            unclosed <- unclosed + 1

            Console.WriteLine (
                "UNBALANCED  "
                + relative
                + ":"
                + (line + 1).ToString()
                + " — '(*FOR-REVIEW' opened and never closed"
            )

        if not file.Regions.IsEmpty then
            changed <- changed + 1

        for r in file.Regions do
            comments <- comments + 1
            let preview = file.Lines[r.First].Substring(r.Start)

            let preview =
                if preview.Length > 60 then
                    preview.Substring (0, 57) + "..."
                else
                    preview

            let span =
                if r.First = r.Last then
                    ""
                else
                    " (+" + (r.Last - r.First).ToString() + " lines)"

            Console.WriteLine (
                "  "
                + relative
                + ":"
                + (r.First + 1).ToString()
                + span
                + "  "
                + preview
            )

    if comments = 0 && unclosed = 0 then
        Console.WriteLine "No FOR-REVIEW comments."
    else
        Console.WriteLine (
            comments.ToString ()
            + " FOR-REVIEW comment(s) in "
            + changed.ToString ()
            + " file(s)."
        )

        if remove then
            if unclosed > 0 then
                failwith "A block marker is unbalanced; fix it before stripping."

            for file in scans do
                if not file.Regions.IsEmpty then
                    strip file

            Console.WriteLine (
                "Stripped "
                + comments.ToString ()
                + " comments from "
                + changed.ToString ()
                + " files."
            )
        elif check then
            failwith "FOR-REVIEW comments must not be committed."
