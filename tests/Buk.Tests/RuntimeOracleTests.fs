// What this file is:
// Native runtime-oracle controls and request/identity regressions.
// What it does:
// Runs ordinary source through paired requests and native fixtures through the emitted
// LlvmStorage helpers, retaining exact outputs and artifact identities for the baseline census.
// Why and how:
// Each request and fixture is isolated. Native fixtures consume the real emitted allocator;
// they do not implement quarantine, and an observed clean run only establishes non-detection.
namespace Buk.Tests

open System
open System.Collections.Concurrent
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Buk.Base
open Buk.Compiler
open Buk.Codegen
open Buk.Backend.Llvm
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "native"); Trait("Category", "RuntimeOracle")>]
type RuntimeOracleTests() =
    let repository = Helpers.repositoryRoot AppContext.BaseDirectory

    let digest bytes =
        Convert.ToHexString(SHA256.HashData(bytes: byte array)).ToLowerInvariant()

    let request mode =
        BuildRequest.ofProcess () |> BuildRequest.withRuntimeInstrumentation mode

    let nativeToolResult tool arguments =
        let start =
            ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true)

        arguments |> List.iter start.ArgumentList.Add
        use child = Process.Start start
        let output = child.StandardOutput.ReadToEndAsync()
        let error = child.StandardError.ReadToEndAsync()
        child.WaitForExit()
        child.ExitCode, output.Result, error.Result

    let runNativeTool tool arguments =
        let exit, output, error = nativeToolResult tool arguments
        Assert.True((exit = 0), output + error)

    let observe
        (root: string)
        (case: string)
        (mode: string)
        (route: string)
        (source: string)
        (identity: string)
        (objectPaths: string list)
        (executable: string)
        =
        let images () =
            {| compiler = digest (Encoding.UTF8.GetBytes(CompilerBuildIdentity.currentPhysicalImage ()))
               assembly = digest (File.ReadAllBytes typeof<RuntimeOracleTests>.Assembly.Location)
               driver = digest (File.ReadAllBytes(Path.Combine(repository, "tests/Buk.Tests/RuntimeOracleTests.fs")))
               linker = digest (File.ReadAllBytes(Helpers.nativeLinker ()))
               cCompiler = digest (File.ReadAllBytes(Helpers.nativeCCompiler ())) |}

        let objects () =
            objectPaths
            |> List.map (fun path ->
                {| path = path
                   sha256 = digest (File.ReadAllBytes path) |})

        let before = images ()
        let beforeObjects = objects ()
        let executableHash = digest (File.ReadAllBytes executable)

        let start =
            ProcessStartInfo(
                executable,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        use child = Process.Start start
        let stdout = child.StandardOutput.ReadToEndAsync()
        let stderr = child.StandardError.ReadToEndAsync()

        if not (child.WaitForExit(TimeSpan.FromMinutes 2.0)) then
            child.Kill true
            failwith "runtime oracle fixture timed out"

        let output = stdout.Result
        let error = stderr.Result
        let after = images ()
        let afterObjects = objects ()
        let executableHashAfter = digest (File.ReadAllBytes executable)

        let identityStable =
            before = after
            && beforeObjects = afterObjects
            && executableHash = executableHashAfter

        let verificationPolicy =
            BuildRequest.verification (request mode)
            |> Helpers.get
            |> VerificationPolicy.name

        let executionIdentity compiler assembly driver =
            {| sourceCommit = Environment.GetEnvironmentVariable "BUK_ORACLE_COMMIT"
               tree = Environment.GetEnvironmentVariable "BUK_ORACLE_TREE"
               compilerSha256 = compiler
               assemblySha256 = assembly
               driverSha256 = driver
               verificationPolicy = verificationPolicy
               route = route |}

        let anchor =
            match Environment.GetEnvironmentVariable "BUK_ORACLE_ANCHOR" with
            | null -> null
            | value -> value + "-" + route

        let observation =
            {| phase = "provisional"
               anchorId = anchor
               caseId = case
               inputSha256 = digest (Encoding.UTF8.GetBytes source)
               sourceCommit = Environment.GetEnvironmentVariable "BUK_ORACLE_COMMIT"
               tree = Environment.GetEnvironmentVariable "BUK_ORACLE_TREE"
               compilerSha256 = before.compiler
               assemblySha256 = before.assembly
               driverSha256 = before.driver
               verificationPolicy = verificationPolicy
               identityBefore = executionIdentity before.compiler before.assembly before.driver
               identityAfter = executionIdentity after.compiler after.assembly after.driver
               route = route
               command = Environment.GetEnvironmentVariable "BUK_ORACLE_COMMAND"
               outcome = "accepted"
               diagnosticIds = Array.empty<string>
               stage = "native"
               exitCode = child.ExitCode
               evidencePath = root
               classificationArgument = (None: string option)
               memoryOutcome =
                if NativeSupport.hasRuntimeOracleViolation error then
                    "canary-detected"
                else
                    "recorded-output"
               instrumentation = mode
               codegenIdentity = identity
               objects = beforeObjects
               objectsAfter = afterObjects
               executableSha256 = executableHash
               executableSha256After = executableHashAfter
               identityStable = identityStable
               linkerSha256 = before.linker
               cCompilerSha256 = before.cCompiler
               stdout = output
               stderr = error |}

        File.WriteAllText(
            Path.Combine(root, "observation.json"),
            JsonSerializer.Serialize(observation, JsonSerializerOptions(WriteIndented = true))
        )

        Assert.Equal(before, after)
        Assert.True((beforeObjects = afterObjects), "native object bytes drifted during execution")
        Assert.Equal(executableHash, executableHashAfter)
        child.ExitCode

    let captureLink output action =
        let record (observation: NativeLinkObservation) =
            File.WriteAllText(
                Path.Combine(output, "native-link-" + observation.State + ".json"),
                JsonSerializer.Serialize(observation, JsonSerializerOptions(WriteIndented = true))
            )

        let result, observerFailures = NativeBuild.withLinkObserver output record action

        if not observerFailures.IsEmpty then
            File.WriteAllText(
                Path.Combine(output, "native-observer-errors.log"),
                observerFailures |> List.map string |> String.concat Environment.NewLine
            )

            match result with
            | Ok _ ->
                raise (AggregateException("native link observation failed after a successful build", observerFailures))
            | Error _ -> ()

        result

    let build mode source =
        let root = Helpers.tempKernelSourcePackage source
        let output = Path.Combine(root, "out")

        captureLink output (fun () ->
            Service.buildWithOptionsFor
                (request mode)
                { Inspect = true }
                "baseline"
                (Path.Combine(root, "buk.toml"))
                output)
        |> Helpers.get

    let assertMode mode (artifact: BuildArtifact) =
        Assert.Contains("|" + mode + "|", artifact.CodegenIdentity)
        let text = artifact.LlvmText.Value |> Helpers.get

        if mode = "poison-quarantine-v1" then
            Assert.Contains("buk_oracle_allocate_v1", text)
        else
            Assert.DoesNotContain("buk_oracle_allocate_v1", text)

    let nativeResultWithOptions options mode name body =
        let source =
            "@link(test) module Main; export extern unsafe func oracle_probe(): i32 [noalloc, no_panic, no_trap]; export func Main(): i32 { unsafe \"native oracle fixture controls raw storage lifetime\" { return oracle_probe(); } }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let authority =
            Ffi.grantRawFfi true "Buk.Tests" (Set.singleton "Main") "same-owner oracle native fixture"
            |> Helpers.get

        let program =
            source
            |> Helpers.parse
            |> Binding.bindFfiModule "Buk.Tests" authority context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let ready =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Helpers.admittedMir builtins

        let ordinary = Abi.plan Helpers.target ready |> Helpers.get

        let planned =
            { ordinary with
                Policy =
                    { ordinary.Policy with
                        Instrumentation = mode } }
            |> Abi.admit
            |> Option.get

        let artifact = Backend.emitVerifiedInspectedObject false planned |> Helpers.get
        Assert.Contains("|" + mode + "|", artifact.CodegenIdentity)
        let root = Helpers.testArtifactRoot ("oracle-native-" + name + "-" + mode)
        let bukObject = Path.Combine(root, "buk.obj")
        let cObject = Path.Combine(root, "probe.obj")
        let cSource = Path.Combine(root, "probe.c")
        let executable = Path.Combine(root, "probe.exe")
        File.WriteAllBytes(bukObject, artifact.ObjectBytes)

        let declarations =
            "typedef unsigned long long U; __declspec(dllimport) void* GetProcessHeap(void); __declspec(dllimport) void* HeapAlloc(void*,unsigned int,U); __declspec(dllimport) void* HeapReAlloc(void*,unsigned int,void*,U); __declspec(dllimport) int HeapFree(void*,unsigned int,void*);\n"
            + (if mode = "poison-quarantine-v1" then
                   "void* buk_oracle_allocate_v1(void*,U); void buk_oracle_retire_v1(void*); void* buk_oracle_resize_v1(void*,void*,U); void* buk_oracle_region_enter_v1(U); void* buk_oracle_region_child_v1(void*,U); void buk_oracle_region_end_v1(void*);\n#define alloc(n) ((unsigned char*)buk_oracle_allocate_v1(GetProcessHeap(),(n)))\n#define release(p) buk_oracle_retire_v1(p)\n#define resize(p,n) ((unsigned char*)buk_oracle_resize_v1(GetProcessHeap(),(p),(n)))\n#define ORACLE 1\n"
               else
                   "#define alloc(n) ((unsigned char*)HeapAlloc(GetProcessHeap(),0,(n)))\n#define release(p) HeapFree(GetProcessHeap(),0,(p))\n#define resize(p,n) ((unsigned char*)HeapReAlloc(GetProcessHeap(),0,(p),(n)))\n#define ORACLE 0\n")

        let creator =
            if mode = "poison-quarantine-v1" then
                "static unsigned char* ended_creator(void) { unsigned char* p=buk_oracle_region_enter_v1(64); unsigned char* c=buk_oracle_region_child_v1(p,8); c[0]=42; buk_oracle_region_end_v1(p); return c; }\n"
            else
                ""

        let nativeSource =
            declarations + creator + "int oracle_probe(void) { " + body + " }\n"

        File.WriteAllText(cSource, nativeSource)
        File.WriteAllText(Path.Combine(root, "emitted.ll"), artifact.Inspection.Value.RawLlvmText)
        let cArguments = options @ Helpers.nativeCCompileArguments cSource cObject
        runNativeTool (Helpers.nativeCCompiler ()) cArguments

        let plan =
            Service.createLinkPlanMany Helpers.target (Helpers.nativeLinker ()) [ bukObject; cObject ] executable
            |> Service.verifyLinkPlan
            |> Helpers.get
            |> LinkPlan.value

        File.WriteAllText(
            Path.Combine(root, "native-command.json"),
            JsonSerializer.Serialize(
                {| cCompiler = Helpers.nativeCCompiler ()
                   cArguments = cArguments
                   linker = plan.LinkerPath
                   linkArguments = plan.Arguments |},
                JsonSerializerOptions(WriteIndented = true)
            )
        )

        runNativeTool plan.LinkerPath plan.Arguments

        let exit =
            observe root name mode "native" nativeSource artifact.CodegenIdentity [ bukObject; cObject ] executable

        use record =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "observation.json")))

        exit, record.RootElement.GetProperty("stderr").GetString()

    let nativeResult mode name body =
        nativeResultWithOptions [] mode name body

    let native mode name body = nativeResult mode name body |> fst

    let assertViolation (exit: int, stderr: string) =
        Assert.Equal(125, exit)
        Assert.True(NativeSupport.hasRuntimeOracleViolation stderr, "missing exact runtime oracle violation marker")

    // The canonical plan and actual start witness order and published/staged byte equality.
    // Never infer this order from directory enumeration or retag an old partial observation.
    let sourceObjects (artifact: BuildArtifact) =
        let directory = Path.GetDirectoryName artifact.ObjectPath

        let objects state =
            use record =
                JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "native-link-" + state + ".json")))

            let root = record.RootElement
            Assert.Equal(artifact.CodegenIdentity, root.GetProperty("CodegenIdentity").GetString())
            Assert.Equal(AbsolutePath.normalize artifact.ExecutablePath, root.GetProperty("OutputPath").GetString())

            [ for item in root.GetProperty("Objects").EnumerateArray() do
                  let published = item.GetProperty("PublishedPath").GetString()
                  let expected = item.GetProperty("PublishedSha256").GetString()
                  Assert.Equal(expected, item.GetProperty("LinkedSha256").GetString())
                  Assert.Equal(expected, digest (File.ReadAllBytes published))
                  yield published, expected ]

        let planned = objects "plan"

        if File.Exists(Path.Combine(directory, "native-link-receipt-reused.json")) then
            Assert.Equal<(string * string)>(planned, objects "receipt-reused")
            Assert.False(File.Exists(Path.Combine(directory, "native-link-launch.json")))
        else
            Assert.Equal<(string * string)>(planned, objects "launch")
            Assert.Equal<(string * string)>(planned, objects "completed")

        Assert.NotEmpty planned
        Assert.Equal(AbsolutePath.normalize artifact.ObjectPath, planned.Head |> fst)
        planned |> List.map fst

    let observeSource mode case source (artifact: BuildArtifact) =
        let directory = Path.GetDirectoryName artifact.ObjectPath
        let objects = sourceObjects artifact
        NativeSupport.recordRuntimeInstrumentation mode objects artifact.ExecutablePath directory
        File.WriteAllText(Path.Combine(directory, "emitted.ll"), artifact.RawLlvmText.Value |> Helpers.get)
        let sourceRoot = Path.GetDirectoryName directory
        File.Copy(Path.Combine(sourceRoot, "src/main.buk"), Path.Combine(directory, "main.executed.buk"))
        File.Copy(Path.Combine(sourceRoot, "buk.toml"), Path.Combine(directory, "buk.toml"))
        observe directory case mode "source" source artifact.CodegenIdentity objects artifact.ExecutablePath

    // AbiPlan fixes this byte payload at offset 32; LlvmTypes emits its four i64 header words.
    // Native fixtures read/corrupt the existing control block, never transport an Allocator.
    let sharedNativeHeader =
        "#include <stddef.h>\ntypedef unsigned long long U; struct Table { U abi; void* allocate; void* resize; void* reclaim; }; struct Control { U strong; U weak; U provider; U context; unsigned char payload[1]; }; _Static_assert(offsetof(struct Control,payload)==32, \"Shared payload ABI\"); static struct Control* control(const void* payload) { return (struct Control*)((unsigned char*)payload - offsetof(struct Control,payload)); }\n"

    let sourceWithNative mode linkName source native =
        let root = Helpers.tempKernelSourcePackage source

        let nativeObject, _ =
            NativeSupport.compileWindowsProbe Helpers.target.Triple root native

        let manifest = Path.Combine(root, "buk.toml")

        File.AppendAllText(
            manifest,
            $"\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\"]\n[native.{linkName}.targets.\"{Helpers.target.Triple}\"]\norder = [{{ input = \"consumer\" }}]\n[native.{linkName}.targets.\"{Helpers.target.Triple}\".inputs.consumer]\nkind = \"object-file\"\npath = \"probe.obj\"\n"
        )

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel"; "test" ]
        |> Helpers.get
        |> ignore

        let artifact =
            let output = Path.Combine(root, "out")

            captureLink output (fun () ->
                Service.buildWithOptionsFor (request mode) { Inspect = true } "baseline" manifest output)
            |> Helpers.get

        let objects = sourceObjects artifact
        let directory = Path.GetDirectoryName artifact.ObjectPath
        Assert.Contains(AbsolutePath.normalize nativeObject, objects)

        NativeSupport.recordRuntimeInstrumentation
            mode
            (objects |> List.filter (fun path -> path <> AbsolutePath.normalize nativeObject))
            artifact.ExecutablePath
            directory

        File.WriteAllText(Path.Combine(directory, "emitted.ll"), artifact.RawLlvmText.Value |> Helpers.get)
        File.Copy(Path.Combine(root, "src/main.buk"), Path.Combine(directory, "main.executed.buk"))
        File.Copy(Path.Combine(root, "probe.c"), Path.Combine(directory, "probe.c"))
        File.Copy(manifest, Path.Combine(directory, "buk.toml"))
        File.Copy(Path.Combine(root, "native-c-command.json"), Path.Combine(directory, "native-c-command.json"))

        File.Copy(
            Path.Combine(root, "native-archive-command.json"),
            Path.Combine(directory, "native-archive-command.json")
        )

        artifact, objects

    let observedScratch mode source =
        let observer =
            "__declspec(dllimport) void* GetStdHandle(unsigned int); __declspec(dllimport) int WriteFile(void*,const void*,unsigned int,unsigned int*,void*); int oracle_observe(int value){ char out[9]; unsigned int bits=(unsigned int)value; const char hex[]=\"0123456789abcdef\"; for(int i=0;i<8;i++) out[i]=hex[(bits >> ((7-i)*4)) & 15]; out[8]='\\n'; unsigned int written=0; WriteFile(GetStdHandle((unsigned int)-11),out,9,&written,0); return value; }"

        sourceWithNative mode "oracle_observe" source observer

    [<Fact>]
    member _.``native link observer restores nested failures and isolates concurrent siblings``() =
        let source = "module Main; export func Main(): i32 { return 42; }"
        let package () = Helpers.tempSourcePackage source
        let observedRoot = package ()
        let nestedRoot = package ()
        let siblingRoot = package ()
        let laterRoot = package ()
        let output root = Path.Combine(root, "out")
        let observations = ConcurrentQueue<NativeLinkObservation>()
        let nested = ConcurrentQueue<NativeLinkObservation>()
        let nestedResult = ref None
        let nestedException = ref None
        use rendezvous = new Barrier(2)

        let compile root =
            Service.buildWithOptionsFor
                (request "none")
                { Inspect = false }
                "baseline"
                (Path.Combine(root, "buk.toml"))
                (output root)

        let retain queue (observation: NativeLinkObservation) =
            (queue: ConcurrentQueue<NativeLinkObservation>).Enqueue observation

            File.WriteAllText(
                Path.Combine(Path.GetDirectoryName observation.OutputPath, "native-link-" + observation.State + ".json"),
                JsonSerializer.Serialize(observation, JsonSerializerOptions(WriteIndented = true))
            )

        let observed =
            Task.Run(fun () ->
                NativeBuild.withLinkObserver
                    (output observedRoot)
                    (fun observation ->
                        retain observations observation

                        if observation.State = "plan" then
                            if not (rendezvous.SignalAndWait(TimeSpan.FromMinutes 2.0)) then
                                failwith "concurrent sibling did not enter during the observed request"

                            raise (InvalidOperationException "observer callback sentinel"))
                    (fun () ->
                        try
                            NativeBuild.withLinkObserver (output nestedRoot) (retain nested) (fun () ->
                                nestedResult.Value <- Some(compile nestedRoot)
                                raise (InvalidOperationException "nested scope sentinel"))
                            |> ignore
                        with failure ->
                            nestedException.Value <- Some failure

                        compile observedRoot))

        let sibling =
            Task.Run(fun () ->
                if not (rendezvous.SignalAndWait(TimeSpan.FromMinutes 2.0)) then
                    failwith "observed request did not overlap its concurrent sibling"

                compile siblingRoot)

        Task.WaitAll [| observed :> Task; sibling :> Task |]
        let observedResult, observerFailures = observed.Result
        let laterResult = compile laterRoot

        File.WriteAllText(
            Path.Combine(observedRoot, "observer-scope.json"),
            JsonSerializer.Serialize(
                {| sourceCommit = Environment.GetEnvironmentVariable "BUK_ORACLE_COMMIT"
                   tree = Environment.GetEnvironmentVariable "BUK_ORACLE_TREE"
                   anchorId = Environment.GetEnvironmentVariable "BUK_ORACLE_ANCHOR"
                   verificationPolicy =
                    request "none"
                    |> BuildRequest.verification
                    |> Helpers.get
                    |> VerificationPolicy.name
                   instrumentation = "none"
                   route = "source"
                   command = Environment.GetEnvironmentVariable "BUK_ORACLE_COMMAND"
                   observed = observations.ToArray()
                   nested = nested.ToArray()
                   observerFailures = observerFailures |> List.map string
                   nestedException = nestedException.Value |> Option.map string
                   unobservedSiblingOutput = output siblingRoot
                   unobservedLaterOutput = output laterRoot |},
                JsonSerializerOptions(WriteIndented = true)
            )
        )

        let artifact = observedResult |> Helpers.get
        sibling.Result |> Helpers.get |> ignore
        laterResult |> Helpers.get |> ignore
        nestedResult.Value.Value |> Helpers.get |> ignore
        Assert.True(File.Exists artifact.ExecutablePath)
        Assert.Single observerFailures |> ignore
        Assert.Equal("observer callback sentinel", observerFailures.Head.Message)
        Assert.Equal("nested scope sentinel", nestedException.Value.Value.Message)

        for root, rows in [ observedRoot, observations.ToArray(); nestedRoot, nested.ToArray() ] do
            Assert.Equal<string>([ "plan"; "launch"; "completed" ], rows |> Array.map _.State)

            for row in rows do
                let executable = if OperatingSystem.IsWindows() then "test.exe" else "test"
                Assert.Equal(AbsolutePath.normalize (Path.Combine(output root, executable)), row.OutputPath)
                Assert.Single row.Objects |> ignore
                Assert.Equal(row.Objects.Head.PublishedSha256, row.Objects.Head.LinkedSha256)

            Assert.Equal(Some 0, rows[2].ExitCode)

        for root in [ siblingRoot; laterRoot ] do
            Assert.Empty(Directory.GetFiles(output root, "native-link-*.json"))

    [<Fact>]
    member _.``request mode is snapshotted closed and keyed through normal oracle normal``() =
        let source = "module Main; export func Main(): i32 { return 42; }"
        let root = Helpers.tempSourcePackage source

        let compile mode output =
            let output = Path.Combine(root, output)

            captureLink output (fun () ->
                Service.buildWithOptionsFor
                    (request mode)
                    { Inspect = true }
                    "baseline"
                    (Path.Combine(root, "buk.toml"))
                    output)

        let normal = compile "none" "normal" |> Helpers.get
        let oracle = compile "poison-quarantine-v1" "oracle" |> Helpers.get
        let warm = compile "poison-quarantine-v1" "warm" |> Helpers.get
        let again = compile "none" "again" |> Helpers.get

        let results =
            [ for mode, case, artifact in
                  [ "none", "O24-mode-normal", normal
                    "poison-quarantine-v1", "O24-mode-oracle", oracle
                    "poison-quarantine-v1", "O24-mode-warm", warm
                    "none", "O24-mode-again", again ] do
                  assertMode mode artifact
                  yield observeSource mode case source artifact ]

        for result in results do
            Assert.Equal(42, result)

        Assert.NotEqual<string>(normal.CodegenIdentity, oracle.CodegenIdentity)
        Assert.Equal(oracle.CodegenIdentity, warm.CodegenIdentity)

        match compile "misspelled-oracle" "invalid" with
        | Error(InfrastructureFailure message) -> Assert.Contains("CGN004", message)
        | Error _ -> Assert.Fail("unknown instrumentation failed outside its owning boundary")
        | Ok _ -> Assert.Fail("unknown instrumentation was admitted")

        let retained = request "none"
        let other = request "poison-quarantine-v1"
        Assert.Equal("none", BuildRequest.runtimeInstrumentation retained)
        Assert.Equal("poison-quarantine-v1", BuildRequest.runtimeInstrumentation other)

    [<Fact>]
    member _.``source deleted generic consumer and prepared dependencies keep the captured mode``() =
        let producer =
            "module Main; import OracleScratch.{Probe}; export func Main(): i32 { return Probe[1](); }"

        let librarySource =
            "module OracleScratch; export func Probe[const N: usize](): i32 { scratch N as temp { return 42; } }"

        let consumer =
            "module Main; import OracleScratch.{Probe}; export func Main(): i32 { return Probe[2](); }"

        for mode in [ "none"; "poison-quarantine-v1" ] do
            let captured = request mode
            let root = Helpers.tempKernelSourcePackage producer
            let library = Path.Combine(root, "scratch")
            Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
            let libraryPath = Path.Combine(library, "src", "scratch.buk")
            File.WriteAllText(libraryPath, librarySource)

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"oracle-scratch\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            let manifest = Path.Combine(root, "buk.toml")
            File.AppendAllText(manifest, "scratch = { path = \"scratch\" }\n")

            Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
            |> Helpers.get
            |> ignore

            let output = Path.Combine(root, "out")

            let artifact =
                Service.buildWithOptionsFor captured { Inspect = true } "baseline" manifest output
                |> Helpers.get

            assertMode mode artifact
            let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"

            let dependencies =
                Directory.GetFiles(output, "*" + extension)
                |> Array.filter (fun path -> path <> artifact.ObjectPath)
                |> Array.sort
                |> Array.toList

            NativeSupport.recordRuntimeInstrumentation
                mode
                (artifact.ObjectPath :: dependencies)
                artifact.ExecutablePath
                output

            Assert.Equal(
                42,
                observe
                    output
                    "O24-prepared-producer"
                    mode
                    "source"
                    (producer + librarySource)
                    artifact.CodegenIdentity
                    (artifact.ObjectPath :: dependencies)
                    artifact.ExecutablePath
            )

            let packages =
                Directory.GetFiles(output, "*.bki")
                |> Array.sort
                |> Array.map (fun path ->
                    let name = Path.GetFileNameWithoutExtension path
                    StableKey.create name |> Helpers.get, path, name = "oracle-scratch" || name = "Buk.Std.Kernel")
                |> Array.toList

            for path in [ libraryPath; Path.Combine(root, "src", "main.buk") ] do
                File.Delete path
                Assert.False(File.Exists path)

            let sources =
                Text.admit (SourceFileId.create 901) (Encoding.UTF8.GetBytes consumer)
                |> Helpers.get
                |> PackageSources.single "consumer.buk" "consumer.buk"

            let compiled =
                Service.compilePublishedPackageSourceFreeWithOptimizationFor
                    captured
                    "baseline"
                    Helpers.target
                    sources
                    packages
                |> Helpers.get

            Assert.Contains("|" + mode + "|", compiled.Artifact.CodegenIdentity)
            let directory = Path.Combine(root, "consumer")
            Directory.CreateDirectory directory |> ignore
            let objectPath = Path.Combine(directory, "consumer" + extension)
            File.WriteAllBytes(objectPath, compiled.Artifact.ObjectBytes)

            let executable =
                Path.Combine(
                    directory,
                    if OperatingSystem.IsWindows() then
                        "consumer.exe"
                    else
                        "consumer"
                )

            let plan =
                Service.createLinkPlanMany
                    Helpers.target
                    (Helpers.nativeLinker ())
                    (objectPath :: dependencies)
                    executable
                |> Service.verifyLinkPlan
                |> Helpers.get
                |> LinkPlan.value

            runNativeTool plan.LinkerPath plan.Arguments
            NativeSupport.recordRuntimeInstrumentation mode (objectPath :: dependencies) executable directory

            Assert.Equal(
                42,
                observe
                    directory
                    "O24-source-free-consumer"
                    mode
                    "source-free"
                    consumer
                    compiled.Artifact.CodegenIdentity
                    (objectPath :: dependencies)
                    executable
            )

            let opposite = if mode = "none" then "poison-quarantine-v1" else "none"

            let incompatible =
                Service.compilePublishedPackageSourceFreeWithOptimizationFor
                    (request opposite)
                    "baseline"
                    Helpers.target
                    sources
                    packages
                |> Helpers.get

            let wrongObject = Path.Combine(directory, "incompatible" + extension)
            File.WriteAllBytes(wrongObject, incompatible.Artifact.ObjectBytes)

            let wrongExecutable =
                Path.Combine(
                    directory,
                    if OperatingSystem.IsWindows() then
                        "incompatible.exe"
                    else
                        "incompatible"
                )

            let wrongPlan =
                Service.createLinkPlanMany
                    Helpers.target
                    (Helpers.nativeLinker ())
                    (wrongObject :: dependencies)
                    wrongExecutable
                |> Service.verifyLinkPlan
                |> Helpers.get
                |> LinkPlan.value

            let linkExit, linkOutput, linkError =
                nativeToolResult wrongPlan.LinkerPath wrongPlan.Arguments

            File.WriteAllText(
                Path.Combine(directory, "mixed-mode-refusal.json"),
                JsonSerializer.Serialize(
                    {| producerMode = mode
                       consumerMode = opposite
                       consumerCodegenIdentity = incompatible.Artifact.CodegenIdentity
                       linkExit = linkExit
                       stdout = linkOutput
                       stderr = linkError
                       linker = wrongPlan.LinkerPath
                       arguments = wrongPlan.Arguments |},
                    JsonSerializerOptions(WriteIndented = true)
                )
            )

            Assert.NotEqual(0, linkExit)
            Assert.Contains(RuntimeInstrumentation.anchor mode, linkOutput + linkError)

    [<Theory; InlineData(0); InlineData(1); InlineData(16); InlineData(255)>]
    member _.``valid raw owner allocations preserve output and balance``(size: int) =
        if OperatingSystem.IsWindows() then
            let body =
                $"unsigned char* p=alloc({size}); if(!p) return 2; if({size}>0) {{ p[0]=42; if(p[0]!=42) return 3; }} release(p); return 42;"

            for mode in [ "none"; "poison-quarantine-v1" ] do
                Assert.Equal(42, native mode ("O04-" + string size) body)

    [<Fact>]
    member _.``raw free then read authentic paired control``() =
        if OperatingSystem.IsWindows() then
            let body =
                "unsigned char* p=alloc(128); p[64]=42; release(p); return ((volatile unsigned char*)p)[64];"

            Assert.Equal(42, native "none" "O02-free-read" body)
            Assert.Equal(221, native "poison-quarantine-v1" "O02-free-read" body)

    [<Theory; InlineData("p[0]=7;"); InlineData("p[-1]=7;"); InlineData("p[8]=7;")>]
    member _.``retired payload and both guards affect the process verdict``(write: string) =
        if OperatingSystem.IsWindows() then
            nativeResult
                "poison-quarantine-v1"
                "O07-stale-write"
                ("unsigned char* p=alloc(8); release(p); " + write + " return 42;")
            |> assertViolation

    [<Theory; InlineData(256); InlineData(128); InlineData(64); InlineData(0)>]
    member _.``every successful resize moves preserves the prefix and retires old storage``(size: int) =
        if OperatingSystem.IsWindows() then
            let body =
                $"unsigned char* p=alloc(128); p[0]=42; unsigned char* q=resize(p,{size}); if(!q) return 2; if(ORACLE && q==p) return 3; if({size}>0 && q[0]!=42) return 4; if(ORACLE && ((volatile unsigned char*)p)[0]!=221) return 5; release(q); return 42;"

            for mode in [ "none"; "poison-quarantine-v1" ] do
                Assert.Equal(42, native mode ("O10-O11-" + string size) body)

    [<Fact>]
    member _.``failed moving resize leaves the original alive``() =
        if OperatingSystem.IsWindows() then
            let body =
                "unsigned char* p=alloc(128); p[0]=42; unsigned char* q=resize(p,~(U)0); if(q) return 2; int result=p[0]; release(p); return result;"

            for mode in [ "none"; "poison-quarantine-v1" ] do
                Assert.Equal(42, native mode "O05-failed-resize" body)

    [<Fact>]
    member _.``physical allocation failure returns null without a quarantine record``() =
        if OperatingSystem.IsWindows() then
            for mode in [ "none"; "poison-quarantine-v1" ] do
                Assert.Equal(
                    42,
                    native mode "O05-failed-allocation" "unsigned char* p=alloc(~(U)0); if(p) return 2; return 42;"
                )

    [<Fact>]
    member _.``writes through old resize storage are detected after successful movement``() =
        if OperatingSystem.IsWindows() then
            nativeResult
                "poison-quarantine-v1"
                "O10-resize-write"
                "unsigned char* p=alloc(8); p[0]=42; unsigned char* q=resize(p,16); if(!q) return 2; ((volatile unsigned char*)p)[0]=7; release(q); return 42;"
            |> assertViolation

    [<Fact>]
    member _.``quarantine forbids reuse across intervening allocations``() =
        if OperatingSystem.IsWindows() then
            Assert.Equal(
                42,
                native
                    "poison-quarantine-v1"
                    "O08-reuse"
                    "unsigned char* p=alloc(64); release(p); for(int i=0;i<100;i++){ unsigned char* q=alloc(64); if(p==q) return 2; release(q); } return ((volatile unsigned char*)p)[0]==221 ? 42 : 3;"
            )

    [<Theory; InlineData("release(p); release(p);"); InlineData("unsigned char other; release(&other);")>]
    member _.``duplicate and unknown reclamations fail at the oracle boundary``(operation: string) =
        if OperatingSystem.IsWindows() then
            nativeResult
                "poison-quarantine-v1"
                "O09-hostile-reclaim"
                ("unsigned char* p=alloc(8); " + operation + " return 42;")
            |> assertViolation

    [<Fact>]
    member _.``same owner region end retires children preserves siblings and reentry``() =
        if OperatingSystem.IsWindows() then
            Assert.Equal(
                42,
                native
                    "poison-quarantine-v1"
                    "O18-O19-region"
                    "unsigned char* a=buk_oracle_region_enter_v1(64); unsigned char* b=buk_oracle_region_enter_v1(64); unsigned char* c=buk_oracle_region_child_v1(a,8); b[0]=42; c[0]=42; buk_oracle_region_end_v1(a); if(c[0]!=221 || b[0]!=42) return 2; unsigned char* d=buk_oracle_region_enter_v1(64); if(d==a) return 3; buk_oracle_region_end_v1(b); buk_oracle_region_end_v1(d); return 42;"
            )

            Assert.Equal(
                221,
                native
                    "poison-quarantine-v1"
                    "O18-returned-creator"
                    "unsigned char* p=ended_creator(); return ((volatile unsigned char*)p)[0];"
            )

            nativeResult
                "poison-quarantine-v1"
                "O18-region-write"
                "unsigned char* a=buk_oracle_region_enter_v1(64); unsigned char* c=buk_oracle_region_child_v1(a,8); buk_oracle_region_end_v1(a); ((volatile unsigned char*)c)[0]=7; return 42;"
            |> assertViolation

    [<Fact>]
    member _.``unobserved and self compared stale reads document non detection``() =
        if OperatingSystem.IsWindows() then
            for body in
                [ "unsigned char* p=alloc(8); release(p); (void)((volatile unsigned char*)p)[0]; return 42;"
                  "unsigned char* p=alloc(8); release(p); return ((volatile unsigned char*)p)[0]==((volatile unsigned char*)p)[0] ? 42 : 2;" ] do
                Assert.Equal(42, native "poison-quarantine-v1" "O06-read-limit" body)

            let exit, stderr =
                nativeResultWithOptions
                    [ "-O2" ]
                    "poison-quarantine-v1"
                    "O06-elided-read"
                    "unsigned char* p=alloc(8); release(p); (void)p[0]; return 42;"

            Assert.Equal(42, exit)
            Assert.False(NativeSupport.hasRuntimeOracleViolation stderr)

    [<Theory>]
    [<InlineData("scratch 4 as temp { let v = try Box[i32].Create(42, in: temp); return Consume(take v); }", 42)>]
    [<InlineData("var total = 0; scratch 4 as temp { let v = try Box[i32].Create(42, in: temp); total = Consume(take v); } return total;",
                 42)>]
    [<InlineData("var total = 0; while true { scratch 4 as temp { let v = try Box[i32].Create(42, in: temp); total = Consume(take v); break; } } return total;",
                 42)>]
    [<InlineData("scratch 4 as outer { let left = try Box[i32].Create(20, in: outer); scratch 4 as inner { let right = try Box[i32].Create(22, in: inner); let n = Consume(take right); } return Consume(take left) + 22; }",
                 42)>]
    [<InlineData("if false { scratch 4 as temp { let v = try Box[i32].Create(42, in: temp); let n = Consume(take v); } } fail 7;",
                 7)>]
    [<InlineData("var i = 0; while i < 2 { scratch 4 as temp { let v = try Box[i32].Create(21, in: temp); i = i + 1; if i == 1 { continue; } return Consume(take v) + 21; } } return 0;",
                 42)>]
    [<InlineData("scratch 4 as temp { let v = try Box[i32].Create(42, in: temp); let n = Consume(take v); fail 7; }", 7)>]
    [<InlineData("scratch 3 as temp { let v = try Box[i32].Create(42, in: temp); return Consume(take v); }", 101)>]
    [<InlineData("scratch 4 as temp { let v = try Box[i32].Create(42, in: temp); let n = Consume(take v); panic; }", 101)>]
    member _.``scratch exits preserve return failure continue and controlled panic``(body: string, expected: int) =
        let source =
            "module Main; func Consume(take value: Box[i32]): i32 { return value.Get(); } func Run(): i32 fails i32 | AllocError { "
            + body
            + " } export func Main(): i32 { return Run() catch { value: i32 => value, _ => 0, }; }"

        let results =
            [ for mode in [ "none"; "poison-quarantine-v1" ] do
                  let artifact = build mode source
                  assertMode mode artifact
                  yield observeSource mode "O12-O16-scratch-exit" source artifact ]

        for result in results do
            Assert.Equal(expected, result)

    [<Theory; InlineData(16, 42); InlineData(15, 101)>]
    member _.``oracle scratch preserves alignment padding and capacity admission``(capacity: int, expected: int) =
        let source =
            $"module Main; func Byte(take value: Box[u8]): i32 {{ return 20; }} func Wide(take value: Box[i64]): i32 {{ return 22; }} func Run(): i32 fails AllocError {{ scratch {capacity} as temp {{ let first = try Box[u8].Create(1, in: temp); let left = Byte(take first); let second = try Box[i64].Create(2, in: temp); return left + Wide(take second); }} }} export func Main(): i32 {{ return Run() catch {{ _ => 0, }}; }}"

        let results =
            [ for mode in [ "none"; "poison-quarantine-v1" ] do
                  let artifact = build mode source
                  assertMode mode artifact
                  yield observeSource mode "O13-alignment" source artifact ]

        for result in results do
            Assert.Equal(expected, result)

    [<Theory>]
    [<InlineData("scratch 0 as temp { return 42; }", 42)>]
    [<InlineData("scratch 4 as temp { let first = try Box[i32].Create(20, in: temp); let ignored = Consume(take first); let second = try Box[i32].Create(22, in: temp); return ignored + Consume(take second); }",
                 101)>]
    [<InlineData("scratch 28 as temp { var values = try List[i32].Create(1, in: temp); values.AddReserved(42); try values.Reserve(1); try values.Reserve(2); return 42; }",
                 42)>]
    member _.``oracle scratch keeps zero monotonic reclaim and multiple growth boundaries``
        (body: string, expected: int)
        =
        let source =
            "module Main; func Consume(take value: Box[i32]): i32 { return value.Get(); } func Run(): i32 fails AllocError { "
            + body
            + " } export func Main(): i32 { return Run() catch { _ => 0, }; }"

        let results =
            [ for mode in [ "none"; "poison-quarantine-v1" ] do
                  let artifact = build mode source
                  assertMode mode artifact
                  yield observeSource mode "O10-O13-scratch-bounds" source artifact ]

        for result in results do
            Assert.Equal(expected, result)

    [<Theory; InlineData(0); InlineData(1); InlineData(2); InlineData(3)>]
    member _.``captured allocator hostile native words reach existing authentication guards``(fault: int) =
        if OperatingSystem.IsWindows() then
            let source =
                "@link(oracle_corrupt) module Main; export extern unsafe func oracle_corrupt(value: Ptr[C.Void], fault: i32): C.Void [noalloc, no_panic, no_trap]; struct Cell { Bytes: [u8; 1]; } func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[Cell].Create(Cell { Bytes: [42] }); unsafe \"native fixture corrupts only this owned Shared control's captured storage metadata\" { oracle_corrupt(owner.Get().Bytes.AsSpan().AsPointer().Reinterpret[C.Void](), "
                + string fault
                + "); } owner.Release(); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

            let native =
                sharedNativeHeader
                + "static struct Table wrong={2,0,0,0}; static struct Table missing={1,0,0,0}; void oracle_corrupt(const void* value,int fault) { struct Control* captured=control(value); if(fault==0) captured->provider=0; else if(fault==1) captured->context=0; else if(fault==2) captured->provider=(U)&wrong; else captured->provider=(U)&missing; }"

            let results =
                [ for mode in [ "none"; "poison-quarantine-v1" ] do
                      let artifact, objects = sourceWithNative mode "oracle_corrupt" source native
                      assertMode mode artifact
                      let raw = artifact.RawLlvmText.Value |> Helpers.get
                      Assert.Matches(@"%buk_shared_control_[0-9]+ = type \{ i64, i64, i64, i64, ", raw)

                      for guard in
                          [ "allocator_provider_present"
                            "allocator_context_valid"
                            "allocator_abi_matches"
                            "allocator_operation_present" ] do
                          Assert.Contains(guard, raw)

                      yield
                          observe
                              (Path.GetDirectoryName artifact.ObjectPath)
                              ("O09-capability-" + string fault)
                              mode
                              "source"
                              (source + native)
                              artifact.CodegenIdentity
                              objects
                              artifact.ExecutablePath ]

            for result in results do
                Assert.Equal(103, result)

    [<Fact>]
    member _.``null resize allocates through the captured System provider and balances reclaim``() =
        if OperatingSystem.IsWindows() then
            let source =
                "@link(oracle_null_resize) module Main; export extern unsafe func oracle_null_resize(value: Ptr[C.Void]): i32 [no_panic, no_trap]; struct Cell { Bytes: [u8; 1]; } func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[Cell].Create(Cell { Bytes: [0] }); var result = 0; unsafe \"native fixture calls the actual captured resize operation with null backing and reclaims its successful result\" { result = oracle_null_resize(owner.Get().Bytes.AsSpan().AsPointer().Reinterpret[C.Void]()); } owner.Release(); return result; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

            let native =
                sharedNativeHeader
                + "int oracle_null_resize(const void* value) { struct Control* captured=control(value); struct Table* table=(struct Table*)captured->provider; unsigned char* p=((void* (*)(U,void*,U,U,U))table->resize)(captured->context,0,0,8,1); if(!p) return 2; p[0]=42; int result=p[0]; if(!((_Bool (*)(U,void*))table->reclaim)(captured->context,p)) return 3; return result; }"

            let results =
                [ for mode in [ "none"; "poison-quarantine-v1" ] do
                      let artifact, objects = sourceWithNative mode "oracle_null_resize" source native
                      assertMode mode artifact
                      let raw = artifact.RawLlvmText.Value |> Helpers.get
                      Assert.Matches(@"%buk_shared_control_[0-9]+ = type \{ i64, i64, i64, i64, ", raw)
                      Assert.Contains("system_resize_has_backing", raw)
                      Assert.Contains("system_resize_allocated", raw)
                      Assert.Contains("system_resize_allocate_succeeded", raw)

                      yield
                          observe
                              (Path.GetDirectoryName artifact.ObjectPath)
                              "O11-null-resize"
                              mode
                              "source"
                              (source + native)
                              artifact.CodegenIdentity
                              objects
                              artifact.ExecutablePath ]

            for result in results do
                Assert.Equal(42, result)

    [<Fact>]
    member _.``logical outstanding trap remains before oracle sweep``() =
        let source =
            "module Main; export func Main(in storage: Allocator): i32 { return 42; }"

        let results =
            [ for mode in [ "none"; "poison-quarantine-v1" ] do
                  let artifact = build mode source
                  assertMode mode artifact
                  let raw = artifact.RawLlvmText.Value |> Helpers.get
                  Assert.Contains("storage_leaked", raw)

                  if mode = "poison-quarantine-v1" then
                      let balanced = raw.IndexOf("storage_balanced:", StringComparison.Ordinal)
                      Assert.True(balanced >= 0)
                      Assert.Contains("call void @buk_oracle_sweep_v1", raw.Substring balanced)

                  yield observeSource mode "O25-storage-balance" source artifact ]

        for result in results do
            Assert.Equal(42, result)

    [<Fact>]
    member _.``Shared Weak and executable closure cleanup retain logical balance``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func With(func action(): i32 fails AllocError): i32 fails AllocError { return try action(); } func Run(in storage: Allocator): i32 fails AllocError { return try With(|| { use owner = try Shared[Cell].Create(Cell { Value: 42 }); use retained = owner.Retain(); use weak = owner.Downgrade(); return retained.Get().Value; }); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let results =
            [ for mode in [ "none"; "poison-quarantine-v1" ] do
                  let artifact = build mode source
                  assertMode mode artifact
                  yield observeSource mode "O25-shared-closure" source artifact ]

        for result in results do
            Assert.Equal(42, result)

    [<Fact>]
    member _.``abrupt trap preserves fatal exit without promising a canary sweep``() =
        if OperatingSystem.IsWindows() then
            let source = "module Main; export func Main(): i32 { scratch 4 as temp { trap; } }"

            let results =
                [ for mode in [ "none"; "poison-quarantine-v1" ] do
                      let artifact = build mode source
                      assertMode mode artifact
                      yield observeSource mode "O17-trap" source artifact ]

            for result in results do
                Assert.Equal(103, result)

    [<Fact>]
    member _.``H08 production sibling rejects and isolated control image exposes stale resize``() =
        let source =
            File.ReadAllText(Path.Combine(repository, "tests/corpus/fail/memory-safety/call-access-callable-local.buk"))

        let root = Helpers.tempKernelSourcePackage source

        let compile mode output =
            let output = Path.Combine(root, output)

            captureLink output (fun () ->
                Service.buildWithOptionsFor
                    (request mode)
                    { Inspect = true }
                    "baseline"
                    (Path.Combine(root, "buk.toml"))
                    output)

        if Environment.GetEnvironmentVariable "BUK_ORACLE_CONTROL_EXPECTED" = "1" then
            let ordinary = compile "none" "normal" |> Helpers.get
            let oracle = compile "poison-quarantine-v1" "oracle" |> Helpers.get
            assertMode "none" ordinary
            assertMode "poison-quarantine-v1" oracle

            let ordinaryExit = observeSource "none" "O01-H08" source ordinary
            let oracleExit = observeSource "poison-quarantine-v1" "O01-H08" source oracle
            Assert.Equal(42, ordinaryExit)
            Assert.Equal(221, oracleExit)
        else
            let results =
                [ for mode in [ "none"; "poison-quarantine-v1" ] do
                      yield mode, compile mode mode ]

            File.WriteAllText(
                Path.Combine(root, "h08-rejections.json"),
                JsonSerializer.Serialize(
                    [| for mode, result in results do
                           let outcome, diagnostics, failure =
                               match result with
                               | Error(UserDiagnostics values) -> "rejected", values, null
                               | Error failure -> "failed", [], sprintf "%A" failure
                               | Ok _ -> "accepted", [], null

                           yield
                               {| caseId = "O01-H08-normal-rejection"
                                  sourceCommit = Environment.GetEnvironmentVariable "BUK_ORACLE_COMMIT"
                                  tree = Environment.GetEnvironmentVariable "BUK_ORACLE_TREE"
                                  anchorId = Environment.GetEnvironmentVariable "BUK_ORACLE_ANCHOR"
                                  instrumentation = mode
                                  verificationPolicy =
                                   request mode
                                   |> BuildRequest.verification
                                   |> Helpers.get
                                   |> VerificationPolicy.name
                                  route = "source"
                                  inputSha256 = digest (File.ReadAllBytes(Path.Combine(root, "src/main.buk")))
                                  compilerSha256 =
                                   digest (Encoding.UTF8.GetBytes(CompilerBuildIdentity.currentPhysicalImage ()))
                                  assemblySha256 =
                                   digest (File.ReadAllBytes typeof<RuntimeOracleTests>.Assembly.Location)
                                  driverSha256 =
                                   digest (
                                       File.ReadAllBytes(
                                           Path.Combine(repository, "tests/Buk.Tests/RuntimeOracleTests.fs")
                                       )
                                   )
                                  outcome = outcome
                                  diagnosticIds = diagnostics |> List.map _.Id
                                  diagnostics = diagnostics |> List.map Diagnostics.render
                                  failure = failure
                                  nativeExecuted = false |} |],
                    JsonSerializerOptions(WriteIndented = true)
                )
            )

            for _, result in results do
                match result with
                | Error(UserDiagnostics diagnostics) ->
                    Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
                | Error _ -> Assert.Fail("H08 failed outside the borrow contract")
                | Ok _ -> Assert.Fail("the production compiler lost H08 CALL-ACCESS rejection")

    [<Theory; InlineData("c1"); InlineData("c3")>]
    member _.``C33 original probes retain contract unsoundness independently of detection``(case: string) =
        let source =
            File.ReadAllText(Path.Combine(repository, "tests/fixtures/runtime-oracle/" + case + ".buk"))

        let results =
            [ for mode in [ "none"; "poison-quarantine-v1" ] do
                  let artifact = build mode source
                  assertMode mode artifact
                  let directory = Path.GetDirectoryName artifact.ObjectPath
                  let objects = sourceObjects artifact
                  NativeSupport.recordRuntimeInstrumentation mode objects artifact.ExecutablePath directory

                  let result =
                      observe
                          directory
                          ("O20-O21-" + case)
                          mode
                          "source"
                          source
                          artifact.CodegenIdentity
                          objects
                          artifact.ExecutablePath

                  use record =
                      JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "observation.json")))

                  let stderr = record.RootElement.GetProperty("stderr").GetString()
                  let marker = NativeSupport.hasRuntimeOracleViolation stderr

                  let classification =
                      if marker && result = 125 then
                          "oracle-violation"
                      elif not marker && result = 42 then
                          "constant-return-non-detection"
                      elif not marker && OperatingSystem.IsWindows() && result = -1073741819 then
                          "observed-access-violation"
                      else
                          "unresolved"

                  // Original probes are observations; the separate read-through control must be caught.
                  File.WriteAllText(
                      Path.Combine(directory, "c33-classification.json"),
                      JsonSerializer.Serialize(
                          {| caseId = case
                             instrumentation = mode
                             exitCode = result
                             stdout = record.RootElement.GetProperty("stdout").GetString()
                             stderr = stderr
                             classification = classification
                             contractStatus = "C33 remains contract-unsound independently of detection" |},
                          JsonSerializerOptions(WriteIndented = true)
                      )
                  )

                  yield result, stderr ]

        // Complete both runs before checking marker coherence; no guessed exit is a golden.
        for result, stderr in results do
            if NativeSupport.hasRuntimeOracleViolation stderr then
                assertViolation (result, stderr)

    [<Fact>]
    member _.``C33 read through escaped scratch claim authentic paired control``() =
        if OperatingSystem.IsWindows() then
            let source =
                File.ReadAllText(Path.Combine(repository, "tests/fixtures/runtime-oracle/c1-read.buk"))

            let ordinary, ordinaryObjects = observedScratch "none" source
            let oracle, oracleObjects = observedScratch "poison-quarantine-v1" source
            assertMode "none" ordinary
            assertMode "poison-quarantine-v1" oracle

            let run mode objects (artifact: BuildArtifact) =
                let directory = Path.GetDirectoryName artifact.ObjectPath

                let exit =
                    observe
                        directory
                        "O03-c1-read"
                        mode
                        "source"
                        source
                        artifact.CodegenIdentity
                        objects
                        artifact.ExecutablePath

                use record =
                    JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "observation.json")))

                exit,
                record.RootElement.GetProperty("stdout").GetString(),
                record.RootElement.GetProperty("stderr").GetString()

            let normalExit, normalOutput, normalError = run "none" ordinaryObjects ordinary

            let oracleExit, oracleOutput, oracleError =
                run "poison-quarantine-v1" oracleObjects oracle

            Assert.Equal(42, normalExit)
            Assert.False(NativeSupport.hasRuntimeOracleViolation normalError)
            Assert.Equal("00000028\n", normalOutput.Replace("\r\n", "\n"))
            Assert.Equal("dddddddd\n", oracleOutput.Replace("\r\n", "\n"))
            assertViolation (oracleExit, oracleError)

    [<Fact>]
    member _.``callee using caller scratch preserves the callers active reservation``() =
        let source =
            "module Main; func Consume(take value: Box[i32]): i32 { return value.Get(); } func Child(in storage: Allocator): i32 fails AllocError { let value = try Box[i32].Create(21); return Consume(take value); } func Run(): i32 fails AllocError { scratch 8 as temp { return try Child(in: temp) + try Child(in: temp); } } export func Main(): i32 { return Run() catch { _ => 0, }; }"

        let results =
            [ for mode in [ "none"; "poison-quarantine-v1" ] do
                  let artifact = build mode source
                  assertMode mode artifact
                  yield observeSource mode "O14-caller-owned" source artifact ]

        for result in results do
            Assert.Equal(42, result)

    [<Fact>]
    member _.``C33 safe stable backing neighbour retains exact cleanup``() =
        let source =
            File.ReadAllText(Path.Combine(repository, "tests/fixtures/runtime-oracle/c1-safe.buk"))

        let results =
            [ for mode in [ "none"; "poison-quarantine-v1" ] do
                  let artifact = build mode source
                  assertMode mode artifact
                  yield observeSource mode "O22-stable-neighbor" source artifact ]

        for result in results do
            Assert.Equal(42, result)

    [<Fact>]
    member _.``oracle marker distinguishes ordinary exit125 from a canary collision``() =
        if OperatingSystem.IsWindows() then
            for mode in [ "none"; "poison-quarantine-v1" ] do
                let exit, stderr = nativeResult mode "O25-normal-exit125" "return 125;"
                Assert.Equal(125, exit)
                Assert.False(NativeSupport.hasRuntimeOracleViolation stderr)

            let exit, stderr =
                nativeResult
                    "poison-quarantine-v1"
                    "O07-exit125-collision"
                    "unsigned char* p=alloc(8); release(p); p[0]=7; return 125;"

            Assert.Equal(125, exit)
            Assert.True(NativeSupport.hasRuntimeOracleViolation stderr)
