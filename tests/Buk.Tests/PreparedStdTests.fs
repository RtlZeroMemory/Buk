// What this file is:
// Prepared library tests (PERF-PRODUCTS-001 T2.4). `PreparedStdTests` is one xUnit class.
// What it does:
// Drives the real bukc host against a private store: builds bsum and then Rift and checks that Rift
// is served every shared Std package; prepares libraries with `bukc prepare` and checks that a root
// with the same grant scopes is served them while a root whose scope differs is not, and that
// prepare refuses executables and missing grants like any build.
// Why and how:
// Library keys hold no root identity: the root profile and toolchain equal every package's own in
// one load, and grant scopes name only the package and its rows. Prepared libraries are therefore
// ordinary store entries any matching root reuses; each consumer still admits them and applies its
// own authority. Every reused build is compared with a build that has no store.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text.Json
open Buk.Base
open Buk.Compiler
open Xunit

module private PreparedFixture =
    let write root (relative: string) (text: string) =
        let path = Path.Combine(root, relative)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllText(path, text)

    // A private store and key directory; `withoutStore` turns the store off (size cap 0).
    let settings root =
        [ "BUK_CACHE_DIR", Path.Combine(root, "cache")
          "BUK_CACHE_KEY_DIR", Path.Combine(root, "keys") ]

    let withoutStore root =
        ("BUK_CACHE_MAX_BYTES", "0") :: settings root

    let bukc (settings: (string * string) list) (arguments: string list) =
        let start =
            ProcessStartInfo(
                Helpers.compilerPath (),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetTempPath()
            )

        arguments |> List.iter start.ArgumentList.Add

        for name, value in settings do
            start.Environment[name] <- value

        use child = Process.Start start
        child.StandardInput.Close()
        let output = child.StandardOutput.ReadToEndAsync()
        let error = child.StandardError.ReadToEndAsync()
        child.WaitForExit()
        child.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult()

    /// One reported build: spans by name with call counts, the executable and its bytes.
    let build settings manifest (output: string) =
        let report = output + "-report.json"

        let exitCode, _, error =
            bukc settings [ "build"; manifest; "--out"; output; "--report"; report ]

        Assert.True((exitCode = 0), $"bukc build failed ({exitCode}): {error}")
        use document = JsonDocument.Parse(File.ReadAllText report)

        let spans =
            document.RootElement.GetProperty("phases").EnumerateArray()
            |> Seq.map (fun phase -> phase.GetProperty("name").GetString(), phase.GetProperty("callCount").GetInt64())
            |> Seq.groupBy fst
            |> Seq.map (fun (name, calls) -> name, calls |> Seq.sumBy snd)
            |> Map.ofSeq

        // `.exe` on Windows; elsewhere the one output with an execute bit, since a package name
        // such as `Buk.Rift` gives the executable an apparent extension (PERF-VERIFY-001 T3.15).
        let executable =
            Directory.GetFiles output
            |> Array.filter (fun path ->
                if OperatingSystem.IsWindows() then
                    path.EndsWith(".exe", StringComparison.Ordinal)
                else
                    File.GetUnixFileMode path &&& UnixFileMode.UserExecute <> UnixFileMode.None)
            |> Array.exactlyOne

        spans, executable, File.ReadAllBytes executable

    let span name (spans: Map<string, int64>) =
        spans |> Map.tryFind name |> Option.defaultValue 0L

    let entries root =
        let directory = LibraryArtifactStore.entriesDirectory (Path.Combine(root, "cache"))

        if Directory.Exists directory then
            Directory.GetFiles(directory, "*.entry") |> Array.sort
        else
            [||]

    // Tracked sources only: no lock, grant or build output of the checkout.
    let copy (source: string) (target: string) =
        for file in Directory.GetFiles(source, "*", SearchOption.AllDirectories) do
            let relative = Path.GetRelativePath(source, file)

            let generated =
                relative.Split([| '\\'; '/' |])
                |> Array.exists (fun part -> part = ".buk" || part = "bin" || part = "obj")

            if not generated && Path.GetFileName file <> "buk.lock" then
                let destination = Path.Combine(target, relative)
                Directory.CreateDirectory(Path.GetDirectoryName destination) |> ignore
                File.Copy(file, destination)

[<Trait("Slice", "native"); Trait("Category", "PreparedStd")>]
type PreparedStdTests() =

    [<Fact; Trait("Category", "Dogfood")>]
    member _.``Rift built after bsum hits every shared Std package``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let root = Helpers.testArtifactRoot "prepared-rift"
        PreparedFixture.copy (Path.Combine(repository, "lib")) (Path.Combine(root, "lib"))

        let program name =
            PreparedFixture.copy (Path.Combine(repository, "dogfood", name)) (Path.Combine(root, "dogfood", name))
            let manifest = Path.Combine(root, "dogfood", name, "buk.toml")

            Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
            |> Helpers.get
            |> ignore

            manifest

        let bsum = program "bsum"
        let rift = program "Rift"
        let settings = PreparedFixture.settings root

        let bsumSpans, _, _ =
            PreparedFixture.build settings bsum (Path.Combine(root, "bsum-out"))

        let shared = PreparedFixture.span "library-store-publish" bsumSpans
        Assert.True(shared >= 9L, $"bsum published {shared} libraries")

        // Rift's Std graph is bsum's: every package is served from the store, none compiled.
        let riftSpans, _, riftExecutable =
            PreparedFixture.build settings rift (Path.Combine(root, "rift-out"))

        Assert.Equal(shared, PreparedFixture.span "library-store-hit" riftSpans)
        Assert.Equal(0L, PreparedFixture.span "library-store-miss" riftSpans)
        Assert.Equal(0L, PreparedFixture.span "leaf-bind" riftSpans)

        let _, _, cleanExecutable =
            PreparedFixture.build (PreparedFixture.withoutStore root) rift (Path.Combine(root, "rift-clean"))

        Assert.Equal<byte>(cleanExecutable, riftExecutable)

    [<Fact; Trait("Category", "FFI")>]
    member _.``prepared libraries serve roots with equal grant scopes and never a different scope``() =
        let root = Helpers.testArtifactRoot "prepared-scope"

        PreparedFixture.write
            root
            "plain/buk.toml"
            "[package]\nname = \"prep-plain\"\nkind = \"library\"\nroot = \"src\"\n"

        PreparedFixture.write root "plain/src/plain.buk" "module Prep.Plain; export func Plain(): i32 { return 42; }"

        PreparedFixture.write
            root
            "trusted/buk.toml"
            "[package]\nname = \"prep-trusted\"\nkind = \"library\"\nroot = \"src\"\n"

        PreparedFixture.write
            root
            "trusted/src/trusted.buk"
            "module Prep.Trusted; export trusted func Boundary(value: i32): i32 { return value; }"

        let app name =
            PreparedFixture.write
                root
                $"{name}/buk.toml"
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nplain = {{ path = \"../plain\" }}\ntrusted = {{ path = \"../trusted\" }}\n"

            PreparedFixture.write
                root
                $"{name}/src/main.buk"
                "module Main; import Prep.Plain.{Plain}; import Prep.Trusted.{Boundary}; export func Main(): i32 { return Plain(); }"

            Path.Combine(root, name, "buk.toml")

        let plain = Path.Combine(root, "plain", "buk.toml")
        let trusted = Path.Combine(root, "trusted", "buk.toml")
        let granted = app "granted-app"
        let ungranted = app "ungranted-app"
        let settings = PreparedFixture.settings root

        // Prepare reads authority like any build: without the library's own grant it fails
        // with PRJ032 and publishes nothing for the requesting package.
        let missingExit, _, missingError =
            PreparedFixture.bukc settings [ "prepare"; trusted ]

        Assert.Equal(1, missingExit)
        Assert.Contains("PRJ032", missingError)
        Assert.Empty(PreparedFixture.entries root)

        // Only libraries are prepared.
        let executableExit, _, executableError =
            PreparedFixture.bukc settings [ "prepare"; granted ]

        Assert.NotEqual(0, executableExit)
        Assert.Contains("PRP001", executableError)

        for manifest in [ trusted; granted ] do
            Service.grantResolvedAuthority manifest [ "prep-trusted" ]
            |> Helpers.get
            |> ignore

        let preparedExit, preparedOutput, preparedError =
            PreparedFixture.bukc settings [ "prepare"; plain; trusted ]

        Assert.True((preparedExit = 0), preparedError)
        Assert.Contains("prepared prep-plain", preparedOutput)
        Assert.Contains("prepared prep-trusted", preparedOutput)
        // Exactly the two prepared libraries, plus exactly the partition entries their receipts
        // reference (CS-NATIVE2: a library's objects are stored as its partition set).
        let prepared = PreparedFixture.entries root

        let libraries =
            prepared
            |> Array.filter (fun path -> Path.GetFileNameWithoutExtension path |> ContentHash.tryParse |> Option.isSome)

        Assert.Equal(2, libraries.Length)

        let store =
            LibraryArtifactStore.open'
                (LibraryArtifactStore.entriesDirectory (Path.Combine(root, "cache")))
                (LibraryCacheKey.obtainIn (Path.Combine(root, "keys"))
                 |> Result.mapError _.Message
                 |> Helpers.get)
                LibraryArtifactStore.defaultMaxBytes

        let referenced =
            libraries
            |> Array.collect (fun path ->
                let key =
                    Path.GetFileNameWithoutExtension path |> ContentHash.tryParse |> Option.get

                match LibraryArtifactStore.lookup store LibraryArtifactStore.Library key with
                | LibraryArtifactStore.Hit entry ->
                    Assert.NotEmpty entry.Objects

                    entry.Objects
                    |> List.map (fun reference ->
                        "partition-" + ContentHash.value reference.CodegenIdentity + ".entry")
                    |> Array.ofList
                | other -> failwithf "expected a prepared library entry: %A" other)
            |> Array.distinct

        Assert.Equal<string array>(
            Array.append (libraries |> Array.map Path.GetFileName) referenced |> Array.sort,
            prepared |> Array.map Path.GetFileName |> Array.sort
        )

        // A root whose grant authorizes the same scopes is served both prepared libraries in a
        // fresh process and builds what a store-less build builds.
        let grantedSpans, grantedPath, grantedExecutable =
            PreparedFixture.build settings granted (Path.Combine(root, "granted-out"))

        Assert.Equal(2L, PreparedFixture.span "library-store-hit" grantedSpans)
        Assert.Equal(0L, PreparedFixture.span "library-store-miss" grantedSpans)
        Assert.Equal(42, Helpers.run grantedPath)

        let _, _, cleanExecutable =
            PreparedFixture.build (PreparedFixture.withoutStore root) granted (Path.Combine(root, "granted-clean"))

        Assert.Equal<byte>(cleanExecutable, grantedExecutable)

        // A root without the grant compiles prep-trusted under its own (empty) scope: that key
        // was never prepared, so it misses, fails this root's authority check exactly as without a
        // store, and adds no entry. The scope-free library is still shared.
        let before = PreparedFixture.entries root

        let ungrantedExit, _, ungrantedError =
            PreparedFixture.bukc settings [ "build"; ungranted; "--out"; Path.Combine(root, "ungranted-out") ]

        Assert.Equal(1, ungrantedExit)
        Assert.Contains("PRJ032", ungrantedError)
        Assert.Equal<string array>(before, PreparedFixture.entries root)
