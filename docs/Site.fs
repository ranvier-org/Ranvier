module Docs.Site

open System.IO
open Feliz.ViewEngine
open Nacara.Core
open Nacara.Plugins
open Partas.Nacara.Theme

let versions = [ SiteVersion.root "0.2" ]

/// <summary>The public API of the assemblies built beside the site.</summary>
let apiOptions =
    let beside =
        System.Reflection.Assembly.GetExecutingAssembly().Location
        |> Path.GetDirectoryName

    { FSharpApi.defaults with
        Root = "reference"
        Title = "API reference"
        Sources =
            [
                for name in
                    [
                        "Ranvier"
                        "Ranvier.CSharp"
                        "Ranvier.Elmish"
                        "Ranvier.Query"
                        "Ranvier.Wire"
                        "Ranvier.Dom"
                        "Ranvier.Mcp"
                    ] -> FSharpApiSource.create (Path.Combine (beside, $"%s{name}.dll"))
            ]
    }

/// The documentation sites of the packages built in the other ranvier-org repositories.
module Packages =
    let views = "https://ranvier-org.github.io/Ranvier.View.NET/"
    let css = "https://ranvier-org.github.io/Ranvier.Css.NET/"
    let persistence = "https://ranvier-org.github.io/Ranvier.Persistence.NET/"
    let dag = "https://github.com/ranvier-org/Ranvier.Dag.NET"

/// The Rocq/Iris proofs of the reactive core, deployed at /proofs/ of this site by the Docs workflow.
let proofs = "https://ranvier-org.github.io/Ranvier.NET/proofs/"

let theme =
    Theme.theme (
        Theme.navbar
            [
                NavbarSection ("Guide", "guide", "/guide/")
                NavbarDropdown (
                    "Packages",
                    [
                        NavbarDescribed ("Ranvier.View", "Templates, DOM and server rendering, motion and the analyzers", Packages.views)
                        NavbarDescribed ("Ranvier.Css", "Typed CSS, utilities and static extraction", Packages.css)
                        NavbarDescribed ("Ranvier.Persistence", "Persisted signals and the Marten and KurrentDB stores", Packages.persistence)
                        NavbarDescribed ("Ranvier.Dag", "Multi-core content-addressed incremental demand graphs", Packages.dag)
                    ]
                )
                NavbarDropdown (
                    "Reference",
                    [
                        NavbarSection ("API reference", "reference", "/reference/")
                        NavbarLink ("Analyzers", Packages.views + "analyzers/")
                        NavbarLink ("Proofs", proofs)
                    ]
                )
                NavbarDropdown (
                    "Learn",
                    [
                        NavbarSection ("Concepts", "concepts", "/concepts/")
                        NavbarSection ("Blog", "blog", "/blog/")
                        NavbarSection ("Benchmarks", "benchmarks", "/benchmarks/")
                    ]
                )
            ]
        >> Theme.menu
            "guide"
            [
                Menu.section
                    "Introduction"
                    [
                        Menu.page "guide/index.md"
                        Menu.page "guide/getting-started.md"
                        Menu.page "guide/csharp.md"
                        Menu.page "guide/blazor-server.md"
                        Menu.page "guide/fable.md"
                    ]
                Menu.section
                    "Core"
                    [
                        Menu.section
                            "Core concepts"
                            [
                                Menu.page "guide/graph.md"
                                Menu.page "guide/lifetimes.md"
                                Menu.page "guide/signals.md"
                                Menu.page "guide/memos-and-ce.md"
                                Menu.page "guide/memo-tables.md"
                                Menu.page "guide/effects-and-bindings.md"
                                Menu.page "guide/editable-and-forms.md"
                                Menu.page "guide/equality-and-timing.md"
                            ]
                        Menu.section
                            "Async, streams and threading"
                            [
                                Menu.page "guide/async-and-boundaries.md"
                                Menu.page "guide/streams-and-threading.md"
                                Menu.page "guide/testing.md"
                            ]
                        Menu.section
                            "Collections"
                            [
                                Menu.page "guide/collections.fsx"
                                Menu.page "guide/collection-views-and-aggregates.fsx"
                                Menu.page "guide/lookups-and-selectors.fsx"
                            ]
                    ]
                Menu.section "Extensions" [ Menu.page "guide/queries.md"; Menu.page "guide/integrations.md" ]
                Menu.section
                    "Reference"
                    [
                        Menu.page "guide/tooling.md"
                        Menu.page "guide/tracing-and-journal.md"
                        Menu.page "guide/signal-maps.md"
                        Menu.page "guide/troubleshooting.md"
                    ]
            ]
        >> Theme.menu
            "concepts"
            [
                Menu.section
                    "Concepts"
                    [
                        Menu.page "concepts/index.md"
                        Menu.page "concepts/architecture.md"
                        Menu.page "concepts/contracts.md"
                        Menu.page "concepts/ecosystem.md"
                    ]
            ]
        >> Theme.menu
            "benchmarks"
            [
                Menu.section
                    "Benchmarks"
                    [
                        Menu.page "benchmarks/index.md"
                        Menu.page "benchmarks/signals.md"
                        Menu.page "benchmarks/memos.md"
                        Menu.page "benchmarks/effects.md"
                        Menu.page "benchmarks/lifetimes.md"
                        Menu.page "benchmarks/projections.md"
                        Menu.page "benchmarks/suspension.md"
                        Menu.page "benchmarks/streams.md"
                        Menu.page "benchmarks/counters.md"
                        Menu.page "benchmarks/tracing.md"
                    ]
                Menu.section "Ranvier.Query" [ Menu.page "benchmarks/queries.md" ]
            ]
        >> Theme.menu
            "blog"
            [
                Menu.section "Blog" [ Menu.page "blog/index.md"; Menu.page "blog/desktop-adaptive.md" ]
            ]
        >> Theme.navbarEnd
            [
                NavbarIcon ("GitHub", "https://github.com/ranvier-org/Ranvier.NET", Icons.github)
            ]
        >> Theme.editUrl "https://github.com/ranvier-org/Ranvier.NET/edit/master/docs"
        >> Theme.footer (
            Html.p
                [
                    Html.text "Ranvier · "
                    Html.a [ prop.href "https://github.com/ranvier-org/Ranvier.NET"; prop.text "GitHub" ]
                    Html.text " · Built with Nacara"
                ]
        )
    )

/// The og card of each docs path, most specific first, with the card's alt text. A key names a page or a section by its
/// source path without the extension.
let private ogCards =
    let core =
        "core", "Signals, memos and effects: a write jumps node to node along a nerve while unchanged branches stay dark"

    let collections =
        "collections", "Keyed collections: one row per key, the changed row carrying the pulse"

    let extensions =
        "extensions", "Packages on the graph: Query, Elmish, Dom, Wire and Mcp branching from one fibre"

    let pending = "async", "Async and pending: boundary states along a nerve fibre"

    [
        yield "guide/async-and-boundaries", fst pending, snd pending
        yield "guide/tracing-and-journal", "tracing", "Tracing: a cause chain traced back along a nerve fibre"
        yield "guide/signal-maps", "signal-maps", "Signal maps: a traced graph drawn live, a write travelling its edges"
        yield "guide/equality-and-timing", "timing", "Debounce and throttle: capture changes now, admit them after quiet or at a fixed deadline"

        for page in
            [
                "graph"
                "lifetimes"
                "signals"
                "memos-and-ce"
                "memo-tables"
                "effects-and-bindings"
                "editable-and-forms"
            ] -> $"guide/{page}", fst core, snd core

        for page in [ "collections"; "collection-views-and-aggregates"; "lookups-and-selectors" ] -> $"guide/{page}", fst collections, snd collections

        for page in [ "queries"; "integrations" ] -> $"guide/{page}", fst extensions, snd extensions
        yield "guide/fable", "fable", "Ranvier on Fable: the JavaScript target"
        yield "guide", "guide", "Ranvier guide: build with signals"
        yield "concepts", "concepts", "Ranvier concepts: how the graph works"
        yield "benchmarks", "benchmarks", "Ranvier benchmarks: measured per commit"
        yield "reference", "reference", "Ranvier API reference: a nerve in cross-section, one axon lit"
        yield "blog", "blog", "Ranvier blog: building with Ranvier"
    ]

/// The card of the most specific key that names the page or a section containing it.
let private sectionCard (page: Page) =
    let path =
        "/"
        + Path.ChangeExtension (page.Id.Replace(':', '/').Replace('\\', '/'), null)

    ogCards
    |> List.tryFind (fun (key, _, _) ->
        path.EndsWith ("/" + key)
        || path.Contains ("/" + key + "/"))
    |> Option.map (fun (_, card, alt) ->
        OgImage.image $"/og/%s{card}.png"
        |> OgImage.withAlt alt
        |> OgImage.withSize 2400 1260)

let private ogImages (options: OgImageOptions) =
    options
    |> OgImage.fallback sectionCard
    |> OgImage.defaultImage (
        OgImage.image "/og/home.png"
        |> OgImage.withAlt "Ranvier: fine-grained reactive computation for .NET"
        |> OgImage.withSize 2400 1260
    )

/// The shipped C# grammar (<c>c_sharp</c>, after its wasm's <c>tree_sitter_c_sharp</c> export), also written with
/// <c>csharp</c>, <c>cs</c> or <c>c#</c> fences.
let private csharpGrammar (options: TreeSitterOptions) =
    let grammar = TreeSitter.bundled "c_sharp"

    options
    |> TreeSitter.grammars (
        TreeSitter.aliases [ "csharp"; "cs"; "c#" ] grammar
        :: options.Grammars
    )

let reference =
    FSharpApi.collection "reference" DocFrontMatter.decoder apiOptions
    |> Collection.title _.Title
    |> Collection.layout (Theme.layout theme)

let site =
    Site.create "Ranvier"
    |> Site.baseUrl Spec.baseUrl
    |> Site.origin "https://ranvier-org.github.io"
    |> Site.output "output"
    |> Site.staticFiles "static"
    |> Markdown.register
    |> Literate.registerWith (fun options -> { options with Extensions = [ ".fsx" ] })
    |> TreeSitter.registerWith csharpGrammar
    |> Docs.Directives.register
    |> Docs.Math.register
    |> Sitemap.register
    |> FSharpApi.register apiOptions
    |> LinkValidator.register
    |> LiveExample.registerWith (
        LiveExample.fable (Hosted ("fickl", Fickl.version, Fickl.standaloneUrl, Fickl.metadataUrl))
        >> LiveExample.fableCommand "dotnet" [ "fickl" ]
        >> LiveExample.requirePrecompile true
        >> LiveExample.preset (
            LiveExamplePreset.create "maps"
            |> LiveExamplePreset.project "maps/Ranvier.Docs.Maps.fsproj"
            |> LiveExamplePreset.property "RanvierTrace" "true"
            |> LiveExamplePreset.css "../brand/tokens/ranvier-brand-tokens.css"
            |> LiveExamplePreset.css "theme/maps.css"
            |> LiveExamplePreset.template "live/snippet.html"
            |> LiveExamplePreset.asDefault
        )
    )
    |> LiveExampleMetadata.register
        [
            LiveExampleMetadata.nuget
                (Path.Combine (__SOURCE_DIRECTORY__, "obj", "project.assets.json"))
                "Xantham.Fable.Core.TS"
                "0.2.1"
                "net8.0"
                "Xantham.Fable.Core.TS"
            LiveExampleMetadata.nuget
                (Path.Combine (__SOURCE_DIRECTORY__, "obj", "project.assets.json"))
                "Xantham.Fable.Core"
                "0.2.0"
                "net8.0"
                "Xantham.Fable.Core"
        ]
    |> OgImage.registerWith ogImages
    |> AgentFriendly.registerWith (
        AgentFriendly.summary "Fine-grained reactive computation for .NET, with a Fable target"
        >> AgentFriendly.details
            "Start with the guide. Concepts explains the engine's model; Benchmarks holds measured results. Views, typed CSS and persistence are documented in the Ranvier.View, Ranvier.Css and Ranvier.Persistence sites."
    )
    |> LightningCss.register
    |> Esbuild.register
    |> Nuglify.minifyHtml
    |> RanvierExamples.registerWith
        { RanvierExamples.defaults with
            Packages = [ "animejs", "4.5.0" ]
        }
    |> Versions.register versions
    |> Theme.register theme
    |> Site.collection (Theme.docs theme "content")
    |> Site.collection reference

/// The pages under docs/content that no menu lists: the landing page, which the navbar's brand links to.
let private unlistedPages = set [ "index.md" ]

/// <summary>
/// Runs the site. A <c>build</c> exits with 1, generating nothing, while <c>MenuCoverage.check</c> reports a page
/// outside every menu or a menu entry without a page; <c>watch</c> prints the same report and serves the site.
/// <c>check-menus</c> runs only the check, and exits with 1 on a report.
/// </summary>
[<EntryPoint>]
let main argv =
    let problems =
        MenuCoverage.check (Path.Combine (__SOURCE_DIRECTORY__, "content")) unlistedPages theme.Menus

    for problem in problems do
        eprintfn "menu coverage: %s" problem

    let failed = not problems.IsEmpty

    match argv with
    | [| "check-menus" |] -> if failed then 1 else 0
    | _ when failed && Array.contains "build" argv ->
        eprintfn "menu coverage: %d problem(s); the build stops before generating the site." problems.Length
        1
    | _ -> Nacara.run site argv
