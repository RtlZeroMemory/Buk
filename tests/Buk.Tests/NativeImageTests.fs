// What this file is:
// Isolated startup and held-backing proofs for the fixed LLVM image cohort.
// What it does:
// Runs actual default/disabled/prior/custom/late resolver paths in fresh processes,
// checks every observed image through the owning lease, and compares emitted bytes.
// Why and how:
// An assembly resolver is process-once state. Each child uses its own actual LLVM
// toolchain copy so replacement probes never change another test's loaded files.
namespace Buk.Tests

open System
open System.Diagnostics
open System.Collections.Generic
open System.IO
open System.Runtime.InteropServices
open System.Threading.Tasks
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open LLVMSharp.Interop
open Xunit

[<Trait("Slice", "backend"); Trait("Category", "NativeImages")>]
type NativeImageTests() =
    static member private Emit() =
        let bound =
            Helpers.bind "module Main; func Answer(): i32 { return 42; } export func Main(): i32 { return Answer(); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let ready =
            Pipeline.lower builtins hir
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get

        let unit = Abi.planVerified Helpers.target ready |> Helpers.get

        Backend.emitVerifiedObject Buk.Base.WorkerBudget.shared System.Threading.CancellationToken.None false unit
        |> Helpers.get

    // This public method is called only by the isolated FSI child below. It is
    // deliberately not another discovered test or production initialization API.
    member _.Probe(mode: string, directory: string) =
        let key = "LLVMSharp.Interop.DisableResolveLibraryHook"

        let original: obj =
            match mode with
            | "disabled"
            | "disabled-alternative"
            | "owner" -> box true
            | "disabled-string" -> box "TrUe"
            | "false-string" -> box "false"
            | "invalid-data" -> box "unknown"
            | _ -> null

        AppContext.SetData(key, original)
        let callbacks = ref 0

        let handler =
            DllImportResolver(fun name assembly search ->
                callbacks.Value <- callbacks.Value + 1

                if mode = "conditional" && callbacks.Value > 4 then
                    NativeLibrary.Load(name, assembly, search)
                else
                    0n)

        match mode with
        | "prior" ->
            let context = LLVMContextRef.Create()
            context.Dispose()
        | "owner" -> NativeLibrary.SetDllImportResolver(typeof<LLVM>.Assembly, DllImportResolver(fun _ _ _ -> 0n))
        | "handler"
        | "conditional" -> LLVM.add_ResolveLibrary handler
        | _ -> ()

        let qualified =
            mode <> "prior" && mode <> "owner" && mode <> "handler" && mode <> "conditional"

        let observations =
            if mode = "concurrent" then
                Array.init 8 (fun _ -> Task.Run(fun () -> Backend.nativeImageFiles ()))
                |> Task.WhenAll
                |> fun tasks -> tasks.GetAwaiter().GetResult()
            else
                [| Backend.nativeImageFiles () |]

        Assert.Same(original, AppContext.GetData key)

        for observation in observations do
            let reason =
                match observation with
                | Ok _ -> "unexpected qualified cohort"
                | Error reason -> reason

            Assert.True((qualified = Result.isOk observation), reason)

        if qualified then
            let files = observations[0] |> Helpers.get
            Assert.Contains(files, fun path -> Path.GetFileName path = "LLVMSharp.Interop.dll")
            Assert.Contains(files, fun path -> Path.GetFileName path = "LLVMSharp.dll")
            let selected = if mode = "alternative" then "LLVM-C.dll" else "libLLVM.dll"
            Assert.Contains(files, fun path -> Path.GetFileName path = selected)

            Assert.Contains(
                files,
                fun path -> Path.GetFileName(path).Equals("MSVCP140.dll", StringComparison.OrdinalIgnoreCase)
            )

            Assert.Contains(
                files,
                fun path -> Path.GetFileName(path).Equals("VCRUNTIME140.dll", StringComparison.OrdinalIgnoreCase)
            )

            Assert.Contains(
                files,
                fun path -> Path.GetFileName(path).Equals("VCRUNTIME140_1.dll", StringComparison.OrdinalIgnoreCase)
            )

            use scope = ToolchainFileLease.hold ()
            let identity = CompilerBuildIdentity.nativeImageFor scope |> Helpers.get
            let again = CompilerBuildIdentity.nativeImageFor scope |> Helpers.get
            Assert.Equal(identity, again)

        if mode = "late" then
            LLVM.add_ResolveLibrary handler

        let first = NativeImageTests.Emit()
        let second = NativeImageTests.Emit()
        Assert.Equal(NativeObjects.identity first.Objects, NativeObjects.identity second.Objects)
        Assert.Equal(first.CodegenIdentity, second.CodegenIdentity)
        Assert.Equal(0, first.LlvmTextRenderCount)
        Assert.Equal(0, second.LlvmTextRenderCount)

        if mode = "late" then
            Assert.Equal(0, callbacks.Value)

        if mode = "handler" || mode = "conditional" then
            Assert.True(callbacks.Value > 4)

        if mode = "replacement" then
            let files = Backend.nativeImageFiles () |> Helpers.get
            let native = files |> List.find (fun path -> Path.GetFileName path = "libLLVM.dll")
            Assert.Equal(directory, Path.GetDirectoryName native)
            let moved = native + ".moved"
            File.Move(native, moved)
            File.Copy(moved, native)

            try
                use scope = ToolchainFileLease.hold ()
                Assert.True((CompilerBuildIdentity.nativeImageFor scope).IsError)

                Assert.Equal(
                    NativeObjects.identity first.Objects,
                    NativeImageTests.Emit().Objects |> NativeObjects.identity
                )
            finally
                File.Delete native
                File.Move(moved, native)

            use scope = ToolchainFileLease.hold ()
            Assert.True((CompilerBuildIdentity.nativeImageFor scope).IsOk)

        let root = Path.Combine(directory, "program")

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        write "lib/buk.toml" "[package]\nname = \"native-image-lib\"\nkind = \"library\"\nroot = \"src\"\n"
        write "lib/src/lib.buk" "module Native.Image; export func Answer(): i32 { return 42; }"

        write
            "buk.toml"
            "[package]\nname = \"native-image-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nimage = { path = \"lib\" }\n"

        write "src/main.buk" "module Main; import Native.Image.{Answer}; export func Main(): i32 { return Answer(); }"
        let request = BuildRequest.ofProcess ()

        let variables =
            Dictionary<string, string>(request.Environment, BuildRequest.environmentComparer)

        let cache = Path.Combine(root, "private-cache")
        variables["BUK_CACHE_DIR"] <- cache
        variables["BUK_CACHE_KEY_DIR"] <- Path.Combine(root, "private-keys")

        let request =
            { request with
                UserStore = true
                Environment =
                    variables
                    |> Seq.map (fun pair -> pair.Key, pair.Value)
                    |> BuildRequest.environment
                    |> Helpers.get }

        let memo = LibraryCompilationMemo.create 64

        let build () =
            NativeBuild.buildWithSessionMeasured
                memo
                { Inspect = false }
                (PackageCompilation.createSessionWithPolicyMeasured
                    request
                    QueryLimits.defaults
                    (Path.Combine(root, "buk.toml"))
                    true)
                true
                (Path.Combine(root, "out"))
                WorkMeasure.Measured
            |> Helpers.get

        let cold, coldWork = build ()
        let warm, warmWork = build ()

        let emissionCalls (queries: QueryExecutor) =
            queries.PhaseRecords()
            |> List.filter (fun phase -> phase.Name = "llvm-emit")
            |> List.sumBy _.CallCount

        Assert.Equal(2L, emissionCalls coldWork)
        Assert.Equal((if qualified then 0L else 2L), emissionCalls warmWork)
        Assert.Equal(coldWork.RequestWorkTotal "mir-work", warmWork.RequestWorkTotal "mir-work")
        Assert.Equal((if qualified then 2 else 0), LibraryCompilationMemo.count memo)
        let entries = LibraryArtifactStore.entriesDirectory cache

        let published =
            if Directory.Exists entries then
                Directory.GetFiles(entries, "*.entry").Length
            else
                0

        Assert.Equal(qualified, published > 0)

        Assert.Equal(
            ContentHash.ofBytes (File.ReadAllBytes cold.ExecutablePath),
            ContentHash.ofBytes (File.ReadAllBytes warm.ExecutablePath)
        )

        use execution =
            Process.Start(ProcessStartInfo(warm.ExecutablePath, UseShellExecute = false, CreateNoWindow = true))

        Assert.True(execution.WaitForExit 10000)
        Assert.Equal(42, execution.ExitCode)

        let held = Path.Combine(root, "scope.bin")
        File.WriteAllBytes(held, [| 1uy |])
        let current = ref None
        let captured: ToolchainFileLease.Scope option ref = ref None

        let underScope action =
            CompilerBuildIdentity.withNativeImages current (fun status ->
                let scope, observed = current.Value.Value
                captured.Value <- Some scope
                Assert.Equal(status, observed)
                scope.Identity held |> ignore

                Assert.Throws<IOException>(fun () ->
                    use writer = File.Open(held, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)
                    ())
                |> ignore

                action ())

        let released () =
            Assert.True(current.Value.IsNone)

            Assert.Throws<ObjectDisposedException>(fun () -> captured.Value.Value.Identity held |> ignore)
            |> ignore

            use writer = File.Open(held, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)
            ()

        Assert.Equal<Result<unit, string>>(Error "primary refusal", underScope (fun () -> Error "primary refusal"))
        released ()
        let failure = IOException "primary native failure"

        let observed =
            Assert.Throws<IOException>(fun () -> underScope (fun () -> raise failure) |> ignore)

        Assert.Same(failure, observed)
        released ()
        let cancellation = OperationCanceledException "primary native cancellation"

        let canceled =
            Assert.Throws<OperationCanceledException>(fun () -> underScope (fun () -> raise cancellation) |> ignore)

        Assert.Same(cancellation, canceled)
        released ()

        printfn "NATIVE-IMAGE-PROBE:%s" (NativeObjects.identity first.Objects |> ContentHash.value)

    [<Theory;
      InlineData("default");
      InlineData("disabled");
      InlineData("disabled-string");
      InlineData("false-string");
      InlineData("invalid-data");
      InlineData("alternative");
      InlineData("disabled-alternative");
      InlineData("concurrent");
      InlineData("prior");
      InlineData("owner");
      InlineData("handler");
      InlineData("conditional");
      InlineData("late");
      InlineData("replacement")>]
    member _.``actual isolated LLVM startup preserves bytes and qualifies only owned backing``(mode: string) =
        if OperatingSystem.IsWindows() then
            let root = Helpers.testArtifactRoot "native-image"
            let directory = Path.GetDirectoryName typeof<LLVM>.Assembly.Location

            for name in [ "LLVMSharp.Interop.dll"; "LLVMSharp.dll"; "libLLVM.dll" ] do
                File.Copy(Path.Combine(directory, name), Path.Combine(root, name))

            if mode = "alternative" || mode = "disabled-alternative" then
                File.Copy(Path.Combine(root, "libLLVM.dll"), Path.Combine(root, "LLVM-C.dll"))

            let script = Path.Combine(root, "probe.fsx")

            let references =
                [ "Buk.Base.dll"
                  "Buk.SourceSyntax.dll"
                  "Buk.Project.dll"
                  "Buk.Semantics.dll"
                  "Buk.Mir.dll"
                  "Buk.Codegen.dll"
                  "Buk.Backend.Llvm.dll"
                  "bukc-host.dll"
                  "xunit.assert.dll"
                  "xunit.core.dll"
                  "xunit.abstractions.dll" ]
                |> List.map (fun name ->
                    File.Copy(Path.Combine(directory, name), Path.Combine(root, name))
                    "#r @\"" + Path.Combine(root, name) + "\"\n")
                |> String.concat ""

            let tests = Path.Combine(root, "Buk.Tests.dll")
            File.Copy(typeof<NativeImageTests>.Assembly.Location, tests)

            File.WriteAllText(
                script,
                "#r @\""
                + Path.Combine(root, "LLVMSharp.Interop.dll")
                + "\"\n"
                + "#r @\""
                + Path.Combine(root, "LLVMSharp.dll")
                + "\"\n"
                + references
                + "#r @\""
                + tests
                + "\"\n"
                + "Buk.Tests.NativeImageTests().Probe (\""
                + mode
                + "\", @\""
                + root
                + "\")\n"
            )

            let start =
                ProcessStartInfo("dotnet", UseShellExecute = false, CreateNoWindow = true)

            start.ArgumentList.Add "fsi"
            start.ArgumentList.Add "--exec"
            start.ArgumentList.Add script
            start.WorkingDirectory <- Helpers.repositoryRoot AppContext.BaseDirectory
            start.RedirectStandardOutput <- true
            start.RedirectStandardError <- true
            use child = Process.Start start
            let output = child.StandardOutput.ReadToEndAsync()
            let errors = child.StandardError.ReadToEndAsync()

            if not (child.WaitForExit 60000) then
                child.Kill true
                child.WaitForExit()
                failwith "isolated native image probe exceeded 60 seconds"

            let observed = output.GetAwaiter().GetResult()
            Assert.True(child.ExitCode = 0, observed + errors.GetAwaiter().GetResult())

            let expected =
                NativeImageTests.Emit().Objects |> NativeObjects.identity |> ContentHash.value

            Assert.Contains("NATIVE-IMAGE-PROBE:" + expected, observed)
        else
            Assert.True((Backend.nativeImageFiles ()).IsError)
