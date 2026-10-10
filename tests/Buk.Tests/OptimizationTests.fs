// What this file is:
// Opt-in LLVM optimization profile tests.
// What it does:
// Proves profile identity, exact-plan admission, native equivalence and rejection.
// Why and how:
// Reuses the existing backend and native helpers so one test surface covers the policy boundary.
// The slow representative-consumer matrix lives in OptimizationConsumerTests so it runs as a
// parallel xUnit collection; OptimizationProfiles keeps one candidate list for both classes.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Security.Cryptography
open System.Text.Json
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

// OptimizationProfiles names the normal LLVM profile candidates once for both optimization
// collections, so every per-profile matrix iterates the same list.
module internal OptimizationProfiles =
    let candidates =
        [ "baseline"; "development"; "o2"; "o3"; "size"; "size-aggressive" ]

[<Trait("Slice", "optimization")>]
type OptimizationTests() =

    [<Fact>]
    member _.``pinned host digest shares immutable bytes and releases idle locks``() =
        if OperatingSystem.IsWindows() then
            let root = Helpers.testArtifactRoot "compiler-pinned-toolchain"
            let linker = Path.Combine(root, "lld-link.exe")
            File.WriteAllBytes(linker, [| 1uy |])
            use fingerprints = new CompilationHost.PinnedToolchainFingerprints()
            let expected = CompilationHost.toolchainIdentity linker
            let stamp = File.GetLastWriteTimeUtc linker

            let requests =
                [| for _ in 1..8 -> Threading.Tasks.Task.Run(fun () -> fingerprints.Identity linker) |]

            for request in requests do
                Assert.Equal(expected, request.Result)

            Assert.Equal(1, fingerprints.DigestComputations)

            Assert.Throws<IOException>(fun () -> File.WriteAllBytes(linker, [| 2uy |]))
            |> ignore

            Assert.Throws<IOException>(fun () -> File.Delete linker) |> ignore

            Assert.Throws<IOException>(fun () -> File.Move(linker, linker + ".moved"))
            |> ignore

            fingerprints.Release()
            File.WriteAllBytes(linker, [| 2uy |])
            File.SetLastWriteTimeUtc(linker, stamp)
            Assert.NotEqual<string>(expected, fingerprints.Identity linker)
            Assert.Equal(2, fingerprints.DigestComputations)
            // No lookup renews the lease. Its timer also releases an idle host, one timer
            // period after the one-second lease ends; a loaded thread pool may run that
            // period late, so the write is retried within a generous bound.
            let deadline = Stopwatch.StartNew()

            let rec writeAfterRelease () =
                try
                    File.WriteAllBytes(linker, [| 3uy |])
                with :? IOException when deadline.Elapsed < TimeSpan.FromSeconds 30.0 ->
                    Threading.Thread.Sleep 50
                    writeAfterRelease ()

            writeAfterRelease ()
            Assert.Equal(CompilationHost.toolchainIdentity linker, fingerprints.Identity linker)

    [<Fact>]
    member _.``pinned host digest observes retargeted directory junction``() =
        if OperatingSystem.IsWindows() then
            let root = Helpers.testArtifactRoot "compiler-pinned-junction"
            let first = Path.Combine(root, "first")
            let second = Path.Combine(root, "second")
            let junction = Path.Combine(root, "selected")

            for directory, value in [ first, 1uy; second, 2uy ] do
                Directory.CreateDirectory directory |> ignore
                File.WriteAllBytes(Path.Combine(directory, "lld-link.exe"), [| value |])

            let pointTo directory =
                let start = ProcessStartInfo("cmd.exe")

                for argument in [ "/c"; "mklink"; "/J"; junction; directory ] do
                    start.ArgumentList.Add argument

                Assert.Equal(0, (ChildProcess.run start).ExitCode)

            use fingerprints = new CompilationHost.PinnedToolchainFingerprints()
            pointTo first

            try
                let selected = Path.Combine(junction, "lld-link.exe")
                let original = fingerprints.Identity selected
                Directory.Delete junction
                pointTo second
                Assert.NotEqual<string>(original, fingerprints.Identity selected)
                Assert.Equal(2, fingerprints.DigestComputations)
            finally
                Directory.Delete junction

    [<Fact>]
    member _.``pinned file identity never substitutes an alternate data stream``() =
        if OperatingSystem.IsWindows() then
            let root = Helpers.testArtifactRoot "compiler-pinned-stream"
            let linker = Path.Combine(root, "lld-link.exe")
            let alternate = linker + ":other"
            File.WriteAllBytes(linker, [| 1uy |])
            File.WriteAllBytes(alternate, [| 2uy |])
            let expected = CompilationHost.toolchainIdentity alternate
            use fingerprints = new CompilationHost.PinnedToolchainFingerprints()
            let original = fingerprints.Identity linker
            Assert.NotEqual<string>(original, fingerprints.Identity alternate)
            Assert.Equal(expected, fingerprints.Identity alternate)
            Assert.Equal(3, fingerprints.DigestComputations)

    [<Fact>]
    member _.``failed linker observations and disposal never lend or leak a pin``() =
        let root = Helpers.testArtifactRoot "compiler-pinned-failure"
        let first = Path.Combine(root, "first.exe")
        let second = Path.Combine(root, "second.exe")
        File.WriteAllBytes(first, [| 1uy |])
        File.WriteAllBytes(second, [| 2uy |])
        use fingerprints = new CompilationHost.PinnedToolchainFingerprints()
        let expected = fingerprints.Identity first

        Assert.Throws<FileNotFoundException>(fun () ->
            fingerprints.Identity(Path.Combine(root, "missing.exe")) |> ignore)
        |> ignore

        if OperatingSystem.IsWindows() then
            use writer = File.Open(second, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)

            Assert.Throws<IOException>(fun () -> fingerprints.Identity second |> ignore)
            |> ignore

        Assert.Equal(expected, fingerprints.Identity first)
        (fingerprints :> IDisposable).Dispose()
        File.WriteAllBytes(first, [| 3uy |])

        Assert.Throws<ObjectDisposedException>(fun () -> fingerprints.Identity first |> ignore)
        |> ignore

        File.WriteAllBytes(first, [| 4uy |])
        File.Delete first

    [<Fact>]
    member _.``Windows linker search observes cwd PATH ordering and file changes``() =
        let root = Helpers.testArtifactRoot "compiler-linker-search"
        let first = Path.Combine(root, "first path")
        let second = Path.Combine(root, "second")

        for directory in [ first; second ] do
            Directory.CreateDirectory directory |> ignore
            File.WriteAllBytes(Path.Combine(directory, "lld-link.exe"), [| 1uy |])

        let search = $"{Char.MinValue};\"{first}\";second"
        Assert.Equal(Some(Path.Combine(first, "lld-link.exe")), CompilationHost.findWindowsLinker root search)
        Assert.Equal(Some(Path.Combine(second, "lld-link.exe")), CompilationHost.findWindowsLinker root "second")
        File.WriteAllBytes(Path.Combine(root, "lld-link.exe"), [| 2uy |])
        Assert.Equal(Some(Path.Combine(root, "lld-link.exe")), CompilationHost.findWindowsLinker root search)
        File.Delete(Path.Combine(root, "lld-link.exe"))
        File.Delete(Path.Combine(first, "lld-link.exe"))
        Assert.Equal(Some(Path.Combine(second, "lld-link.exe")), CompilationHost.findWindowsLinker root search)
        File.Delete(Path.Combine(second, "lld-link.exe"))
        Assert.Equal(None, CompilationHost.findWindowsLinker root search)

    [<Fact>]
    member _.``link plan reuses captured observation and rejects same length replacement``() =
        let root = Helpers.testArtifactRoot "compiler-linker-plan-observation"
        let linker = Path.Combine(root, "clang")
        let objectPath = Path.Combine(root, "main.o")
        File.WriteAllBytes(linker, [| 1uy |])
        File.WriteAllBytes(objectPath, [| 0uy |])
        let observed = CompilationHost.toolchainObservation linker
        let stamp = File.GetLastWriteTimeUtc linker
        File.WriteAllBytes(linker, [| 2uy |])
        File.SetLastWriteTimeUtc(linker, stamp)

        let plan =
            CompilationHost.createLinkPlanManyWithNativeAccounted
                None
                (Some observed)
                (Target.resolve "x86_64-unknown-linux-gnu" |> Helpers.get)
                linker
                [ objectPath ]
                (Path.Combine(root, "main"))
                []
                []
                { Payloads = [] }
            |> Helpers.get

        Assert.Equal(Some(ContentHash.ofBytes [| 1uy |]), plan.LinkerIdentity)
        Assert.Equal(Error "LNK012 linker identity changed", CompilationHost.verifyLinkPlan plan |> Result.map ignore)
        File.WriteAllBytes(linker, [| 1uy |])
        Assert.True(CompilationHost.verifyLinkPlan plan |> Result.isOk)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``O2 plan verifies and emits with an explicit identity``() =
        let root = Helpers.tempSourcePackage Helpers.canonical

        let artifact =
            Service.buildInspectedWithOptimization "o2" (Path.Combine(root, "buk.toml")) (Path.Combine(root, "o2"))
            |> Helpers.get

        Assert.Contains("o2|", artifact.CodegenIdentity)
        Assert.Contains("default<O2>", artifact.CodegenIdentity)

        Assert.False(
            String.Equals(
                (artifact.RawLlvmText.Value |> Helpers.get),
                (artifact.LlvmText.Value |> Helpers.get),
                StringComparison.Ordinal
            )
        )

        Assert.NotEmpty(artifact.RawLlvmText.Value |> Helpers.get)
        Assert.NotEmpty(File.ReadAllBytes artifact.ObjectPath)

        let evidence =
            Path.Combine(
                Helpers.repositoryRoot AppContext.BaseDirectory,
                ".buk",
                "product-workers",
                "S17-LLVM-O2",
                "artifacts"
            )

        Directory.CreateDirectory evidence |> ignore
        File.WriteAllText(Path.Combine(evidence, "o2-raw.ll"), (artifact.RawLlvmText.Value |> Helpers.get))
        File.WriteAllText(Path.Combine(evidence, "o2-optimized.ll"), (artifact.LlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "LLVM")>]
    member _.``normal LLVM profile candidates bind exact pass pipelines``() =
        let root = Helpers.tempSourcePackage Helpers.canonical
        let manifest = Path.Combine(root, "buk.toml")

        let expected =
            [ "o2", "default<O2>"
              "o3", "default<O3>"
              "size", "default<Os>"
              "size-aggressive", "default<Oz>" ]

        for profile, pipeline in expected do
            let artifact =
                Service.buildInspectedWithOptimization profile manifest (Path.Combine(root, profile))
                |> Helpers.get

            Assert.Contains($"{profile}|", artifact.CodegenIdentity)
            Assert.Contains(pipeline, artifact.CodegenIdentity)

            Assert.NotEqual<string>(
                (artifact.RawLlvmText.Value |> Helpers.get),
                (artifact.LlvmText.Value |> Helpers.get)
            )

            Assert.NotEmpty(File.ReadAllBytes artifact.ObjectPath)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``host observations bind baseline and O2 plans``() =
        let root = Helpers.tempSourcePackage Helpers.canonical
        let manifest = Path.Combine(root, "buk.toml")
        let actualLinker = Helpers.executableOnPath "lld-link.exe"
        let observations = Helpers.testArtifactRoot "optimization-toolchain-observations"
        let firstLinker = Path.Combine(observations, "first", "lld-link.exe")
        let secondLinker = Path.Combine(observations, "second", "lld-link.exe")

        Directory.CreateDirectory(Path.GetDirectoryName firstLinker) |> ignore
        Directory.CreateDirectory(Path.GetDirectoryName secondLinker) |> ignore
        File.Copy(actualLinker, firstLinker)
        File.Copy(actualLinker, secondLinker)

        // Observation-only fixture: the alternate bytes are never launched.
        do
            use append =
                new FileStream(secondLinker, FileMode.Append, FileAccess.Write, FileShare.Read)

            append.WriteByte 0uy

        let plan profile linker : CodegenUnit * string =
            let session =
                PackageCompilation.createSessionWithLoaderProfileMeasuredAtLinker
                    System.Threading.CancellationToken.None
                    QueryLimits.defaults
                    manifest
                    profile
                    false
                    linker
                |> Helpers.get

            let unit = session.CodegenUnit() |> Helpers.get

            let publicIdentity =
                session.PublicProjection()
                |> Helpers.get
                |> Projection.inputPublicContract
                |> ContentHash.value

            unit, publicIdentity

        let linkerHash (identity: string) =
            identity.Substring(identity.LastIndexOf(':') + 1)

        let observedLinkerHash linker =
            use stream = File.OpenRead linker

            SHA256.HashData stream
            |> Convert.ToHexString
            |> fun value -> value.ToLowerInvariant()

        for profile, expected in [ "release", Baseline; "development", Development; "o2", O2 ] do
            let first, firstPublic = plan profile firstLinker
            let second, secondPublic = plan profile secondLinker

            Assert.Equal(expected, first.Policy.Profile)
            Assert.Equal(expected, second.Policy.Profile)
            Assert.Equal(Helpers.target, first.Policy.Target)
            Assert.Equal(Helpers.target, second.Policy.Target)
            Assert.Equal(64, linkerHash first.Policy.ToolchainIdentity |> String.length)
            Assert.Equal(64, linkerHash second.Policy.ToolchainIdentity |> String.length)
            Assert.Equal(observedLinkerHash firstLinker, linkerHash first.Policy.ToolchainIdentity)
            Assert.Equal(observedLinkerHash secondLinker, linkerHash second.Policy.ToolchainIdentity)
            Assert.True(first.Policy.ToolchainIdentity <> second.Policy.ToolchainIdentity)
            Assert.True(CodegenPolicy.identity first.Policy <> CodegenPolicy.identity second.Policy)
            Assert.Equal(firstPublic, secondPublic)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``development admits only no passes and machine none with a bound toolchain``() =
        let root = Helpers.tempSourcePackage Helpers.canonical
        let manifest = Path.Combine(root, "buk.toml")

        let session, _ =
            PackageCompilation.createSessionWithLoaderProfile
                System.Threading.CancellationToken.None
                QueryLimits.defaults
                manifest
                "development"
            |> Helpers.get

        let unit = session.CodegenUnit() |> Helpers.get
        Assert.Equal(Development, unit.Policy.Profile)
        Assert.Equal("none", unit.Policy.CodegenOptLevel)
        Assert.Equal(None, unit.Policy.PassPipeline)
        Assert.True(Abi.verify unit)

        for policy in
            [ { unit.Policy with
                  CodegenOptLevel = "default" }
              { unit.Policy with
                  CodegenOptLevel = "less" }
              { unit.Policy with
                  PassPipeline = Some "default<O0>" }
              { unit.Policy with
                  PassPipeline = Some "default<O2>" }
              { unit.Policy with Profile = Baseline }
              { unit.Policy with
                  TargetCpu = "native" } ] do
            let forged = { unit with Policy = policy }
            Assert.False(Abi.verify forged)
            Assert.True(Abi.admit forged |> Option.isNone)
            Assert.Equal(Error $"LLVM001 unsupported target '{unit.Abi.Target.Triple}'", Backend.emitObject forged)

        Assert.False(
            Abi.verify
                { unit with
                    ToolchainObservation = None }
        )

        let baseline = Abi.plan Helpers.target (Helpers.codegenReady 42) |> Helpers.get
        Assert.Equal("default", baseline.Policy.CodegenOptLevel)

        Assert.False(
            Abi.verify
                { baseline with
                    Policy =
                        { baseline.Policy with
                            CodegenOptLevel = "none" } }
        )

    [<Fact; Trait("Category", "LLVM")>]
    member _.``forged optimization policy is rejected at the codegen boundary``() =
        let unit = Abi.plan Helpers.target (Helpers.codegenReady 42) |> Helpers.get

        let forged =
            { unit with
                Policy =
                    { unit.Policy with
                        PassPipeline = Some "default<O3>" } }

        Assert.False(Abi.verify forged)
        Assert.True(Abi.admit forged |> Option.isNone)

        Assert.False(
            Abi.verify
                { unit with
                    Policy = { unit.Policy with Profile = O3 } }
        )

        let forgedTarget =
            { unit with
                Policy =
                    { unit.Policy with
                        Target =
                            { unit.Policy.Target with
                                Triple = "x86_64-unknown-linux-gnu" } } }

        Assert.False(Abi.verify forgedTarget)

        Assert.False(
            Abi.verify
                { unit with
                    Policy =
                        { unit.Policy with
                            ToolchainIdentity = "" } }
        )

    [<Fact; Trait("Category", "Native")>]
    member _.``baseline and O2 native builds preserve the executable result``() =
        let root = Helpers.tempSourcePackage Helpers.canonical
        let manifest = Path.Combine(root, "buk.toml")

        let baseline =
            Service.buildInspectedWithOptimization "baseline" manifest (Path.Combine(root, "baseline"))
            |> Helpers.get

        let o2 =
            Service.buildInspectedWithOptimization "o2" manifest (Path.Combine(root, "o2"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run baseline.ExecutablePath)
        Assert.Equal(42, Helpers.run o2.ExecutablePath)
        Assert.Contains("baseline|", baseline.CodegenIdentity)
        Assert.Contains("o2|", o2.CodegenIdentity)
        Assert.NotEmpty(baseline.RawLlvmText.Value |> Helpers.get)
        Assert.NotEmpty(o2.RawLlvmText.Value |> Helpers.get)

        let evidence =
            Path.Combine(
                Helpers.repositoryRoot AppContext.BaseDirectory,
                ".buk",
                "product-workers",
                "S17-LLVM-O2",
                "artifacts"
            )

        Directory.CreateDirectory evidence |> ignore
        File.WriteAllText(Path.Combine(evidence, "baseline-raw.ll"), (baseline.RawLlvmText.Value |> Helpers.get))
        File.WriteAllText(Path.Combine(evidence, "baseline-optimized.ll"), (baseline.LlvmText.Value |> Helpers.get))
        File.WriteAllText(Path.Combine(evidence, "o2-build-raw.ll"), (o2.RawLlvmText.Value |> Helpers.get))
        File.WriteAllText(Path.Combine(evidence, "o2-build-optimized.ll"), (o2.LlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "Native")>]
    member _.``O2 preserves typed failure and cleanup on the native route``() =
        let source =
            "module Main; struct Cell { Value: i32; } struct Holder { Value: Cell; } @must_drop struct Resource { Target: MutView[Cell]; @cleanup func Close(take self) { self.Target.Value = 42; return; } } func Borrow(change holder: Holder): MutView[Cell] { return holder.Value; } func Work(take resource: Resource): i32 fails i32 { use owned = take resource; fail 7; } func Run(): i32 { var holder = Holder { Value: Cell { Value: 0 } }; use resource = Resource { Target: Borrow(change holder) }; let result = Work(take resource) catch { _ => 42, }; if result == 42 { if holder.Value.Value == 42 { return 42; } } return 0; } export func Main(): i32 { return Run(); }"

        let root = Helpers.tempSourcePackage source

        for profile in OptimizationProfiles.candidates do
            let artifact =
                Service.buildWithOptimization profile (Path.Combine(root, "buk.toml")) (Path.Combine(root, profile))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
            Assert.Contains($"{profile}|", artifact.CodegenIdentity)

    [<Fact; Trait("Category", "Native")>]
    member _.``O2 preserves multiple cleanup owners and source evaluation order``() =
        let source =
            "module Main; struct Cell { Value: i32; } struct Holder { Value: Cell; } struct Pair { First: i32; Second: i32; } @must_drop struct Resource { Target: MutView[Cell]; Code: i32; @cleanup func Close(take self) { self.Target.Value = self.Code; return; } } func Borrow(change holder: Holder): MutView[Cell] [borrows(result, holder.Value), backed_by(result, holder.Value)] { return holder.Value; } func Mark(change trace: i32, digit: i32): i32 { trace = trace * 10 + digit; return digit; } func Work(take resource: Resource): i32 fails i32 { use owned = take resource; fail 7; } func Run(): i32 { var holder = Holder { Value: Cell { Value: 0 } }; var firstResult = 0; { use first = Resource { Target: Borrow(change holder), Code: 1 }; firstResult = Work(take first) catch { _ => 42, }; } var secondResult = 0; { use second = Resource { Target: Borrow(change holder), Code: 2 }; secondResult = Work(take second) catch { _ => 42, }; } var trace = 0; let pair = Pair { Second: Mark(change trace, 2), First: Mark(change trace, 1) }; if firstResult == 42 and secondResult == 42 and trace == 21 and pair.First == 1 and pair.Second == 2 and holder.Value.Value == 2 { return 42; } return 0; } export func Main(): i32 { return Run(); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")

        for profile in OptimizationProfiles.candidates do
            let artifact =
                Service.buildWithOptimization profile manifest (Path.Combine(root, profile))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``O2 preserves LIFO cleanup order``() =
        let source =
            "module Main; struct Cell { Value: i32; } struct Holder { Values: [Cell; 3]; } @must_drop struct Resource { Target: MutPtr[Cell]; Marker: MutPtr[Cell]; Code: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { unsafe \"the test pointers name live holder cells\" { self.Marker.Write(Cell { Value: 1 }); self.Target.Write(Cell { Value: self.Code }); } return; } } func Pointer(change holder: Holder): MutPtr[Cell] { unsafe \"the test pointer is borrowed from the live mutable array\" { return holder.Values.AsMutableSpan().AsPointer(); } } func Work(take first: Resource, take second: Resource): i32 fails i32 { use left = take first; use right = take second; fail 7; } func Run(): i32 { var holder = Holder { Values: [Cell { Value: 0 }, Cell { Value: 0 }, Cell { Value: 0 }] }; let pointer = Pointer(change holder); let firstMarker = unsafe \"the first marker stays in the same live array\" { pointer.Offset(1) }; let secondMarker = unsafe \"the second marker stays in the same live array\" { pointer.Offset(2) }; use first = Resource { Target: pointer, Marker: firstMarker, Code: 1 }; use second = Resource { Target: pointer, Marker: secondMarker, Code: 2 }; let result = Work(take first, take second) catch { _ => 42, }; if result == 42 and holder.Values[0].Value == 1 and holder.Values[1].Value == 1 and holder.Values[2].Value == 1 { return 42; } return 0; } export func Main(): i32 { return Run(); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")

        for profile in OptimizationProfiles.candidates do
            let artifact =
                Service.buildWithOptimization profile manifest (Path.Combine(root, profile))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``O2 preserves controlled panic and fatal trap exits``() =
        let target = Target.admittedHost () |> Helpers.get
        let root = Helpers.testArtifactRoot "optimization-panic"
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        let cSource = Path.Combine(root, "cleanup.c")
        let cObject = Path.Combine(root, "cleanup.obj")

        File.WriteAllText(
            cSource,
            "static int mode; __declspec(dllimport) void ExitProcess(unsigned int); void arm(int value) { mode = value; } void mark_cleanup(int value) { if (mode == 1 && value == 1) { ExitProcess(42); } if (mode == 2 && value == 1) { ExitProcess(44); } }"
        )

        let compileC tool arguments =
            let start =
                ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.True(child.ExitCode = 0, error)

        compileC (Helpers.nativeCCompiler ()) (Helpers.nativeCCompileArguments cSource cObject)

        let source =
            "@link(test) module Main; export extern unsafe func arm(mode: i32): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap]; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { unsafe \"the native test oracle observes cleanup before terminal exit\" { mark_cleanup(self.Value); } return; } } func PanicRun(): i32 { use resource = Resource { Value: 1 }; panic; } func TrapRun(): i32 { use resource = Resource { Value: 1 }; trap; } export func Main(): i32 { unsafe \"the native test selects the cleanup oracle\" { arm(MODE); } return ENTRY(); }"

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            source.Replace("MODE", "1").Replace("ENTRY()", "PanicRun()")
        )

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\"]\n[native.system.targets.\"{target.Triple}\"]\norder = [{{ input = \"oracle\" }}]\n[native.system.targets.\"{target.Triple}\".inputs.oracle]\nkind = \"object-file\"\npath = \"cleanup.obj\"\n"
        )

        let buildRun mode entry expectCleanup =
            File.WriteAllText(
                Path.Combine(root, "src", "main.buk"),
                source.Replace("MODE", string mode).Replace("ENTRY()", entry)
            )

            Service.grantResolvedAuthority manifest [ "test" ] |> Helpers.get |> ignore

            OptimizationProfiles.candidates
            |> List.map (fun profile ->
                let artifact =
                    Service.buildInspectedWithOptimization profile manifest (Path.Combine(root, $"{mode}-{profile}"))
                    |> Helpers.get

                let evidence =
                    Path.Combine(
                        Helpers.repositoryRoot AppContext.BaseDirectory,
                        ".buk",
                        "product-workers",
                        "S17-LLVM-O2",
                        "artifacts"
                    )

                Directory.CreateDirectory evidence |> ignore

                File.WriteAllText(
                    Path.Combine(evidence, $"panic-{mode}-{profile}-raw.ll"),
                    (artifact.RawLlvmText.Value |> Helpers.get)
                )

                File.WriteAllText(
                    Path.Combine(evidence, $"panic-{mode}-{profile}-optimized.ll"),
                    (artifact.LlvmText.Value |> Helpers.get)
                )

                let exitCode = Helpers.run artifact.ExecutablePath

                if expectCleanup then
                    Assert.Equal(42, exitCode)
                else
                    Assert.NotEqual(0, exitCode)
                    Assert.NotEqual(44, exitCode)

                exitCode)

        let panicResults = buildRun 1 "PanicRun()" true
        Assert.Equal(panicResults.Head, panicResults.Tail.Head)

        let trapResults = buildRun 2 "TrapRun()" false
        Assert.Equal(trapResults.Head, trapResults.Tail.Head)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``O2 compiles a source-free dependency consumer``() =
        let root = Helpers.testArtifactRoot "optimization-source-free"
        let library = Path.Combine(root, "Lib")
        let app = Path.Combine(root, "App")

        for directory in [ library; app ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "lib.buk"),
            "module Lib; export func Identity[T](value: T): T requires T: Copy { return value; } export func Answer(): i32 { let values: [i32; 2] = [20, 22]; return Identity[i32](values[0] + values[1]); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"lib\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(app, "src", "main.buk"),
            "module Main; import Lib.{Answer, Identity}; export func Main(): i32 { return Identity[i32](Answer()); }"
        )

        File.WriteAllText(
            Path.Combine(app, "buk.toml"),
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nlib = { path = \"../Lib\" }\n"
        )

        let builtArtifacts =
            OptimizationProfiles.candidates
            |> List.map (fun profile ->
                profile,
                Service.buildWithOptimization profile (Path.Combine(app, "buk.toml")) (Path.Combine(app, profile))
                |> Helpers.get)

        let consumerSource = File.ReadAllBytes(Path.Combine(app, "src", "main.buk"))
        File.Delete(Path.Combine(app, "src", "main.buk"))
        File.Delete(Path.Combine(library, "src", "lib.buk"))

        let package = StableKey.create "lib" |> Helpers.get

        let compileSourceFree profile output =
            let sourceFree =
                Service.compilePublishedSourceFreeWithOptimization
                    profile
                    Helpers.target
                    (SourceFileId.create 1)
                    consumerSource
                    [ package, Path.Combine(output, "lib.bki"), true ]
                |> Helpers.get

            let consumerObject = Path.Combine(output, $"{profile}-source-free.obj")
            File.WriteAllBytes(consumerObject, sourceFree.Artifact.ObjectBytes)
            let executable = Path.Combine(output, $"{profile}-source-free.exe")

            let rawPlan =
                Service.createLinkPlanMany
                    Helpers.target
                    (Helpers.executableOnPath "lld-link.exe")
                    [ consumerObject; Path.Combine(output, "lib.obj") ]
                    executable

            match
                CompilationHost.verifyLinkPlanForToolchain (Abi.toolchainIdentity (String.replicate 64 "0")) rawPlan
            with
            | Error message -> Assert.Equal("LNK013 linker identity differs from the admitted toolchain", message)
            | Ok _ -> failwith "mismatched linker identity was admitted"

            let plan =
                CompilationHost.verifyLinkPlanForToolchain sourceFree.Abi.Policy.ToolchainIdentity rawPlan
                |> Helpers.get
                |> LinkPlan.value

            let start =
                ProcessStartInfo(
                    plan.LinkerPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            plan.Arguments |> List.iter start.ArgumentList.Add
            use link = Process.Start start
            link.WaitForExit()
            let output = link.StandardOutput.ReadToEnd() + link.StandardError.ReadToEnd()
            Assert.True(link.ExitCode = 0, output)
            Assert.Equal(42, Helpers.run executable)
            Assert.Contains($"{profile}|", sourceFree.Artifact.CodegenIdentity)
            sourceFree

        let sourceFreeArtifacts =
            OptimizationProfiles.candidates
            |> List.map (fun profile -> profile, compileSourceFree profile (Path.Combine(app, profile)))

        let baselineArtifact =
            builtArtifacts |> List.find (fun (profile, _) -> profile = "baseline") |> snd

        let artifact =
            builtArtifacts |> List.find (fun (profile, _) -> profile = "o2") |> snd

        let baselineSourceFree =
            sourceFreeArtifacts
            |> List.find (fun (profile, _) -> profile = "baseline")
            |> snd

        let sourceFree =
            sourceFreeArtifacts |> List.find (fun (profile, _) -> profile = "o2") |> snd

        let forgedPipeline =
            { sourceFree.Abi with
                Policy =
                    { sourceFree.Abi.Policy with
                        PassPipeline = Some "default<O3>" } }

        let forgedToolchain =
            { sourceFree.Abi with
                Policy =
                    { sourceFree.Abi.Policy with
                        ToolchainIdentity = Abi.toolchainIdentity (String.replicate 64 "0") } }

        let malformedToolchain =
            { sourceFree.Abi with
                Policy =
                    { sourceFree.Abi.Policy with
                        ToolchainIdentity = "not-a-toolchain" } }

        let missingObservation =
            { sourceFree.Abi with
                ToolchainObservation = None }

        Assert.NotEmpty baselineArtifact.CodegenIdentity
        Assert.True(baselineArtifact.CodegenIdentity <> artifact.CodegenIdentity)
        Assert.False(Abi.verify forgedPipeline)
        Assert.False(Abi.verify forgedToolchain)
        Assert.False(Abi.verify malformedToolchain)
        Assert.False(Abi.verify missingObservation)

        for profile, pipeline in [ "o3", "default<Os>"; "size", "default<Oz>"; "size-aggressive", "default<O3>" ] do
            let candidate =
                sourceFreeArtifacts |> List.find (fun (value, _) -> value = profile) |> snd

            let forged =
                { candidate.Abi with
                    Policy =
                        { candidate.Abi.Policy with
                            PassPipeline = Some pipeline } }

            Assert.False(Abi.verify forged)

        for profile in [ "o3"; "size"; "size-aggressive" ] do
            let candidate =
                sourceFreeArtifacts |> List.find (fun (value, _) -> value = profile) |> snd

            let forged =
                { candidate.Abi with
                    Policy =
                        { candidate.Abi.Policy with
                            ToolchainIdentity = Abi.toolchainIdentity (String.replicate 64 "0") } }

            Assert.False(Abi.verify forged)

        Assert.Contains("baseline|", baselineSourceFree.Artifact.CodegenIdentity)
        Assert.Contains("o2|", sourceFree.Artifact.CodegenIdentity)

        for profile, sourceFree in sourceFreeArtifacts do
            Assert.Contains($"{profile}|", sourceFree.Artifact.CodegenIdentity)

    [<Fact; Trait("Category", "Native")>]
    member _.``O2 locked build, package and measurement retain profile identity``() =
        let root = Helpers.tempSourcePackage Helpers.canonical
        let manifest = Path.Combine(root, "buk.toml")

        let compiler = Helpers.compilerPath ()

        let runCli arguments =
            let start =
                ProcessStartInfo(
                    compiler,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let output = child.StandardOutput.ReadToEnd() + child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.True(child.ExitCode = 0, output)

        Service.buildWithOptimization "baseline" manifest (Path.Combine(root, "baseline"))
        |> Helpers.get
        |> ignore

        for profile in [ "development"; "o2"; "o3"; "size"; "size-aggressive" ] do
            match Service.buildLockedWithOptimization profile manifest (Path.Combine(root, $"stale-{profile}")) with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "PRJ024")
            | Error failure -> failwithf "expected PRJ024 stale-lock rejection, got %A" failure
            | Ok _ -> failwithf "$profile accepted a stale lock without profile resolution"

            let archive = Path.Combine(root, $"{profile}.zip")
            let sample = Path.Combine(root, $"{profile}.json")
            runCli [ "resolve"; manifest; "--profile"; profile ]

            runCli
                [ "build"
                  manifest
                  "--locked"
                  "--profile"
                  profile
                  "--out"
                  Path.Combine(root, $"locked-{profile}") ]

            Assert.Equal(42, Helpers.run (Path.Combine(root, $"locked-{profile}", "test.exe")))

            runCli [ "package"; manifest; "--profile"; profile; "--out"; archive ]
            use zip = ZipFile.OpenRead archive

            Assert.Contains(
                zip.Entries,
                fun entry -> entry.FullName.EndsWith("test.exe", StringComparison.OrdinalIgnoreCase)
            )

            let lockEntry =
                zip.Entries
                |> Seq.find (fun entry -> entry.FullName.EndsWith("buk.lock", StringComparison.OrdinalIgnoreCase))

            use lockReader = new StreamReader(lockEntry.Open())
            Assert.Contains($"\"profile\": \"{profile}\"", lockReader.ReadToEnd())

            runCli [ "measure"; "native"; manifest; "--profile"; profile; "--out"; sample ]
            use document = JsonDocument.Parse(File.ReadAllText sample)
            Assert.Equal(profile, document.RootElement.GetProperty("profile").GetString())
            Assert.Contains($"{profile}|", document.RootElement.GetProperty("codegenIdentity").GetString())
            Assert.Equal(42, document.RootElement.GetProperty("executionExitCode").GetInt32())
            Assert.True(document.RootElement.GetProperty("measuredObjectBytes").GetInt64() > 0L)
            Assert.True(document.RootElement.GetProperty("measuredExecutableBytes").GetInt64() > 0L)
            let runtimeWall = document.RootElement.GetProperty("runtimeWallMilliseconds")
            let runtimeCpu = document.RootElement.GetProperty("runtimeProcessCpuMilliseconds")
            Assert.Equal(JsonValueKind.Number, runtimeWall.ValueKind)
            Assert.Equal(JsonValueKind.Number, runtimeCpu.ValueKind)
            Assert.True(runtimeWall.GetDouble() > 0.0)
            Assert.True(runtimeCpu.GetDouble() >= 0.0)
            let rawLlvm = File.ReadAllText(Path.Combine(root, $"{profile}.raw.ll"))
            let optimizedLlvm = File.ReadAllText(Path.Combine(root, $"{profile}.optimized.ll"))
            Assert.NotEmpty rawLlvm
            Assert.NotEmpty optimizedLlvm

            if profile = "development" then
                Assert.Equal(rawLlvm, optimizedLlvm)
            else
                Assert.NotEqual<string>(rawLlvm, optimizedLlvm)

        let firstSample = Path.Combine(root, "sidecar-first.json")
        let secondSample = Path.Combine(root, "sidecar-second.json")
        runCli [ "resolve"; manifest; "--profile"; "o2" ]
        runCli [ "measure"; "native"; manifest; "--profile"; "o2"; "--out"; firstSample ]
        let firstRaw = File.ReadAllText(Path.Combine(root, "sidecar-first.raw.ll"))

        let firstOptimized =
            File.ReadAllText(Path.Combine(root, "sidecar-first.optimized.ll"))

        runCli [ "resolve"; manifest; "--profile"; "o3" ]
        runCli [ "measure"; "native"; manifest; "--profile"; "o3"; "--out"; secondSample ]
        Assert.Equal(firstRaw, File.ReadAllText(Path.Combine(root, "sidecar-first.raw.ll")))
        Assert.Equal(firstOptimized, File.ReadAllText(Path.Combine(root, "sidecar-first.optimized.ll")))

        Assert.Contains(
            "o2|",
            JsonDocument.Parse(File.ReadAllText firstSample).RootElement.GetProperty("codegenIdentity").GetString()
        )

        Assert.Contains(
            "o3|",
            JsonDocument.Parse(File.ReadAllText secondSample).RootElement.GetProperty("codegenIdentity").GetString()
        )

    [<Fact; Trait("Category", "Native")>]
    member _.``unknown optimization profile fails before loading a manifest``() =
        match Service.buildWithOptimization "unknown" "missing/buk.toml" "unused" with
        | Error(InfrastructureFailure message) -> Assert.Contains("CGN002", message)
        | other -> failwithf "expected CGN002, got %A" other
