// What this file is:
// Native runtime-oracle controls and request/identity regressions.
// What it does:
// Runs ordinary source through paired requests and native fixtures through the emitted
// LlvmStorage helpers, retaining exact outputs and artifact identities for the baseline census.
// Why and how:
// Each request and fixture is isolated. Native fixtures consume the real emitted allocator;
// they do not implement quarantine, and an observed clean run only establishes non-detection.
// Boundary controls observe lexical retirement before function fallback and real logical
// allocation counts before teardown; source-derived omission criteria are not mutant runs.
namespace Buk.Tests

open System
open System.Collections.Concurrent
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Text.RegularExpressions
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

    // The execution identity every observation record binds: compiler image, test assembly,
    // this driver file and the native tools.
    let executionImages () =
        {| compiler = digest (Encoding.UTF8.GetBytes(CompilerBuildIdentity.currentPhysicalImage ()))
           assembly = digest (File.ReadAllBytes typeof<RuntimeOracleTests>.Assembly.Location)
           driver = digest (File.ReadAllBytes(Path.Combine(repository, "tests/Buk.Tests/RuntimeOracleTests.fs")))
           linker = digest (File.ReadAllBytes(Helpers.nativeLinker ()))
           cCompiler = digest (File.ReadAllBytes(Helpers.nativeCCompiler ())) |}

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
        let images = executionImages

        let objects () =
            objectPaths
            |> List.map (fun path ->
                {| path = path
                   sha256 = digest (File.ReadAllBytes path) |})

        let nativeStable =
            if route = "source" || route = "source-free" then
                NativeSupport.recordRuntimeInstrumentation
                    mode
                    (Path.Combine(root, "native-link-evidence.json"))
                    executable
                    root
            else
                fun () -> () // The pre-stated same-owner raw emitter uses the witness below.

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
        nativeStable ()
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

    let portableLink = NativeSupport.portableLink
    let captureLink = NativeSupport.captureLink

    let buildResult mode source =
        let root = Helpers.tempKernelSourcePackage source
        let output = Path.Combine(root, "out")

        captureLink output (fun () ->
            Service.buildWithOptionsFor
                (request mode)
                { Inspect = true }
                "baseline"
                (Path.Combine(root, "buk.toml"))
                output)

    let build mode source = buildResult mode source |> Helpers.get

    let assertMode mode (artifact: BuildArtifact) =
        Assert.Contains("|" + mode + "|", artifact.CodegenIdentity)
        let text = artifact.LlvmText.Value |> Helpers.get

        if mode = "poison-quarantine-v1" then
            Assert.Contains("buk_oracle_allocate_v1", text)
        else
            Assert.DoesNotContain("buk_oracle_allocate_v1", text)

    let probeSource =
        "@link(test) module Main; export extern unsafe func oracle_probe(): i32 [noalloc, no_panic, no_trap]; export func Main(): i32 { unsafe \"native oracle fixture controls raw storage lifetime\" { return oracle_probe(); } }"

    let nativeResultFrom source options mode name body =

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

        let artifact =
            Backend.emitVerifiedInspectedObject
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                false
                planned
            |> Helpers.get

        Assert.Contains("|" + mode + "|", artifact.CodegenIdentity)
        let root = Helpers.testArtifactRoot ("oracle-native-" + name + "-" + mode)
        let bukObject = Path.Combine(root, "buk.obj")
        let cObject = Path.Combine(root, "probe.obj")
        let cSource = Path.Combine(root, "probe.c")
        let executable = Path.Combine(root, "probe.exe")
        let bukObjects = NativeObjects.write bukObject artifact.Objects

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
            Service.createLinkPlanMany Helpers.target (Helpers.nativeLinker ()) (bukObjects @ [ cObject ]) executable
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
            observe root name mode "native" nativeSource artifact.CodegenIdentity (bukObjects @ [ cObject ]) executable

        use record =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "observation.json")))

        exit, record.RootElement.GetProperty("stderr").GetString()

    let nativeResultWithOptions options mode name body =
        nativeResultFrom probeSource options mode name body

    let nativeResult mode name body =
        nativeResultWithOptions [] mode name body

    let native mode name body = nativeResult mode name body |> fst

    // Min-of-3 oracle execution time of one source built in the oracle mode (exit 42, clean).
    let oracleMilliseconds source =
        let artifact = build "poison-quarantine-v1" source
        assertMode "poison-quarantine-v1" artifact

        [ for _ in 1..3 do
              let watch = Stopwatch.StartNew()
              let exit, _, stderr = nativeToolResult artifact.ExecutablePath []
              watch.Stop()
              Assert.Equal(42, exit)
              Assert.False(NativeSupport.hasRuntimeOracleViolation stderr, stderr)
              yield watch.Elapsed.TotalMilliseconds ]
        |> List.min

    // BP-R84: every linearity sample is appended to one artifact, so runs show the actual times.
    let recordLinearity (name: string) (single: float) (double: float) =
        let directory = Helpers.testArtifactRoot "oracle-linearity"
        Directory.CreateDirectory directory |> ignore

        File.AppendAllText(
            Path.Combine(directory, "samples.jsonl"),
            JsonSerializer.Serialize(
                {| test = name
                   single = single
                   double = double |}
            )
            + "
"
        )

    let assertViolation (exit: int, stderr: string) =
        Assert.Equal(125, exit)
        Assert.True(NativeSupport.hasRuntimeOracleViolation stderr, "missing exact runtime oracle violation marker")

    // The canonical plan and actual start witness order and published/staged byte equality.
    // Never infer this order from directory enumeration or retag an old partial observation.
    let sourceObjects (artifact: BuildArtifact) =
        let directory = Path.GetDirectoryName artifact.ObjectPaths.Head

        let objects state =
            use record =
                JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "native-link-" + state + ".json")))

            let root = record.RootElement
            Assert.Equal(artifact.CodegenIdentity, root.GetProperty("CodegenIdentity").GetString())
            Assert.Equal(AbsolutePath.normalize artifact.ExecutablePath, root.GetProperty("OutputPath").GetString())
            Assert.Equal(17, root.EnumerateObject() |> Seq.length)

            for library in root.GetProperty("SystemLibraries").EnumerateArray() do
                Assert.Equal(3, library.EnumerateObject() |> Seq.length)

            for library in root.GetProperty("SdkLibraries").EnumerateArray() do
                Assert.Equal(6, library.EnumerateObject() |> Seq.length)

            for payload in root.GetProperty("RuntimePayloads").EnumerateArray() do
                Assert.Equal(8, payload.EnumerateObject() |> Seq.length)

            let nativeIds =
                root.GetProperty("NativeInputs").EnumerateArray()
                |> Seq.map (fun input -> input.GetProperty("Id").GetString())
                |> Seq.toList

            for item in root.GetProperty("NativeOrder").EnumerateArray() do
                Assert.Equal(2, item.EnumerateObject() |> Seq.length)

                let ids =
                    item.GetProperty("InputIds").EnumerateArray()
                    |> Seq.map _.GetString()
                    |> Seq.toList

                match item.GetProperty("Kind").GetString() with
                | "input"
                | "whole-archive" -> Assert.Single ids |> ignore
                | "group" -> ()
                | kind -> Assert.Fail("unknown native order observation kind: " + kind)

                for id in ids do
                    Assert.Contains(id, nativeIds)

            for input in root.GetProperty("NativeInputs").EnumerateArray() do
                Assert.Equal(6, input.EnumerateObject() |> Seq.length)

                for name in [ "Dependency"; "Id"; "Kind"; "RecordedSha256" ] do
                    Assert.False(String.IsNullOrEmpty(input.GetProperty(name).GetString()))

                let path = input.GetProperty("Path").GetString()
                let current = input.GetProperty("CurrentSha256").GetString()

                if not (isNull path) then
                    Assert.Equal(input.GetProperty("RecordedSha256").GetString(), current)
                    Assert.Equal(current, digest (File.ReadAllBytes path))
                else
                    Assert.Null current

            let linkedObjects =
                root.GetProperty("Objects").EnumerateArray()
                |> Seq.map (fun item -> item.GetProperty("LinkedPath").GetString())
                |> Seq.toList

            let actualOrder =
                root.GetProperty("Arguments").EnumerateArray()
                |> Seq.map _.GetString()
                |> Seq.filter (fun argument -> List.contains argument linkedObjects)
                |> Seq.toList

            Assert.Equal<string>(linkedObjects, actualOrder)

            Assert.Equal(
                root.GetProperty("LinkerSha256").GetString(),
                digest (File.ReadAllBytes(root.GetProperty("LinkerPath").GetString()))
            )

            [ for item in root.GetProperty("Objects").EnumerateArray() do
                  Assert.Equal(4, item.EnumerateObject() |> Seq.length)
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
        // The root's native partition set links first, in set order (NativeObjects.write).
        Assert.Equal<string list>(
            artifact.ObjectPaths |> List.map AbsolutePath.normalize,
            planned |> List.truncate artifact.ObjectPaths.Length |> List.map fst
        )

        planned |> List.map fst

    let observeSource mode case source (artifact: BuildArtifact) =
        let directory = Path.GetDirectoryName artifact.ObjectPaths.Head
        let objects = sourceObjects artifact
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
        let directory = Path.GetDirectoryName artifact.ObjectPaths.Head
        Assert.Contains(AbsolutePath.normalize nativeObject, objects)

        // observe owns the actual source execution's native pre/post witness.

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

    // Fixture-only reporting makes the actual live/ended byte and root count observable.
    // It does not allocate through, modify or replace any Buk storage owner.
    let nativeByteReporter =
        "__declspec(dllimport) void* GetStdHandle(unsigned int); __declspec(dllimport) int WriteFile(void*,const void*,unsigned int,unsigned int*,void*); static int report_byte(const char* label,unsigned int value) { if(value>255) return -2; char text[32]; unsigned int size=0; while(label[size]) { text[size]=label[size]; ++size; } const char hex[]=\"0123456789abcdef\"; text[size++]=hex[(value>>4)&15]; text[size++]=hex[value&15]; text[size++]='\\n'; unsigned int written=0; if(!WriteFile(GetStdHandle((unsigned int)-11),text,size,&written,0) || written!=size) return -3; return (int)value; }\n"

    let sourceNativeResult mode case source native (artifact: BuildArtifact) objects =
        let directory = Path.GetDirectoryName artifact.ObjectPaths.Head

        let exit =
            observe
                directory
                case
                mode
                "source"
                (source + native)
                artifact.CodegenIdentity
                objects
                artifact.ExecutablePath

        use record =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "observation.json")))

        exit, record.RootElement.GetProperty("stdout").GetString(), record.RootElement.GetProperty("stderr").GetString()

    let sharedCellLayout (raw: string) =
        let require pattern =
            let matched = Regex.Match(raw, pattern, RegexOptions.Multiline)
            Assert.True(matched.Success, "Shared Cell fixture lacks its actual emitted layout: " + pattern)
            matched

        let control =
            require
                @"^(?<control>%buk_shared_control_(?<id>[0-9]+)) = type \{ i64, i64, i64, i64, (?<cell>%buk_type_[0-9]+) \}$"

        Assert.Equal("%buk_type_" + control.Groups["id"].Value, control.Groups["cell"].Value)

        let cell =
            require (
                "^"
                + Regex.Escape control.Groups["cell"].Value
                + @" = type \{ (?<array>%[A-Za-z0-9_.]+) \}$"
            )

        let array =
            require ("^" + Regex.Escape cell.Groups["array"].Value + @" = type \{ \[1 x i8\] \}$")

        {| controlDefinition = control.Value
           cellDefinition = cell.Value
           byteArrayDefinition = array.Value
           payloadOffset = 32
           cellFieldOffset = 0
           arrayFieldOffset = 0 |}

    let lexicalBoundaryWitness boundary mode (artifact: BuildArtifact) =
        let raw = artifact.RawLlvmText.Value |> Helpers.get
        let layout = sharedCellLayout raw

        let capture =
            raw.IndexOf("call i32 @oracle_lexical_capture(", StringComparison.Ordinal)

        Assert.True(capture >= 0, "lexical fixture lacks its actual capture call")

        let activationAt offset =
            let beginning = raw.LastIndexOf("\ndefine ", offset, StringComparison.Ordinal) + 1
            let ending = raw.IndexOf("\n}", offset, StringComparison.Ordinal)
            Assert.True(beginning > 0 && ending > offset, "lexical call lacks an emitted activation")
            raw.Substring(beginning, ending + 2 - beginning)

        let captureActivation = activationAt capture

        // Native partitions give every Buk function a keyed external symbol, so the helper's
        // linkage is no longer private; its scalar signature is what this witness needs.
        let captureHeader =
            Regex.Match(captureActivation, @"^define (?:[a-z_]+ )*i32 @(?<symbol>[A-Za-z0-9_]+)\(")

        Assert.True(captureHeader.Success, "capture helper lacks its actual emitted scalar signature")
        Assert.DoesNotContain("@buk_oracle_region_end_v1(", captureActivation)
        Assert.DoesNotContain("%scratch_", captureActivation)
        Assert.DoesNotContain("atomicrmw sub", captureActivation)

        let liveCall =
            raw.IndexOf("call i32 @oracle_lexical_live(", StringComparison.Ordinal)

        Assert.True(liveCall >= 0, "lexical fixture lacks its actual live-read call")
        let activation = activationAt liveCall

        Assert.False(
            String.Equals(captureActivation, activation, StringComparison.Ordinal),
            "capture helper must be separate from Run's Scratch-owning activation and lifetime probes"
        )

        let helperCall = "call i32 @" + captureHeader.Groups["symbol"].Value + "("
        Assert.Contains(helperCall, activation)

        let live =
            activation.IndexOf("call i32 @oracle_lexical_live(", StringComparison.Ordinal)

        let after =
            activation.IndexOf("call i32 @oracle_lexical_after(", StringComparison.Ordinal)

        Assert.True(
            live >= 0 && after >= 0,
            "live and post-lexical reads must execute in the same enclosing activation"
        )

        let ends =
            Regex.Matches(activation, @"call void @buk_oracle_region_end_v1\([^\r\n]+")
            |> Seq.map (fun matched ->
                {| textOffset = matched.Index
                   instruction = matched.Value |})
            |> Seq.toArray

        if mode = "poison-quarantine-v1" then
            // The runtime phase pair distinguishes lexical retirement from these terminal
            // fallbacks. Text offsets are retained as text, not claimed as CFG dominance.
            Assert.True(ends.Length >= 2, "inner and enclosing reservations need actual emitted retirement calls")

            Assert.True(
                ends |> Array.exists (fun ended -> ended.textOffset > after),
                "post-lexical read must precede function-terminal retirement"
            )

            Assert.Contains("store ptr null, ptr %scratch_end_address", activation)
        else
            Assert.Empty ends

        File.WriteAllText(
            Path.Combine(Path.GetDirectoryName artifact.ObjectPaths.Head, "boundary-witness.json"),
            JsonSerializer.Serialize(
                {| boundary = boundary
                   instrumentation = mode
                   actualSharedCellLayout = layout
                   emittedActivation = activation
                   emittedCaptureActivation = captureActivation
                   actualCaptureSymbol = captureHeader.Groups["symbol"].Value
                   captureTextOffset =
                    captureActivation.IndexOf("call i32 @oracle_lexical_capture(", StringComparison.Ordinal)
                   helperCallTextOffset = activation.IndexOf(helperCall, StringComparison.Ordinal)
                   liveTextOffset = live
                   afterTextOffset = after
                   endInstructions = ends
                   requiredRuntimeOrder =
                    "live=2a before inner exit, ended=2a ordinary/ended=dd oracle before enclosing return"
                   omissionCriterion =
                    "proposed: deleting only the MirStorageDead oracle hook leaves the post-inner read live and fails ended=dd; premature retirement fails live=2a"
                   omissionExecuted = false |},
                JsonSerializerOptions(WriteIndented = true)
            )
        )

    let logicalNative mode corruptRetired retainLeak =
        sharedNativeHeader
        + nativeByteReporter
        + "struct SystemContext { void* heap; U outstanding; }; _Static_assert(offsetof(struct SystemContext,outstanding)==8 && sizeof(struct SystemContext)==16, \"actual emitted System context ABI\"); static struct SystemContext* observed_context; int oracle_logical_prepare(const void* value) { struct Control* captured=control(value); struct Table* table=(struct Table*)captured->provider; observed_context=(struct SystemContext*)captured->context; unsigned char* pending=((void* (*)(U,U,U))table->allocate)(captured->context,8,1); if(!pending) return 2; pending[0]=42;"
        + (if corruptRetired then
               " unsigned char* retired=((void* (*)(U,U,U))table->allocate)(captured->context,8,1); if(!retired) return 3; retired[0]=42; if(!((_Bool (*)(U,void*))table->reclaim)(captured->context,retired)) return 4;"
               + (if mode = "poison-quarantine-v1" then
                      " ((volatile unsigned char*)retired)[0]=7;"
                  else
                      "")
           else
               "")
        + (if retainLeak then
               ""
           else
               " if(!((_Bool (*)(U,void*))table->reclaim)(captured->context,pending)) return 5;")
        + " return 42; } int oracle_logical_count(void) { if(!observed_context) return -4; U actual=observed_context->outstanding; if(actual>255) return -5; return report_byte(\"count=\",(unsigned int)actual); }\n"

    let logicalSource (expectedCount: int) =
        "@link(oracle_logical) module Main; export extern unsafe func oracle_logical_prepare(value: Ptr[C.Void]): i32; export extern unsafe func oracle_logical_count(): i32 [noalloc, no_panic, no_trap]; struct Cell { Bytes: [u8; 1]; } func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[Cell].Create(Cell { Bytes: [42] }); let payload = owner.Get(); var status = 0; unsafe \"native fixture calls this real captured System provider, deliberately retains one allocation when requested and only observes its logical count\" { status = oracle_logical_prepare(payload.Bytes.AsSpan().AsPointer().Reinterpret[C.Void]()); } owner.Release(); var actual = 0; unsafe \"observe the genuine root provider count after ordinary Shared cleanup without changing it\" { actual = oracle_logical_count(); } if status != 42 { return 0; } if actual != "
        + string expectedCount
        + " { return 0; } return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

    let logicalCountWitness mode corruptRetired retainLeak (native: string) (artifact: BuildArtifact) =
        let raw = artifact.RawLlvmText.Value |> Helpers.get
        let layout = sharedCellLayout raw
        Assert.Contains("%buk_system_allocator_context = type { ptr, i64 }", raw)
        Assert.Contains("system_allocate_allocator_outstanding", raw)
        Assert.Contains("system_reclaim_allocator_outstanding", raw)
        Assert.Matches(@"storage_is_balanced[0-9]* = icmp eq i64 %system_outstanding[0-9]*, 0", raw)
        Assert.Matches(@"br i1 %storage_is_balanced[0-9]*, label %storage_balanced, label %storage_leaked", raw)
        // The leak trap takes precedence over a canary verdict: under the oracle it exits with the
        // trap status directly, without the trap handler's quarantine sweep (BP-R25).
        if mode = "poison-quarantine-v1" then
            Assert.Matches(@"(?m)^storage_leaked:[^\r\n]*\r?\n\s*call void @ExitProcess\(i32 103\)\s*unreachable", raw)
        else
            Assert.Matches(@"(?m)^storage_leaked:[^\r\n]*\r?\n\s*call void @buk\.trap\(\)\s*unreachable", raw)

        if mode = "poison-quarantine-v1" then
            Assert.Matches(@"(?m)^storage_balanced:[^\r\n]*\r?\n\s*call void @buk_oracle_sweep_v1\(\)", raw)

        let staleWrite = "((volatile unsigned char*)retired)[0]=7;"

        Assert.Equal(
            corruptRetired && mode = "poison-quarantine-v1",
            native.Contains(staleWrite, StringComparison.Ordinal)
        )

        File.WriteAllText(
            Path.Combine(Path.GetDirectoryName artifact.ObjectPaths.Head, "count-witness.json"),
            JsonSerializer.Serialize(
                {| instrumentation = mode
                   expectedCountAfterSharedRelease = if retainLeak then 1 else 0
                   corruptRetired = corruptRetired
                   staleWriteIncluded = corruptRetired && mode = "poison-quarantine-v1"
                   nativeSourceSha256 = digest (Encoding.UTF8.GetBytes native)
                   ordinarySiblingNativeSourceSha256 =
                    digest (Encoding.UTF8.GetBytes(logicalNative "none" corruptRetired retainLeak))
                   actualSharedCellLayout = layout
                   ownerLayout =
                    "%buk_system_allocator_context = type { ptr, i64 }; actual captured Shared provider/context, four i64 header words and payload offset32"
                   countRoute =
                    "captured actual System allocate/reclaim -> ordinary Shared.Release -> native read of actual context.outstanding -> startup nonzero trap before sweep"
                   omissionCriterion =
                    "proposed: deleting logical increment or nonzero startup trap fails leak103; moving sweep before the count trap makes the oracle collision125+marker instead of103/no-marker"
                   omissionExecuted = false |},
                JsonSerializerOptions(WriteIndented = true)
            )
        )

    // Inspection text concatenates the native partition modules of one LLVM context, so a
    // structurally emitted type may print under a uniqued (`.N`) or shared name; the witness
    // binds each use to its definition by name, not to one naming scheme.
    let observedScratch mode source =
        // LayoutPlan represents Shared as one address; Resource's sole field is at zero.
        // AbiPlan/LlvmTypes put State's i32 payload after the four i64 control words.
        // oracle_observe keeps the escaped claim's control address inside the scratch region;
        // oracle_report reads its payload after the region and performs the escaped claim's
        // release (the strong-count decrement normal cleanup would do), the write the oracle's
        // quarantine sweep must catch.
        let observer =
            "#include <stddef.h>\ntypedef unsigned long long U; struct StatePayload { int value; }; struct SharedStateControl { U strong; U weak; U provider; U context; struct StatePayload payload; }; struct Resource { struct SharedStateControl* state; }; _Static_assert(sizeof(int)==4 && sizeof(struct Resource)==8 && offsetof(struct Resource,state)==0, \"Resource/State ABI\"); _Static_assert(offsetof(struct SharedStateControl,payload)==32 && sizeof(struct SharedStateControl)==40 && offsetof(struct StatePayload,value)==0, \"Shared State payload ABI\"); __declspec(dllimport) void* GetStdHandle(unsigned int); __declspec(dllimport) int WriteFile(void*,const void*,unsigned int,unsigned int*,void*); static struct SharedStateControl* captured; int oracle_observe(const struct Resource* items){ captured=items[0].state; return 0; } int oracle_report(void){ int value=captured->payload.value; captured->strong-=1; char out[9]; unsigned int bits=(unsigned int)value; const char hex[]=\"0123456789abcdef\"; for(int i=0;i<8;i++) out[i]=hex[(bits >> ((7-i)*4)) & 15]; out[8]='\\n'; unsigned int written=0; WriteFile(GetStdHandle((unsigned int)-11),out,9,&written,0); return value; }"

        let artifact, objects = sourceWithNative mode "oracle_observe" source observer
        let raw = artifact.RawLlvmText.Value |> Helpers.get
        Assert.Contains("target datalayout = \"" + Helpers.target.DataLayout + "\"", raw)
        Assert.Contains("target triple = \"" + Helpers.target.Triple + "\"", raw)

        let require pattern =
            let matched = Regex.Match(raw, pattern, RegexOptions.Multiline)
            Assert.True(matched.Success, "c1 native observer layout/path lacks emitted witness: " + pattern)
            matched

        let definition name body =
            require ("^" + Regex.Escape name + " = type " + body + "$")

        let control =
            require
                @"^(?<type>%buk_shared_control_(?<payloadId>[0-9]+)) = type \{ i64, i64, i64, i64, (?<payload>%buk_type_[0-9]+) \}$"

        Assert.Equal("%buk_type_" + control.Groups["payloadId"].Value, control.Groups["payload"].Value)
        let state = definition control.Groups["payload"].Value @"\{ i32 \}"

        let live =
            require
                @"(?<value>%list_address_live[0-9]*) = getelementptr(?: inbounds)? (?<type>%[A-Za-z0-9_.]+), ptr (?<backing>%list_address_backing[0-9]*), i64 (?<cursor>%list_address_cursor[0-9]*)"

        let resource = definition live.Groups["type"].Value @"\{ ptr \}"

        let backing =
            require (
                Regex.Escape live.Groups["backing"].Value
                + @" = extractvalue (?<type>%[A-Za-z0-9_.]+) [^\r\n]+, 0"
            )

        let list =
            definition backing.Groups["type"].Value @"\{ ptr, i64, i64, i64, i64, i64, i64 \}"

        let cursor =
            require (
                Regex.Escape live.Groups["cursor"].Value
                + " = extractvalue "
                + Regex.Escape backing.Groups["type"].Value
                + @" [^\r\n]+, 6"
            )

        let spanAddress =
            require (
                @"(?<value>%list_span_address[0-9]*) = insertvalue (?<type>%[A-Za-z0-9_.]+) undef, ptr "
                + Regex.Escape live.Groups["value"].Value
                + ", 0"
            )

        let spanCount =
            require (
                @"(?<value>%list_span_count[0-9]*) = insertvalue "
                + Regex.Escape spanAddress.Groups["type"].Value
                + " "
                + Regex.Escape spanAddress.Groups["value"].Value
                + @", i64 (?<count>%list_count[0-9]*), 1"
            )

        let count =
            require (
                Regex.Escape spanCount.Groups["count"].Value
                + " = extractvalue "
                + Regex.Escape backing.Groups["type"].Value
                + @" [^\r\n]+, 1"
            )

        let pointer =
            require (
                @"(?<value>%span_address[0-9]*) = extractvalue "
                + Regex.Escape spanAddress.Groups["type"].Value
                + " "
                + Regex.Escape spanCount.Groups["value"].Value
                + ", 0"
            )

        let span = definition spanAddress.Groups["type"].Value @"\{ ptr, i64 \}"

        let argumentPattern =
            "store ptr "
            + Regex.Escape pointer.Groups["value"].Value
            + @", ptr (?<slot>%local_[0-9]+), align 8\r?\n\s*(?<value>%load_[0-9]+) = load ptr, ptr \k<slot>, align 8\r?\n\s*%[A-Za-z0-9_.]+ = call i32 @oracle_observe\(ptr \k<value>\)"

        let argument = require argumentPattern

        let connected (text: string) =
            Regex.IsMatch(text, argumentPattern, RegexOptions.Multiline)

        let replaced =
            argument.Value.Replace("store ptr " + pointer.Groups["value"].Value + ",", "store ptr null,")

        let disconnected =
            argument.Value.Replace(
                "= load ptr, ptr " + argument.Groups["slot"].Value + ",",
                "= load ptr, ptr %oracle_unrelated_slot,"
            )

        Assert.False(connected replaced, "c1 witness admitted a replaced producer pointer")
        Assert.False(connected disconnected, "c1 witness admitted a disconnected argument load")

        File.WriteAllText(
            Path.Combine(Path.GetDirectoryName artifact.ObjectPaths.Head, "c1-layout.json"),
            JsonSerializer.Serialize(
                {| sourceSha256 = digest (Encoding.UTF8.GetBytes source)
                   nativeSourceSha256 = digest (Encoding.UTF8.GetBytes observer)
                   rawLlvmSha256 = digest (Encoding.UTF8.GetBytes raw)
                   target = Helpers.target.Triple
                   dataLayout = Helpers.target.DataLayout
                   sharedPayloadTypeId = control.Groups["payloadId"].Value
                   resource = resource.Value
                   state = state.Value
                   sharedControl = control.Value
                   listOwner = list.Value
                   liveListPointer = live.Value
                   backing = backing.Value
                   cursor = cursor.Value
                   span = span.Value
                   spanAddress = spanAddress.Value
                   spanCount = spanCount.Value
                   liveCount = count.Value
                   spanPointer = pointer.Value
                   argumentSnapshot = argument.Value
                   argumentSlot = argument.Groups["slot"].Value
                   observerArgument = argument.Groups["value"].Value
                   resourceStateOffset = 0
                   sharedPayloadOffset = 32
                   stateValueOffset = 0
                   timing = "native read and stdout before ordinary returned List cleanup" |},
                JsonSerializerOptions(WriteIndented = true)
            )
        )

        artifact, objects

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
                JsonSerializer.Serialize(portableLink observation, JsonSerializerOptions(WriteIndented = true))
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
                   observed = observations.ToArray() |> Array.map portableLink
                   nested = nested.ToArray() |> Array.map portableLink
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

        // Synthetic DTO roundtrips are not recorded as observed plan inputs.
        let syntheticOrder =
            [ { Kind = "input"
                InputIds = [ "quoted\"id" ] }
              { Kind = "group"
                InputIds = [ "second"; "quoted\"id"; "second" ] }
              { Kind = "whole-archive"
                InputIds = [ "archive/id" ] } ]

        let synthetic =
            { observations.ToArray()[0] with
                NativeOrder = syntheticOrder }

        use roundtrip = JsonDocument.Parse(JsonSerializer.Serialize(portableLink synthetic))

        let savedOrder =
            roundtrip.RootElement.GetProperty("NativeOrder").EnumerateArray() |> Seq.toList

        Assert.Equal(3, savedOrder.Length)

        for expected, saved in List.zip syntheticOrder savedOrder do
            Assert.Equal(2, saved.EnumerateObject() |> Seq.length)
            Assert.Equal(expected.Kind, saved.GetProperty("Kind").GetString())

            Assert.Equal<string>(
                expected.InputIds,
                saved.GetProperty("InputIds").EnumerateArray()
                |> Seq.map _.GetString()
                |> Seq.toList
            )

        use portable =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(observedRoot, "observer-scope.json")))

        for name, root, rows in
            [ "observed", observedRoot, observations.ToArray()
              "nested", nestedRoot, nested.ToArray() ] do
            Assert.Equal<string>([ "plan"; "launch"; "completed" ], rows |> Array.map _.State)

            let retained =
                portable.RootElement.GetProperty(name).EnumerateArray() |> Seq.toArray

            Assert.Equal(rows.Length, retained.Length)

            for row, saved in Array.zip rows retained do
                let executable = if OperatingSystem.IsWindows() then "test.exe" else "test"
                Assert.Equal(AbsolutePath.normalize (Path.Combine(output root, executable)), row.OutputPath)
                // One package links as its native partition set: support first, then buckets.
                Assert.NotEmpty row.Objects

                Assert.Equal("test.support", Path.GetFileNameWithoutExtension row.Objects.Head.PublishedPath)

                for object in row.Objects do
                    Assert.StartsWith("test.", Path.GetFileName object.PublishedPath)
                    Assert.Equal(object.PublishedSha256, object.LinkedSha256)

                Assert.Equal(17, saved.EnumerateObject() |> Seq.length)
                Assert.Equal(row.SystemLibraries.Length, saved.GetProperty("SystemLibraries").GetArrayLength())
                Assert.Equal(row.SdkLibraries.Length, saved.GetProperty("SdkLibraries").GetArrayLength())
                Assert.Equal(row.RuntimePayloads.Length, saved.GetProperty("RuntimePayloads").GetArrayLength())

                for library, retainedLibrary in
                    Seq.zip row.SystemLibraries (saved.GetProperty("SystemLibraries").EnumerateArray()) do
                    Assert.Equal(3, retainedLibrary.EnumerateObject() |> Seq.length)
                    Assert.Equal(library.Path, retainedLibrary.GetProperty("Path").GetString())
                    Assert.Equal(library.RecordedSha256, retainedLibrary.GetProperty("RecordedSha256").GetString())
                    Assert.Equal(library.CurrentSha256, retainedLibrary.GetProperty("CurrentSha256").GetString())

                Assert.Equal(row.State, saved.GetProperty("State").GetString())
                Assert.Equal(row.CodegenIdentity, saved.GetProperty("CodegenIdentity").GetString())
                Assert.Equal(row.OutputPath, saved.GetProperty("OutputPath").GetString())

                let savedObjects = saved.GetProperty("Objects").EnumerateArray() |> Seq.toList
                Assert.Equal(row.Objects.Length, savedObjects.Length)

                for object, savedObject in List.zip row.Objects savedObjects do
                    Assert.Equal(4, savedObject.EnumerateObject() |> Seq.length)
                    Assert.Equal(object.PublishedPath, savedObject.GetProperty("PublishedPath").GetString())
                    Assert.Equal(object.LinkedPath, savedObject.GetProperty("LinkedPath").GetString())
                    Assert.Equal(object.PublishedSha256, savedObject.GetProperty("PublishedSha256").GetString())
                    Assert.Equal(object.LinkedSha256, savedObject.GetProperty("LinkedSha256").GetString())

                use state =
                    JsonDocument.Parse(
                        File.ReadAllText(Path.Combine(output root, "native-link-" + row.State + ".json"))
                    )

                Assert.True(JsonElement.DeepEquals(saved, state.RootElement), "portable scope and event records differ")

            Assert.Equal(Some 0, rows[2].ExitCode)
            Assert.Equal(0, retained[2].GetProperty("ExitCode").GetInt32())

        for root in [ siblingRoot; laterRoot ] do
            Assert.Empty(Directory.GetFiles(output root, "native-link-*.json"))

    [<Fact>]
    member _.``prepared Buk dependency guard refuses missing poison anchor and admits empty objects``() =
        // A scratch-allocating body: oracle mode changes the bucket code itself, not only the
        // anchors, so a mixed set really mixes code of both modes (BP-R18 M1).
        let source =
            "module Main; func Child(in storage: Allocator): i32 fails AllocError { let value = try Box[i32].Create(21); return value.Get(); } func Run(): i32 fails AllocError { scratch 64 as temp { return try Child(in: temp) + try Child(in: temp); } } export func Main(): i32 { return Run() catch { _ => 0, }; }"

        let ordinary = build "none" source
        let poisoned = build "poison-quarantine-v1" source

        let refused code mode objects =
            match NativeBuild.verifyDependencyInstrumentation mode objects with
            | Error(InfrastructureFailure message) -> Assert.StartsWith(code, message)
            | other -> Assert.Fail($"a mixed-mode object set was admitted in mode {mode}: %A{other}")

        Assert.True(
            NativeBuild.verifyDependencyInstrumentation "none" ordinary.ObjectPaths
            |> Result.isOk
        )

        Assert.True(
            NativeBuild.verifyDependencyInstrumentation "poison-quarantine-v1" poisoned.ObjectPaths
            |> Result.isOk
        )

        refused "ORC002 dependency object lacks oracle identity:" "poison-quarantine-v1" ordinary.ObjectPaths
        refused "ORC003 oracle-instrumented object in an ordinary build:" "none" poisoned.ObjectPaths

        let empty =
            Path.Combine(Path.GetDirectoryName ordinary.ObjectPaths.Head, "empty.obj")

        File.WriteAllBytes(empty, [||])

        for mode in [ "none"; "poison-quarantine-v1" ] do
            Assert.True(NativeBuild.verifyDependencyInstrumentation mode [ empty ] |> Result.isOk)

        // Every partition proves its own mode: both mixed cells are refused in both modes.
        let isSupport (path: string) =
            Path.GetFileNameWithoutExtension(path).EndsWith(".support", StringComparison.Ordinal)

        let support paths = paths |> List.filter isSupport
        let buckets paths = paths |> List.filter (isSupport >> not)
        Assert.Single(support poisoned.ObjectPaths) |> ignore
        Assert.Single(support ordinary.ObjectPaths) |> ignore
        Assert.NotEmpty(buckets poisoned.ObjectPaths)
        Assert.Equal((buckets ordinary.ObjectPaths).Length, (buckets poisoned.ObjectPaths).Length)

        for ordinaryBucket, poisonedBucket in List.zip (buckets ordinary.ObjectPaths) (buckets poisoned.ObjectPaths) do
            Assert.NotEqual<byte array>(File.ReadAllBytes ordinaryBucket, File.ReadAllBytes poisonedBucket)

        let poisonedSupportOrdinaryBuckets =
            support poisoned.ObjectPaths @ buckets ordinary.ObjectPaths

        let ordinarySupportPoisonedBuckets =
            support ordinary.ObjectPaths @ buckets poisoned.ObjectPaths

        for set in [ poisonedSupportOrdinaryBuckets; ordinarySupportPoisonedBuckets ] do
            refused "ORC002 dependency object lacks oracle identity:" "poison-quarantine-v1" set
            refused "ORC003 oracle-instrumented object in an ordinary build:" "none" set

    // FFI inputs belong to the actual link/native-input witness, not this Buk-only guard.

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
                captureLink output (fun () ->
                    Service.buildWithOptionsFor captured { Inspect = true } "baseline" manifest output)
                |> Helpers.get

            assertMode mode artifact
            let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"

            let dependencies =
                (NativeSupport.linkedObservation (Path.Combine(output, "native-link-evidence.json"))).Objects
                |> List.map _.PublishedPath
                |> List.filter (fun path ->
                    artifact.ObjectPaths
                    |> List.forall (fun root -> AbsolutePath.normalize root <> AbsolutePath.normalize path))

            let producerStable =
                NativeSupport.recordRuntimeInstrumentation
                    mode
                    (Path.Combine(output, "native-link-evidence.json"))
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
                    (artifact.ObjectPaths @ dependencies)
                    artifact.ExecutablePath
            )

            producerStable ()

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
            let objectPaths = NativeObjects.write objectPath compiled.Artifact.Objects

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
                    (objectPaths @ dependencies)
                    executable
                |> Service.verifyLinkPlan
                |> Helpers.get

            captureLink directory (fun () -> Service.linkVerifiedFor captured compiled.Artifact.CodegenIdentity plan)
            |> Helpers.get
            |> ignore

            let consumerStable =
                NativeSupport.recordRuntimeInstrumentation
                    mode
                    (Path.Combine(directory, "native-link-evidence.json"))
                    executable
                    directory

            Assert.Equal(
                42,
                observe
                    directory
                    "O24-source-free-consumer"
                    mode
                    "source-free"
                    consumer
                    compiled.Artifact.CodegenIdentity
                    (objectPaths @ dependencies)
                    executable
            )

            consumerStable ()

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
            let wrongObjects = NativeObjects.write wrongObject incompatible.Artifact.Objects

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
                    (wrongObjects @ dependencies)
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

    [<Theory; InlineData("fallthrough"); InlineData("break"); InlineData("continue")>]
    member _.``inner scratch lexical retirement precedes the enclosing function exit``(boundary: string) =
        if OperatingSystem.IsWindows() then
            let inner exit =
                "scratch 64 as inner { use owner = try Shared[Cell].Create(Cell { Bytes: [42] }, in: inner); before = Capture(owner); owner.Release(); if before != 42 { return 0; } unsafe \"volatile live neighbor follows ordinary Shared cleanup and precedes the actual inner lexical exit\" { before = oracle_lexical_live(); } "
                + exit
                + " }"

            let body =
                match boundary with
                | "fallthrough" -> inner ""
                | "break" -> "while true { " + inner "break;" + " }"
                | "continue" ->
                    "var iteration = 0; while iteration < 1 { "
                    + inner "iteration = iteration + 1; continue;"
                    + " }"
                | _ -> invalidArg (nameof boundary) "unknown lexical boundary fixture"

            let source =
                // The ordinary body-bearing helper owns no Scratch or cleanup. Its
                // scalar result carries no view, while Run keeps both lifetime probes.
                "@link(oracle_lexical) module Main; export extern unsafe func oracle_lexical_capture(value: Ptr[C.Void]): i32 [noalloc, no_panic, no_trap]; export extern unsafe func oracle_lexical_live(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func oracle_lexical_after(): i32 [noalloc, no_panic, no_trap]; struct Cell { Bytes: [u8; 1]; } func Capture(owner: Shared[Cell]): i32 { let payload = owner.Get(); unsafe \"native fixture records this live payload; its saved raw address is observed only by the audited volatile boundary probe\" { return oracle_lexical_capture(payload.Bytes.AsSpan().AsPointer().Reinterpret[C.Void]()); } } func Run(): i32 fails AllocError { var before = 0; scratch 64 as outer { "
                + body
                + " if before != 42 { return 0; } unsafe \"volatile fixture read occurs after the inner lexical exit while this enclosing function and outer reservation remain alive\" { return oracle_lexical_after(); } } } export func Main(): i32 { return Run() catch { _ => 0, }; }"

            let native =
                nativeByteReporter
                + "static volatile const unsigned char* captured; int oracle_lexical_capture(const void* value) { captured=(volatile const unsigned char*)value; if(!captured) return -4; return *captured; } int oracle_lexical_live(void) { if(!captured) return -5; return report_byte(\"live=\",*captured); } int oracle_lexical_after(void) { if(!captured) return -6; return report_byte(\"ended=\",*captured); }\n"

            let results =
                [ for mode in [ "none"; "poison-quarantine-v1" ] do
                      let artifact, objects = sourceWithNative mode "oracle_lexical" source native
                      assertMode mode artifact
                      lexicalBoundaryWitness boundary mode artifact
                      yield mode, sourceNativeResult mode ("O12-lexical-" + boundary) source native artifact objects ]

            for mode, (exit, stdout, stderr) in results do
                Assert.Equal((if mode = "none" then 42 else 221), exit)

                Assert.Equal(
                    (if mode = "none" then
                         "live=2a\nended=2a\n"
                     else
                         "live=2a\nended=dd\n"),
                    stdout.Replace("\r\n", "\n")
                )

                Assert.False(NativeSupport.hasRuntimeOracleViolation stderr)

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
                "@link(oracle_corrupt) module Main; export extern unsafe func oracle_corrupt(value: Ptr[C.Void], fault: i32): C.Void [noalloc, no_panic, no_trap]; struct Cell { Bytes: [u8; 1]; } func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[Cell].Create(Cell { Bytes: [42] }); let payload = owner.Get(); unsafe \"native fixture corrupts only this owned Shared control's captured storage metadata\" { oracle_corrupt(payload.Bytes.AsSpan().AsPointer().Reinterpret[C.Void](), "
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
                              (Path.GetDirectoryName artifact.ObjectPaths.Head)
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
                "@link(oracle_null_resize) module Main; export extern unsafe func oracle_null_resize(value: Ptr[C.Void]): i32; struct Cell { Bytes: [u8; 1]; } func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[Cell].Create(Cell { Bytes: [0] }); let payload = owner.Get(); var result = 0; unsafe \"native fixture calls the actual captured resize operation with null backing and reclaims its successful result\" { result = oracle_null_resize(payload.Bytes.AsSpan().AsPointer().Reinterpret[C.Void]()); } owner.Release(); return result; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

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
                              (Path.GetDirectoryName artifact.ObjectPaths.Head)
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
    member _.``genuine nonzero System count traps in both runtime modes``() =
        if OperatingSystem.IsWindows() then
            let source = logicalSource 1

            let results =
                [ for mode in [ "none"; "poison-quarantine-v1" ] do
                      let native = logicalNative mode false true
                      let artifact, objects = sourceWithNative mode "oracle_logical" source native
                      assertMode mode artifact
                      logicalCountWitness mode false true native artifact
                      yield sourceNativeResult mode "O25-nonzero-count" source native artifact objects ]

            for exit, stdout, stderr in results do
                Assert.Equal(103, exit)
                Assert.Equal("count=01\n", stdout.Replace("\r\n", "\n"))
                Assert.False(NativeSupport.hasRuntimeOracleViolation stderr)

    [<Theory; InlineData(true); InlineData(false)>]
    member _.``logical leak wins over a real canary collision with a balanced sibling``(retainLeak: bool) =
        if OperatingSystem.IsWindows() then
            let source = logicalSource (if retainLeak then 1 else 0)

            let modes =
                if retainLeak then
                    [ "none"; "poison-quarantine-v1" ]
                else
                    [ "poison-quarantine-v1" ]

            let results =
                [ for mode in modes do
                      let native = logicalNative mode true retainLeak
                      let artifact, objects = sourceWithNative mode "oracle_logical" source native
                      assertMode mode artifact
                      logicalCountWitness mode true retainLeak native artifact

                      yield
                          sourceNativeResult
                              mode
                              (if retainLeak then
                                   "O25-leak-collision"
                               else
                                   "O25-balanced-collision")
                              source
                              native
                              artifact
                              objects ]

            for exit, stdout, stderr in results do
                Assert.Equal((if retainLeak then "count=01\n" else "count=00\n"), stdout.Replace("\r\n", "\n"))

                if retainLeak then
                    Assert.Equal(103, exit)
                    Assert.False(NativeSupport.hasRuntimeOracleViolation stderr)
                else
                    assertViolation (exit, stderr)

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
    member _.``abrupt trap keeps its fatal exit after the oracle sweep``() =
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
                               | Error(Helpers.Diagnosed values) -> "rejected", values, null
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
                | Error(Helpers.Diagnosed diagnostics) ->
                    Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
                | Error _ -> Assert.Fail("H08 failed outside the borrow contract")
                | Ok _ -> Assert.Fail("the production compiler lost H08 CALL-ACCESS rejection")

    // BORROW-CLOSEOUT-002 C10b, the stack-lifetime oracle (LlvmStorage.poisonDeadFrames): an oracle
    // build overwrites every surviving stack slot of a dying frame with 0xDB (a volatile memset
    // before each `ret`, and at each lifetime end of an inlined callee, whose markers are then
    // removed); a Production build has none of it. The BP-R248 copy-local span (a Look pass of a
    // Copy indexed element lent a copy in the callee frame) is the witness: production rejects
    // nothing and runs 42 in both modes; the `stack-copy-local` control image (the BP-R248 binder
    // repair reverted, tests/fuzz/controls) accepts the dangling span again, and its oracle build
    // diverges from 42 while the ordinary build, with no call between the return and the read,
    // still reads the dead frame intact (42): only the oracle exposes it.
    [<Fact>]
    member _.``StackLifetime oracle poisons dead frames and exposes the control image's dangling stack span``() =
        let source =
            "module Main; struct Inner { A: [i32; 2]; } struct B { L: Inner; } func ItemsB(b: B): Span[i32] { return b.L.A.AsSpan(); } func Elem(arr: [B; 2], i: usize): Span[i32] { return ItemsB(arr[i]); } export func Main(): i32 { var arr: [B; 2] = [B { L: Inner { A: [42, 1] } }, B { L: Inner { A: [3, 4] } }]; let s = Elem(arr, 0); return s[0]; }"

        let run (artifact: BuildArtifact) =
            let start =
                ProcessStartInfo(artifact.ExecutablePath, UseShellExecute = false, RedirectStandardError = true)

            use child = Process.Start start
            let stderr = child.StandardError.ReadToEnd()
            child.WaitForExit()
            child.ExitCode, stderr

        let ordinary = build "none" source
        let oracle = build "poison-quarantine-v1" source
        assertMode "none" ordinary
        assertMode "poison-quarantine-v1" oracle
        let poisonFill = "i8 -37, i64"
        let oracleText = oracle.LlvmText.Value |> Helpers.get
        let ordinaryText = ordinary.LlvmText.Value |> Helpers.get
        Assert.Contains("@llvm.memset.p0.i64(ptr", oracleText)
        Assert.Contains(poisonFill, oracleText)
        Assert.DoesNotContain("@llvm.lifetime.", oracleText)
        Assert.DoesNotContain(poisonFill, ordinaryText)

        let ordinaryExit, _ = run ordinary
        let oracleExit, oracleStderr = run oracle

        if Environment.GetEnvironmentVariable "BUK_ORACLE_CONTROL_EXPECTED" = "1" then
            Assert.Equal(42, ordinaryExit)
            Assert.NotEqual(42, oracleExit)
        else
            Assert.Equal(42, ordinaryExit)
            Assert.Equal(42, oracleExit)
            Assert.False(NativeSupport.hasRuntimeOracleViolation oracleStderr, oracleStderr)

    // SCRATCH-CLAIM-CONTAINER-ESCAPE-001 (ruling BP-R21): the original probes were accepted, and
    // c3 crashed natively (0xC0000005) while the oracle caught c1 (exit 125 with the marker). Both
    // are now rejected at compile time with SEM351 in either instrumentation mode, so neither builds.
    [<Theory; InlineData("c1"); InlineData("c3")>]
    member _.``C33 original probes are rejected at compile time``(case: string) =
        let source =
            File.ReadAllText(Path.Combine(repository, "tests/fixtures/runtime-oracle/" + case + ".buk"))

        for mode in [ "none"; "poison-quarantine-v1" ] do
            match buildResult mode source with
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM351")
            | Error failure -> Assert.Fail($"C33 {case} failed outside the borrow contract: %A{failure}")
            | Ok _ -> Assert.Fail($"C33 {case} escapes its scratch region and must not build")

    // BP-R32: two confirmed contract violations stay open in Sprint 1, which changes no verdict.
    // C06 coincident liveness accepts a read through a span whose list reallocated, and the oracle
    // run returns the poison word. Join(a) aggregate-local forms publish Committed(Eat) on the
    // failure path where Eat never ran (p-let is rejected first, SEM149). The repairs
    // COINCIDENT-USE-LIVENESS-001 and FALLIBLE-JOIN-DISPOSITION-001 must flip these assertions.
    // BP-R44 extends the C06 cohort (field store, method reading self, copy carrier). BP-R45 adds the
    // loop-carried call-result origins (LOOP-CALL-RESULT-ORIGINS-001): `let v = Pass(s)` in a loop
    // inherits only s's entry-value loans, so the reallocating Add before v's use is missed. BP-R49
    // adds the C33 closure-captured write-token escape (SCRATCH-CLAIM-CONTAINER-ESCAPE-001). BP-R61
    // adds Join(a)-family mutable-alias retention (a false published fact, not wrong code).
    // BP-R73 adds the C33 scratch escape that TOTAL-VERIFY's TV-11 fix unmasked: the ABI002 two-package
    // generic step (n1; its directory holds lib.buk and main.buk).
    // The soundness integration (BORROW-SOUNDNESS-INTEGRATION-001) lands the four repairs and flips
    // every case except BP-R61 to its rejection; OWNERSHIP's carriesWriteAuthority (442dde59c) then
    // flips BP-R61 to SEM174.
    // Each case writes one bp-r32-observation.json that the census anchors.
    [<Theory>]
    [<InlineData("bp-r32-c06-coincident-uaf")>]
    [<InlineData("bp-r44-c06-f1")>]
    [<InlineData("bp-r44-c06-f6")>]
    [<InlineData("bp-r44-c06-f8")>]
    [<InlineData("bp-r45-loop-call-result-f9")>]
    [<InlineData("bp-r45-loop-call-result-f9b")>]
    [<InlineData("bp-r45-loop-call-result-f9c")>]
    [<InlineData("bp-r49-closure-token-scratch-escape")>]
    [<InlineData("bp-r28-consumer-generic-step-abi002")>]
    [<InlineData("bp-r61-mutview-retention")>]
    [<InlineData("join-a-p-assign")>]
    [<InlineData("join-a-p-let")>]
    [<InlineData("join-a-p-letty")>]
    [<InlineData("join-a-p-match")>]
    [<InlineData("join-a-p-nested")>]
    [<InlineData("join-a-p-struct")>]
    [<InlineData("join-a-p-tuple")>]
    [<InlineData("join-a-p-var")>]
    member _.``BP-R32 confirmed soundness probes retain today's outcome``(case: string) =
        let library = case = "bp-r28-consumer-generic-step-abi002"

        let caseId =
            if library then
                "roadmap/assessments/borrow-baseline-integration-001/probes/"
                + case
                + "/main.buk"
            elif case.StartsWith("bp-r", StringComparison.Ordinal) then
                "roadmap/assessments/borrow-baseline-integration-001/probes/" + case + ".buk"
            else
                "roadmap/assessments/borrow-baseline-001/fallible-probes/" + case + ".buk"

        let source = File.ReadAllText(Path.Combine(repository, caseId))
        let before = executionImages ()

        // A library case builds as a real two-package graph (source-path mode): the probe's lib.buk is
        // the library, main.buk its consumer.
        let package () =
            let root = Helpers.tempKernelSourcePackage source

            if library then
                let lib = Path.Combine(Path.GetDirectoryName root, "Lib")
                Directory.CreateDirectory(Path.Combine(lib, "src")) |> ignore

                File.WriteAllText(
                    Path.Combine(lib, "buk.toml"),
                    "[package]\nname = \"lib\"\nkind = \"library\"\nroot = \"src\"\nversion = \"0.1.0\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
                )

                File.Copy(
                    Path.Combine(repository, Path.GetDirectoryName caseId, "lib.buk"),
                    Path.Combine(lib, "src", "lib.buk")
                )

                File.AppendAllText(Path.Combine(root, "buk.toml"), "lib = { path = \"../Lib\", version = \"0.1.0\" }\n")

                Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
                |> Helpers.get
                |> ignore

            root

        let runs =
            [ for mode in [ "none"; "poison-quarantine-v1" ] do
                  let root = package ()
                  let output = Path.Combine(root, "out")

                  let result =
                      captureLink output (fun () ->
                          Service.buildWithOptionsFor
                              (request mode)
                              { Inspect = true }
                              "baseline"
                              (Path.Combine(root, "buk.toml"))
                              output)

                  match result with
                  | Ok artifact ->
                      assertMode mode artifact
                      let exit = observeSource mode ("BP-R32-" + case) source artifact
                      let directory = Path.GetDirectoryName artifact.ObjectPaths.Head

                      use record =
                          JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "observation.json")))

                      yield
                          {| mode = mode
                             outcome = "accepted"
                             diagnosticIds = List.empty<string>
                             exitCode = System.Nullable<int> exit
                             stdout = record.RootElement.GetProperty("stdout").GetString()
                             stderr = record.RootElement.GetProperty("stderr").GetString()
                             observation = Path.Combine(directory, "observation.json") |}
                  | Error(Helpers.Diagnosed diagnostics) ->
                      yield
                          {| mode = mode
                             outcome = "rejected"
                             diagnosticIds = diagnostics |> List.map _.Id |> List.distinct
                             exitCode = System.Nullable<int>()
                             stdout = ""
                             stderr = ""
                             observation = "" |}
                  | Error failure -> failwith $"{case} {mode}: internal failure %A{failure}" ]

        let facts =
            let root = Helpers.tempKernelSourcePackage source

            match Service.semanticReport "failure" (Path.Combine(root, "buk.toml")) with
            | Ok report ->
                report.Facts
                |> List.filter (fun fact -> fact.Kind = "failure" && fact.Subject = "Save")
                |> List.collect (fun fact ->
                    fact.Properties
                    |> List.filter (fun (name, _) -> name = "fallible-take-dispositions")
                    |> List.map (fun (name, value) -> fact.Subject + ": " + name + " = " + value))
            | Error _ -> []

        let after = executionImages ()
        let directory = Helpers.testArtifactRoot ("bp-r32-" + case)
        Directory.CreateDirectory directory |> ignore

        File.WriteAllText(
            Path.Combine(directory, "bp-r32-observation.json"),
            JsonSerializer.Serialize(
                {| caseId = caseId
                   sourceSha256 = digest (File.ReadAllBytes(Path.Combine(repository, caseId)))
                   anchorId = Environment.GetEnvironmentVariable "BUK_ORACLE_ANCHOR"
                   sourceCommit = Environment.GetEnvironmentVariable "BUK_ORACLE_COMMIT"
                   tree = Environment.GetEnvironmentVariable "BUK_ORACLE_TREE"
                   command = Environment.GetEnvironmentVariable "BUK_ORACLE_COMMAND"
                   imagesBefore = before
                   imagesAfter = after
                   failureFacts = facts
                   runs = runs |},
                JsonSerializerOptions(WriteIndented = true)
            )
        )

        Assert.Equal(before, after)

        if case = "join-a-p-let" then
            for run in runs do
                Assert.Equal("rejected", run.outcome)
                Assert.Contains("SEM149", run.diagnosticIds)
        elif case.StartsWith("join-a-", StringComparison.Ordinal) then
            // Join(a), repaired by FALLIBLE-JOIN-DISPOSITION-001 (soundness integration): a move of the
            // Take parameter outside a recognised disposition site makes the path incomplete, so Save
            // is SEM174 in both modes. A rejected program publishes no facts at all, so `facts` proves
            // nothing here (BP-R90 F6); the rejection is the assertion.
            for run in runs do
                Assert.Equal("rejected", run.outcome)
                Assert.Contains("SEM174", run.diagnosticIds)
        elif case = "bp-r61-mutview-retention" then
            // BP-R61, repaired by OWNERSHIP (442dde59c, carriesWriteAuthority): Keep receives the Take owner
            // beside a MutView rooted at Save's own frame-local array, so it may keep the owner there and the
            // call is not Save's disposition. The false Committed(Keep) fact is gone with the program: Save is
            // SEM174 in both modes, the probe header's verdict. A rejected program publishes no facts, so the
            // rejection is the assertion (as for Join(a)); the valid twin
            // run/control/fallible-take-retention-parameter-view keeps Committed(Keep) and runs its failure edge.
            Assert.Empty facts

            for run in runs do
                Assert.Equal("rejected", run.outcome)
                Assert.Contains("SEM174", run.diagnosticIds)
        elif case = "bp-r49-closure-token-scratch-escape" || library then
            // BP-R49 and BP-R73 C33 cohort, repaired by SCRATCH-CLAIM-CONTAINER-ESCAPE-001 (soundness
            // integration): the creator retains the scratch claim's allocation backing in the captured
            // token's referent (BP-R49) or the stored element (BP-R73 n1), so the escape is SEM351 in both
            // modes and never builds.
            for run in runs do
                Assert.Equal("rejected", run.outcome)
                Assert.Contains("SEM351", run.diagnosticIds)
        else
            // The C06 cohort (bp-r32-c06, bp-r44-c06-*), repaired by COINCIDENT-USE-LIVENESS-001: a use at
            // a loan's own kill point keeps the loan live from its issue. The loop cohort
            // (bp-r45-loop-call-result-*), repaired by LOOP-CALL-RESULT-ORIGINS-001: a call result in a
            // loop inherits the loans its argument carries in from the previous trip. In both, the
            // reallocating write before the stale read now conflicts: SEM202 in both modes, nothing builds
            // (soundness integration).
            for run in runs do
                Assert.Equal("rejected", run.outcome)
                Assert.Contains("SEM202", run.diagnosticIds)

    [<Fact>]
    member _.``C33 read through escaped scratch claim authentic paired control``() =
        if OperatingSystem.IsWindows() then
            let source =
                File.ReadAllText(Path.Combine(repository, "tests/fixtures/runtime-oracle/c1-read.buk"))

            let canonical =
                File.ReadAllText(Path.Combine(repository, "tests/fixtures/runtime-oracle/c1.buk"))

            // The control shares c1's types and iterator; since SCRATCH-CLAIM-CONTAINER-ESCAPE-001
            // rejects c1's safe escape (SEM351), its claim leaves the scratch region only through
            // the unsafe native observer, which keeps the address and reads it after the region.
            let recipe (text: string) =
                let start = text.IndexOf("struct State", StringComparison.Ordinal)
                let ending = "conform Resources to Iterator;"
                text.Substring(start, text.IndexOf(ending, StringComparison.Ordinal) + ending.Length - start)

            Assert.Equal(recipe canonical, recipe source)

            let ordinary, ordinaryObjects = observedScratch "none" source
            let oracle, oracleObjects = observedScratch "poison-quarantine-v1" source
            assertMode "none" ordinary
            assertMode "poison-quarantine-v1" oracle

            let run mode objects (artifact: BuildArtifact) =
                let directory = Path.GetDirectoryName artifact.ObjectPaths.Head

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

    // BP-R20: deep recursive teardown under the oracle stays linear in depth. Before the
    // address index every retirement scanned the whole quarantine, so doubling the depth
    // quadrupled the oracle time; the bound below leaves margin for timing noise only.
    // This is a wall-clock cost regression (a quadratic owner fails it), not a measurement:
    // gate-table timings come only from the D protocol (REV-BB-GATE final r1 F5).
    // BP-R84: each depth's time is the minimum of three runs (oracleMilliseconds), and the smaller
    // depth is large enough (about 180 ms on the Sprint 1 machine) that scheduler and timer noise
    // cannot dominate; at 200000 it took 73 ms and a loaded S3 run failed the ratio. Depths stay at
    // or below about 10^6 reservations, where the oracle's address index is constant per record.
    [<Fact>]
    member _.``oracle deep cons list teardown grows linearly with depth``() =
        let source (depth: int) =
            "module Main; union Chain { Nil, Cons(i32, Box[Chain]) } export func Main(in storage: Allocator): i32 { var chain: Chain = .Nil; var i = 0; while i < "
            + string depth
            + " { let tail = Box[Chain].Create(take chain) catch { _ => panic, }; chain = .Cons(i, take tail); i = i + 1; } return 42; }"

        let timed depth = oracleMilliseconds (source depth)

        let single = timed 500000
        let double = timed 1000000

        recordLinearity "teardown" single double

        Assert.True(
            (double < 3.0 * single),
            $"oracle teardown is not linear: depth 500000 took %.0f{single} ms, depth 1000000 took %.0f{double} ms"
        )

    // BP-R23: a scratch exit retires only its own region's records; it no longer sweeps the
    // whole quarantine, which made many scratch exits over a large quarantine quadratic.
    // A wall-clock cost regression like the teardown test above, never measurement evidence; its
    // depths follow the same BP-R84 rule (minimum of three runs, smaller depth not noise-dominated).
    [<Fact>]
    member _.``oracle scratch exits over a growing quarantine grow linearly``() =
        let source (depth: int) =
            "module Main; union Chain { Nil, Cons(i32, Box[Chain]) } func Child(in storage: Allocator): i32 fails AllocError { let value = try Box[i32].Create(1); return value.Get(); } func Run(in storage: Allocator): i32 fails AllocError { var chain: Chain = .Nil; var i = 0; var total = 0; while i < "
            + string depth
            + " { let tail = try Box[Chain].Create(take chain); chain = .Cons(i, take tail); scratch 64 as temp { total = total + try Child(in: temp); } i = i + 1; } if total != "
            + string depth
            + " { return 1; } return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let single = oracleMilliseconds (source 250000)
        let double = oracleMilliseconds (source 500000)

        recordLinearity "scratch" single double

        Assert.True(
            (double < 3.0 * single),
            $"oracle scratch exits are not linear: depth 250000 took %.0f{single} ms, depth 500000 took %.0f{double} ms"
        )

    // BP-R25: abnormal exits through the runtime's own handlers verify the quarantine, so a
    // stale write into retired storage is reported although no scratch exit swept it.
    [<Theory; InlineData("panic"); InlineData("trap")>]
    member _.``stale write before a runtime panic or trap exit is reported``(exit: string) =
        if OperatingSystem.IsWindows() then
            let source =
                "@link(test) module Main; export extern unsafe func oracle_probe(): i32 [noalloc, no_panic, no_trap]; export func Main(): i32 { var status = 0; unsafe \"native oracle fixture writes retired storage\" { status = oracle_probe(); } if status == 42 { "
                + exit
                + "; } return status; }"

            let body =
                "unsigned char* p=alloc(8); release(p); ((volatile unsigned char*)p)[0]=7; return 42;"

            let ordinaryExit, ordinaryError =
                nativeResultFrom source [] "none" ("O26-clean-" + exit) "return 42;"

            Assert.Equal((if exit = "panic" then 101 else 103), ordinaryExit)
            Assert.False(NativeSupport.hasRuntimeOracleViolation ordinaryError)

            nativeResultFrom source [] "poison-quarantine-v1" ("O26-stale-" + exit) body
            |> assertViolation
