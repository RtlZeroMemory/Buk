// What this file is:
// Syntax, package and binding tests. `PackageTests` is one xUnit collection in that domain.
// What it does:
// Parses, binds and lowers source without claiming host execution.
// Why and how:
// Callable and package cases are split so focused filters match their domain. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "syntax")>]
type PackageTests() =

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``lock verification and atomic replacement coexist without partial images``() =
        let root = Helpers.tempSourcePackage Helpers.canonical

        let snapshot =
            Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test"
            |> Helpers.get

        let path = Loader.writeLock snapshot
        let expected = File.ReadAllBytes path

        // Hold a complete old image across replacement, independently of scheduling.
        // Windows Move(overwrite=true) fails here even when delete sharing is allowed.
        do
            use oldImage =
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read ||| FileShare.Delete)

            let changed =
                Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "development" "test"
                |> Helpers.get

            Loader.writeLock changed |> ignore
            use bytes = new MemoryStream()
            oldImage.CopyTo bytes
            Assert.Equal<byte>(expected, bytes.ToArray())
            Assert.True(Loader.verifyLock changed |> Result.isOk)

            match Loader.verifyLock snapshot with
            | Error [ diagnostic ] -> Assert.Equal("PRJ024", diagnostic.Id)
            | other -> failwithf "expected previous-policy mismatch, got %A" other

        Loader.writeLock snapshot |> ignore
        use start = new System.Threading.ManualResetEventSlim(false)

        let writer =
            System.Threading.Tasks.Task.Run(fun () ->
                start.Wait()

                for _ in 1..200 do
                    Loader.writeLock snapshot |> ignore)

        let readers =
            [| for _ in 1..3 ->
                   System.Threading.Tasks.Task.Run(fun () ->
                       start.Wait()

                       for _ in 1..1000 do
                           Assert.True(Loader.verifyLock snapshot |> Result.isOk)) |]

        start.Set()
        System.Threading.Tasks.Task.WaitAll(Array.append [| writer |] readers)
        Assert.Equal<byte>(expected, File.ReadAllBytes path)
        Assert.Empty(Directory.GetFiles(root, "buk.lock.*.tmp"))

        // Exercise changed publication as well as the equal-image fast path above.
        let changed =
            Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "development" "test"
            |> Helpers.get

        use changing = new System.Threading.ManualResetEventSlim(false)

        let publisher =
            System.Threading.Tasks.Task.Run(fun () ->
                changing.Wait()

                for index in 1..200 do
                    Loader.writeLock (if index % 2 = 0 then snapshot else changed) |> ignore)

        let observers =
            [| for _ in 1..3 ->
                   System.Threading.Tasks.Task.Run(fun () ->
                       changing.Wait()

                       for _ in 1..1000 do
                           match Loader.verifyLock snapshot with
                           | Ok _ -> ()
                           | Error [ diagnostic ] when diagnostic.Id = "PRJ024" -> ()
                           | other -> failwithf "expected a complete current or other-policy image, got %A" other) |]

        changing.Set()
        System.Threading.Tasks.Task.WaitAll(Array.append [| publisher |] observers)
        Loader.writeLock snapshot |> ignore
        Assert.Equal<byte>(expected, File.ReadAllBytes path)
        let written = File.GetLastWriteTimeUtc path
        Loader.writeLock snapshot |> ignore
        Assert.Equal(written, File.GetLastWriteTimeUtc path)
        Assert.Empty(Directory.GetFiles(root, "buk.lock.*.tmp"))

        File.AppendAllText(path, " ")

        match Loader.verifyLock snapshot with
        | Error [ diagnostic ] -> Assert.Equal("PRJ024", diagnostic.Id)
        | other -> failwithf "expected exact stale-lock rejection, got %A" other

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``loader source byte policy rejects before UTF-8 admission and preserves cancellation``() =
        let source = "module Main; // π\nexport func Main(): i32 { return 42; }"
        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let sourcePath = Path.Combine(root, "src", "main.buk")
        let size = System.Text.Encoding.UTF8.GetByteCount source

        let load maximum =
            Loader.loadWithPolicy
                System.Threading.CancellationToken.None
                { QueryLimits.defaults with
                    MaxSourceBytes = maximum }
                manifest
                Helpers.target
                "release"
                "test"

        Assert.Equal(source, PackageSources.text (load size |> Helpers.get).Sources |> Text.content)

        match load (size - 1) with
        | Error [ { Kind = ProjectErrorKind.Capacity capacity } ] ->
            Assert.Equal("source-bytes", capacity.Limit)
            Assert.Equal(int64 size, capacity.Observed)
        | other -> failwithf "expected loader capacity, got %A" other

        File.WriteAllBytes(sourcePath, [| 255uy; 255uy |])

        match load 1 with
        | Error [ { Kind = ProjectErrorKind.Capacity _ } ] -> ()
        | other -> failwithf "expected capacity before UTF-8 validation, got %A" other

        match load 2 with
        | Error [ { Id = "PRJ013" } ] -> ()
        | other -> failwithf "expected invalid UTF-8, got %A" other

        use cancellation = new System.Threading.CancellationTokenSource()
        cancellation.Cancel()

        match
            Loader.loadWithPolicy cancellation.Token QueryLimits.defaults "unused.toml" Helpers.target "release" "test"
        with
        | Error [ { Id = "PRJ031"
                    Kind = ProjectErrorKind.Cancelled } ] -> ()
        | other -> failwithf "expected loader cancellation, got %A" other

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``local dependency graph is canonical and rejects cycles``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-graph-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "model")
        let executable = Path.Combine(root, "tool")

        for directory in [ library; executable ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "model.buk"),
            "module Model; export func Value(): i32 { return 42; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"model\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(executable, "src", "main.buk"),
            "module Main; export func Main(): i32 { return 42; }"
        )

        let executableManifest = Path.Combine(executable, "buk.toml")

        File.WriteAllText(
            executableManifest,
            "[package]\nname = \"tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../model\" }\n"
        )

        let snapshot =
            Loader.load executableManifest Helpers.target "release" "test" |> Helpers.get

        let alias, dependency = Assert.Single snapshot.Dependencies
        Assert.Equal("model", alias)
        Assert.Equal("model", dependency.Manifest.Name)

        let totalBytes =
            int (
                (FileInfo((PackageSources.primary snapshot.Sources).Path)).Length
                + (FileInfo((PackageSources.primary dependency.Sources).Path)).Length
            )

        let manifestBytes = int (FileInfo(executableManifest)).Length

        let load limits =
            Loader.loadWithPolicy
                System.Threading.CancellationToken.None
                limits
                executableManifest
                Helpers.target
                "release"
                "test"

        for limits, expected in
            [ { QueryLimits.defaults with
                  MaxPackages = 1 },
              "packages"
              { QueryLimits.defaults with
                  MaxLoadDepth = 1 },
              "load-depth"
              { QueryLimits.defaults with
                  MaxTotalSourceBytes = totalBytes - 1 },
              "total-source-bytes"
              { QueryLimits.defaults with
                  MaxManifestBytes = manifestBytes - 1 },
              "manifest-bytes" ] do
            match load limits with
            | Error [ { Kind = ProjectErrorKind.Capacity capacity } ] -> Assert.Equal(expected, capacity.Limit)
            | other -> failwithf "expected %s capacity, got %A" expected other

        load
            { QueryLimits.defaults with
                MaxPackages = 2
                MaxLoadDepth = 2
                MaxTotalSourceBytes = totalBytes
                MaxManifestBytes = manifestBytes }
        |> Helpers.get
        |> ignore

        File.AppendAllText(executableManifest, "modelagain = { path = \"../model\" }\n")

        let shared =
            load
                { QueryLimits.defaults with
                    MaxPackages = 2
                    MaxTotalSourceBytes = totalBytes }
            |> Helpers.get

        Assert.Equal(2, shared.Dependencies.Length)
        Assert.Same(snd shared.Dependencies[0], snd shared.Dependencies[1])

        File.AppendAllText(Path.Combine(library, "buk.toml"), "[dependencies]\ntool = { path = \"../tool\" }\n")

        match Loader.load executableManifest Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ016")
        | Ok _ -> failwith "dependency cycle loaded"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``exact package versions and deterministic lock bind the resolved graph``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-lock-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "model")
        let tool = Path.Combine(root, "tool")

        for directory in [ library; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "model.buk"),
            "module Model; export func Value(): i32 { return 42; }"
        )

        File.WriteAllText(Path.Combine(library, "buk.toml"), "[package]\nname = \"model\"\nversion = \"1.2.3\"\n")
        File.WriteAllText(Path.Combine(tool, "src", "main.buk"), "module Main; export func Main(): i32 { return 42; }")
        let manifest = Path.Combine(tool, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"tool\"\nversion = \"2.0.0\"\nkind = \"executable\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../model\", version = \"1.2.3\" }\n"
        )

        let snapshot = Loader.load manifest Helpers.target "release" "test" |> Helpers.get
        Assert.Equal("2.0.0", snapshot.Manifest.Version)
        let first = Loader.writeLock snapshot
        let bytes = File.ReadAllBytes first
        Assert.True(bytes |> Array.forall (fun value -> value <> 13uy))
        Assert.Equal(first, Loader.writeLock snapshot)
        Assert.Equal<byte>(bytes, File.ReadAllBytes first)
        Assert.Empty(Directory.GetFiles(tool, "buk.lock.*.tmp"))
        Assert.True(Loader.verifyLock snapshot |> Result.isOk)

        File.AppendAllText(Path.Combine(library, "src", "model.buk"), "\n")
        let changed = Loader.load manifest Helpers.target "release" "test" |> Helpers.get
        Assert.True(Loader.verifyLock changed |> Result.isError)

        File.WriteAllText(
            manifest,
            "[package]\nname = \"tool\"\nkind = \"executable\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../model\", version = \"9.0.0\" }\n"
        )

        match Loader.load manifest Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ022")
        | Ok _ -> failwith "mismatched exact dependency version loaded"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("01.2.3")>]
    [<InlineData("1.02.3")>]
    [<InlineData("1.2.03")>]
    [<InlineData("1.2.3-01")>]
    [<InlineData("1.2")>]
    member _.``package versions reject non-SemVer forms``(version: string) =
        let root = Helpers.tempPackage 0
        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"invalid_version\"\nversion = \"{version}\"\nkind = \"executable\"\nentry = \"src/main.buk\"\n"
        )

        match Loader.load manifest Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ003")
        | Ok _ -> failwith $"invalid SemVer '{version}' loaded"

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``canonical manifest loads through package owner``() =
        let manifest =
            Path.Combine(
                Helpers.repositoryRoot AppContext.BaseDirectory,
                "tests",
                "fixtures",
                "native-spine",
                "basic",
                "buk.toml"
            )

        let snapshot =
            Loader.load manifest Helpers.target "release" "test-toolchain" |> Helpers.get

        Assert.Equal("native-spine-basic", snapshot.Manifest.Name)
        Assert.Equal("Main", (Parser.parsePackage snapshot.Sources).ModulePath |> List.exactlyOne |> _.Text)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``multi-module Std Kernel library loads through the package owner``() =
        let manifest =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib", "Std.Kernel", "buk.toml")

        let snapshot =
            Loader.load manifest Helpers.target "release" "test-toolchain" |> Helpers.get

        Assert.Equal("Buk.Std.Kernel", snapshot.Manifest.Name)
        Assert.Equal("library", snapshot.Manifest.Kind)
        Assert.True(snapshot.Manifest.Entry.IsNone)

        // Kernel is split by concern (SB5, SB14); every member module loads with the package.
        Assert.Equal<string list>(
            [ "Std.Kernel"
              "Std.Kernel.Float"
              "Std.Kernel.FloatText"
              "Std.Kernel.Format"
              "Std.Kernel.Functions"
              "Std.Kernel.Scalars"
              "Std.Kernel.Text" ],
            (Parser.parsePackage snapshot.Sources).Modules
            |> List.map PackageModules.name
            |> List.sort
        )

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``manifest target tables select per-target files beside shared files``() =
        let root =
            Helpers.tempManifest
                "[package]
name = \"platform.library\"
kind = \"library\"
root = \"src\"
[source.targets.\"x86_64-pc-windows-msvc\"]
paths = [\"src/windows.buk\"]
[source.targets.\"x86_64-unknown-linux-gnu\"]
paths = [\"src/linux.buk\"]
"

        File.WriteAllText(Path.Combine(root, "src", "windows.buk"), "module Platform.Native;")
        File.WriteAllText(Path.Combine(root, "src", "linux.buk"), "module Platform.Native;")
        File.WriteAllText(Path.Combine(root, "src", "shared.buk"), "module Platform.Shared;")
        let manifest = Path.Combine(root, "buk.toml")

        let windowsTarget =
            { Triple = "x86_64-pc-windows-msvc"
              DataLayout = ""
              LinkerKind = "lld-link" }

        let windows = Loader.load manifest windowsTarget "release" "test" |> Helpers.get

        let linuxTarget =
            { Helpers.target with
                Triple = "x86_64-unknown-linux-gnu"
                DataLayout = "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
                LinkerKind = "clang" }

        let linux = Loader.load manifest linuxTarget "release" "test" |> Helpers.get

        let members (snapshot: WorkspaceSnapshot) =
            PackageSources.members snapshot.Sources |> List.map _.RelativePath

        Assert.Equal<string list>([ "src/shared.buk"; "src/windows.buk" ], members windows)
        Assert.Equal<string list>([ "src/linux.buk"; "src/shared.buk" ], members linux)
        Assert.NotEqual(windows.Identity, linux.Identity)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``multi-module Std Memory library loads through the package owner``() =
        let manifest =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib", "Std.Memory", "buk.toml")

        let snapshot =
            Loader.load manifest Helpers.target "release" "test-toolchain" |> Helpers.get

        Assert.Equal("Buk.Std.Memory", snapshot.Manifest.Name)
        Assert.Equal("library", snapshot.Manifest.Kind)
        Assert.True(snapshot.Manifest.Entry.IsNone)

        Assert.Equal<string list>(
            [ "Std.Memory"; "Std.Memory.Collections"; "Std.Memory.Text" ],
            (Parser.parsePackage snapshot.Sources).Modules
            |> List.map PackageModules.name
            |> List.sort
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``library members are every source file in ordinal path order``() =
        let root =
            Helpers.tempManifest "[package]\nname = \"test.library\"\nkind = \"library\"\nroot = \"src\"\n"

        let manifest = Path.Combine(root, "buk.toml")

        match Loader.load manifest Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ012")
        | Ok _ -> failwith "empty library source root loaded"

        File.WriteAllText(Path.Combine(root, "src", "two.buk"), "module Two;")
        File.WriteAllText(Path.Combine(root, "src", "one.buk"), "module One;")

        let snapshot = Loader.load manifest Helpers.target "release" "test" |> Helpers.get

        Assert.Equal<string list>(
            [ "src/one.buk"; "src/two.buk" ],
            PackageSources.members snapshot.Sources |> List.map _.RelativePath
        )

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``entry traversal is rejected``() =
        let root = Helpers.tempPackage 42

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"../outside.buk\"\n"
        )

        Assert.True(
            Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test"
            |> Result.isError
        )

    [<Theory; Trait("Category", "NativeSpine")>]
    [<InlineData("path = \"../model\", path = \"../other\"")>]
    [<InlineData("path = \"../model\", version = \"1.0.0\", version = \"1.0.1\"")>]
    member _.``duplicate dependency members are rejected``(members: string) =
        let root =
            Helpers.tempManifest (
                "[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { "
                + members
                + " }\n"
            )

        match Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ004")
        | Ok _ -> failwith "duplicate dependency member loaded"

    [<Theory; Trait("Category", "NativeSpine")>]
    [<InlineData("name = \"bad\"")>]
    [<InlineData("[package]\nname")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\nextra = \"no\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"library\"\nroot = \"src\"\nentry = \"src/main.buk\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nentry = \"src/main.buk\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"../outside\"\nentry = \"../outside/main.buk\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/missing.buk\"")>]
    [<InlineData("[package]\nname = \"../escape\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"")>]
    member _.``manifest failures are typed and bounded``(manifest: string) =
        let root = Helpers.tempManifest manifest

        Assert.True(
            Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test"
            |> Result.isError
        )

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``manifest control characters cannot escape as path exceptions``() =
        let root =
            Helpers.tempManifest
                "[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\u0000\"\nentry = \"src/main.buk\""

        match Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ003")
        | result -> failwithf "expected one typed manifest error, got %A" result
