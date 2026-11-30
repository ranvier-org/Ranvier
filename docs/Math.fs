module Docs.Math

open System
open System.Collections.Concurrent
open System.Diagnostics
open System.IO
open System.Text
open System.Text.Json
open System.Text.RegularExpressions
open Markdig
open Markdig.Extensions.Mathematics
open Markdig.Renderers
open Markdig.Renderers.Html
open Nacara.Core

let private katexVersion = "0.16.21"

let private workspace = Path.Combine (__SOURCE_DIRECTORY__, ".nacara", "katex")

let private packageJson =
    $"{{\n  \"name\": \"ranvier-docs-katex\",\n  \"private\": true,\n  \"type\": \"module\",\n  \"dependencies\": {{\n    \"katex\": \"%s{katexVersion}\"\n  }}\n}}\n"

let private renderScript =
    """import readline from "node:readline";
import katex from "katex";

const rl = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });
for await (const line of rl) {
  if (!line) continue;
  let reply;
  try {
    const { tex, displayMode } = JSON.parse(line);
    const html = katex.renderToString(tex, {
      displayMode: !!displayMode,
      throwOnError: true,
      strict: "ignore",
      output: "htmlAndMathml",
    });
    reply = { ok: true, html };
  } catch (err) {
    reply = { ok: false, error: err && err.message ? err.message : String(err) };
  }
  process.stdout.write(JSON.stringify(reply) + "\n");
}
"""

let private gate = obj ()
let mutable private installed = false
let mutable private worker: Process option = None
let private cache = ConcurrentDictionary<bool * string, Result<string, string>>()
let private errors = ConcurrentQueue<int * string * string>()

let private writeIfChanged (path: string) (content: string) =
    Directory.CreateDirectory (Path.GetDirectoryName path)
    |> ignore

    if
        not (File.Exists path)
        || File.ReadAllText path <> content
    then
        File.WriteAllText (path, content)

let private npmExecutable () =
    let name = if OperatingSystem.IsWindows () then "npm.cmd" else "npm"

    (Environment.GetEnvironmentVariable "PATH").Split Path.PathSeparator
    |> Array.map (fun directory -> Path.Combine (directory.Trim '"', name))
    |> Array.tryFind File.Exists
    |> Option.defaultValue name

let private ensureInstalled () =
    lock gate (fun () ->
        if not installed then
            Directory.CreateDirectory workspace |> ignore
            writeIfChanged (Path.Combine (workspace, "package.json")) packageJson
            writeIfChanged (Path.Combine (workspace, "render.mjs")) renderScript

            let katexEntry =
                Path.Combine (workspace, "node_modules", "katex", "dist", "katex.mjs")

            if not (File.Exists katexEntry) then
                Log.info $"math: installing katex %s{katexVersion}"

                let info =
                    ProcessStartInfo (
                        npmExecutable (),
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WorkingDirectory = workspace
                    )

                info.ArgumentList.Add "install"
                info.ArgumentList.Add "--no-audit"
                info.ArgumentList.Add "--no-fund"

                use proc = Process.Start info
                let stderrTask = proc.StandardError.ReadToEndAsync ()
                let stdout = proc.StandardOutput.ReadToEnd ()
                let stderr = stderrTask.GetAwaiter().GetResult()
                proc.WaitForExit ()

                if proc.ExitCode <> 0 then
                    invalidOp $"math: npm install katex failed (exit %d{proc.ExitCode}):\n%s{stdout}\n%s{stderr}"

            installed <- true)

let private stopWorker () =
    lock gate (fun () ->
        match worker with
        | None -> ()
        | Some proc ->
            worker <- None

            try
                if not proc.HasExited then
                    proc.StandardInput.Close ()

                    if not (proc.WaitForExit 2000) then
                        proc.Kill true
            with _ ->
                ()

            proc.Dispose ())

let private ensureWorker () =
    match worker with
    | Some proc when not proc.HasExited -> proc
    | _ ->
        stopWorker ()
        ensureInstalled ()

        let utf8NoBom = UTF8Encoding false

        let info =
            ProcessStartInfo (
                "node",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = utf8NoBom,
                StandardOutputEncoding = utf8NoBom,
                StandardErrorEncoding = utf8NoBom,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = workspace
            )

        info.ArgumentList.Add "render.mjs"
        let proc = new Process (StartInfo = info)
        proc.Start () |> ignore
        // Drain stderr asynchronously so it can never block the pipe.
        proc.BeginErrorReadLine ()
        worker <- Some proc
        proc

let private renderTex (displayMode: bool) (tex: string) : Result<string, string> =
    cache.GetOrAdd (
        (displayMode, tex),
        fun (isDisplay, rawTex) ->
            lock gate (fun () ->
                let proc = ensureWorker ()

                let payload =
                    JsonSerializer.Serialize
                        {|
                            displayMode = isDisplay
                            tex = rawTex
                        |}

                proc.StandardInput.WriteLine payload
                proc.StandardInput.Flush ()
                let line = proc.StandardOutput.ReadLine ()

                if isNull line then
                    Error "math: katex worker exited unexpectedly"
                else
                    use doc = JsonDocument.Parse line
                    let root = doc.RootElement

                    if root.GetProperty("ok").GetBoolean() then
                        Ok (root.GetProperty("html").GetString())
                    else
                        Error (root.GetProperty("error").GetString()))
    )

type private KatexInlineRenderer() =
    inherit HtmlObjectRenderer<MathInline>()

    override _.Write(renderer: HtmlRenderer, obj: MathInline) =
        let displayMode = obj.DelimiterCount >= 2
        let tex = obj.Content.ToString ()

        match renderTex displayMode tex with
        | Ok html ->
            let cls =
                if displayMode then
                    "rv-math rv-math--display"
                else
                    "rv-math"

            renderer.Write($"<span class=\"%s{cls}\">").Write(html).Write("</span>")
            |> ignore
        | Error err ->
            errors.Enqueue (obj.Line + 1, tex, err)

            renderer.Write("<code class=\"rv-math-error\">").WriteEscape(tex).Write("</code>")
            |> ignore

type private KatexBlockRenderer() =
    inherit HtmlObjectRenderer<MathBlock>()

    override _.Write(renderer: HtmlRenderer, obj: MathBlock) =
        let sb = StringBuilder ()
        let lines = obj.Lines

        for i in 0 .. lines.Count - 1 do
            if i > 0 then
                sb.Append '\n' |> ignore

            sb.Append (lines.Lines[i].Slice.ToString())
            |> ignore

        let tex = sb.ToString ()

        match renderTex true tex with
        | Ok html ->
            renderer.EnsureLine () |> ignore

            renderer.Write("<div class=\"rv-math rv-math--display\">").Write(html).WriteLine("</div>")
            |> ignore
        | Error err ->
            errors.Enqueue (obj.Line + 1, tex, err)
            renderer.EnsureLine () |> ignore

            renderer.Write("<pre class=\"rv-math-error\">").WriteEscape(tex).WriteLine("</pre>")
            |> ignore

type private KatexMarkdownExtension() =
    let inner = MathExtension ()

    interface IMarkdownExtension with
        member _.Setup(pipeline: MarkdownPipelineBuilder) =
            (inner :> IMarkdownExtension).Setup pipeline

        member _.Setup(_pipeline: MarkdownPipeline, renderer: IMarkdownRenderer) =
            match renderer with
            | :? HtmlRenderer as html ->
                html.ObjectRenderers.RemoveAll (fun r ->
                    r :? HtmlMathInlineRenderer
                    || r :? HtmlMathBlockRenderer
                    || r :? KatexInlineRenderer
                    || r :? KatexBlockRenderer)
                |> ignore

                html.ObjectRenderers.Insert (0, KatexInlineRenderer ())
                html.ObjectRenderers.Insert (0, KatexBlockRenderer ())
            | _ -> ()

let private woff2OnlyCss =
    Regex (
        @"url\(fonts/([^)]+\.woff2)\)\s*format\(""woff2""\)\s*,\s*url\(fonts/[^)]+\.woff\)\s*format\(""woff""\)\s*,\s*url\(fonts/[^)]+\.ttf\)\s*format\(""truetype""\)",
        RegexOptions.Compiled
    )

let private emitAssets (context: HookContext) =
    ensureInstalled ()
    let dist = Path.Combine (workspace, "node_modules", "katex", "dist")
    let rawCss = File.ReadAllText (Path.Combine (dist, "katex.min.css"))
    let cleanCss = woff2OnlyCss.Replace (rawCss, @"url(fonts/$1) format(""woff2"")")

    context.Write "_ranvier/katex/katex.min.css" cleanCss
    |> ignore

    if context.Writes then
        let outFonts =
            Path.Combine (AbsolutePath.value context.OutputDirectory, "_ranvier", "katex", "fonts")

        Directory.CreateDirectory outFonts |> ignore

        for font in Directory.GetFiles (Path.Combine (dist, "fonts"), "*.woff2") do
            let target = Path.Combine (outFonts, Path.GetFileName font)

            if
                not (File.Exists target)
                || (FileInfo target).Length <> (FileInfo font).Length
            then
                File.Copy (font, target, true)

let private finishBuild (context: HookContext) =
    let mutable item = Unchecked.defaultof<int * string * string>

    while errors.TryDequeue (&item) do
        let line, tex, err = item
        context.Diagnostics.Add (Diagnostic.error "math" $"KaTeX error near line %d{line} in `%s{tex}`: %s{err}")

    if not context.IsWatch then
        stopWorker ()

/// <summary>Registers build-time KaTeX math rendering (<c>$...$</c> and <c>$$...$$</c>) and emits KaTeX styles and fonts.</summary>
let register (site: Site) : Site =
    Site.plugin
        { new IPlugin with
            member _.Name = "ranvier-math"

            member _.Configure registry =
                registry
                |> Registry.extra (KatexMarkdownExtension () :> IMarkdownExtension)
                |> Registry.preserve "_ranvier/katex/fonts"
                |> Registry.onPagesRouted emitAssets
                |> Registry.onBuildComplete finishBuild
        }
        site
