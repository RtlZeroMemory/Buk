namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Base
open Buk.Project
open Buk.Semantics
open Buk.Mir
open Buk.Codegen
open Buk.Backend.Llvm
open Buk.Compiler
open Xunit

type FfiTests() =
    let windowsTarget =
        { Triple = "x86_64-pc-windows-msvc"
          DataLayout = ""
          LinkerKind = "lld-link" }

    [<Fact>]
    member _.``C scalar identity and pointer family bind as compiler-owned types``() =
        let context = Helpers.semanticContext ()

        let source =
            "@link(kernel32) module Main; export extern unsafe func Beep(C.UInt frequency, C.UInt duration): C.Bool; export func Main(): i32 { return 0; }"

        let program =
            source |> Helpers.parse |> Binding.bindFfiModule context |> Helpers.get

        let external = Assert.Single program.ImportedFunctions
        let builtins = SemanticContext.builtins context
        Assert.Equal("Beep", external.LinkName)
        Assert.True([ builtins.CUInt; builtins.CUInt ] = external.ParameterTypes)
        Assert.Equal(builtins.CBool, external.ResultType)

    [<Fact>]
    member _.``Raw FFI cannot be self-granted by source``() =
        let result =
            "@link(kernel32) module Main; export extern unsafe func Beep(C.UInt frequency, C.UInt duration): C.Bool; export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match result with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM236")
        | Ok _ -> Assert.Fail("expected RawFfi authority rejection")

    [<Fact>]
    member _.``Raw C calls use the ordinary HIR MIR ABI and LLVM path``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let source =
            "@link(test) module Main; export extern unsafe func answer(): i32; export func Main(): i32 { unsafe \"C declaration and linked definition agree\" { return answer(); } }"

        let program =
            source
            |> Helpers.parse
            |> Binding.bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let operation = Assert.Single program.Module.UnsafeOperations
        Assert.Equal(FfiCall, operation.Category)
        Assert.Equal("C declaration and linked definition agree", operation.Reason)

        let codegen =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get

        Assert.Single((Pipeline.value codegen.Mir).ImportedFunctions) |> ignore
        let foreign = Assert.Single codegen.Abi.ForeignFunctions
        Assert.Equal(Some "test", foreign.NativeDependency)
        Assert.Equal(CAbiDirect [ "integer" ], foreign.Return.Passing)
        Assert.NotEmpty((Backend.emitObject codegen |> Helpers.get).ObjectBytes)

    [<Fact>]
    member _.``Windows C layouts keep long wchar and size identities exact``() =
        Assert.Equal(Ok { CSize = 4; CAlignment = 4 }, Ffi.scalarLayout windowsTarget CScalar.CLong)
        Assert.Equal(Ok { CSize = 2; CAlignment = 2 }, Ffi.scalarLayout windowsTarget CScalar.CWChar)
        Assert.Equal(Ok { CSize = 8; CAlignment = 8 }, Ffi.scalarLayout windowsTarget CScalar.CSize)

        Assert.Equal(
            Ok
                { Layout = { CSize = 8; CAlignment = 8 }
                  Passing = CAbiDirect [ "floating" ]
                  Convention = C },
            Ffi.classify windowsTarget C (CScalarValue CScalar.CDouble)
        )

        let triple =
            CStructValue(
                "Triple",
                CRepresentation,
                [ "x", CScalarValue CScalar.CInt
                  "y", CScalarValue CScalar.CInt
                  "z", CScalarValue CScalar.CInt ]
            )

        Assert.Equal(CAbiIndirect 4, (Ffi.classify windowsTarget C triple |> Helpers.get).Passing)

        let sysvTarget =
            { windowsTarget with
                Triple = "x86_64-unknown-linux-gnu" }

        Assert.Equal(CAbiDirect [ "integer"; "integer" ], (Ffi.classify sysvTarget C triple |> Helpers.get).Passing)

        let callback =
            CFunctionPointerValue(
                C,
                [ CPointerValue(ReadPointer, CScalarValue CScalar.CVoid) ],
                CScalarValue CScalar.CInt
            )

        Assert.Equal(CAbiDirect [ "integer" ], (Ffi.classify windowsTarget C callback |> Helpers.get).Passing)

    [<Fact>]
    member _.``Calling conventions are closed and WinApi survives binding``() =
        let accepted =
            "@link(kernel32) module Raw; @callconv(.WinApi) export extern unsafe func GetCurrentProcessId(): C.UInt;"
            |> Helpers.parse
            |> Binding.bindFfiModule (Helpers.semanticContext ())
            |> Helpers.get

        Assert.Equal(WinApi, accepted.ImportedFunctions.Head.Ffi.Value.Convention)

        let rejected =
            "@link(test) module Raw; @callconv(.invented) export extern unsafe func call(): C.Int;"
            |> Helpers.parse
            |> Binding.bindFfiModule (Helpers.semanticContext ())

        match rejected with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM249")
        | Ok _ -> Assert.Fail("expected unknown calling convention rejection")

    [<Fact>]
    member _.``Out values fail closed until initialized and can be taken once``() =
        let empty = Ffi.emptyOut<int>
        Assert.Equal(Error "FFI015 cannot read an uninitialized out value", Ffi.takeOut empty)

        let initialized = Ffi.initializeOut 42 empty |> Helpers.get
        let value, taken = Ffi.takeOut initialized |> Helpers.get
        Assert.Equal(42, value)
        Assert.Equal(Error "FFI016 out value was already taken", Ffi.takeOut taken)

    [<Fact>]
    member _.``Raw pointer operations require reasons and lower through LLVM``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let source =
            "module Main; export unsafe func Read(Ptr[i32] pointer): i32 [noalloc, no_panic, no_trap] { unsafe \"caller proves one readable aligned element\" { return pointer.Read(); } } export func Main(): i32 { return 0; }"

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let operation = Assert.Single program.Module.UnsafeOperations
        Assert.Equal(RawPointerDeref, operation.Category)
        Assert.Equal("caller proves one readable aligned element", operation.Reason)

        let llvm =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.render
            |> Helpers.get

        Assert.Contains("raw_pointer_read", llvm)

        let rejected =
            "module Raw; export unsafe func Read(Ptr[i32] pointer): i32 { return pointer.Read(); }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match rejected with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM257")
        | Ok _ -> Assert.Fail("expected reasoned unsafe rejection")

    [<Fact>]
    member _.``Span raw extraction is reasoned and keeps its backing loan``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "module Main; unsafe func First(Span[u8] values): u8 [noalloc, no_panic, no_trap] { unsafe \"span stays live for the immediate pointer read\" { let pointer = values.AsPointer(); return pointer.Read(); } } unsafe func Second(Span[u8] values): u8 [noalloc, no_panic, no_trap] { unsafe \"checked offset keeps the same span provenance\" { let pointer = values.AsPointer(); let offset = pointer.Offset(1); return offset.Read(); } } unsafe func Recast(Ptr[u8] pointer): Ptr[C.Char] [noalloc, no_panic, no_trap] { unsafe \"C API consumes the same byte address as char\" { return pointer.Reinterpret[C.Char](); } } export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        Assert.Contains(program.Module.UnsafeOperations, fun operation -> operation.Category = PointerReinterpret)

        let llvm =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.render
            |> Helpers.get

        Assert.Contains("span_address", llvm)

        let stateBypass =
            "module Raw; unsafe func Bad(Out[i32] output): MutPtr[i32] { unsafe \"attempted state bypass\" { return output.Reinterpret[i32](); } }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match stateBypass with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM258")
        | Ok _ -> Assert.Fail("expected initialization-state reinterpretation rejection")

        let rejected =
            "module Raw; unsafe func Leak(Span[u8] values): Ptr[u8] { return values.AsPointer(); }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match rejected with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM257")
        | Ok _ -> Assert.Fail("expected raw extraction reason")

    [<Fact>]
    member _.``Out storage is explicit and taking it consumes the state``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "module Main; export unsafe func ReadOutput(): i32 [noalloc, no_panic, no_trap] { let output = Out[i32].Create(); unsafe \"foreign call initialized output\" { return output.Take(); } } export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let operation = Assert.Single program.Module.UnsafeOperations
        Assert.Equal(OutPointerTake, operation.Category)

        let llvm =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.render
            |> Helpers.get

        Assert.Contains("uninitialized_storage", llvm)

        let doubleTake =
            "module Raw; export unsafe func Bad(): i32 { let output = Out[i32].Create(); unsafe \"claimed initialized\" { let first = output.Take(); return output.Take(); } }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match doubleTake with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
        | Ok _ -> Assert.Fail("expected consumed Out state rejection")

    [<Fact>]
    member _.``Treaty verification names missing safety facts``() =
        let treaty =
            { SchemaVersion = "buk.ffi-treaty.v1"
              Symbol = "read"
              Target = None
              Facts = [] }

        Assert.Equal(
            Error [ "NeedsResultOwnership"; "NeedsBlocking" ],
            Ffi.verifyTreaty [ NeedsResultOwnership; NeedsBlocking ] treaty
        )

    [<Fact>]
    member _.``CAbiSafe requires explicit recursive representation``() =
        let context = Helpers.semanticContext ()

        let accepted =
            "@link(test) module Raw; @repr(C) export struct Point { C.Int X; C.Int Y; } export extern unsafe func use_point(Point value): C.Int;"
            |> Helpers.parse
            |> Binding.bindFfiModule context

        Assert.True(Result.isOk accepted)

        let rejected =
            "@link(test) module Raw; export struct Point { C.Int X; } export extern unsafe func use_point(Point value): C.Int;"
            |> Helpers.parse
            |> Binding.bindFfiModule (Helpers.semanticContext ())

        match rejected with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM247")
        | Ok _ -> Assert.Fail("expected default Buk representation rejection")

    [<Fact>]
    member _.``Raw represented union requires unsafe declaration``() =
        let result =
            "module Raw; @repr(C) export union Number { Integer(C.LongLong), Real(C.Double) }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match result with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM245")
        | Ok _ -> Assert.Fail("expected raw union unsafe requirement")

    [<Fact>]
    member _.``Clang bindgen emits deterministic ordinary Buk and authenticated receipt``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-bindgen-" + System.Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let output = Path.Combine(root, "Basic.buk")
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let header = Path.Combine(repository, "tests", "fixtures", "ffi", "basic.h")

        FfiBindgen.generate header "Basic.Raw" "basic" output |> Helpers.get |> ignore
        let source = File.ReadAllText output
        Assert.Contains("NullablePtr[Point] point", source)
        Assert.Contains("NullablePtr[C.Int] values", source)

        let program =
            source
            |> Helpers.parse
            |> Binding.bindFfiModule (Helpers.semanticContext ())
            |> Helpers.get

        Assert.Equal(
            2,
            program.Types
            |> List.filter (fun type' -> type'.Representation.IsSome)
            |> List.length
        )

        Assert.Equal(2, program.ImportedFunctions.Length)
        Assert.True(File.Exists(output + ".receipt.json"))

    [<Fact>]
    member _.``Clang bindgen fails closed on variadic declarations``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-bindgen-variadic-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let header = Path.Combine(root, "variadic.h")
        let output = Path.Combine(root, "Variadic.buk")
        File.WriteAllText(header, "int log_values(const char *format, ...);")

        match FfiBindgen.generate header "Variadic.Raw" "variadic" output with
        | Error message -> Assert.Contains("variadic", message)
        | Ok _ -> Assert.Fail("expected unsupported variadic rejection")

    [<Fact>]
    member _.``Clang bindgen preserves enum constants packing and size identity``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-bindgen-enum-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let header = Path.Combine(repository, "tests", "fixtures", "ffi", "enum-packed.h")
        let output = Path.Combine(root, "EnumPacked.buk")

        FfiBindgen.generate header "EnumPacked.Raw" "enum-packed" output
        |> Helpers.get
        |> ignore

        let source = File.ReadAllText output
        Assert.Contains("export func MODE_FAST(): Mode", source)
        Assert.Contains("Value: -1", source)
        Assert.Contains("@repr(C, packed: 1) export struct PackedPair", source)
        Assert.Contains("C.Size count", source)
        Assert.Contains("Ptr[PackedPair] values", source)

        source
        |> Helpers.parse
        |> Binding.bindFfiModule (Helpers.semanticContext ())
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``C export owns its native symbol and header comes from semantic truth``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "module Main; @export(.C) export func Identity(C.Int value): C.Int [noalloc, no_panic, no_trap] { return value; } export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let header = FfiHeader.generate program.Module |> Helpers.get
        Assert.Contains("int Identity(int value);", header)

        let llvm =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.render
            |> Helpers.get

        Assert.Contains("@Identity", llvm)

        let panicContext = Helpers.semanticContext ()
        let panicBuiltins = SemanticContext.builtins panicContext

        let panicking =
            "module Main; @export(.C) export func Add(i32 left, i32 right): i32 [noalloc, no_panic, no_trap] { return left + right; } export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule panicContext
            |> Result.bind (EntryPoint.validateExecutable panicBuiltins)

        match panicking with
        | Error diagnostics -> Assert.Fail($"unexpected binding rejection: {diagnostics}")
        | Ok program ->
            let builtins = SemanticContext.builtins program.Module.Context

            let result =
                program
                |> Hir.lower
                |> Hir.verify builtins
                |> Result.map (Pipeline.lower builtins)
                |> Result.bind Pipeline.instantiate
                |> Result.bind Pipeline.specialize
                |> Result.bind Pipeline.primitive
                |> Result.bind Pipeline.codegenReady
                |> Result.bind (Abi.plan (Target.admittedHost () |> Helpers.get))

            match result with
            | Error message -> Assert.Contains("ABI015", message)
            | Ok _ -> Assert.Fail("expected panicking C export rejection")

    [<Fact>]
    member _.``Treaty parser verifies raw shape target authority and evidence``() =
        let treaty =
            """{"schemaVersion":"buk.ffi-treaty.v1","symbol":"read","target":"x86_64-pc-windows-msvc","facts":[{"kind":"parameter-nullability","parameter":0,"value":"nonnull","evidence":{"kind":"header","anchor":"native.sqlite","authority":"clang-20","identity":"sha256:abc"}},{"kind":"blocking","value":"nonblocking","evidence":{"kind":"docs","anchor":"native.sqlite","authority":"review","identity":"sha256:def"}}]}"""
            |> TreatyVerifier.parse
            |> Helpers.get

        let raw =
            { Symbol = "read"
              Target = "x86_64-pc-windows-msvc"
              NativeDependency = "native.sqlite"
              ParameterCount = 1
              PointerParameters = Set.singleton 0
              OutParameters = Set.empty
              CallbackParameters = Set.empty
              ReturnsPointer = false
              RawFfiAuthenticated = true
              EvidenceIdentities = Set.ofList [ "sha256:abc"; "sha256:def" ] }

        Assert.True(
            TreatyVerifier.verify raw [ NeedsParameterNullability 0; NeedsBlocking ] treaty
            |> Result.isOk
        )

        let adapter = TreatyVerifier.planSafeAdapter raw treaty |> Helpers.get
        Assert.Equal(NonBlocking, adapter.Blocking)
        Assert.Equal("native.sqlite", adapter.NativeDependency)

        let hostile =
            { raw with
                PointerParameters = Set.empty }

        match TreatyVerifier.verify hostile [ NeedsParameterNullability 0 ] treaty with
        | Error errors -> Assert.Contains(errors, fun error -> error.Contains("raw pointer parameter"))
        | Ok _ -> Assert.Fail("treaty invented pointer nullability")

        let forgedEvidence =
            { treaty with
                Facts =
                    treaty.Facts
                    |> List.map (fun fact ->
                        { fact with
                            Evidence =
                                { fact.Evidence with
                                    Identity = "sha256:forged" } }) }

        match TreatyVerifier.verify raw [] forgedEvidence with
        | Error errors -> Assert.Contains(errors, fun error -> error.Contains("not authenticated"))
        | Ok _ -> Assert.Fail("treaty invented evidence authority")

    [<Fact>]
    member _.``Callback adaptation requires policy containment and retained unregister``() =
        let raw =
            { Symbol = "visit"
              Target = "x86_64-pc-windows-msvc"
              NativeDependency = "native.visit"
              ParameterCount = 1
              PointerParameters = Set.empty
              OutParameters = Set.empty
              CallbackParameters = Set.singleton 0
              ReturnsPointer = false
              RawFfiAuthenticated = true
              EvidenceIdentities = Set.singleton "sha256:visit" }

        let evidence =
            { Kind = "treaty"
              Anchor = "native.visit"
              Authority = "audit"
              Identity = "sha256:visit" }

        let treaty facts =
            { SchemaVersion = "buk.ffi-treaty.v1"
              Symbol = "visit"
              Target = Some raw.Target
              Facts = facts |> List.map (fun fact -> { Fact = fact; Evidence = evidence }) }

        match TreatyVerifier.planSafeAdapter raw (treaty [ Blocking NonBlocking ]) with
        | Error errors ->
            Assert.Contains("NeedsCallbackPolicy", errors)
            Assert.Contains("NeedsCallbackPanicContainment", errors)
        | Ok _ -> Assert.Fail("callback policy was guessed")

        let retained =
            treaty
                [ Blocking NonBlocking
                  CallbackPolicy(Many, Serialized, NonReentrant, RegisteringContext)
                  CallbackPanic(MapPanicTo -1L)
                  TreatyRetainedUntil "registration" ]

        match TreatyVerifier.planSafeAdapter raw retained with
        | Error errors -> Assert.Contains("NeedsCallbackUnregister", errors)
        | Ok _ -> Assert.Fail("retained callback unregister was guessed")

        let complete =
            { retained with
                Facts =
                    retained.Facts
                    @ [ { Fact = CallbackUnregister("visit_stop", "quiescent-before-return")
                          Evidence = evidence } ] }

        let plan = TreatyVerifier.planSafeAdapter raw complete |> Helpers.get
        Assert.Equal(Some("visit_stop", "quiescent-before-return"), plan.CallbackUnregister)
        Assert.Equal(Some(MapPanicTo -1L), plan.PanicContainment)

    [<Fact>]
    member _.``Treaty error conventions identify ordered capture boundaries``() =
        let evidence =
            { Kind = "platform-contract"
              Anchor = "native.read"
              Authority = "audit"
              Identity = "sha256:read" }

        let raw =
            { Symbol = "read"
              Target = "x86_64-pc-windows-msvc"
              NativeDependency = "native.read"
              ParameterCount = 0
              PointerParameters = Set.empty
              OutParameters = Set.empty
              CallbackParameters = Set.empty
              ReturnsPointer = false
              RawFfiAuthenticated = true
              EvidenceIdentities = Set.singleton evidence.Identity }

        let treaty convention =
            { SchemaVersion = "buk.ffi-treaty.v1"
              Symbol = raw.Symbol
              Target = Some raw.Target
              Facts =
                [ { Fact = Blocking NonBlocking
                    Evidence = evidence }
                  { Fact = ErrorConvention convention
                    Evidence = evidence } ] }

        let errno = TreatyVerifier.planSafeAdapter raw (treaty "errno") |> Helpers.get
        Assert.Equal(Some Errno, errno.ErrorConvention)
        Assert.Equal(Some "errno", errno.ImmediateErrorCapture)

        match TreatyVerifier.planSafeAdapter raw (treaty "guess-by-name") with
        | Error errors -> Assert.Contains(errors, fun error -> error.Contains("unsupported foreign error convention"))
        | Ok _ -> Assert.Fail("expected unknown error convention rejection")

    [<Fact>]
    member _.``Native LinkPlan preserves typed logical order and content identity``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-native-plan-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let objectPath = Path.Combine(root, "main.obj")
        let archivePath = Path.Combine(root, "basic.lib")
        File.WriteAllBytes(objectPath, [| 0uy |])
        File.WriteAllBytes(archivePath, [| 1uy; 2uy; 3uy |])

        let input =
            { Dependency = "basic"
              Id = "basic-static"
              Kind = StaticArchive
              Path = Some archivePath
              SdkName = None
              Identity = File.ReadAllBytes archivePath |> ContentHash.ofBytes }

        let plan =
            LinkPlan.createManyWithNative
                (Target.admittedHost () |> Helpers.get)
                (Helpers.executableOnPath "lld-link.exe")
                [ objectPath ]
                (Path.Combine(root, "main.exe"))
                false
                [ input ]
                [ NativeInput input.Id ]
                { Payloads = [] }
            |> Helpers.get

        Assert.True(LinkPlan.verify plan |> Result.isOk)

        Assert.True(
            LinkPlan.verify
                { plan with
                    NativeOrder = [ NativeInput "forged" ] }
            |> Result.isError
        )

    [<Fact>]
    member _.``Manifest resolves logical native inputs without raw linker flags``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-native-manifest-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(root, "vendor")) |> ignore
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), "module Main; export func Main(): i32 { return 0; }")
        File.WriteAllBytes(Path.Combine(root, "vendor", "basic.lib"), [| 1uy |])
        File.WriteAllBytes(Path.Combine(root, "vendor", "basic.dll"), [| 2uy |])

        let target = Target.admittedHost () |> Helpers.get

        let manifest =
            """[package]
name = "native_test"
kind = "executable"
root = "src"
entry = "src/main.buk"

[unsafe]
reasons = "strict"
raw_ffi = "audited"
raw_ffi_modules = ["Basic.Raw"]

[native.basic]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []

[native.basic.targets."$TARGET"]
order = [{ input = "basic" }]
runtime = [
  { id = "basic-runtime", path = "vendor/basic.dll", destination = "basic.dll", loader = "basic.dll" },
]

[native.basic.targets."$TARGET".inputs.basic]
kind = "import-library"
path = "vendor/basic.lib"
deployment = "packaged"
loader = "basic.dll"
runtime = "basic-runtime"
"""
                .Replace("$TARGET", target.Triple)

        File.WriteAllText(Path.Combine(root, "buk.toml"), manifest)

        let snapshot =
            Loader.load (Path.Combine(root, "buk.toml")) target "debug" "test"
            |> Helpers.get

        Assert.True(snapshot.Manifest.StrictUnsafeReasons)
        Assert.Equal<string list>([ "Basic.Raw" ], snapshot.Manifest.RawFfiModules)
        let native = snapshot.Manifest.NativeDependencies.Head.Targets.Head
        Assert.Equal(ManifestImportLibrary, native.Inputs.Head.Kind)
        Assert.Equal("basic.dll", native.Runtime.Head.Destination)
        Assert.Single(snapshot.NativeInputs) |> ignore
        Assert.Single(snapshot.RuntimePayloads) |> ignore
        Loader.writeLock snapshot |> ignore
        File.WriteAllBytes(Path.Combine(root, "vendor", "basic.lib"), [| 3uy |])

        let changed =
            Loader.load (Path.Combine(root, "buk.toml")) target "debug" "test"
            |> Helpers.get

        Assert.True(Loader.verifyLock changed |> Result.isError)

    [<Fact>]
    member _.``RawFfi authority requires a compiler-signed matching generation receipt``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-ffi-authority-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(root, "vendor")) |> ignore
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let header = Path.Combine(root, "vendor", "basic.h")
        File.Copy(Path.Combine(repository, "tests", "fixtures", "ffi", "basic.h"), header)
        let output = Path.Combine(root, "src", "Basic.buk")
        FfiBindgen.generate header "Basic.Raw" "basic" output |> Helpers.get |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            """[package]
name = "basic_raw"
kind = "library"
root = "src"

[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Basic.Raw"]

[native.basic]
headers = ["vendor/basic.h"]

[native.basic.targets."x86_64-pc-windows-msvc"]
order = [{ input = "kernel32" }]

[native.basic.targets."x86_64-pc-windows-msvc".inputs.kernel32]
kind = "system-library"
name = "Kernel32.lib"
"""
        )

        let snapshot =
            Loader.load (Path.Combine(root, "buk.toml")) (Target.admittedHost () |> Helpers.get) "debug" "test"
            |> Helpers.get

        Assert.True(FfiBindgen.authenticate snapshot)
        File.AppendAllText(output, "// tampered")
        Assert.False(FfiBindgen.authenticate snapshot)

        FfiBindgen.grant snapshot |> Helpers.get |> ignore
        Assert.True(FfiBindgen.authenticate snapshot)

        File.AppendAllText(Path.Combine(root, "buk.toml"), "\n# manifest identity changed\n")

        let changed =
            Loader.load (Path.Combine(root, "buk.toml")) (Target.admittedHost () |> Helpers.get) "debug" "test"
            |> Helpers.get

        Assert.False(FfiBindgen.authenticate changed)

    [<Fact>]
    member _.``Manifest treaty verification authenticates declaration shape and header evidence``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-ffi-treaty-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(root, "vendor")) |> ignore
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let header = Path.Combine(root, "vendor", "basic.h")
        File.Copy(Path.Combine(repository, "tests", "fixtures", "ffi", "basic.h"), header)
        let output = Path.Combine(root, "src", "Basic.buk")
        FfiBindgen.generate header "Basic.Raw" "basic" output |> Helpers.get |> ignore
        File.AppendAllText(output, "export func Marker(): i32 { return 0; }\n")

        let identity =
            File.ReadAllBytes header
            |> ContentHash.ofBytes
            |> ContentHash.value
            |> fun hash -> "sha256:" + hash

        File.WriteAllText(
            Path.Combine(root, "vendor", "basic.treaty.json"),
            $"""{{"schemaVersion":"buk.ffi-treaty.v1","symbol":"add_point","target":"x86_64-pc-windows-msvc","facts":[{{"kind":"parameter-nullability","parameter":0,"value":"nonnull","evidence":{{"kind":"header","anchor":"basic","authority":"clang","identity":"{identity}"}}}},{{"kind":"blocking","value":"nonblocking","evidence":{{"kind":"header","anchor":"basic","authority":"clang","identity":"{identity}"}}}}]}}"""
        )

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            """[package]
name = "basic_raw"
kind = "library"
root = "src"

[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Basic.Raw"]

[native.basic]
headers = ["vendor/basic.h"]
treaties = ["vendor/basic.treaty.json"]

[native.basic.targets."x86_64-pc-windows-msvc"]
order = [{ input = "kernel32" }]

[native.basic.targets."x86_64-pc-windows-msvc".inputs.kernel32]
kind = "system-library"
name = "Kernel32.lib"
"""
        )

        Loader.load manifest (Target.admittedHost () |> Helpers.get) "debug" "test"
        |> Helpers.get
        |> FfiBindgen.grant
        |> Helpers.get
        |> ignore

        let verified = Service.verifyFfiTreaties manifest |> Helpers.get
        Assert.Contains("add_point\tbasic\tNonBlocking\tbasic.treaty.json", verified)

        File.AppendAllText(header, "\n/* evidence changed */\n")

        match Service.verifyFfiTreaties manifest with
        | Error(InfrastructureFailure message) -> Assert.Contains("not authenticated", message)
        | value -> Assert.Fail($"expected forged evidence rejection, got {value}")

    [<Fact>]
    member _.``Projected raw FFI preserves authority and requires its native companion``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let bound =
            "@link(test) module Raw; export extern unsafe func answer(extern(\"c\") unsafe func(C.Int): C.Int callback): C.Int; export func Marker(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindFfiModule context
            |> Helpers.get

        let hir =
            Hir.lower
                { Module = bound
                  Main = bound.Functions.Head }
            |> Hir.verifyLibrary builtins
            |> Helpers.get

        let package = StableKey.create "raw_package" |> Helpers.get
        let nativeKey = StableKey.create "raw_package/native/test" |> Helpers.get
        let native = Projection.nativeCompanion [ nativeKey ]
        let signer, trust = ProjectionAuthority.createEphemeral ()

        let root =
            Path.Combine(Path.GetTempPath(), "buk-ffi-projection-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        let emit path companion =
            Projection.projectModule package "test" builtins bound hir [] None companion
            |> Result.bind (Projection.emit signer path)
            |> Helpers.get
            |> ignore

        let path = Path.Combine(root, "raw.bki")
        emit path (Some native)

        let verified =
            Projection.openBundle path
            |> Result.bind (Projection.authenticate trust package "test")
            |> Result.bind Projection.verify
            |> Helpers.get

        let contract =
            Projection.declarations verified
            |> List.find (fun declaration -> declaration.Name = "answer")

        match contract.Shape with
        | FunctionDeclaration({ Ffi = Some ffi } as callable) ->
            Assert.True(ffi.RawFfiAuthenticated)
            Assert.Equal("test", ffi.NativeDependency)
            Assert.True(callable.UnsafeCallerObligation)

            let callback =
                Projection.declarations verified
                |> List.find (fun declaration -> declaration.DeclarationKey = callable.Parameters.Head.TypeKey)

            match callback.Shape with
            | TypeDeclaration { Kind = CFunctionPointerContract(C, [ parameter ], result) } ->
                Assert.Equal(parameter, result)
            | _ -> Assert.Fail("expected projected C callback type")
        | _ -> Assert.Fail("expected projected FFI contract")

        let hostilePath = Path.Combine(root, "raw-without-native.bki")
        emit hostilePath None

        match
            Projection.openBundle hostilePath
            |> Result.bind (Projection.authenticate trust package "test")
            |> Result.bind Projection.verify
        with
        | Error(VerificationFailed problem) -> Assert.Contains("BKI240", problem)
        | value -> Assert.Fail($"expected missing native companion rejection, got {value}")

    [<Fact>]
    member _.``Generated header compiles and a C caller crosses both ABI directions``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "@link(test) module Main; export extern unsafe func call_identity(): i32; @export(.C) export func Identity(C.Int value): C.Int [noalloc, no_panic, no_trap] { return value; } export func Main(): i32 { unsafe \"C caller uses the generated header and linked Identity symbol\" { return call_identity(); } }"
            |> Helpers.parse
            |> Binding.bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let artifact =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitObject
            |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-c-roundtrip-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let bukObject = Path.Combine(root, "buk.obj")
        let cSource = Path.Combine(root, "caller.c")
        let cObject = Path.Combine(root, "caller.obj")
        let header = Path.Combine(root, "main.h")
        let executable = Path.Combine(root, "roundtrip.exe")
        File.WriteAllBytes(bukObject, artifact.ObjectBytes)
        File.WriteAllText(header, FfiHeader.generate program.Module |> Helpers.get)
        File.WriteAllText(cSource, "#include \"main.h\"\nint call_identity(void) { return Identity(42); }\n")

        let run tool arguments =
            let start =
                ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.True(child.ExitCode = 0, error)

        run (Helpers.executableOnPath "clang.exe") [ "--target=x86_64-pc-windows-msvc"; "-c"; cSource; "-o"; cObject ]

        let plan =
            LinkPlan.createMany
                (Target.admittedHost () |> Helpers.get)
                (Helpers.executableOnPath "lld-link.exe")
                [ bukObject; cObject ]
                executable
                false
            |> LinkPlan.verify
            |> Helpers.get
            |> LinkPlan.value

        run plan.LinkerPath plan.Arguments

        use childProcess =
            Process.Start(ProcessStartInfo(executable, UseShellExecute = false))

        childProcess.WaitForExit()
        Assert.Equal(42, childProcess.ExitCode)

    [<Fact>]
    member _.``Native C aggregate return parameter and out storage share the verified ABI plan``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "@link(test) module Main; @repr(C) struct Pair { i32 Left; i32 Right; } @repr(C) struct Triple { i32 First; i32 Second; i32 Third; } @repr(C) unsafe union Number { Integer(i64), Real(C.Double) } @repr(C, packed: 1) struct PackedValue { C.Char Tag; i32 Value; } @repr(C) struct Nested { Pair Inner; C.Long Tail; } export extern unsafe func make_pair(): Pair; export extern unsafe func sum_pair(Pair value): i32; export extern unsafe func make_triple(): Triple; export extern unsafe func sum_triple(Triple value): i32; export extern unsafe func fill_value(Out[i32] output): i32; export extern unsafe func check_scalars(C.Long long_value, C.Size size_value, C.Float float_value, C.Double double_value): i32; export extern unsafe func long_value(): C.Long; export extern unsafe func size_value(): C.Size; export extern unsafe func float_value(): C.Float; export extern unsafe func double_value(): C.Double; export extern unsafe func null_value(): NullableMutPtr[i32]; export extern unsafe func check_null(NullableMutPtr[i32] value): i32; export extern unsafe func make_number(): Number; export extern unsafe func check_number(Number value): i32; export extern unsafe func make_packed(): PackedValue; export extern unsafe func check_packed(PackedValue value): i32; export extern unsafe func make_nested(): Nested; export extern unsafe func check_nested(Nested value): i32; export extern unsafe func owner_open(): C.Size; export extern unsafe func owner_close(C.Size value): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func owner_close_count(): i32; @move_only @must_drop opaque ForeignOwner: C.Size { func Open(): ForeignOwner { unsafe \"the native function returns one owned test handle\" { return ForeignOwner { Value: owner_open() }; } } unsafe func Detach(take self): C.Size [noalloc, no_panic, no_trap] { return self.Value; } @cleanup func Close(take self) { unsafe \"the owner uniquely holds the native test handle\" { owner_close(self.Value); } } } func ExerciseOwner() { use owner = ForeignOwner.Open(); } func ExerciseDetach(): C.Size { use owner = ForeignOwner.Open(); return unsafe \"ownership transfers permanently to the foreign test library\" { take owner.Detach() }; } export func Main(): i32 { ExerciseOwner(); let detached = ExerciseDetach(); unsafe \"compiled C definitions match the authenticated declarations and initialize output\" { let pair = make_pair(); let triple = make_triple(); let output = Out[i32].Create(); fill_value(output); let scalars = check_scalars(long_value(), size_value(), float_value(), double_value()); let nullable = check_null(null_value()); let number = check_number(make_number()); let packed = check_packed(make_packed()); let nested = check_nested(make_nested()); return sum_pair(pair) + sum_triple(triple) + output.Take() - 22 + scalars + nullable + number + packed + nested + owner_close_count() - 43; } }"
            |> Helpers.parse
            |> Binding.bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let artifact =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitObject
            |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-c-shapes-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let bukObject = Path.Combine(root, "buk.obj")
        let cSource = Path.Combine(root, "shapes.c")
        let cObject = Path.Combine(root, "shapes.obj")
        let executable = Path.Combine(root, "shapes.exe")
        File.WriteAllBytes(bukObject, artifact.ObjectBytes)

        File.WriteAllText(
            cSource,
            "#include <stddef.h>\nstruct Pair { int Left; int Right; };\nstruct Triple { int First; int Second; int Third; };\nunion Number { long long Integer; double Real; };\n#pragma pack(push, 1)\nstruct PackedValue { char Tag; int Value; };\n#pragma pack(pop)\nstruct Nested { struct Pair Inner; long Tail; };\nstatic int closes;\nstruct Pair make_pair(void) { struct Pair value = {10, 12}; return value; }\nint sum_pair(struct Pair value) { return value.Left + value.Right; }\nstruct Triple make_triple(void) { struct Triple value = {5, 7, 10}; return value; }\nint sum_triple(struct Triple value) { return value.First + value.Second + value.Third; }\nint fill_value(int *output) { *output = 20; return 0; }\nlong long_value(void) { return 17; }\nsize_t size_value(void) { return 23; }\nfloat float_value(void) { return 1.5f; }\ndouble double_value(void) { return 2.5; }\nint check_scalars(long a, size_t b, float c, double d) { return a == 17 && b == 23 && c == 1.5f && d == 2.5 ? 7 : 0; }\nint *null_value(void) { return 0; }\nint check_null(int *value) { return value == 0 ? 5 : 0; }\nunion Number make_number(void) { union Number value; value.Integer = 99; return value; }\nint check_number(union Number value) { return value.Integer == 99 ? 9 : 0; }\nstruct PackedValue make_packed(void) { struct PackedValue value = {3, 101}; return value; }\nint check_packed(struct PackedValue value) { return value.Tag == 3 && value.Value == 101 ? 11 : 0; }\nstruct Nested make_nested(void) { struct Nested value = {{4, 6}, 8}; return value; }\nint check_nested(struct Nested value) { return value.Inner.Left == 4 && value.Inner.Right == 6 && value.Tail == 8 ? 10 : 0; }\nsize_t owner_open(void) { return 1; }\nvoid owner_close(size_t value) { if (value == 1) ++closes; }\nint owner_close_count(void) { return closes; }\n"
        )

        let run tool arguments =
            let start =
                ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.True(child.ExitCode = 0, error)

        run (Helpers.executableOnPath "clang.exe") [ "--target=x86_64-pc-windows-msvc"; "-c"; cSource; "-o"; cObject ]

        LinkPlan.createMany
            (Target.admittedHost () |> Helpers.get)
            (Helpers.executableOnPath "lld-link.exe")
            [ bukObject; cObject ]
            executable
            false
        |> LinkPlan.verify
        |> Helpers.get
        |> LinkPlan.value
        |> fun plan -> run plan.LinkerPath plan.Arguments

        use childProcess =
            Process.Start(ProcessStartInfo(executable, UseShellExecute = false))

        childProcess.WaitForExit()
        Assert.Equal(42, childProcess.ExitCode)

    [<Fact>]
    member _.``C callers receive direct and indirect exported aggregates through generated headers``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "@link(test) module Main; @repr(C) export struct Pair { i32 Left; i32 Right; } @repr(C) export struct Triple { i32 First; i32 Second; i32 Third; } export extern unsafe func call_exports(): i32; @export(.C) export func MakePair(): Pair [noalloc, no_panic, no_trap] { return Pair { Left: 10, Right: 12 }; } @export(.C) export func MakeTriple(): Triple [noalloc, no_panic, no_trap] { return Triple { First: 5, Second: 7, Third: 10 }; } @export(.C) export func FirstOfTriple(Triple value): i32 [noalloc, no_panic, no_trap] { return value.First; } export func Main(): i32 { unsafe \"the generated header fixes both aggregate export signatures\" { return call_exports(); } }"
            |> Helpers.parse
            |> Binding.bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let artifact =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitObject
            |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-c-export-shapes-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let bukObject = Path.Combine(root, "buk.obj")
        let header = Path.Combine(root, "main.h")
        let cSource = Path.Combine(root, "caller.c")
        let cObject = Path.Combine(root, "caller.obj")
        let executable = Path.Combine(root, "exports.exe")
        File.WriteAllBytes(bukObject, artifact.ObjectBytes)
        File.WriteAllText(header, FfiHeader.generate program.Module |> Helpers.get)

        File.WriteAllText(
            cSource,
            "#include \"main.h\"\nint call_exports(void) { Pair pair = MakePair(); Triple triple = MakeTriple(); return pair.Left + pair.Right + triple.First + triple.Second + triple.Third + FirstOfTriple(triple) - 7; }\n"
        )

        let run tool arguments =
            let start =
                ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.True(child.ExitCode = 0, error)

        run (Helpers.executableOnPath "clang.exe") [ "--target=x86_64-pc-windows-msvc"; "-c"; cSource; "-o"; cObject ]

        LinkPlan.createMany
            (Target.admittedHost () |> Helpers.get)
            (Helpers.executableOnPath "lld-link.exe")
            [ bukObject; cObject ]
            executable
            false
        |> LinkPlan.verify
        |> Helpers.get
        |> LinkPlan.value
        |> fun plan -> run plan.LinkerPath plan.Arguments

        use childProcess =
            Process.Start(ProcessStartInfo(executable, UseShellExecute = false))

        childProcess.WaitForExit()
        Assert.True(childProcess.ExitCode = 42, artifact.LlvmText)

    [<Fact>]
    member _.``Native C invokes an exact capture-free Buk callback``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "@link(test) module Main; export extern unsafe func invoke_callback(extern(\"c\") unsafe func(i32): i32 callback, i32 value): i32; @export(.C) export func Identity(i32 value): i32 [noalloc, no_panic, no_trap] { return value; } export func Main(): i32 { unsafe \"the callback is capture-free and C invokes it synchronously\" { let callback: extern(\"c\") unsafe func(i32): i32 = Identity; return invoke_callback(callback, 42); } }"
            |> Helpers.parse
            |> Binding.bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        Assert.Contains(program.Module.UnsafeOperations, fun operation -> operation.Category = ExternCallback)

        let artifact =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitObject
            |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-c-callback-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let bukObject = Path.Combine(root, "buk.obj")
        let cSource = Path.Combine(root, "callback.c")
        let cObject = Path.Combine(root, "callback.obj")
        let executable = Path.Combine(root, "callback.exe")
        File.WriteAllBytes(bukObject, artifact.ObjectBytes)
        File.WriteAllText(cSource, "int invoke_callback(int (*callback)(int), int value) { return callback(value); }\n")

        let run tool arguments =
            let start =
                ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.True(child.ExitCode = 0, error)

        run (Helpers.executableOnPath "clang.exe") [ "--target=x86_64-pc-windows-msvc"; "-c"; cSource; "-o"; cObject ]

        LinkPlan.createMany
            (Target.admittedHost () |> Helpers.get)
            (Helpers.executableOnPath "lld-link.exe")
            [ bukObject; cObject ]
            executable
            false
        |> LinkPlan.verify
        |> Helpers.get
        |> LinkPlan.value
        |> fun plan -> run plan.LinkerPath plan.Arguments

        use child = Process.Start(ProcessStartInfo(executable, UseShellExecute = false))
        child.WaitForExit()
        Assert.True(child.ExitCode = 42, artifact.LlvmText)

    [<Fact>]
    member _.``C callback acquisition is reasoned unsafe and signature exact``() =
        let outside =
            "@link(test) module Main; export extern unsafe func Accept(extern(\"c\") unsafe func(i32): i32 callback): i32; @export(.C) export func Identity(i32 value): i32 [noalloc, no_panic, no_trap] { return value; } export func Main(): i32 { let callback: extern(\"c\") unsafe func(i32): i32 = Identity; return 0; }"
            |> Helpers.parse
            |> Binding.bindFfiModule (Helpers.semanticContext ())

        match outside with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM257")
        | Ok _ -> Assert.Fail("expected unsafe callback acquisition rejection")

        let mismatch =
            "@link(test) module Main; export extern unsafe func Accept(extern(\"c\") unsafe func(i32): i32 callback): i32; export func Identity(i32 value): i32 [noalloc, no_panic, no_trap] { return value; } export func Main(): i32 { unsafe \"the callback target is deliberately checked against the exact C signature\" { let callback: extern(\"c\") unsafe func(i32): i32 = Identity; return 0; } }"
            |> Helpers.parse
            |> Binding.bindFfiModule (Helpers.semanticContext ())

        match mismatch with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM261")
        | Ok _ -> Assert.Fail("expected callback signature rejection")

    [<Fact>]
    member _.``Authenticated source-free raw to wrapper to application chain builds``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-ffi-chain-" + Guid.NewGuid().ToString("N"))

        let rawRoot = Path.Combine(root, "raw")
        let safeRoot = Path.Combine(root, "safe")
        let appRoot = Path.Combine(root, "app")

        for directory in [ rawRoot; safeRoot; appRoot ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(rawRoot, "src", "main.buk"),
            "@link(kernel32) module Basic.Raw; export extern unsafe func GetCurrentProcessId(): C.UInt; export func Marker(): i32 { return 0; }"
        )

        File.WriteAllText(
            Path.Combine(rawRoot, "buk.toml"),
            """[package]
name = "raw_pkg"
kind = "library"
root = "src"

[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Basic.Raw"]

[native.kernel32]

[native.kernel32.targets."x86_64-pc-windows-msvc"]
order = [{ input = "kernel32" }]

[native.kernel32.targets."x86_64-pc-windows-msvc".inputs.kernel32]
kind = "system-library"
name = "Kernel32.lib"
"""
        )

        File.WriteAllText(
            Path.Combine(safeRoot, "src", "main.buk"),
            "module Basic.Safe; import Basic.Raw.{GetCurrentProcessId}; export func ProcessId(): C.UInt { unsafe \"Windows process API is linked by the authenticated raw package\" { return GetCurrentProcessId(); } }"
        )

        File.WriteAllText(
            Path.Combine(safeRoot, "buk.toml"),
            $"""[package]
name = "safe_pkg"
kind = "library"
root = "src"

[dependencies]
raw = {{ path = "../raw" }}

[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Basic.Safe"]
"""
        )

        File.WriteAllText(
            Path.Combine(appRoot, "src", "main.buk"),
            "module Main; import Basic.Safe.{ProcessId}; export func Main(): i32 { ProcessId(); return 0; }"
        )

        File.WriteAllText(
            Path.Combine(appRoot, "buk.toml"),
            $"""[package]
name = "ffi_app"
kind = "executable"
root = "src"
entry = "src/main.buk"

[dependencies]
safe = {{ path = "../safe" }}
"""
        )

        let target = Target.admittedHost () |> Helpers.get

        for manifest in [ Path.Combine(rawRoot, "buk.toml"); Path.Combine(safeRoot, "buk.toml") ] do
            Loader.load manifest target "debug" "test"
            |> Helpers.get
            |> FfiBindgen.grant
            |> Helpers.get
            |> ignore

        let artifact =
            Service.build (Path.Combine(appRoot, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        use childProcess =
            Process.Start(ProcessStartInfo(artifact.ExecutablePath, UseShellExecute = false))

        childProcess.WaitForExit()
        Assert.Equal(0, childProcess.ExitCode)
