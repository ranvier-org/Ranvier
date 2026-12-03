module Ranvier.Build.Compatibility

open System
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Xml.Linq

let private el name =
    XName.Get (name)

let private attr name (node: XElement) =
    node.Attribute(el name).Value

let private read (path: string) =
    XDocument.Load path

let private run root command args =
    let info =
        ProcessStartInfo (command, WorkingDirectory = root, UseShellExecute = false)

    for arg in args do
        info.ArgumentList.Add (arg)

    use child = Process.Start info
    child.WaitForExit ()

    if child.ExitCode <> 0 then
        failwith (
            command
            + " "
            + String.concat " " args
            + " failed."
        )

let private validate id name path =
    use archive = ZipFile.OpenRead path

    let xml (entry: ZipArchiveEntry) =
        if isNull entry then
            failwith ("Missing package entry in " + id)

        use stream = entry.Open ()
        XDocument.Load stream

    let fable = xml (archive.GetEntry ("fable/" + name + ".fsproj"))
    let items = Seq.toList (fable.Descendants (el "Compile"))

    if items.IsEmpty then
        failwith (id + " has no Fable sources")

    for item in items do
        let includePath =
            "fable/"
            + (attr "Include" item).Replace('\\', '/')

        if
            not (isNull (item.Attribute (el "Condition")))
            || isNull (archive.GetEntry includePath)
        then
            failwith (
                id
                + " has unsupported or missing Fable source "
                + includePath
            )

    let spec =
        archive.Entries
        |> Seq.find (fun e -> e.Name.EndsWith (".nuspec", StringComparison.Ordinal))
        |> xml

    let dependencies =
        spec.Descendants ()
        |> Seq.filter (fun e -> e.Name.LocalName = "dependency")
        |> List.ofSeq

    if
        dependencies
        |> List.exists (fun e -> List.contains (attr "id" e) [ "Fable.Package.SDK"; "Fable.Core" ])
    then
        failwith (
            id
            + " includes Fable tooling as a runtime dependency"
        )

    let core =
        dependencies
        |> List.filter (fun e -> attr "id" e = "FSharp.Core")

    if
        core.Length <> 2
        || core
           |> List.exists (fun e -> attr "version" e <> "8.0.100")
    then
        failwith (
            id
            + " must declare FSharp.Core 8.0.100 for both targets"
        )

let verify (root: string) checkFable =
    let scratch = Directory.CreateTempSubdirectory ("ranvier-packages-")

    let directory name =
        Directory.CreateDirectory(Path.Combine (scratch.FullName, name)).FullName

    let feed, consumer = directory "feed", directory "consumer"

    let local name =
        Path.Combine (consumer, name)

    let dotnet = run root "dotnet"

    let project name =
        Path.Combine (root, "src", name, name + ".fsproj")

    let version name =
        ((read (project name)).Descendants(el "Version")
         |> Seq.find (fun x -> x.Value <> ""))
            .Value

    let restore target =
        dotnet [ "restore"; target; "--configfile"; local "NuGet.Config" ]

    let refs =
        [
            "Ranvier"
            "Ranvier.Elmish"
            "Ranvier.CSharp"
            "Ranvier.Query"
            "Ranvier.Wire"
        ]

    let entries = ResizeArray<string>()
    let packages = Path.Combine (scratch.FullName, "packages")

    try
        let config =
            XDocument.Parse (
                """<configuration><packageSources><clear/><add key="local"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources></configuration>"""
            )

        (config.Descendants (el "add") |> Seq.head).SetAttributeValue(el "value", feed)
        config.Save (local "NuGet.Config")
        File.Copy (Path.Combine (root, "Build/compat-consumer/Program.cs"), local "Program.cs")

        for traced in [ false; true ] do
            let id name =
                if traced then name + ".Traced" else name

            let cs =
                XDocument.Parse (
                    """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><WarningsAsErrors>NU1605</WarningsAsErrors></PropertyGroup><ItemGroup><PackageReference Include="FSharp.Core" Version="8.0.100" /></ItemGroup></Project>"""
                )

            (cs.Root.Element (el "PropertyGroup")).SetElementValue(el "RestorePackagesPath", packages)

            let addRef name =
                let reference = XElement (el "PackageReference")
                reference.SetAttributeValue (el "Include", id name)
                reference.SetAttributeValue (el "Version", version name)
                reference

            for name in refs do
                dotnet
                    [
                        "pack"
                        project name
                        "-c"
                        "Release"
                        "-p:RanvierTrace="
                        + traced.ToString().ToLowerInvariant()
                        "-o"
                        feed
                    ]

                validate (id name) name (Path.Combine (feed, id name + "." + version name + ".nupkg"))
                cs.Root.Element(el "ItemGroup").Add(addRef name)

            cs.Save (local "Consumer.csproj")
            restore (local "Consumer.csproj")
            dotnet [ "run"; "--project"; local "Consumer.csproj"; "-c"; "Release"; "--no-restore" ]

            if checkFable then
                let dir = Path.Combine (root, "fable/Ranvier.Tests.Fable")
                let fable = read (Path.Combine (dir, "Ranvier.Tests.Fable.fsproj"))

                for tag, key in [ "Compile", "Include"; "Import", "Project" ] do
                    for item in fable.Descendants (el tag) do
                        item.SetAttributeValue (el key, Path.GetFullPath ((attr key item).Replace('\\', '/'), dir))

                for item in Seq.toArray (fable.Descendants (el "ProjectReference")) do
                    item.ReplaceWith (addRef (Path.GetFileNameWithoutExtension ((attr "Include" item).Replace('\\', '/'))))

                (fable.Root.Element (el "PropertyGroup")).SetElementValue(el "RestorePackagesPath", packages)
                let target = local "FableConsumer.fsproj"
                fable.Save target
                restore target
                let output = local (if traced then "fable-traced" else "fable")

                dotnet (
                    [ "fickl"; target; "-e"; ".fs.js"; "-o"; output; "-c"; "Release" ]
                    @ (if traced then [ "--define"; "RANVIER_TRACE" ] else [])
                )

                File.WriteAllText (Path.Combine (output, "package.json"), """{"type":"module"}""")

                entries.Add (
                    Directory.GetFiles (output, "Main.fs.js", SearchOption.AllDirectories)
                    |> Array.exactlyOne
                )

        if checkFable then
            run
                root
                "node"
                ([ "fable/Ranvier.Tests.Fable/Report.mjs" ]
                 @ List.ofSeq entries
                 @ [ Path.Combine (scratch.FullName, "fable-compat.md") ])
    finally
        scratch.Delete true
