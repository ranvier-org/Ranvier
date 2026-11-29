# Ranvier examples for Nacara

`Nacara.Plugin.Ranvier` scans Markdown and literate `.fsx` pages, compiles `Ranvier.View` components and interactive signal maps, renders static HTML during the site build, and bundles client hydration code. The scanner and renderer have no `Partas.Solid` dependency.

Install Fickl in the site's tool manifest, then reference this project from the Nacara site:

```shell
dotnet new tool-manifest
dotnet tool install fickl
```

Register after HTML minification so hydration markers are preserved:

```fsharp
open Nacara.Plugins

site
|> RanvierExamples.registerWith
    { Project = "examples/Examples.fsproj"
      Repository = ".."
      Packages = [] }
```

`Project` is relative to the Nacara project root, must reference `Ranvier.View.Dom`, and includes the types used by examples. `Repository` locates shared build configuration; `Packages` lists runtime npm dependencies to bundle (such as `"animejs", "4.5.0"`).

## Choose a fence

- **`fsharp ranvier`** renders a `Component<unit>` on the server and adopts/hydrates its HTML in the browser.
- **`fsharp map`** rewrites a scenario and `controls` list into an interactive [signal map](../content/guide/signal-maps.md) (`Ranvier.Docs.Maps` via `docs/maps/Ranvier.Docs.Maps.fsproj`).
- **`fsharp live`**, supplied by Nacara's `LiveExample` plugin, opens an in-browser editor that compiles F# via Fable standalone when **Run** is pressed and mounts into a fresh output frame.

### Component fences (`fsharp ranvier`)

An expression fence evaluates to `Component<unit>`:

````markdown
```fsharp ranvier
MyExamples.counter
```
````

Use `setup` for declarations shared by later fences on the page, or `render=counter` to render a component declared inside the current fence. `show=both` is the default; `show=output`, `show=inline`, and `show=code` control displayed code and preview; `id=counter` sets a stable host id. Code-only cells type-check alongside the page when it contains a rendered example. Both backtick and tilde fences work, and duplicate ids, invalid flags, or unclosed fences emit source-line diagnostics.

### Literate scripts (`.fsx`) and IntelliSense

For literate pages under `docs/content/guide`, load `docs/literate.fsx` inside a hidden block so editors provide full F# completion, tooltips, and diagnostics:

```fsharp
(*** hide ***)
#load "../../literate.fsx"

open Ranvier
open Ranvier.CE
open Ranvier.Docs.Maps

let graph = new Graph ()
let active = graph.Activate ()
```

Build the map dependencies once before opening `.fsx` pages in Rider or Ionide (and reload the editor session after engine/map changes):

```shell
dotnet build docs/maps/Ranvier.Docs.Maps.fsproj -c Debug -p:RanvierTrace=true
```

Place map blocks directly after a `(*** map ... ***)` literate annotation (supporting all `fsharp map` options). Keep each map block self-contained — browser compilation runs every map against its own fresh `Graph`, independent of `(*** hide ***)` setup:

```fsharp
(*** map replay speed=0.5 code=collapsed ***)
let count = signal { return 1 }
let doubled = memo { let! c = count in return c * 2 }
effect { let! d = doubled in ignore d }

controls [
    sliderSignal "Count" (1, 10) count [ 5 ]
    |> describe "The input refreshes doubled from 2 to 10."
    |> expect "doubled settles at 10" (fun () -> doubled.Peek = 10)
]

(*** hide ***)
active.Dispose ()
graph.Dispose ()
```

The docs build type-checks every `.fsx` script and executes all `expect` assertions under Fable and Node.js. See [`collection-views-and-aggregates.fsx`](../content/guide/collection-views-and-aggregates.fsx) for a complete literate guide.

## Browser editing (`fsharp live`)

The site pairs `Nacara.Plugin.Ranvier` with Nacara's `LiveExample` plugin using `docs/maps/Ranvier.Docs.Maps.fsproj` as the default preset. Standard `Ranvier.View` components need no Fable compiler plugin; packages requiring compiler plugins (such as `Ranvier.View.Arms` and `Arms.With` / `Arms.Match`) are excluded from the in-browser editor and require a local build.

When a preset references Xantham's DOM bindings, declare both packages in the site project and register `LiveExampleMetadata` from `obj/project.assets.json`:

```xml
<PackageReference Include="Xantham.Fable.Core.TS" Version="0.2.1" />
<PackageReference Include="Xantham.Fable.Core" Version="0.2.0" />
```

```fsharp
let assets = Path.Combine (__SOURCE_DIRECTORY__, "obj", "project.assets.json")

site
|> LiveExample.registerWith configureLiveExamples
|> LiveExampleMetadata.register
    [ LiveExampleMetadata.nuget assets "Xantham.Fable.Core.TS" "0.2.1" "net8.0" "Xantham.Fable.Core.TS"
      LiveExampleMetadata.nuget assets "Xantham.Fable.Core" "0.2.0" "net8.0" "Xantham.Fable.Core" ]
```

During the site build, `LiveExampleMetadata` prepares `.dll.txt` references and losslessly decompresses F# signature/optimization resources in those packages and `Fable.Precompiled.dll.txt` so the first browser compile avoids a ~2-minute decompression stall.

## Checks

```shell
dotnet run --project docs/maps/tests/Ranvier.Docs.Maps.Tests.fsproj
dotnet build docs/plugin/Nacara.Plugin.Ranvier.fsproj
dotnet fsi --exec docs/plugin/tests/MetadataTests.fsx
dotnet fsi --exec build.fsx -- docs
```

Playwright suites under `docs/maps/tests/browser` verify map hydration, replay scrubbing, source-line highlighting, and live-editor compilation.
