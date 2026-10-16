// What this file is:
// Multi-module package tests. `ModulePackageTests` is one xUnit collection in the package domain.
// What it does:
// Checks member discovery, target selection, identity and lock coverage, the merged package tree,
// library projection with module-qualified identities for source and source-free consumers,
// package-internal visibility across packages, member-file diagnostics and build determinism.
// Why and how:
// Corpus package cases cover single-package language behavior; these cases need F# because
// they inspect loader snapshots, locks, diagnostics and two-package or source-deleted builds.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "syntax")>]
type ModulePackageTests() =
    static let executable =
        "[package]\nname = \"modules\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"

    static let mainSource =
        "module Main;\n\nimport App.Scale.{Double};\n\nexport func Main(): i32\n{\n    return Double(21);\n}\n"

    static let scaleSource =
        "module App.Scale;\n\ninternal func Double(value: i32): i32\n{\n    return value + value;\n}\n"

    static let unitsSource = "module App.Units;\n\ninternal const Unit: i32 = 1;\n"

    // Writes `files` (relative path, text) in the given order under a fresh package root.
    static let writePackage name (manifest: string) (files: (string * string) list) =
        let root = Helpers.testArtifactRoot name
        File.WriteAllText(Path.Combine(root, "buk.toml"), manifest)

        for relative, text in files do
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        root

    static let load root =
        Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test"
        |> Helpers.get

    static let run executable =
        use child =
            Process.Start(ProcessStartInfo(executable, UseShellExecute = false, RedirectStandardOutput = true))

        child.StandardOutput.ReadToEnd() |> ignore
        child.WaitForExit()
        child.ExitCode

    static let members (snapshot: WorkspaceSnapshot) =
        PackageSources.members snapshot.Sources |> List.map _.RelativePath

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``package identity covers every member independent of creation order``() =
        let files =
            [ "src/main.buk", mainSource
              "src/scale.buk", scaleSource
              "src/nested/units.buk", unitsSource ]

        let forward = load (writePackage "modules-order" executable files)
        let backward = load (writePackage "modules-order" executable (List.rev files))

        Assert.Equal<string list>([ "src/main.buk"; "src/nested/units.buk"; "src/scale.buk" ], members forward)
        Assert.Equal<string list>(members forward, members backward)
        Assert.Equal(PackageSources.identity forward.Sources, PackageSources.identity backward.Sources)
        Assert.Equal(forward.Identity, backward.Identity)
        Assert.Equal("src/main.buk", (PackageSources.primary forward.Sources).RelativePath)

        // Editing one non-entry member changes the package identity and invalidates its lock.
        let root = Path.GetDirectoryName forward.ManifestPath
        let lockPath = Loader.writeLock forward
        let lock = File.ReadAllText lockPath
        Assert.Contains("\"schema\": \"buk.lock.v3\"", lock)

        for relative in members forward do
            Assert.Contains($"\"path\": \"{relative}\"", lock)

        File.AppendAllText(Path.Combine(root, "src", "nested", "units.buk"), "\n")
        let edited = load root
        Assert.NotEqual(forward.Identity, edited.Identity)
        Assert.True(Loader.verifyLock edited |> Result.isError)

    [<Theory; Trait("Category", "SourceSyntax")>]
    [<InlineData("path = \"src/windows.buk\"", "PRJ002")>]
    [<InlineData("paths = []", "PRJ003")>]
    [<InlineData("paths = [\"src/windows.buk\", \"src/windows.buk\"]", "PRJ004")>]
    [<InlineData("paths = [\"src/missing.buk\"]", "PRJ012")>]
    [<InlineData("paths = [\"../outside.buk\"]", "PRJ011")>]
    [<InlineData("paths = [\"src/notes.txt\"]", "PRJ007")>]
    member _.``target tables admit only a non-empty exact paths list``(field: string, expected: string) =
        let root =
            writePackage
                "modules-targets"
                (executable + $"[source.targets.\"{Helpers.target.Triple}\"]\n{field}\n")
                [ "src/main.buk", mainSource
                  "src/scale.buk", scaleSource
                  "src/windows.buk", "module Host;\n"
                  "src/notes.txt", "notes" ]

        match Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = expected)
        | Ok _ -> failwithf "target table '%s' was admitted" field

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``an entry listed only for another target is not a member``() =
        let other =
            Target.admittedTargets
            |> List.find (fun target -> target.Triple <> Helpers.target.Triple)

        let root =
            writePackage
                "modules-entry-target"
                (executable
                 + $"[source.targets.\"{Helpers.target.Triple}\"]\npaths = [\"src/scale.buk\"]\n[source.targets.\"{other.Triple}\"]\npaths = [\"src/main.buk\"]\n")
                [ "src/main.buk", mainSource; "src/scale.buk", scaleSource ]

        match Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ012")
        | Ok _ -> failwith "an excluded entry was loaded"

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``member trees share one package source space``() =
        let root =
            writePackage "modules-parse" executable [ "src/main.buk", mainSource; "src/scale.buk", scaleSource ]

        let sources = (load root).Sources
        let tree = Parser.parsePackage sources

        Assert.Equal(PackageSources.compositeFileId, tree.FileId)

        Assert.Equal<string list>(
            [ "Main"; "App.Scale" ],
            tree.Modules |> List.map (_.Path >> List.map _.Text >> String.concat ".")
        )

        Assert.Equal<string list>([ "src/main.buk"; "src/scale.buk" ], tree.Modules |> List.map _.File)

        // Member extents are disjoint, and each declaration range maps back to its own file.
        let first, second = tree.Modules[0].Extent, tree.Modules[1].Extent
        Assert.True(TextRange.finish first < second.Start)

        let double =
            tree.Functions
            |> List.find (fun function' -> function'.Name.Value.Text = "Double")

        let owner, local =
            PackageSources.localize double.Name.Value.Range sources |> Option.get

        Assert.Equal("src/scale.buk", owner.RelativePath)
        Assert.Equal("Double", (Text.content owner.Source).Substring(local.Start, local.Length))

        // A one-member package parses exactly like its only file.
        let single =
            PackageSources.single
                "main.buk"
                "src/main.buk"
                (Text.admit (SourceFileId.create 1) (Text.bytes (PackageSources.primary sources).Source)
                 |> Helpers.get)

        Assert.Equal(Parser.dump (Parser.parse (PackageSources.text single)), Parser.dump (Parser.parsePackage single))
        Assert.Equal(SourceFileId.create 1, (Parser.parsePackage single).FileId)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``library modules project module-qualified exports to source and source-free consumers``() =
        let root = Helpers.testArtifactRoot "modules-library"
        let model = Path.Combine(root, "model")
        let app = Path.Combine(root, "app")
        Directory.CreateDirectory(Path.Combine(model, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(app, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(model, "buk.toml"),
            "[package]\nname = \"model\"\nversion = \"1.0.0\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(model, "src", "shapes.buk"),
            "module Model.Shapes;\n\nimport Model.Units.{Meters, Scale};\n\nexport struct Square\n{\n    side: Meters;\n}\n\nexport func Area(square: Square): i32\n{\n    return Scale(square.side) * Scale(square.side);\n}\n\ninternal func Hidden(): i32\n{\n    return 1;\n}\n"
        )

        File.WriteAllText(
            Path.Combine(model, "src", "units.buk"),
            "module Model.Units;\n\nexport struct Meters\n{\n    value: i32;\n}\n\nexport func Make(value: i32): Meters\n{\n    return Meters { value: value };\n}\n\ninternal func Scale(meters: Meters): i32\n{\n    return meters.value;\n}\n"
        )

        let consumer =
            "module Main;\n\nimport Model.Shapes.{Square, Area};\nimport Model.Units.{Make};\n\nexport func Main(): i32\n{\n    let square = Square { side: Make(6) };\n    return Area(square) + 6;\n}\n"

        File.WriteAllText(Path.Combine(app, "src", "main.buk"), consumer)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../model\", version = \"1.0.0\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, run artifact.ExecutablePath)

        // The bundle names each export under its own module.
        let bundle = Path.Combine(root, "published", "model.bki")
        Directory.CreateDirectory(Path.GetDirectoryName bundle) |> ignore
        File.Copy(Path.Combine(output, "model.bki"), bundle)
        let text = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes bundle)
        Assert.Contains("model/Model.Shapes/function/Area", text)
        Assert.Contains("model/Model.Units/function/Make", text)
        Assert.DoesNotContain("function/Hidden", text)

        // Source-deleted, same-process consumption of the published bundle.
        Directory.Delete(model, true)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (System.Text.Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "model" |> Helpers.get, bundle, true ]
            |> Helpers.get

        let sourceFree =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, run sourceFree)

        // A multi-module consumer of the published bundle, and its failures in member coordinates.
        let consumerSources (helper: string) =
            [ "main.buk",
              "module Main;\n\nimport Model.Shapes.{Square, Area};\nimport Model.Units.{Make};\nimport App.Help.{Six};\n\nexport func Main(): i32\n{\n    let square = Square { side: Make(6) };\n    return Area(square) + Six();\n}\n"
              "help.buk", helper ]
            |> List.map (fun (name, text: string) ->
                Path.Combine(app, "src", name), "src/" + name, Text.Encoding.UTF8.GetBytes text)
            |> PackageSources.create manifest (Some "src/main.buk")
            |> Result.mapError string
            |> Helpers.get

        let compilePackage helper =
            Service.compilePublishedPackageSourceFree
                (Target.admittedHost () |> Helpers.get)
                (consumerSources helper)
                [ StableKey.create "model" |> Helpers.get, bundle, true ]

        let packaged =
            compilePackage "module App.Help;\n\ninternal func Six(): i32\n{\n    return 6;\n}\n"
            |> Helpers.get

        let packagedExecutable =
            NativeSupport.linkPublishedConsumer
                artifact
                packaged.Artifact.Objects
                []
                (Path.Combine(root, "source-free-package"))

        Assert.Equal(42, run packagedExecutable)

        let failing =
            "module App.Help;\n\ninternal func Six(): i32\n{\n    return Missing();\n}\n"

        match compilePackage failing with
        | Error(ConsumerDiagnostics diagnostics) ->
            let diagnostic =
                diagnostics |> List.find (fun diagnostic -> diagnostic.Id = "SEM017")

            let help = PackageSources.members (consumerSources failing) |> List.item 0
            Assert.Equal("src/help.buk", help.RelativePath)
            Assert.Equal(Some(Text.fileId help.Source), diagnostic.FileId)
            Assert.Equal(failing.IndexOf("Missing"), diagnostic.Range.Value.Start)
        | other -> failwithf "expected SEM017 in src/help.buk, got %A" other

    // A function and a text constant (TEXT-CONST-001) share the package visibility rule.
    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an internal declaration is rejected from a dependent package with its declaring file``(constant: bool) =
        let root =
            Helpers.testArtifactRoot (
                if constant then
                    "modules-internal-const"
                else
                    "modules-internal"
            )

        let declaration, value =
            if constant then
                "internal const Helper: StringView = \"bsum\";\n", "i32.Truncate(Helper.ByteLength())"
            else
                "internal func Helper(): i32\n{\n    return 42;\n}\n", "Helper()"

        let library = Path.Combine(root, "library")
        let app = Path.Combine(root, "app")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(app, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"library\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(library, "src", "api.buk"),
            $"module Library.Api;\n\nimport Library.Detail.{{Helper}};\n\nexport func Value(): i32\n{{\n    return {value};\n}}\n"
        )

        File.WriteAllText(Path.Combine(library, "src", "detail.buk"), "module Library.Detail;\n\n" + declaration)

        File.WriteAllText(
            Path.Combine(app, "src", "main.buk"),
            $"module Main;\n\nimport Library.Detail.{{Helper}};\n\nexport func Main(): i32\n{{\n    return {value};\n}}\n"
        )

        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nlibrary = { path = \"../library\" }\n"
        )

        match Service.build manifest (Path.Combine(root, "out")) with
        | Error(UserDiagnostics [ diagnostic ]) ->
            Assert.Equal("SEM212", diagnostic.Id)
            Assert.Contains("internal to package 'library'", diagnostic.Message)
            Assert.Contains("src/detail.buk", diagnostic.Message)
            let source = Service.rootDiagnosticSource manifest |> List.exactlyOne
            Assert.Equal(Some(Text.fileId source.Content), diagnostic.FileId)
        | other -> failwithf "expected one SEM212, got %A" other

    [<Fact; Trait("Category", "Native")>]
    member _.``diagnostics carry the member file id and render its path``() =
        let root =
            writePackage
                "modules-diagnostics"
                executable
                [ "src/main.buk", mainSource
                  "src/scale.buk",
                  "module App.Scale;\n\ninternal func Double(value: i32): i32\n{\n    return Missing(value);\n}\n" ]

        let manifest = Path.Combine(root, "buk.toml")

        match Service.build manifest (Path.Combine(root, "out")) with
        | Error(UserDiagnostics [ diagnostic ]) ->
            let sources = Service.rootDiagnosticSource manifest
            Assert.Equal(2, sources.Length)

            let scale =
                sources |> List.find (fun source -> source.SourceFile.EndsWith("scale.buk"))

            Assert.Equal(Some(Text.fileId scale.Content), diagnostic.FileId)

            let location =
                Diagnostics.tryLocation (Diagnostics.lookup sources) diagnostic |> Option.get

            Assert.Equal((5, 12), (location.Line, location.Column))

            let rendered = Diagnostics.renderWithSource (Diagnostics.lookup sources) diagnostic
            Assert.StartsWith(scale.SourceFile + ":5:12: SEM017", rendered)
        | other -> failwithf "expected one SEM017 in scale.buk, got %A" other

    [<Fact; Trait("Category", "Native")>]
    member _.``the executable does not depend on file creation order``() =
        let files =
            [ "src/main.buk", mainSource
              "src/scale.buk", scaleSource
              "src/nested/units.buk", unitsSource ]

        let build (files: (string * string) list) =
            let root = writePackage "modules-determinism" executable files

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, run artifact.ExecutablePath)

            NativeSupport.objectIdentity artifact.ObjectPaths,
            File.ReadAllBytes artifact.ExecutablePath,
            (load root).Identity

        let forwardObject, forwardExecutable, forwardIdentity = build files
        let backwardObject, backwardExecutable, backwardIdentity = build (List.rev files)
        Assert.Equal(forwardIdentity, backwardIdentity)
        Assert.Equal(forwardObject, backwardObject)
        Assert.Equal<byte>(forwardExecutable, backwardExecutable)

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``package members are ordered and numbered by ordinal path whatever the input order``() =
        // NTFS enumeration order differs from ordinal order for these names.
        let files =
            [ "C:/p/src/_x.buk", "src/_x.buk", "module X;"
              "C:/p/src/B.buk", "src/B.buk", "module B;"
              "C:/p/src/a.buk", "src/a.buk", "module A;" ]
            |> List.map (fun (path, relative, text) -> path, relative, System.Text.Encoding.UTF8.GetBytes(text: string))

        let expected = [ "src/B.buk"; "src/_x.buk"; "src/a.buk" ]

        for permutation in [ files; List.rev files; [ files[1]; files[2]; files[0] ] ] do
            let sources =
                PackageSources.create "C:/p/buk.toml" None permutation
                |> Result.mapError string
                |> Helpers.get

            let members = PackageSources.members sources
            Assert.Equal<string list>(expected, members |> List.map _.RelativePath)

            Assert.Equal<int list>([ 1; 2; 3 ], members |> List.map (_.Source >> Text.fileId >> SourceFileId.value))

        match PackageSources.create "C:/p/buk.toml" None [ files[0]; files[0] ] with
        | Error(_, problem) -> Assert.Contains("twice", problem)
        | Ok _ -> failwith "a duplicate member path was admitted"

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``member discovery rejects links and enforces depth and entry limits``() =
        let root =
            writePackage "modules-limits" executable [ "src/main.buk", mainSource; "src/a/b/c/scale.buk", scaleSource ]

        let manifest = Path.Combine(root, "buk.toml")

        let load limits =
            Loader.loadWithPolicy Threading.CancellationToken.None limits manifest Helpers.target "release" "test"

        match
            load
                { QueryLimits.defaults with
                    MaxSourceDepth = 2 }
        with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ019")
        | Ok _ -> failwith "the source depth limit was not enforced"

        match
            load
                { QueryLimits.defaults with
                    MaxSourceEntries = 3 }
        with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ019")
        | Ok _ -> failwith "the source entry limit was not enforced"

        Assert.True(load QueryLimits.defaults |> Result.isOk)

        // A junction inside the source root is never followed.
        let target = Helpers.testArtifactRoot "modules-link-target"
        File.WriteAllText(Path.Combine(target, "other.buk"), "module Other;\n")
        let start = ProcessStartInfo("cmd.exe", UseShellExecute = false)

        [ "/d"; "/c"; "mklink"; "/J"; Path.Combine(root, "src", "linked"); target ]
        |> List.iter start.ArgumentList.Add

        use child = Process.Start start
        child.WaitForExit()
        Assert.Equal(0, child.ExitCode)

        match load QueryLimits.defaults with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ011")
        | Ok _ -> failwith "a junction under the source root was followed"

    [<Fact; Trait("Category", "Native")>]
    member _.``diagnostics localize at member ends, in empty members and in CRLF members``() =
        let check (files: (string * string) list) (file: string) (id: string) (line: int) (column: int) =
            let root = writePackage "modules-localize" executable files
            let manifest = Path.Combine(root, "buk.toml")

            match Service.build manifest (Path.Combine(root, "out")) with
            | Error(UserDiagnostics diagnostics) ->
                let sources = Service.rootDiagnosticSource manifest
                let owner = sources |> List.find (fun source -> source.SourceFile.EndsWith(file))

                let located =
                    diagnostics
                    |> List.filter (fun diagnostic -> diagnostic.Id = id)
                    |> List.map (fun diagnostic ->
                        diagnostic.FileId, Diagnostics.tryLocation (Diagnostics.lookup sources) diagnostic)

                Assert.Contains(
                    located,
                    fun (fileId, location) ->
                        fileId = Some(Text.fileId owner.Content)
                        && location
                           |> Option.exists (fun value -> value.Line = line && value.Column = column)
                )
            | other -> failwithf "expected %s in %s, got %A" id file other

        // The end of a member that is not last: a missing close brace at its EOF.
        check
            [ "src/main.buk", mainSource
              "src/scale.buk",
              "module App.Scale;\n\ninternal func Double(value: i32): i32\n{\n    return value + value;\n"
              "src/zz.buk", "module App.Last;\n" ]
            "scale.buk"
            "SYN014"
            6
            1

        // An empty member reports its missing module header in its own file, also when it sorts
        // first and the diagnostic sits at package offset 0.
        check [ "src/main.buk", mainSource; "src/scale.buk", scaleSource; "src/z.buk", "" ] "z.buk" "SYN001" 1 1
        check [ "src/a.buk", ""; "src/main.buk", mainSource; "src/scale.buk", scaleSource ] "a.buk" "SYN001" 1 1

        // A type normalization failure is reported at the type syntax that requested it, in its
        // own member, not at the first member's start.
        check
            [ "src/main.buk", "module Main;\n\nexport func Main(): i32\n{\n    return 42;\n}\n"
              "src/z.buk",
              "module Zed;\n\ninternal struct Tag[T]\n{\n    n: i32;\n}\n\ninternal func F(t: Tag[Allocator]): i32\n{\n    return 1;\n}\n" ]
            "z.buk"
            "SEM148"
            8
            20

        // CRLF line ends do not shift columns.
        check
            [ "src/main.buk", mainSource
              "src/scale.buk",
              "module App.Scale;\r\n\r\ninternal func Double(value: i32): i32\r\n{\r\n    return Missing(value);\r\n}\r\n" ]
            "scale.buk"
            "SEM017"
            5
            12

    [<Fact; Trait("Category", "Native")>]
    member _.``visibility diagnostics name both files``() =
        let root =
            writePackage
                "modules-messages"
                executable
                [ "src/main.buk",
                  "module Main;\n\nimport Parts.Tile.{Make};\n\nexport func Main(): i32\n{\n    return Hidden() + Make().size;\n}\n"
                  "src/tile.buk",
                  "module Parts.Tile;\n\nstruct Tile\n{\n    size: i32;\n}\n\nfunc Hidden(): i32\n{\n    return 1;\n}\n\ninternal func Make(): Tile\n{\n    return Tile { size: 41 };\n}\n" ]

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) ->
            for id in [ "SEM363"; "SEM369" ] do
                let diagnostic = diagnostics |> List.find (fun diagnostic -> diagnostic.Id = id)
                Assert.Contains("module Parts.Tile (src/tile.buk)", diagnostic.Message)
                Assert.Contains("module Main (src/main.buk)", diagnostic.Message)
        | other -> failwithf "expected SEM363 and SEM369, got %A" other

    // RECURSIVE-STORAGE-001 (RS2, RS8): the SEM150 reports of one obligation-carrying
    // application requested from two members are ordered by the package source path, then
    // offset. The module names sort the other way (src/a.buk declares Zeta.Hold, src/z.buk
    // declares Alpha.Hold), and the later file's report has the smaller offset, so neither
    // module-name nor offset order passes.
    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``recursive storage reports follow the package source path order``() =
        let first =
            "// a longer header comment that moves the request past the other file's\nmodule Zeta.Hold;\nimport Shapes.{Handle, Tree};\ninternal struct HoldZ { Item: Tree[Handle]; }\n"

        let second =
            "module Alpha.Hold;\nimport Shapes.{Handle, Tree};\ninternal struct HoldA { Item: Tree[Handle]; }\n"

        let root =
            writePackage
                "modules-recursive-order"
                executable
                [ "src/main.buk", "module Main;\n\nexport func Main(): i32 { return 42; }\n"
                  "src/shapes.buk",
                  "module Shapes;\n@must_drop internal struct Handle { Id: i32; @cleanup func Close(take self) { return; } }\ninternal struct Tree[T] { Value: T; Kids: List[Tree[T]]; }\n"
                  "src/z.buk", second
                  "src/a.buk", first ]

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let reported =
            report.Diagnostics
            |> List.filter (fun value -> value.Id = "SEM150")
            |> List.map (fun value -> value.File, value.Range |> Option.map _.Start)

        Assert.Equal<(string option * int option) list>(
            [ Some "src/a.buk", Some(first.IndexOf "Tree[Handle]")
              Some "src/z.buk", Some(second.IndexOf "Tree[Handle]") ],
            reported
        )

    [<Fact; Trait("Category", "Native")>]
    member _.``semantic reports name the member file of each diagnostic and fix``() =
        let scale =
            "module App.Scale;\n\ninternal func Double(value: i32): i32\n{\n    return Missing(value);\n}\n"

        let root =
            writePackage "modules-facts" executable [ "src/main.buk", mainSource; "src/scale.buk", scale ]

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let diagnostic = report.Diagnostics |> List.find (fun value -> value.Id = "SEM017")
        Assert.Equal(Some "src/scale.buk", diagnostic.File)
        Assert.Equal(scale.IndexOf("Missing"), diagnostic.Range.Value.Start)

        // A canonical fix in a non-primary member names that member, its local range and its
        // content fingerprint, and applies to that file alone.
        let legacy =
            "module Zed;\n\ninternal func Legacy(using storage: Allocator): i32\n{\n    return 42;\n}\n"

        let migrating =
            writePackage
                "modules-facts-fix"
                executable
                [ "src/main.buk",
                  "module Main;\n\nimport Zed.{Legacy};\n\nexport func Main(in storage: Allocator): i32\n{\n    return Legacy();\n}\n"
                  "src/z.buk", legacy ]

        let migration =
            Service.semanticReport "check" (Path.Combine(migrating, "buk.toml"))
            |> Helpers.get

        let fix = migration.Fixes |> List.find (fun fix -> fix.Id = "CAN010")
        let bytes = Text.Encoding.UTF8.GetBytes legacy
        Assert.Equal(Some "src/z.buk", fix.File)
        Assert.Equal(legacy.IndexOf("using"), fix.Range.Start)

        Assert.Equal(
            ContentHash.value (Text.hash (Text.admit (SourceFileId.create 1) bytes |> Helpers.get)),
            fix.SourceFingerprint
        )

        let migrated = Service.applySemanticFix bytes fix |> Helpers.get
        Assert.Contains("func Legacy(in storage: Allocator)", Text.Encoding.UTF8.GetString migrated)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``cross-module conformances, defaults and dependent libraries project and link``() =
        let root = Helpers.testArtifactRoot "modules-conformance"

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        write "plib/buk.toml" "[package]\nname = \"plib\"\nkind = \"library\"\nroot = \"src\"\n"

        // The conformance lives in P.A while its type lives in P.B; P.B also owns an interface
        // with a default method that a P.A type adopts.
        write
            "plib/src/a.buk"
            "module P.A;\n\nimport P.B.{Parcel, Reader};\n\nexport interface Measured\n{\n    func Measure(self): i32;\n}\n\nconform Parcel to Measured\n{\n    func Measure(self): i32 { return self.weight; }\n}\n\nexport struct Plain\n{\n    value: i32;\n}\n\nconform Plain to Reader;\n"

        write
            "plib/src/b.buk"
            "module P.B;\n\nexport struct Parcel\n{\n    weight: i32;\n}\n\nexport interface Reader\n{\n    func Read(self): i32 { return 20; }\n}\n"

        write
            "mid/buk.toml"
            "[package]\nname = \"mid\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nplib = { path = \"../plib\" }\n"

        write
            "mid/src/api.buk"
            "module Mid.Api;\n\nimport Mid.Detail.{Base};\n\nexport func Total(): i32\n{\n    return Base() + 2;\n}\n"

        write
            "mid/src/detail.buk"
            "module Mid.Detail;\n\nimport P.A.{Measured, Plain};\nimport P.B.{Parcel, Reader};\n\ninternal func Base(): i32\n{\n    let parcel = Parcel { weight: 20 };\n    let plain = Plain { value: 0 };\n    return parcel.Measure() + plain.Read() - 20;\n}\n"

        let consumer =
            "module Main;\n\nimport P.A.{Measured, Plain};\nimport P.B.{Parcel, Reader};\nimport Mid.Api.{Total};\n\nexport func Main(): i32\n{\n    let parcel = Parcel { weight: 10 };\n    let plain = Plain { value: 0 };\n    return parcel.Measure() + plain.Read() + Total() - 10;\n}\n"

        write "app/src/main.buk" consumer

        write
            "app/buk.toml"
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nplib = { path = \"../plib\" }\nmid = { path = \"../mid\" }\n"

        let output = Path.Combine(root, "out")

        let artifact =
            Service.build (Path.Combine(root, "app", "buk.toml")) output |> Helpers.get

        Assert.Equal(42, run artifact.ExecutablePath)

        // Source-deleted consumption of both published libraries.
        let published = Path.Combine(root, "published")
        Directory.CreateDirectory published |> ignore

        let bundle name =
            let path = Path.Combine(published, name + ".bki")
            File.Copy(Path.Combine(output, name + ".bki"), path)
            path

        let plib = bundle "plib"
        let mid = bundle "mid"
        Directory.Delete(Path.Combine(root, "plib"), true)
        Directory.Delete(Path.Combine(root, "mid"), true)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (System.Text.Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "plib" |> Helpers.get, plib, true
                  StableKey.create "mid" |> Helpers.get, mid, true ]
            |> Helpers.get

        let sourceFree =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, run sourceFree)

    // RawFfi authority is per exact module: the importing module needs it, whichever is primary.
    // With `mainImports`, Main imports the same raw FFI name too, so an authorized importer
    // precedes the unauthorized one.
    static member RawFfiCases: obj array seq =
        [ [| box "App.Io"; box false; box true |]
          [| box "Main"; box false; box false |]
          [| box "Main"; box true; box false |]
          [| box "Main\", \"App.Io"; box true; box true |] ]

    [<Theory; MemberData(nameof ModulePackageTests.RawFfiCases); Trait("Category", "Native")>]
    member _.``raw FFI authority follows the importing module``(modules: string, mainImports: bool, admitted: bool) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let import, call =
            if OperatingSystem.IsWindows() then
                "import Std.Sys.Console.{GetStdHandle};", "let handle = GetStdHandle(4294967285);"
            else
                "import Std.Sys.Process.{close};", "let status = close(4095);"

        let root =
            writePackage
                "modules-rawffi"
                (executable + "version = \"0.1.0\"\n")
                [ "src/main.buk",
                  (if mainImports then import + "\n" else "")
                  |> sprintf
                      "module Main;\n\n%simport App.Io.{Probe};\n\nexport func Main(): i32\n{\n    return Probe() + 41;\n}\n"
                  "src/io.buk",
                  $"module App.Io;\n\n{import}\n\ninternal func Probe(): i32\n{{\n    unsafe \"the standard handle query has no preconditions\" {{ {call} }}\n    return 1;\n}}\n" ]

        let dependencies =
            [ "console", "Std.Sys.Console"
              "process", "Std.Sys.Process"
              "kernel", "Std.Kernel" ]
            |> List.map (fun (alias, package) ->
                let relative =
                    Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

                $"{alias} = {{ path = \"{relative}\", version = \"0.1.0\" }}")
            |> String.concat "\n"

        let manifest = Path.Combine(root, "buk.toml")

        File.AppendAllText(
            manifest,
            "[dependencies]\n"
            + dependencies
            + $"\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"{modules}\"]\n"
        )

        Service.grantResolvedAuthority
            manifest
            [ "modules"; "Buk.Std.Kernel"; "Buk.Std.Sys.Console"; "Buk.Std.Sys.Process" ]
        |> Helpers.get
        |> ignore

        match Service.build manifest (Path.Combine(root, "out")), admitted with
        | Ok artifact, true -> Assert.Equal(42, run artifact.ExecutablePath)
        | Error(UserDiagnostics diagnostics), false ->
            // Exactly one report, at the unauthorized module's import, naming that module.
            let diagnostic =
                diagnostics
                |> List.filter (fun diagnostic -> diagnostic.Id = "SEM236")
                |> List.exactlyOne

            let sources = Service.rootDiagnosticSource manifest
            let io = sources |> List.find (fun source -> source.SourceFile.EndsWith("io.buk"))
            Assert.Equal(Some(Text.fileId io.Content), diagnostic.FileId)
            Assert.Contains("App.Io", diagnostic.Message)
        | other, _ -> failwithf "RawFfi for [%s]: unexpected %A" modules other

    [<Fact; Trait("Category", "Native")>]
    member _.``a trusted declaration outside the primary module runs after a grant and is refused without``() =
        let build grant =
            let root =
                writePackage
                    (if grant then
                         "modules-trusted"
                     else
                         "modules-trusted-ungranted")
                    executable
                    [ "src/main.buk",
                      // A trusted boundary suspends; Main itself stays synchronous.
                      "module Main;\n\nimport Zed.{Boundary};\n\nfunc Drive(): i32\n{\n    return await Boundary(42);\n}\n\nexport func Main(): i32\n{\n    return 42;\n}\n"
                      "src/z.buk", "module Zed;\n\ninternal trusted func Boundary(value: i32): i32 { return value; }\n" ]

            let manifest = Path.Combine(root, "buk.toml")

            if grant then
                Service.grantResolvedAuthority manifest [ "modules" ] |> Helpers.get |> ignore

            Service.build manifest (Path.Combine(root, "out"))

        match build true with
        | Ok artifact -> Assert.Equal(42, run artifact.ExecutablePath)
        | Error failure -> failwithf "the granted trusted declaration did not build: %A" failure

        match build false with
        | Error(UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM306" || diagnostic.Id = "PRJ032")
        | other -> failwithf "an ungranted trusted declaration was admitted: %A" other

    [<Fact; Trait("Category", "Native")>]
    member _.``canonical semantics are requested for a canonical type in a non-primary module``() =
        let ids (moduleName: string) =
            let root =
                writePackage
                    "modules-canonical"
                    "[package]\nname = \"Buk.Std.Kernel\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
                    // PRJ032 explains a binding failure, so the entry has one.
                    [ "src/main.buk", "module Main;\n\nexport func Main(): i32\n{\n    return Missing();\n}\n"
                      "src/kernel.buk", $"module {moduleName};\n\nexport struct HashState\n{{\n    value: i32;\n}}\n" ]

            match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
            | Ok _ -> []
            | Error(UserDiagnostics diagnostics) -> diagnostics |> List.map _.Id
            | Error other -> [ $"{other}" ]

        Assert.Contains("PRJ032", ids "Std.Kernel")
        Assert.DoesNotContain("PRJ032", ids "Other.Kernel")

    // One owner per import path: the current package's modules and the dependencies' exported
    // modules; a dependency module without exports serves an import only when nothing else can.
    static member ImportOwnerCases: obj array seq =
        [ [| box "internal func Seed(): i32 { return 1; }"; box true; box "" |]
          [| box "internal func Seed(): i32 { return 1; }"; box false; box "SEM212" |]
          [| box "export func Seed(): i32 { return 1; }"; box true; box "SEM367" |] ]

    [<Theory; MemberData(nameof ModulePackageTests.ImportOwnerCases); Trait("Category", "Native")>]
    member _.``an import path has one owning package``(dependencySeed: string, localTwin: bool, expected: string) =
        let root =
            Helpers.testArtifactRoot (
                match localTwin, expected with
                | true, "" -> "modules-owner-local"
                | false, _ -> "modules-owner-dependency"
                | true, _ -> "modules-owner-ambiguous"
            )

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        write "lib2/buk.toml" "[package]\nname = \"lib2\"\nkind = \"library\"\nroot = \"src\"\n"

        write
            "lib2/src/api.buk"
            "module L2.Api;\n\nimport L2.Hidden.{Seed};\n\nexport func Value(): i32\n{\n    return Seed();\n}\n"

        write "lib2/src/hidden.buk" $"module L2.Hidden;\n\n{dependencySeed}\n"

        write
            "app/buk.toml"
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nlib2 = { path = \"../lib2\" }\n"

        write
            "app/src/main.buk"
            "module Main;\n\nimport L2.Hidden.{Seed};\nimport L2.Api.{Value};\n\nexport func Main(): i32\n{\n    return Seed() + Value() + 40;\n}\n"

        if localTwin then
            write "app/src/hidden.buk" "module L2.Hidden;\n\ninternal func Seed(): i32\n{\n    return 1;\n}\n"

        match Service.build (Path.Combine(root, "app", "buk.toml")) (Path.Combine(root, "out")), expected with
        | Ok artifact, "" -> Assert.Equal(42, run artifact.ExecutablePath)
        | Error(UserDiagnostics diagnostics), id when id <> "" ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = id)
        | other, _ -> failwithf "expected '%s', got %A" expected other

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``an entry spelled with another case names the matched member as primary``() =
        if OperatingSystem.IsWindows() then
            let root =
                writePackage
                    "modules-entry-case"
                    (executable.Replace("src/main.buk", "src/Main.buk"))
                    [ "src/main.buk", mainSource; "src/scale.buk", scaleSource ]

            let snapshot = load root
            Assert.Equal("src/main.buk", (PackageSources.primary snapshot.Sources).RelativePath)

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``a synthesized default-noop conformance records the primary module``() =
        // `src/a.buk` sorts first but the entry module Main is primary; the request comes from Zed.
        let root =
            writePackage
                "modules-synthesized"
                executable
                [ "src/a.buk",
                  "module Aaa;\n\n@default_noop internal interface Cleanup[T]\n{\n    func Cleanup(take value: T) [noalloc, no_panic, no_trap];\n}\n\ninternal type Work = scoped noalloc no_panic no_trap func take(): i32;\n\ninternal func Invoke(take work: Work, using cleanup: Cleanup[Work]): i32\n{\n    cleanup.Cleanup(take work);\n    return 42;\n}\n"
                  "src/main.buk",
                  "module Main;\n\nimport Zed.{Run};\n\nexport func Main(): i32\n{\n    return Run();\n}\n"
                  "src/z.buk",
                  "module Zed;\n\nimport Aaa.{Invoke, Work};\n\ninternal func Run(): i32\n{\n    let work: Work = || 42;\n    return Invoke(take work);\n}\n" ]

        let tree = Parser.parsePackage (load root).Sources

        let bound =
            Binding.bindModule (SemanticContext.create ()) tree
            |> Result.mapError (List.map Diagnostics.render >> String.concat "\n")
            |> Helpers.get

        let synthesized = bound.Modules.Conformances |> Map.toList
        Assert.NotEmpty synthesized
        Assert.All(synthesized, fun (_, module') -> Assert.Equal("Main", module'))

        let witnesses =
            bound.Functions
            |> List.filter _.ConformanceId.IsSome
            |> List.map (fun function' -> bound.Modules.Functions[function'.FunctionId])

        Assert.All(witnesses, fun module' -> Assert.Equal("Main", module'))

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("Std.Kernel")>]
    [<InlineData("Nope")>]
    member _.``a dependency import never makes another module's private declaration visible``(path: string) =
        let root =
            writePackage
                "modules-dependency-leak"
                executable
                [ "src/main.buk",
                  $"module Main;\n\nimport {path}.{{Max}};\n\nexport func Main(): i32\n{{\n    return Max(42, 1);\n}}\n"
                  "src/b.buk", "module Parts.Local;\n\nfunc Max(left: i32, right: i32): i32\n{\n    return left;\n}\n" ]

        let manifest = Path.Combine(root, "buk.toml")

        // Every session uses import preparation, so the missing path is rejected before
        // binding and cannot leak Parts.Local's private declaration into Main.
        match Service.emitHir manifest with
        | Error(UserDiagnostics diagnostics) ->
            let diagnostic =
                diagnostics |> List.find (fun diagnostic -> diagnostic.Id = "SEM211")

            let sources = Service.rootDiagnosticSource manifest

            let main =
                sources |> List.find (fun source -> source.SourceFile.EndsWith("main.buk"))

            Assert.Equal(Some(Text.fileId main.Content), diagnostic.FileId)

            Assert.Equal(
                "import path does not name a module of this package or a declared dependency",
                diagnostic.Message
            )

            Assert.DoesNotContain(diagnostics, fun diagnostic -> diagnostic.Id = "SEM363")
        | other -> failwithf "a private declaration was reached through a dependency import: %A" other

    // raw_ffi_modules, the module holding `@link`, and the expected diagnostic (empty: builds).
    static member NonPrimaryExternCases: obj array seq =
        [ [| box "Lib.Native"; box "native"; box "" |]
          [| box "Lib.Api"; box "native"; box "SEM236" |]
          [| box "Lib.Native"; box "api"; box "SEM239" |] ]

    [<Theory; MemberData(nameof ModulePackageTests.NonPrimaryExternCases); Trait("Category", "Native")>]
    member _.``an extern in a non-primary module follows its own module's link and authority``
        (authorized: string, linked: string, expected: string)
        =
        let root = Helpers.testArtifactRoot "modules-extern"
        let library = Path.Combine(root, "lib")
        let app = Path.Combine(root, "app")
        let target = Target.admittedHost () |> Helpers.get

        let symbol, resultType, sdkName =
            if OperatingSystem.IsWindows() then
                "GetCurrentProcessId", "C.UInt", "Kernel32.lib"
            else
                "getpid", "i32", "c"

        let write (path: string) (text: string) =
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        let link module' =
            if linked = module' then "@link(system)\n" else ""

        let apiLink, nativeLink = link "api", link "native"

        // `src/api.buk` sorts first; the extern lives in Lib.Native, reached from Lib.Api through
        // an internal wrapper.
        write
            (Path.Combine(library, "src", "api.buk"))
            $"{apiLink}module Lib.Api;\n\nimport Lib.Native.{{ProcessId}};\n\nexport func Answer(): i32\n{{\n    ProcessId();\n    return 42;\n}}\n"

        write
            (Path.Combine(library, "src", "native.buk"))
            $"{nativeLink}module Lib.Native;\n\nexport extern unsafe func {symbol}(): {resultType};\n\ninternal func ProcessId(): {resultType}\n{{\n    unsafe \"the process identity query has no preconditions\" {{ return {symbol}(); }}\n}}\n"

        let libraryManifest = Path.Combine(library, "buk.toml")

        write
            libraryManifest
            $"""[package]
name = "raw_modules"
version = "1.0.0"
kind = "library"
root = "src"

[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["{authorized}"]

[native.system]

[native.system.targets."{target.Triple}"]
order = [{{ input = "system" }}]

[native.system.targets."{target.Triple}".inputs.system]
kind = "system-library"
name = "{sdkName}"
"""

        if expected = "" then
            write
                (Path.Combine(app, "src", "main.buk"))
                "module Main;\n\nimport Lib.Api.{Answer};\n\nexport func Main(): i32\n{\n    return Answer();\n}\n"

            let manifest = Path.Combine(app, "buk.toml")

            write
                manifest
                "[package]\nname = \"extern_app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nraw = { path = \"../lib\", version = \"1.0.0\" }\n"

            Service.grantResolvedAuthority manifest [ "raw_modules" ]
            |> Helpers.get
            |> ignore

            let output = Path.Combine(root, "out")
            let artifact = Service.build manifest output |> Helpers.get
            Assert.Equal(42, run artifact.ExecutablePath)

            // The extern projects under its declaring module.
            let text =
                System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(output, "raw_modules.bki")))

            Assert.Contains($"raw_modules/Lib.Native/ffi/{symbol}", text)
            Assert.DoesNotContain($"raw_modules/Lib.Api/ffi/", text)
        else
            Service.grantResolvedAuthority libraryManifest [ "raw_modules" ]
            |> Helpers.get
            |> ignore

            match Service.build libraryManifest (Path.Combine(root, "out")) with
            | Error(UserDiagnostics diagnostics) ->
                let diagnostic =
                    diagnostics
                    |> List.filter (fun diagnostic -> diagnostic.Id = expected)
                    |> List.exactlyOne

                let native =
                    Service.rootDiagnosticSource libraryManifest
                    |> List.find (fun source -> source.SourceFile.EndsWith("native.buk"))

                Assert.Equal(Some(Text.fileId native.Content), diagnostic.FileId)
            | other -> failwithf "expected %s in native.buk, got %A" expected other

    // raw_ffi_modules of a package whose Lib.Native declares an extern that Main imports directly.
    static member SiblingExternCases: obj array seq =
        [ [| box "Lib.Native"; box "SEM236" |]
          [| box "Lib.Native\", \"Main"; box "" |] ]

    // An import problem is found before binding, so no missing authority explains it: `facts` and
    // `build` report exactly the import diagnostic for a package whose requested RawFfi authority
    // has no grant (decision MN6).
    [<Fact; Trait("Category", "Native")>]
    member _.``facts and build agree on an import problem of a package without its grant``() =
        let target = Target.admittedHost () |> Helpers.get

        let symbol, resultType, sdkName =
            if OperatingSystem.IsWindows() then
                "GetCurrentProcessId", "C.UInt", "Kernel32.lib"
            else
                "getpid", "i32", "c"

        let root =
            writePackage
                "modules-ungranted-import"
                (executable
                 + $"[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\"]\n\n[native.system]\n\n[native.system.targets.\"{target.Triple}\"]\norder = [{{ input = \"system\" }}]\n\n[native.system.targets.\"{target.Triple}\".inputs.system]\nkind = \"system-library\"\nname = \"{sdkName}\"\n")
                [ "src/main.buk",
                  $"@link(system)\nmodule Main;\n\nimport Nope.{{X}};\n\nexport extern unsafe func {symbol}(): {resultType};\n\nexport func Main(): i32\n{{\n    return 42;\n}}\n" ]

        let manifest = Path.Combine(root, "buk.toml")

        let built =
            match Service.build manifest (Path.Combine(root, "out")) with
            | Error(UserDiagnostics diagnostics) -> diagnostics |> List.map _.Id
            | other -> failwithf "expected the import diagnostic, got %A" other

        let facts =
            Service.semanticReport "check" manifest
            |> Helpers.get
            |> _.Diagnostics
            |> List.map _.Id

        Assert.Equal<string list>([ "SEM211" ], built)
        Assert.Equal<string list>(built, facts)

    [<Theory; MemberData(nameof ModulePackageTests.SiblingExternCases); Trait("Category", "Native")>]
    member _.``a module importing another module's extern needs its own RawFfi authority``
        (modules: string, expected: string)
        =
        let target = Target.admittedHost () |> Helpers.get

        let symbol, resultType, sdkName =
            if OperatingSystem.IsWindows() then
                "GetCurrentProcessId", "C.UInt", "Kernel32.lib"
            else
                "getpid", "i32", "c"

        let root =
            writePackage
                (if expected = "" then
                     "modules-sibling-extern"
                 else
                     "modules-sibling-extern-denied")
                (executable
                 + $"[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"{modules}\"]\n\n[native.system]\n\n[native.system.targets.\"{target.Triple}\"]\norder = [{{ input = \"system\" }}]\n\n[native.system.targets.\"{target.Triple}\".inputs.system]\nkind = \"system-library\"\nname = \"{sdkName}\"\n")
                [ "src/main.buk",
                  $"module Main;\n\nimport Lib.Native.{{{symbol}}};\n\nexport func Main(): i32\n{{\n    unsafe \"the process identity query has no preconditions\" {{ {symbol}(); }}\n    return 42;\n}}\n"
                  "src/native.buk",
                  $"@link(system)\nmodule Lib.Native;\n\nexport extern unsafe func {symbol}(): {resultType};\n" ]

        let manifest = Path.Combine(root, "buk.toml")
        Service.grantResolvedAuthority manifest [ "modules" ] |> Helpers.get |> ignore

        match Service.build manifest (Path.Combine(root, "out")), expected with
        | Ok artifact, "" -> Assert.Equal(42, run artifact.ExecutablePath)
        | Error(UserDiagnostics diagnostics), id when id <> "" ->
            let diagnostic =
                diagnostics
                |> List.filter (fun diagnostic -> diagnostic.Id = id)
                |> List.exactlyOne

            let main =
                Service.rootDiagnosticSource manifest
                |> List.find (fun source -> source.SourceFile.EndsWith("main.buk"))

            Assert.Equal(Some(Text.fileId main.Content), diagnostic.FileId)
            Assert.Contains("module Main imports raw FFI function", diagnostic.Message)
        | other, _ -> failwithf "RawFfi for [%s]: unexpected %A" modules other

    // The second module's declaration of the shared C symbol (a package has one top-level
    // namespace, so the externs differ in Buk name and share the symbol through @extern_name),
    // and the expected diagnostic.
    static member CSymbolCases: obj array seq =
        [ [| box "identical"; box "" |]
          [| box "different-result"; box "SEM372" |]
          [| box "different-callconv"; box "SEM372" |]
          [| box "different-link"; box "SEM372" |]
          [| box "export"; box "SEM372" |] ]

    [<Theory; MemberData(nameof ModulePackageTests.CSymbolCases); Trait("Category", "Native")>]
    member _.``one C symbol in two modules must agree on its signature``(variant: string, expected: string) =
        // The WinApi convention is a Windows convention.
        if variant <> "different-callconv" || OperatingSystem.IsWindows() then
            ModulePackageTests.CSymbolCase variant expected

    static member private CSymbolCase (variant: string) (expected: string) =
        let target = Target.admittedHost () |> Helpers.get

        let symbol, resultType, sdkName =
            if OperatingSystem.IsWindows() then
                "GetCurrentProcessId", "C.UInt", "Kernel32.lib"
            else
                "getpid", "i32", "c"

        let second =
            match variant with
            | "identical" ->
                $"@link(system)\nmodule Lib.Two;\n\n@extern_name({symbol})\nexport extern unsafe func SecondId(): {resultType};\n"
            | "different-result" ->
                $"@link(system)\nmodule Lib.Two;\n\n@extern_name({symbol})\nexport extern unsafe func SecondId(): i64;\n"
            | "different-callconv" ->
                $"@link(system)\nmodule Lib.Two;\n\n@extern_name({symbol})\n@callconv(.WinApi)\nexport extern unsafe func SecondId(): {resultType};\n"
            | "different-link" ->
                $"@link(other)\nmodule Lib.Two;\n\n@extern_name({symbol})\nexport extern unsafe func SecondId(): {resultType};\n"
            | _ ->
                $"module Lib.Two;\n\n@export(.C)\nexport func {symbol}(value: i32): i32 [noalloc, no_panic, no_trap] {{ return value; }}\n"

        // Every native key a module links is declared, so only the symbol's disagreement is reported.
        let native key =
            $"[native.{key}]\n\n[native.{key}.targets.\"{target.Triple}\"]\norder = [{{ input = \"system\" }}]\n\n[native.{key}.targets.\"{target.Triple}\".inputs.system]\nkind = \"system-library\"\nname = \"{sdkName}\"\n"

        let root =
            writePackage
                $"modules-c-symbol-{variant}"
                (executable
                 + "[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\", \"Lib.One\", \"Lib.Two\"]\n\n"
                 + native "system"
                 + "\n"
                 + native "other")
                [ "src/main.buk",
                  $"module Main;\n\nimport Lib.One.{{FirstId}};\n\nexport func Main(): i32\n{{\n    unsafe \"the process identity query has no preconditions\" {{ FirstId(); }}\n    return 42;\n}}\n"
                  "src/one.buk",
                  $"@link(system)\nmodule Lib.One;\n\n@extern_name({symbol})\nexport extern unsafe func FirstId(): {resultType};\n"
                  "src/two.buk", second ]

        let manifest = Path.Combine(root, "buk.toml")
        Service.grantResolvedAuthority manifest [ "modules" ] |> Helpers.get |> ignore

        match Service.build manifest (Path.Combine(root, "out")), expected with
        | Ok artifact, "" -> Assert.Equal(42, run artifact.ExecutablePath)
        | Error(UserDiagnostics [ diagnostic ]), id when id <> "" ->
            Assert.Equal(id, diagnostic.Id)

            for part in [ "module Lib.One (src/one.buk)"; "module Lib.Two (src/two.buk)" ] do
                Assert.Contains(part, diagnostic.Message)

            // The message names what differs.
            let difference =
                match variant with
                | "different-callconv" -> "calling convention"
                | "different-link" -> "native key"
                | _ -> "signature"

            Assert.Contains($"with a different {difference}", diagnostic.Message)
        | other, _ -> failwithf "C symbol %s: unexpected %A" variant other

    [<Fact; Trait("Category", "Native")>]
    member _.``an extern and a C export of one symbol that agree build and link``() =
        let target = Target.admittedHost () |> Helpers.get
        let sdkName = if OperatingSystem.IsWindows() then "Kernel32.lib" else "c"

        let root =
            writePackage
                "modules-c-symbol-agree"
                (executable
                 + $"[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\", \"Lib.One\"]\n\n[native.system]\n\n[native.system.targets.\"{target.Triple}\"]\norder = [{{ input = \"system\" }}]\n\n[native.system.targets.\"{target.Triple}\".inputs.system]\nkind = \"system-library\"\nname = \"{sdkName}\"\n")
                [ "src/main.buk",
                  "module Main;\n\nimport Lib.One.{FirstAnswer};\n\nexport func Main(): i32\n{\n    unsafe \"the exported answer function has no preconditions\" { return FirstAnswer(42); }\n}\n"
                  "src/one.buk",
                  "@link(system)\nmodule Lib.One;\n\n@extern_name(BukProbeAnswer)\nexport extern unsafe func FirstAnswer(value: i32): i32;\n"
                  "src/two.buk",
                  "module Lib.Two;\n\n@export(.C)\nexport func BukProbeAnswer(value: i32): i32 [noalloc, no_panic, no_trap] { return value; }\n" ]

        let manifest = Path.Combine(root, "buk.toml")
        Service.grantResolvedAuthority manifest [ "modules" ] |> Helpers.get |> ignore
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``two C exports of one name in one module are one duplicate name``() =
        let root =
            writePackage
                "modules-c-export-duplicate"
                executable
                [ "src/main.buk",
                  "module Main;\n\n@export(.C)\nexport func Probe(value: i32): i32 [noalloc, no_panic, no_trap] { return value; }\n\n@export(.C)\nexport func Probe(value: i64): i64 [noalloc, no_panic, no_trap] { return value; }\n\nexport func Main(): i32 { return 0; }\n" ]

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Equal<string list>([ "SEM370" ], diagnostics |> List.map _.Id)
        | other -> failwithf "duplicate C export: unexpected %A" other

    // HIR verification keys type names by declaring module (MD1 records): the same name in two
    // modules is admitted; a forged second type of one name in one module, or a named type with no
    // declaring module, is rejected (HIR011).
    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``verified HIR keeps type names unique per declaring module``() =
        let root =
            writePackage
                "modules-hir-type-names"
                "[package]\nname = \"hirnames\"\nkind = \"library\"\nroot = \"src\"\n"
                [ "src/a.buk",
                  "module Lib.A;\n\nexport struct Point\n{\n    x: i32;\n}\n\nexport struct Other\n{\n    y: i32;\n}\n"
                  "src/b.buk", "module Lib.B;\n\nexport struct Point\n{\n    z: i64;\n}\n" ]

        let tree = Parser.parsePackage (load root).Sources

        let bound =
            Binding.bindModule (SemanticContext.create ()) tree
            |> Result.mapError (List.map Diagnostics.render >> String.concat "\n")
            |> Helpers.get

        let builtins = SemanticContext.builtins bound.Context
        let hir = Hir.lower { Module = bound; Main = None }

        Assert.Equal(
            2,
            hir.Types
            |> List.filter (fun definition -> definition.Name = "Point")
            |> List.length
        )

        Hir.verifyLibrary builtins hir |> Helpers.get |> ignore

        let other = hir.Types |> List.find (fun definition -> definition.Name = "Other")

        let forgedName =
            { hir with
                Types =
                    hir.Types
                    |> List.map (fun definition ->
                        if definition.TypeId = other.TypeId then
                            { definition with Name = "Point" }
                        else
                            definition) }

        match Hir.verifyLibrary builtins forgedName with
        | Error message -> Assert.Equal("HIR011 duplicate type name in one module", message)
        | Ok _ -> failwith "two types of one name in one module reached verified HIR"

        let forgedModule =
            { hir with
                TypeModules = Map.remove other.TypeId hir.TypeModules }

        match Hir.verifyLibrary builtins forgedModule with
        | Error message -> Assert.Equal("HIR011 a named type has no declaring module", message)
        | Ok _ -> failwith "a named type without a declaring module reached verified HIR"

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``an unsafe site belongs to the module that declares its function``() =
        // `src/a.buk` is the primary member of this library; the unsafe reconstruction is in Lib.B.
        let root =
            writePackage
                "modules-unsafe-site"
                "[package]\nname = \"unsafesite\"\nkind = \"library\"\nroot = \"src\"\n"
                [ "src/a.buk", "module Lib.A;\n\nexport func Seed(): i32\n{\n    return 1;\n}\n"
                  "src/b.buk",
                  "module Lib.B;\n\nexport unsafe func ReadAt(pointer: Ptr[i32]): i32 [noalloc, no_panic, no_trap]\n{\n    unsafe \"the caller proves one initialized aligned readable element\"\n    {\n        let value = View.FromRaw(pointer);\n        return value;\n    }\n}\n" ]

        let tree = Parser.parsePackage (load root).Sources

        let bound =
            Binding.bindModule (SemanticContext.create ()) tree
            |> Result.mapError (List.map Diagnostics.render >> String.concat "\n")
            |> Helpers.get

        let hir = Hir.lower { Module = bound; Main = None }
        let body = hir.Bodies |> List.find (fun body -> body.Name = "ReadAt")
        Assert.Equal("Lib.B", body.ModuleName)
        // The recorded evidence names the same module, so the verifier admits the site.
        Hir.verifyLibrary (SemanticContext.builtins bound.Context) hir
        |> Helpers.get
        |> ignore


    [<Fact; Trait("Category", "Native")>]
    member _.``two modules import different dependency declarations under one name``() =
        // Each module binds the dependency declaration its own import names (decision M8): Main's
        // `Helper` is P's (40) and App.Other's is Q's (2). Under one package-wide namespace Main's
        // `Helper` silently bound to Q's declaration and the program exited 4.
        let root = Helpers.testArtifactRoot "modules-dependency-name"

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        for name, module', value in [ "p", "P", 40; "q", "Q", 2 ] do
            write $"{name}/buk.toml" $"[package]\nname = \"{name}\"\nkind = \"library\"\nroot = \"src\"\n"

            write
                $"{name}/src/{name}.buk"
                $"module {module'};\n\nexport func Helper(): i32\n{{\n    return {value};\n}}\n"

        write
            "app/buk.toml"
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\np = { path = \"../p\" }\nq = { path = \"../q\" }\n"

        write
            "app/src/main.buk"
            "module Main;\n\nimport P.{Helper};\nimport App.Other.{Two};\n\nexport func Main(): i32\n{\n    return Helper() + Two();\n}\n"

        write
            "app/src/other.buk"
            "module App.Other;\n\nimport Q.{Helper};\n\ninternal func Two(): i32\n{\n    return Helper();\n}\n"

        let output = Path.Combine(root, "out")

        match Service.build (Path.Combine(root, "app", "buk.toml")) output with
        | Ok artifact -> Assert.Equal(42, run artifact.ExecutablePath)
        | other -> failwithf "two modules importing one name from two dependencies: %A" other

        // One module importing the name from both dependency modules binds it twice (SEM370).
        write
            "app/src/main.buk"
            "module Main;\n\nimport P.{Helper};\nimport Q.{Helper};\nimport App.Other.{Two};\n\nexport func Main(): i32\n{\n    return Helper() + Two();\n}\n"

        match Service.build (Path.Combine(root, "app", "buk.toml")) (Path.Combine(root, "out-one")) with
        | Error(UserDiagnostics [ diagnostic ]) ->
            Assert.Equal("SEM370", diagnostic.Id)
            Assert.Contains("dependency module P", diagnostic.Message)
            Assert.Contains("dependency module Q", diagnostic.Message)
            Assert.Contains("module Main (src/main.buk)", diagnostic.Message)
        | other -> failwithf "expected one SEM370 for one module, got %A" other

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``localization keeps same-member related spans and notes the others and the package``() =
        let files =
            [ "C:/p/src/a.buk", "src/a.buk", "module A;\n\nstruct Local\n{\n    value: i32;\n}\n"
              "C:/p/src/main.buk", "src/main.buk", "module Main;\n\nstruct Near\n{\n    value: i32;\n}\n" ]
            |> List.map (fun (path, relative, text) -> path, relative, System.Text.Encoding.UTF8.GetBytes(text: string))

        let sources =
            PackageSources.create "C:/p/buk.toml" (Some "src/main.buk") files
            |> Result.mapError string
            |> Helpers.get

        let a, main =
            match PackageSources.members sources with
            | [ a; main ] -> a, main
            | other -> failwithf "unexpected members %A" other

        let at (member': SourceMember) (text: string) (needle: string) =
            let offset =
                PackageSources.members sources
                |> List.takeWhile (fun candidate -> candidate.RelativePath <> member'.RelativePath)
                |> List.sumBy (fun candidate -> (Text.content candidate.Source).Length + 1)

            TextRange.create (offset + text.IndexOf(needle: string)) needle.Length

        let mainText = Text.content main.Source
        let aText = Text.content a.Source

        let diagnostic =
            { Id = "SEM187"
              Category = Semantic
              Stage = "binding"
              FileId = Some(PackageSources.fileId sources)
              Range = Some(at main mainText "Main")
              Message = "conflict"
              Related =
                [ { Span = at main mainText "Near"
                    Label = "near" }
                  { Span = at a aText "Local"
                    Label = "the local declaration is here" } ]
              Fixes = []
              Notes = [] }

        let localized = Diagnostics.localize sources diagnostic
        Assert.Equal(Some(Text.fileId main.Source), localized.FileId)

        Assert.Equal<RelatedSpan list>(
            [ { Span = TextRange.create (mainText.IndexOf "Near") 4
                Label = "near" } ],
            localized.Related
        )

        Assert.Equal<string list>([ "the local declaration is here: src/a.buk:3:8" ], localized.Notes)

        let packageLevel =
            Diagnostics.localize
                sources
                { diagnostic with
                    FileId = None
                    Range = None
                    Related = [] }

        Assert.Equal<string list>([ "package: C:/p/buk.toml" ], packageLevel.Notes)
        // The note is added once.
        Assert.Equal<string list>(packageLevel.Notes, (Diagnostics.localize sources packageLevel).Notes)
