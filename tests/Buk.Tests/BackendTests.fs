namespace Buk.Tests

open System
open System.IO
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

type BackendTests() =
    [<Fact; Trait("Category", "LLVM"); Trait("Category", "Native")>]
    member _.``failure ABI keeps success and failure tags stable``() =
        let source =
            "module Main; func Answer(): i32 fails i32 { return 42; } func Checked(i32 value): i32 fails i32 { return value + 1; } export func Main(): i32 { return Answer() catch { _ => 0, }; }"

        let mir = Helpers.codegenReadySource source
        let unit = Abi.plan Helpers.target mir |> Helpers.get

        let failing =
            unit.Abi.FunctionExits |> List.filter (fun exit -> exit.FailureType.IsSome)

        Assert.All(
            failing,
            fun exit ->
                Assert.Equal(0uy, exit.SuccessTag)
                Assert.Equal(Some 1uy, exit.FailureTag)
        )

        let panicking = failing |> List.find _.MayPanic
        Assert.Equal(Some 2uy, panicking.PanicTag)

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "LLVM"); Trait("Category", "Native")>]
    member _.``zero sized aggregates emit without unproved pointer attributes``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Empty() { return; } func Value(Unit value): i32 { return 42; } export func Main(): i32 { return Value(Empty()); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.DoesNotContain("noalias", artifact.LlvmText, StringComparison.OrdinalIgnoreCase)
        Assert.DoesNotContain("nonnull", artifact.LlvmText, StringComparison.OrdinalIgnoreCase)
        Assert.DoesNotContain("dereferenceable", artifact.LlvmText, StringComparison.OrdinalIgnoreCase)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``layout plan owns aggregate offsets consumed by LLVM``() =
        let mir =
            Helpers.codegenReadySource
                "module Main; struct Padded { bool Flag; i32 Value; } export func Main(): i32 { let value = Padded { Flag: true, Value: 42 }; if value.Flag { return value.Value; } return 0; }"

        let unit = Abi.plan Helpers.target mir |> Helpers.get
        let layout = unit.Layout.Types |> List.exactlyOne
        Assert.Equal(8, layout.Size)
        Assert.Equal(4, layout.Alignment)
        Assert.Equal<int list>([ 0; 4 ], layout.Fields |> List.map _.Offset)
        Assert.True(Backend.render unit |> Result.isOk)

        let forgedLayout =
            { layout with
                Fields = { layout.Fields.Head with Offset = 1 } :: layout.Fields.Tail }

        let forged =
            { unit with
                Layout =
                    { unit.Layout with
                        Types = [ forgedLayout ] } }

        Assert.True(Backend.render forged |> Result.isError)

        let captured = unit.Layout.CapturedCapabilities |> List.exactlyOne

        let forgedCaptured =
            { unit with
                Layout =
                    { unit.Layout with
                        CapturedCapabilities = [ { captured with Size = 8 } ] } }

        Assert.True(Backend.render forgedCaptured |> Result.isError)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``LLVM verifies and emits object from CodegenReady``() =
        let unit = Abi.plan Helpers.target (Helpers.codegenReady 42) |> Helpers.get

        let artifact = Backend.emitObject unit |> Helpers.get

        Assert.NotEmpty artifact.ObjectBytes
        Assert.Contains("ret i32", artifact.LlvmText)

    [<Fact; Trait("Category", "LLVM"); Trait("Category", "Native")>]
    member _.``captured allocator operations authenticate and dispatch through provider tables``() =
        let source =
            "module Main; func Run(in: Allocator storage): i32 fails AllocError { use owner = Shared[i32].Create(42); var values = List[i32].Create(1); values.Reserve(1); owner.Release(); return 42; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let unit =
            Abi.plan Helpers.target (Helpers.codegenReadySource source) |> Helpers.get

        let text = Backend.render unit |> Helpers.get

        for operation in [ "allocate"; "list_reserve"; "reclaim"; "shared_release_implicit_weak" ] do
            Assert.Contains($"{operation}_allocator_provider_present", text)
            Assert.Contains($"{operation}_allocator_context_valid", text)
            Assert.Contains($"{operation}_allocator_rejected", text)
            Assert.Contains($"{operation}_allocator_abi_matches", text)
            Assert.Contains($"{operation}_allocator_operation", text)

        Assert.Contains("call void @llvm.trap", text)
        Assert.Contains("reclaim_reclaim_failed", text)
        Assert.DoesNotContain("allocator_provider_valid", text)

    [<Theory; Trait("Category", "LLVM")>]
    [<InlineData("C.Long", 4, 8)>]
    [<InlineData("C.ULong", 4, 8)>]
    [<InlineData("C.WChar", 2, 4)>]
    member _.``owning allocation uses the selected target C scalar width``
        (scalar: string, windowsBytes: int, linuxBytes: int)
        =
        let source =
            $"module Main; func Allocate(in: Allocator storage): i32 fails AllocError {{ var values = List[{scalar}].Create(1); return 42; }} export func Main(in: Allocator storage): i32 {{ return Allocate(in: storage) catch {{ _ => 0, }}; }}"

        let ready = Helpers.codegenReadySource source

        let allocationBytes target =
            let llvm = ready |> Abi.plan target |> Helpers.get |> Backend.render |> Helpers.get

            llvm.Split('\n')
            |> Array.find (fun line -> line.Contains("%allocate_backing = call", StringComparison.Ordinal))

        let windowsTarget: TargetIdentity =
            { Triple = "x86_64-pc-windows-msvc"
              DataLayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
              LinkerKind = "lld-link" }

        let linuxTarget: TargetIdentity =
            { Triple = "x86_64-unknown-linux-gnu"
              DataLayout = "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
              LinkerKind = "clang" }

        Assert.Contains($"i64 {windowsBytes}", allocationBytes windowsTarget)
        Assert.Contains($"i64 {linuxBytes}", allocationBytes linuxTarget)

    [<Theory; Trait("Category", "LLVM"); Trait("Category", "Async")>]
    [<InlineData("C.Int", 4, 4)>]
    [<InlineData("C.Long", 4, 8)>]
    [<InlineData("C.WChar", 2, 4)>]
    member _.``retained C scalars use target layout in async frames``
        (scalar: string, windowsBytes: int, linuxBytes: int)
        =
        let source =
            $"module Main; interface Waiter {{ func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; }} func Pause({scalar} value, erased Waiter waiter): {scalar} {{ let resumed = await waiter.Wait(); resumed; return value; }} export func Main(): i32 {{ return 42; }}"

        let ready = Helpers.codegenReadySource source
        let body = Pipeline.value ready
        let builtins = Pipeline.builtins ready

        let scalarType =
            match scalar with
            | "C.Int" -> builtins.CInt
            | "C.Long" -> builtins.CLong
            | "C.WChar" -> builtins.CWChar
            | _ -> failwith "unexpected scalar"

        let pause =
            body.Functions
            |> List.find (fun function' -> function'.Parameters |> List.exists (_.Type >> (=) scalarType))

        let scalarLocal =
            pause.Parameters |> List.find (_.Type >> (=) scalarType) |> _.LocalId

        let retainedBytes target =
            let unit = Abi.plan target ready |> Helpers.get

            unit.Runtime.AsyncFunctions[pause.FunctionId].Fields
            |> List.find (fun field -> field.Role = RetainedLocal scalarLocal)
            |> _.Field.Size

        let windowsTarget: TargetIdentity =
            { Triple = "x86_64-pc-windows-msvc"
              DataLayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
              LinkerKind = "lld-link" }

        let linuxTarget: TargetIdentity =
            { Triple = "x86_64-unknown-linux-gnu"
              DataLayout = "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
              LinkerKind = "clang" }

        Assert.Equal(windowsBytes, retainedBytes windowsTarget)
        Assert.Equal(linuxBytes, retainedBytes linuxTarget)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``aggregate layouts reject admitted-range overflow``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; struct Huge { [u8; 1500000000] First; [u8; 1500000000] Second; } export func Main(): i32 { return 42; }"

        match Abi.plan Helpers.target ready with
        | Error problem -> Assert.Contains("ABI008", problem)
        | Ok _ -> failwith "overflowing aggregate layout was admitted"

    [<Fact; Trait("Category", "LLVM")>]
    member _.``fixed array byte multiplication rejects before logical admission``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; struct Huge { [i64; 268435456] Values; } export func Main(): i32 { return 42; }"

        match Abi.plan Helpers.target ready with
        | Error problem -> Assert.Contains("ABI008 fixed-array", problem)
        | Ok _ -> failwith "overflowing array stride multiplication was admitted"

    [<Theory; Trait("Category", "LLVM")>]
    [<InlineData(15, true)>]
    [<InlineData(16, false)>]
    member _.``layout request logical budget counts shared inline fields``(count: int, admitted: bool) =
        let definitions =
            [ for index in 1..count -> $"struct Group{index} {{ [u8; 65536] Values; }}" ]
            |> String.concat " "

        let ready =
            Helpers.codegenReadySource $"module Main; {definitions} export func Main(): i32 {{ return 42; }}"

        match Abi.plan Helpers.target ready with
        | Ok plan -> Assert.True(admitted && Abi.verify plan)
        | Error problem ->
            Assert.False(admitted)
            Assert.Contains("ABI011", problem)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``storage-owner nesting is iteratively bounded``() =
        let wrappers =
            [ yield "struct Wrapper0 { List[i32] Value; }"
              for index in 1..256 do
                  yield $"struct Wrapper{index} {{ Wrapper{index - 1} Value; }}" ]
            |> String.concat " "

        let ready =
            Helpers.codegenReadySource $"module Main; {wrappers} export func Main(): i32 {{ return 42; }}"

        match Abi.plan Helpers.target ready with
        | Error problem -> Assert.Contains("ABI024", problem)
        | Ok _ -> failwith "unbounded storage-owner nesting was admitted"

    [<Fact; Trait("Category", "LLVM"); Trait("Category", "Architecture")>]
    member _.``diamond cleanup emission is globally bounded``() =
        let wrappers =
            [ yield "struct Leaf { List[i32] Value; }"
              for index in 1..15 do
                  yield $"struct Node{index} {{ Node{index - 1} Left; Node{index - 1} Right; }}" ]
            |> String.concat " "
            |> fun declarations -> declarations.Replace("Node0", "Leaf")

        let source =
            $"module Main; {wrappers} func Drop(take Shared[Node15] value) {{ value.Release(); return; }} export func Main(): i32 {{ return 42; }}"

        let unit =
            Helpers.codegenReadySource source |> Abi.plan Helpers.target |> Helpers.get

        // This failure is raised by cleanup emission after a native context/module
        // exists. Repetition then exercises another context with unrelated facts.
        for _ in 1..3 do
            match Backend.render unit with
            | Error problem ->
                Assert.Contains("LLVM002 invariant:", problem)
                Assert.Contains("LLVM003", problem)
            | Ok _ -> failwith "exponential cleanup emission was admitted"

            let unrelated =
                Helpers.codegenReadySource "module Main; export func Main(): i32 { return 17; }"
                |> Abi.plan Helpers.target
                |> Helpers.get

            Backend.render unrelated |> Helpers.get |> ignore

    [<Fact; Trait("Category", "LLVM")>]
    member _.``ABI target policy fails closed``() =
        let unsupported =
            { Helpers.target with
                Triple = "unsupported" }

        Assert.True(Abi.plan unsupported (Helpers.codegenReady 42) |> Result.isError)

        let wrongLayout =
            { Helpers.target with
                DataLayout = "wrong" }

        Assert.True(Abi.plan wrongLayout (Helpers.codegenReady 42) |> Result.isError)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``backend rejects forged ABI before LLVM emission``() =
        let unit = Abi.plan Helpers.target (Helpers.codegenReady 42) |> Helpers.get

        let forged =
            { unit with
                Abi = { unit.Abi with ReturnType = "i64" } }

        match Backend.render forged with
        | Error message -> Assert.StartsWith("LLVM001", message)
        | Ok _ -> failwith "forged ABI reached LLVM emission"

        let startup = unit.Abi.ProcessArguments

        for forgedStartup in
            [ { startup with
                  CountSymbol = "forged_count" }
              { startup with
                  ValuesSymbol = "forged_values" }
              { startup with
                  LengthSymbol = "forged_length" }
              { startup with
                  LengthBits = startup.LengthBits + 1 }
              { startup with
                  FailureExitCode = startup.FailureExitCode + 1 } ] do
            match
                Backend.render
                    { unit with
                        Abi =
                            { unit.Abi with
                                ProcessArguments = forgedStartup } }
            with
            | Error message -> Assert.StartsWith("LLVM001", message)
            | Ok _ -> failwith "forged startup ABI reached LLVM emission"

        match
            Backend.render
                { unit with
                    Abi =
                        { unit.Abi with
                            ProcessExitSymbol = Some "forged_exit" } }
        with
        | Error message -> Assert.StartsWith("LLVM001", message)
        | Ok _ -> failwith "forged process termination reached LLVM emission"

        let cleanup = unit.Layout.Cleanup
        let functionId = (Pipeline.value unit.Mir).Functions.Head.FunctionId

        for forgedCleanup in
            [ { cleanup with
                  Targets = Map.add unit.Builtins.I32 functionId cleanup.Targets }
              { cleanup with
                  StorageTypes = Set.add unit.Builtins.I32 cleanup.StorageTypes }
              { cleanup with
                  DischargeTypes = Set.add unit.Builtins.I32 cleanup.DischargeTypes } ] do
            let candidate =
                { unit with
                    Layout =
                        { unit.Layout with
                            Cleanup = forgedCleanup } }

            Assert.True(Abi.admit candidate |> Option.isNone)

            match Backend.render candidate with
            | Error message -> Assert.StartsWith("LLVM001", message)
            | Ok _ -> failwith "forged cleanup dependency facts reached LLVM emission"

    [<Fact; Trait("Category", "LLVM")>]
    member _.``backend rejects mutated scalar and foreign physical plans``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @repr(C) struct Triple { i32 First; i32 Second; i32 Third; } @export(.C) export func MakeTriple(): Triple [noalloc, no_panic, no_trap] { return Triple { First: 5, Second: 7, Third: 10 }; } export func Main(): i32 { return 42; }"

        let unit = Abi.plan Helpers.target ready |> Helpers.get
        Assert.True(Abi.verify unit)
        Backend.render unit |> Helpers.get |> ignore

        let reject candidate =
            Assert.False(Abi.verify candidate)

            match Backend.render candidate with
            | Error message -> Assert.StartsWith("LLVM001", message)
            | Ok _ -> failwith "mutated physical facts reached LLVM emission"

        let system = unit.Layout.SystemAllocator

        let wrongCalls =
            match system.CallShape with
            | ProcessHeapCalls -> CAllocatorCalls
            | CAllocatorCalls -> ProcessHeapCalls

        reject
            { unit with
                Layout =
                    { unit.Layout with
                        SystemAllocator = { system with CallShape = wrongCalls } } }

        let typeId, scalar = unit.Layout.CScalarLayouts.Head

        for scalars in
            [ unit.Layout.CScalarLayouts.Tail
              (typeId, { scalar with CSize = scalar.CSize + 1 })
              :: unit.Layout.CScalarLayouts.Tail
              (typeId,
               { scalar with
                   CAlignment = scalar.CAlignment + 1 })
              :: unit.Layout.CScalarLayouts.Tail
              (unit.Builtins.Unit, scalar) :: unit.Layout.CScalarLayouts.Tail ] do
            reject
                { unit with
                    Layout =
                        { unit.Layout with
                            CScalarLayouts = scalars } }

        let carrier = Assert.Single unit.Abi.ForeignTypes

        for carriers in
            [ []
              [ { carrier with
                    Representation = ForeignIntegerLanes [ 0u ] } ]
              [ { carrier with
                    Representation = ForeignIntegerLanes [ 64u; 31u ] } ]
              [ { carrier with
                    TypeId = unit.Builtins.Unit } ]
              [ carrier; carrier ] ] do
            reject
                { unit with
                    Abi =
                        { unit.Abi with
                            ForeignTypes = carriers } }

        // The producer owns target differences even when tests run on one host.
        for triple, expected, longBytes, wideBytes in
            [ "x86_64-pc-windows-msvc", ForeignIndirect, 4, 2
              "x86_64-unknown-linux-gnu", ForeignIntegerLanes [ 64u; 32u ], 8, 4 ] do
            let target = Target.resolve triple |> Helpers.get
            let planned = Abi.plan target ready |> Helpers.get
            Assert.Equal(expected, (Assert.Single planned.Abi.ForeignTypes).Representation)
            let scalars = Map.ofList planned.Layout.CScalarLayouts
            Assert.Equal(longBytes, scalars[planned.Builtins.CLong].CSize)
            Assert.Equal(longBytes, scalars[planned.Builtins.CULong].CSize)
            Assert.Equal(wideBytes, scalars[planned.Builtins.CWChar].CSize)

            Assert.Equal(
                (if triple = "x86_64-pc-windows-msvc" then
                     ProcessHeapCalls
                 else
                     CAllocatorCalls),
                planned.Layout.SystemAllocator.CallShape
            )

    [<Fact; Trait("Category", "LLVM")>]
    member _.``atomic Bool byte representation is authenticated before LLVM``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; export func Main(): i32 { let flag = Atomic[bool].Create(true); return 42; }"

        let unit = Abi.plan Helpers.target ready |> Helpers.get

        let atomic =
            unit.Layout.Types
            |> List.find (fun layout -> layout.Representation = PlannedByteAggregate)

        Assert.Equal(1, atomic.Size)
        Assert.Equal(1, atomic.Alignment)
        Assert.Equal<TypeId list>([ unit.Builtins.Bool ], atomic.Elements)
        Backend.render unit |> Helpers.get |> ignore

        let forged =
            { unit with
                Layout =
                    { unit.Layout with
                        Types =
                            unit.Layout.Types
                            |> List.map (fun layout ->
                                if layout.TypeId = atomic.TypeId then
                                    { layout with
                                        Representation = PlannedAggregate }
                                else
                                    layout) } }

        Assert.True(Abi.admit forged |> Option.isNone)

        match Backend.render forged with
        | Error message -> Assert.StartsWith("LLVM001", message)
        | Ok _ -> failwith "forged atomic physical representation reached LLVM emission"

    [<Fact; Trait("Category", "LLVM")>]
    member _.``link plan rejects argument mutation and missing object``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-link-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let objectPath = Path.Combine(root, "main.obj")
        File.WriteAllBytes(objectPath, [| 0uy |])

        let linker =
            Helpers.executableOnPath (
                if OperatingSystem.IsWindows() then
                    "lld-link.exe"
                else
                    "clang"
            )

        let plan =
            Buk.Compiler.Service.createLinkPlan Helpers.target linker objectPath (Path.Combine(root, "main.exe"))

        Assert.True(Buk.Compiler.Service.verifyLinkPlan plan |> Result.isOk)

        Assert.True(
            Buk.Compiler.Service.verifyLinkPlan { plan with Arguments = [] }
            |> Result.isError
        )

        Assert.True(
            Buk.Compiler.Service.verifyLinkPlan { plan with OutputPath = "." }
            |> Result.isError
        )

        File.Delete objectPath
        Assert.True(Buk.Compiler.Service.verifyLinkPlan plan |> Result.isError)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``resolved link observations preserve SDK occurrences and reject changed hashes``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-resolved-link-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let target = Target.resolve "x86_64-pc-windows-msvc" |> Helpers.get
            let linker = Path.Combine(root, "lld-link.exe")
            let objectPath = Path.Combine(root, "main.obj")
            let library = Path.Combine(root, "sample.lib")

            for path in [ linker; objectPath; library ] do
                File.WriteAllBytes(path, [| 1uy |])

            let identity = File.ReadAllBytes library |> ContentHash.ofBytes

            let input: NativeLinkInput =
                { Dependency = "test"
                  Id = "sdk"
                  Kind = SystemLibrary
                  Path = None
                  SdkName = Some "sample.lib"
                  Identity = identity }

            let occurrence =
                { InputId = "sdk"
                  SdkName = "sample.lib"
                  Path = Some library
                  Identity = Some identity }

            let resolved =
                { SystemLibraryPaths = []
                  SystemLibraryHashes = []
                  SdkLibraries = [ occurrence; occurrence; occurrence ] }

            let plan =
                LinkPlan.createManyWithNative
                    resolved
                    target
                    linker
                    [ objectPath ]
                    (Path.Combine(root, "main.exe"))
                    [ input ]
                    [ NativeInput "sdk"; NativeGroup [ "sdk" ]; NativeWholeArchive "sdk" ]
                    { Payloads = [] }
                |> Helpers.get

            Assert.Equal<string list>([ library; library; "/wholearchive:" + library ], plan.Arguments |> List.skip 8)
            Assert.True(LinkPlan.verify resolved plan |> Result.isOk)
            Assert.True(LinkPlan.verify resolved { plan with SdkLibraries = [] } |> Result.isError)

            let wrong =
                { occurrence with
                    Identity = Some(ContentHash.ofBytes [| 2uy |]) }

            Assert.True(
                LinkPlan.verify
                    resolved
                    { plan with
                        SdkLibraries = [ wrong; occurrence; occurrence ] }
                |> Result.isError
            )

            File.WriteAllBytes(library, [| 3uy |])
            Assert.True(LinkPlan.verify resolved plan |> Result.isError)
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "LLVM")>]
    member _.``resolved Linux link keeps symbolic libraries and group order``() =
        let target = Target.resolve "x86_64-unknown-linux-gnu" |> Helpers.get

        let input: NativeLinkInput =
            { Dependency = "test"
              Id = "system"
              Kind = SystemLibrary
              Path = None
              SdkName = Some "pthread"
              Identity = ContentHash.ofString "system" }

        let resolved =
            { SystemLibraryPaths = []
              SystemLibraryHashes = []
              SdkLibraries = [] }

        let root = Path.GetTempPath()

        let plan =
            LinkPlan.createManyWithNative
                resolved
                target
                (Path.Combine(root, "clang"))
                [ Path.Combine(root, "main.o") ]
                (Path.Combine(root, "main"))
                [ input ]
                [ NativeInput "system"; NativeGroup [ "system" ]; NativeWholeArchive "system" ]
                { Payloads = [] }
            |> Helpers.get

        Assert.Equal<string list>(
            [ "-lpthread"
              "-Wl,--start-group"
              "-lpthread"
              "-Wl,--end-group"
              "-Wl,--whole-archive"
              "-lpthread"
              "-Wl,--no-whole-archive" ],
            plan.Arguments |> List.skip 4
        )

        Assert.Empty plan.SdkLibraries



type SemanticClosureTests() =
    let kernelSource () =
        Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib", "Std.Kernel", "src", "kernel.buk")
        |> File.ReadAllText

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``interface boundary keywords remain lossless typed syntax``() =
        let tree =
            Helpers.parse
                "module Main; interface Reader { func Read(self): i32; } func Static(): opaque Reader { panic; } func Dynamic(erased Reader reader): i32 { return 0; } export func Main(): i32 { return 42; }"

        Assert.Empty tree.Diagnostics
        Assert.Equal(OpaqueInterfaceSyntax, tree.Functions[0].ReturnType.Value.Boundary)
        Assert.Equal(ErasedInterfaceSyntax, tree.Functions[1].Parameters[0].Type.Boundary)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``represented opaque type stays nominal and reaches native layout``() =
        let source =
            "module Main; export opaque HashState: i32; export func Main(): i32 { return 42; }"

        let context = Helpers.semanticContext ()

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify (Helpers.builtins context)
            |> Helpers.get

        let opaque =
            (Hir.value hir).Types
            |> List.find (fun (definition: HirTypeDefinition) -> definition.Name = "HashState")

        Assert.Equal(HirOpaque(Helpers.i32 context), opaque.Kind)

        let unit =
            hir
            |> Pipeline.lower (Helpers.builtins context)
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Result.bind (Abi.plan Helpers.target)
            |> Helpers.get

        let layout =
            unit.Layout.Types |> List.find (fun layout -> layout.TypeId = opaque.TypeId)

        Assert.Equal(4, layout.Size)
        Assert.Equal(4, layout.Alignment)

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``canonical Std Kernel source binds and runs through an executable package``() =
        let source = kernelSource ()
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let module' =
            source
            |> Helpers.parse
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> Helpers.get

        Assert.Equal("Std.Kernel", module'.Name)

        Assert.Equal<string list>(
            [ "CapacityError"
              "FilterIterator"
              "HashState"
              "MapErrorIterator"
              "MapIterator"
              "Never"
              "NumericConversionError"
              "Option"
              "Ordering"
              "PanicReport"
              "Rejected"
              "Result" ],
            (module'.Types @ (module'.TypeTemplates |> List.map _.Definition))
            |> List.map _.Name
            |> List.filter (fun name -> not (name.StartsWith("<", System.StringComparison.Ordinal)))
            |> List.sort
        )

        Assert.Equal<string list>(
            [ "Eq"; "From"; "Hash"; "Iterator"; "Ord"; "TryFrom" ],
            module'.Interfaces |> List.map _.Name |> List.sort
        )

        let tryFrom =
            module'.Interfaces |> List.find (fun interface' -> interface'.Name = "TryFrom")

        let from =
            module'.Interfaces |> List.find (fun interface' -> interface'.Name = "From")

        Assert.Equal(
            18,
            module'.Conformances
            |> List.filter (fun conformance -> conformance.InterfaceId = tryFrom.InterfaceId)
            |> List.length
        )

        let ordinary =
            [ builtins.I32
              builtins.I64
              builtins.U8
              builtins.U16
              builtins.U32
              builtins.USize ]

        let checkedPairs =
            module'.Conformances
            |> List.choose (fun conformance ->
                if conformance.InterfaceId = tryFrom.InterfaceId then
                    Some(conformance.InterfaceArguments.Head, conformance.TargetTypeId)
                else
                    None)
            |> Set.ofList

        let exactPairs =
            ordinary
            |> List.collect (fun source ->
                ordinary
                |> List.choose (fun target ->
                    if IntegerConversion.admits builtins ExactIntegerConversion source target then
                        Some(source, target)
                    else
                        None))
            |> Set.ofList

        let exactConformances =
            module'.Conformances
            |> List.choose (fun conformance ->
                match conformance.InterfaceArguments with
                | [ source ] when
                    conformance.InterfaceId = from.InterfaceId
                    && List.contains source ordinary
                    && List.contains conformance.TargetTypeId ordinary
                    ->
                    Some(source, conformance.TargetTypeId)
                | _ -> None)
            |> Set.ofList

        let allDistinctPairs =
            ordinary
            |> List.collect (fun source ->
                ordinary
                |> List.choose (fun target -> if source = target then None else Some(source, target)))
            |> Set.ofList

        Assert.Equal<Set<TypeId * TypeId>>(exactPairs, exactConformances)
        Assert.Equal<Set<TypeId * TypeId>>(Set.difference allDistinctPairs exactPairs, checkedPairs)

        let projected =
            Service.projectPackageInterface
                (StableKey.create "Buk.Std.Kernel" |> Helpers.get)
                ProjectionCohort.current
                (Helpers.builtins context)
                module'
                []
                None
                None
            |> Helpers.get

        Assert.Equal(
            18,
            projected.Conformances
            |> List.filter (fun conformance ->
                StableKey.value conformance.InterfaceKey = AuthenticatedProtocolIdentity.stableKey TryFromProtocol)
            |> List.length
        )

        let iterator =
            module'.Interfaces |> List.find (fun interface' -> interface'.Name = "Iterator")

        Assert.Single(iterator.AssociatedRelations) |> ignore
        Assert.Empty(RelationDescriptor.relations iterator.Methods.Head.Relations)

        let executableSource =
            "module Main; import Std.Kernel.{Max, Min}; export func Main(): i32 { return Min(41, 42) + Max(1, 0); }"

        let root = Helpers.tempKernelSourcePackage executableSource

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "NumericConversion")>]
    member _.``integer conversion mode mutations fail both semantic verifiers``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let uncheckedHir =
            "module Main; func Convert(u32 value): i32 { return i32.Truncate(value); } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let mutable changedHir = false

        let forgeHirValue (value: HirExpression) =
            match value.Kind with
            | HirUnary(HirIntegerConvert TruncatingIntegerConversion, operand) ->
                changedHir <- true

                { value with
                    Kind = HirUnary(HirIntegerConvert ExactIntegerConversion, operand) }
            | _ -> value

        let forgedHir =
            { uncheckedHir with
                Bodies =
                    uncheckedHir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local, value, origin) -> HirReturn(local, forgeHirValue value, origin)
                                    | statement -> statement) }) }

        Assert.True(changedHir)
        Assert.True(Hir.verify builtins forgedHir |> Result.isError)

        let generic =
            uncheckedHir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let mutable changedMir = false

        let forgeMirValue (value: MirValue) =
            match value.Kind with
            | MirUnary(MirIntegerConvert TruncatingIntegerConversion, operand) ->
                changedMir <- true

                { value with
                    Kind = MirUnary(MirIntegerConvert ExactIntegerConversion, operand) }
            | _ -> value

        let forgeMirInstruction =
            function
            | MirStoreLocal(local, value) -> MirStoreLocal(local, forgeMirValue value)
            | MirEvaluate value -> MirEvaluate(forgeMirValue value)
            | instruction -> instruction

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions = block.Instructions |> List.map forgeMirInstruction
                                                Terminator =
                                                    block.Terminator
                                                    |> Option.map (function
                                                        | MirReturn value -> MirReturn(forgeMirValue value)
                                                        | terminator -> terminator) }) }) })
                generic

        Assert.True(changedMir)
        Assert.True(result |> Result.isError)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Eq { func Equals(self, Self other): bool; }")>]
    [<InlineData("interface Eq { func Equals(self, Self other): bool; } interface Ord requires Self: Eq { func Compare(self, Self other): i32; }")>]
    [<InlineData("interface From[S] { func From(take S value): Self [pure, noalloc]; }")>]
    member _.``kernel interface contracts survive HIR verification``(declarations: string) =
        let context = Helpers.semanticContext ()

        let bound =
            (if declarations.StartsWith("interface From", StringComparison.Ordinal) then
                 $"module Std.Kernel; {declarations} export func Main(): i32 {{ return 42; }}"
                 |> Helpers.parse
                 |> Binding.bindPackageModule
                     "Buk.Std.Kernel"
                     None
                     None
                     (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                     context
             else
                 $"module Main; {declarations} export func Main(): i32 {{ return 42; }}"
                 |> Helpers.parse
                 |> Binding.bindModule context)
            |> Result.map (fun module' -> { module' with Name = "Main" })
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get

        bound
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> function
            | Ok _ -> ()
            | Error problem -> failwith problem

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "NumericConversion")>]
    [<InlineData("export interface From[S] { func From(take S value): Self [noalloc]; }")>]
    [<InlineData("export interface From[S] { func Convert(take S value): Self [pure, noalloc]; }")>]
    [<InlineData("export enum NumericConversionError { OutOfRange } export interface TryFrom[S] { func TryFrom(S value): Self fails NumericConversionError [pure]; }")>]
    [<InlineData("export enum NumericConversionError { OutOfRange } export interface TryFrom[S] { func Convert(S value): Self fails NumericConversionError [pure, noalloc]; }")>]
    [<InlineData("export enum NumericConversionError { OutOfRange } export interface TryFrom[S] { func TryFrom(S value): Self fails NumericConversionError suspends always [pure, noalloc]; }")>]
    member _.``authenticated numeric interfaces reject altered effect and execution shapes``(declarations: string) =
        let result =
            $"module Std.Kernel; {declarations} export func Main(): i32 {{ return 42; }}"
            |> Helpers.parse
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                (Helpers.semanticContext ())

        match result with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM315")
        | Ok _ -> failwith "altered authenticated numeric interface shape was admitted"

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "NumericConversion")>]
    member _.``authenticated numeric interface mutations fail HIR and MIR admission``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            "module Std.Kernel; export interface From[S] { func From(take S value): Self [pure, noalloc]; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> Result.map (fun module' -> { module' with Name = "Main" })
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let fromId = hir.AuthenticatedProtocols |> Map.find FromProtocol

        let forgeHir (interface': HirInterface) =
            if interface'.InterfaceId = fromId then
                { interface' with
                    Methods = interface'.Methods |> List.map (fun method' -> { method' with Pure = false }) }
            else
                interface'

        Assert.True(
            Hir.verify
                builtins
                { hir with
                    Interfaces = hir.Interfaces |> List.map forgeHir }
            |> Result.isError
        )

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let admitMir (update: MirInterface -> MirInterface) =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Interfaces =
                            body.Interfaces
                            |> List.map (fun interface' ->
                                if interface'.InterfaceId = fromId then
                                    update interface'
                                else
                                    interface') })
                generic

        Assert.True(
            admitMir (fun interface' ->
                { interface' with
                    Methods = interface'.Methods |> List.map (fun method' -> { method' with Pure = false }) })
            |> Result.isError
        )

        Assert.True(
            admitMir (fun interface' ->
                { interface' with
                    FailureConversion = false
                    Methods =
                        interface'.Methods
                        |> List.map (fun method' ->
                            { method' with
                                ResultType = builtins.Unit }) })
            |> Result.isError
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``interface prerequisites require nominal conformances``() =
        let source =
            "module Main; interface Eq { func Equals(self, Self other): bool; } interface Ord requires Self: Eq { func Compare(self, Self other): i32; } struct Number { func Equals(self, Number other): bool { return true; } func Compare(self, Number other): i32 { return 0; } } conform Number to Ord; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM187")
        | Ok _ -> failwith "missing interface prerequisite reached accepted semantics"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``explicit control ceilings reject panic implementations``() =
        let source =
            "module Main; interface PureRead { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct Bad { func Read(self): i32 { panic; } } conform Bad to PureRead; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM191")
        | Ok _ -> failwith "effectful implementation exceeded interface ceiling"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``no trap ceilings reject reserved List insertion``() =
        let source =
            "module Main; interface SafeAdd { func Add(self, change List[i32] values) [noalloc, no_panic, no_trap]; } struct Bad { func Add(self, change List[i32] values) { values.AddReserved(42); } } conform Bad to SafeAdd; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM191")
        | Ok _ -> failwith "trapping implementation exceeded interface ceiling"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``pure noalloc ceilings remain orthogonal to panic``() =
        let source =
            "module Main; interface PureRead { func Read(self): i32 [pure, noalloc]; } struct PanicRead { func Read(self): i32 { panic; } } conform PanicRead to PureRead; export func Main(): i32 { return 42; }"

        let context = Helpers.semanticContext ()

        source
        |> Helpers.parse
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nonblocking ceiling rejects a blocking callable transitively``() =
        let source =
            "module Main; func Invoke(func action(): i32): i32 { return action(); } func Lie(func action(): i32): i32 [nonblocking] { return Invoke(action); } export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM310")
        | Ok _ -> failwith "blocking callable escaped a nonblocking effect ceiling"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Value(): i32 { return 42; } func Escape(): scoped func(): i32 { return Value; }")>]
    [<InlineData("struct Holder { scoped func(): i32 Callback; }")>]
    [<InlineData("type Work = scoped func(): i32; func Value(): i32 { return 42; } func Forward[T](take T value): T { return value; } func Escape(): Work { return Forward[Work](Value); }")>]
    [<InlineData("type Work = scoped func(): i32; struct Holder[T] { T Callback; } func Hold(Work callback): Holder[Work] { return Holder[Work] { Callback: callback }; }")>]
    [<InlineData("type Work = scoped func(): i32; func Value(): i32 { return 42; } struct Carrier { i32 Tag; func Forward[T](self, take T value): T { return value; } } func Escape(): Work { let carrier = Carrier { Tag: 0 }; return carrier.Forward[Work](Value); }")>]
    member _.``scoped callables cannot enter escaping positions``(declaration: string) =
        let source = $"module Main; {declaration} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM299")
        | Ok _ -> failwith "scoped callable escaped its lexical boundary"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic interface application cannot return a scoped callable``() =
        let source =
            "module Main; type Work = scoped func(): i32; func Value(): i32 { return 42; } interface Carrier { func Forward[T](self, take T value): T; } func Use[C](C carrier): i32 requires C: Carrier { let work: Work = C.Forward[Work](carrier, Value); return work(); } export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM299")
        | Ok _ -> failwith "generic interface application returned a scoped callable"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``opaque interface return keeps one static implementer through native execution``() =
        let source =
            "module Main; interface Reader { func Read(self): i32; } struct File { i32 Value; func Read(self): i32 { return self.Value; } } conform File to Reader; func Open(): opaque Reader { return File { Value: 42 }; } export func Main(): i32 { let reader = Open(); return reader.Read(); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``opaque return survives cleanup return spill natively``() =
        let source =
            "module Main; interface Reader { func Read(self): i32; } struct File { i32 Value; func Read(self): i32 { return self.Value; } } conform File to Reader; @must_drop struct Guard { i32 Value; @cleanup func Close(take self) { return; } } func Open(): opaque Reader { use guard = Guard { Value: 1 }; return File { Value: 42 }; } export func Main(): i32 { let reader = Open(); return reader.Read(); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``scoped erased interface dispatch is allocation free and native``() =
        let source =
            "module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { i32 Value; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } conform File to Reader; func ReadDynamic(erased Reader reader): i32 { return reader.Read(); } func Through[T](T ignored): i32 { let file = File { Value: 42 }; return ReadDynamic(file); } export func Main(): i32 { return Through[i32](0); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("call i32 %", artifact.LlvmText)

    [<Fact; Trait("Category", "HIR")>]
    member _.``erased dispatch metadata and pack origin are authenticated``() =
        let source =
            "module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { i32 Value; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } struct A[T] { T Value; } struct B[U] { U Value; } conform File to Reader; func ReadDynamic(erased Reader reader): i32 { return reader.Read(); } func Identity[T](T value): T { return value; } func Other[U](U value): U { return value; } export func Main(): i32 { let unused = A[i32] { Value: 0 }; let file = File { Value: 42 }; return ReadDynamic(file); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let rec hirPack (value: HirExpression) =
            match value.Kind with
            | HirErasedPack _ -> Some value
            | HirPass(_, _, _, _, nested) -> hirPack nested
            | HirCall(_, _, _, arguments) -> arguments |> List.tryPick hirPack
            | _ -> None

        let main =
            program.Bodies
            |> List.find (fun body -> body.FunctionId = program.MainFunctionId.Value)

        let pack =
            main.Statements
            |> List.pick (function
                | HirReturn(_, value, _) -> hirPack value
                | _ -> None)

        let forgedOrigin =
            { program with
                Bodies =
                    program.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = main.FunctionId then
                            { body with
                                Statements = HirExpressionStatement(pack, pack.Origin) :: body.Statements }
                        else
                            body) }

        Assert.Equal(Error "HIR052 invalid erased interface pack origin", Hir.verify builtins forgedOrigin)

        Assert.Equal(
            Error "HIR052 invalid erased interface metadata",
            Hir.verify builtins { program with ErasedInterfaces = [] }
        )

        let erased = program.ErasedInterfaces |> List.exactlyOne

        let forgedHiddenConformance =
            { program with
                Conformances =
                    program.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            TargetTypeId = erased.TypeId }) }

        Assert.Equal(
            Error "HIR052 hidden type in interface or conformance metadata",
            Hir.verify builtins forgedHiddenConformance
        )

        let forgedAssociatedIdentity =
            { program with
                Interfaces =
                    program.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            AssociatedTypes = (erased.TypeId, None) :: interface'.AssociatedTypes })
                Conformances =
                    program.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            AssociatedTypes = builtins.I32 :: conformance.AssociatedTypes }) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedAssociatedIdentity)

        let forgedGenericIdentity =
            { program with
                FunctionTemplates =
                    program.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Parameters =
                                template.Parameters
                                |> List.map (fun parameter ->
                                    { parameter with
                                        TypeId = erased.TypeId }) }) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedGenericIdentity)

        let firstGeneric = program.FunctionTemplates.Head.Parameters.Head.TypeId

        let forgedUnrelatedGenericIdentity =
            { program with
                FunctionTemplates =
                    program.FunctionTemplates
                    |> List.mapi (fun index template ->
                        if index = 1 then
                            { template with
                                Parameters =
                                    template.Parameters
                                    |> List.map (fun parameter -> { parameter with TypeId = firstGeneric }) }
                        else
                            template) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedUnrelatedGenericIdentity)

        let firstTypeGeneric = program.TypeTemplates.Head.Parameters.Head.TypeId

        let forgedUnrelatedTypeGenericIdentity =
            { program with
                TypeTemplates =
                    program.TypeTemplates
                    |> List.mapi (fun index template ->
                        if index = 1 then
                            { template with
                                Parameters =
                                    [ { TypeId = firstTypeGeneric
                                        Kind = ConcreteTypeKind } ] }
                        else
                            template) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedUnrelatedTypeGenericIdentity)

        let forgedFunctionTypeGenericIdentity =
            { program with
                FunctionTemplates =
                    program.FunctionTemplates
                    |> List.mapi (fun index template ->
                        if index = 0 then
                            { template with
                                Parameters =
                                    [ { TypeId = firstTypeGeneric
                                        Kind = ConcreteTypeKind } ] }
                        else
                            template) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedFunctionTypeGenericIdentity)

        let firstTypeApplication =
            program.TypeApplications
            |> List.find (fun application -> application.TemplateTypeId = program.TypeTemplates.Head.Definition.TypeId)

        let forgedFunctionOwnerIdentity =
            { program with
                FunctionTemplates =
                    program.FunctionTemplates
                    |> List.mapi (fun index template ->
                        if index = 0 then
                            { template with
                                Body =
                                    { template.Body with
                                        OwnerTypeId = Some firstTypeApplication.TypeId }
                                Parameters =
                                    [ { TypeId = firstTypeGeneric
                                        Kind = ConcreteTypeKind } ] }
                        else
                            template) }

        Assert.Equal(Error "HIR007 invalid body", Hir.verify builtins forgedFunctionOwnerIdentity)

        let generic =
            program |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Assert.Equal(
            Error "MIR060 invalid erased interface metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked (fun body -> { body with ErasedInterfaces = [] }) generic
        )

        Assert.Equal(
            Error "MIR060 hidden type in interface or conformance metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Conformances =
                            body.Conformances
                            |> List.map (fun conformance ->
                                { conformance with
                                    TargetTypeId = erased.TypeId }) })
                generic
        )

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Interfaces =
                            body.Interfaces
                            |> List.map (fun interface' ->
                                { interface' with
                                    AssociatedTypes = (erased.TypeId, None) :: interface'.AssociatedTypes })
                        Conformances =
                            body.Conformances
                            |> List.map (fun conformance ->
                                { conformance with
                                    AssociatedTypes = builtins.I32 :: conformance.AssociatedTypes }) })
                generic
        with
        | Error problem -> Assert.Equal("MIR030 invalid generic application metadata", problem)
        | Ok _ -> failwith "forged function owner reached MIR"

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        FunctionTemplates =
                            body.FunctionTemplates
                            |> List.mapi (fun index template ->
                                if index = 0 then
                                    { template with
                                        Function =
                                            { template.Function with
                                                OwnerTypeId = Some firstTypeApplication.TypeId }
                                        Parameters =
                                            [ { TypeId = firstTypeGeneric
                                                Kind = ConcreteTypeKind } ] }
                                else
                                    template) })
                generic
        with
        | Error problem -> Assert.Equal("MIR025 invalid parameters", problem)
        | Ok _ -> failwith "forged function owner reached MIR"

        Assert.Equal(
            Error "MIR030 invalid generic application metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        TypeTemplates =
                            body.TypeTemplates
                            |> List.mapi (fun index template ->
                                if index = 1 then
                                    { template with
                                        Parameters =
                                            [ { TypeId = firstTypeGeneric
                                                Kind = ConcreteTypeKind } ] }
                                else
                                    template) })
                generic
        )

        Assert.Equal(
            Error "MIR030 invalid generic application metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        FunctionTemplates =
                            body.FunctionTemplates
                            |> List.mapi (fun index template ->
                                if index = 0 then
                                    { template with
                                        Parameters =
                                            [ { TypeId = firstTypeGeneric
                                                Kind = ConcreteTypeKind } ] }
                                else
                                    template) })
                generic
        )

        Assert.Equal(
            Error "MIR030 invalid generic application metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        FunctionTemplates =
                            body.FunctionTemplates
                            |> List.mapi (fun index template ->
                                if index = 1 then
                                    { template with
                                        Parameters =
                                            template.Parameters
                                            |> List.map (fun parameter -> { parameter with TypeId = firstGeneric }) }
                                else
                                    template) })
                generic
        )

        Assert.Equal(
            Error "MIR030 invalid generic application metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        FunctionTemplates =
                            body.FunctionTemplates
                            |> List.map (fun template ->
                                { template with
                                    Parameters =
                                        template.Parameters
                                        |> List.map (fun parameter ->
                                            { parameter with
                                                TypeId = erased.TypeId }) }) })
                generic
        )

        let forgeMirOrigin (body: UncheckedMir) =
            let rec mirPack (value: MirValue) =
                match value.Kind with
                | MirErasedPack _ -> Some value
                | MirPass(_, _, _, _, nested) -> mirPack nested
                | MirCall(_, arguments) -> arguments |> List.tryPick mirPack
                | _ -> None

            let main =
                body.Functions
                |> List.find (fun function' -> function'.FunctionId = body.MainFunctionId.Value)

            let pack =
                main.Blocks
                |> List.collect (fun block ->
                    (block.Instructions
                     |> List.choose (function
                         | MirStoreLocal(_, value)
                         | MirEvaluate value -> Some value
                         | _ -> None))
                    @ (block.Terminator
                       |> Option.bind (function
                           | MirReturn value -> Some value
                           | _ -> None)
                       |> Option.toList))
                |> List.pick mirPack

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = main.FunctionId then
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.mapi (fun index block ->
                                        if index = 0 then
                                            { block with
                                                Instructions = block.Instructions @ [ MirEvaluate pack ] }
                                        else
                                            block) }
                        else
                            function') }

        Assert.Equal(
            Error "MIR060 invalid erased interface pack origin",
            Pipeline.tryAdmitSemanticGenericUnchecked forgeMirOrigin generic
        )

    [<Fact; Trait("Category", "HIR")>]
    member _.``erased borrows preserve source authority through HIR and MIR``() =
        let source =
            "module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { i32 Value; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } conform File to Reader; func Pair(erased Reader reader, change File other): i32 { return reader.Read(); } export func Main(): i32 { var first = File { Value: 42 }; var second = File { Value: 0 }; return Pair(first, change second); }"

        match Helpers.bind (source.Replace("change second", "change first")) with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM125")
        | Ok _ -> failwith "conflicting erased borrow reached accepted semantics"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        program |> Hir.verify builtins |> Helpers.get |> ignore

        let rec hirErasedRoot (value: HirExpression) =
            match value.Kind with
            | HirLocal root -> Some root
            | HirErasedPack(_, _, nested)
            | HirPass(_, _, _, _, nested) -> hirErasedRoot nested
            | _ -> None

        let forgeHirArguments (arguments: HirExpression list) =
            match arguments with
            | [ first; ({ Kind = HirPass(index, mode, retires, cleanup, nested) } as second) ] ->
                match hirErasedRoot first with
                | Some root ->
                    [ first
                      { second with
                          Kind = HirPass(index, mode, retires, cleanup, { nested with Kind = HirLocal root }) } ]
                | None -> arguments
            | values -> values

        let forgedHir =
            { program with
                Bodies =
                    program.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local,
                                                ({ Kind = HirCall(target, owner, failure, arguments) } as value),
                                                origin) ->
                                        HirReturn(
                                            local,
                                            { value with
                                                Kind = HirCall(target, owner, failure, forgeHirArguments arguments) },
                                            origin
                                        )
                                    | statement -> statement) }) }

        match Hir.verify builtins forgedHir with
        | Error problem -> Assert.Equal("HIR027 conflicting call authority", problem)
        | Ok verified -> failwith (Hir.dump verified)

        let generic =
            program |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let rec mirErasedRoot (value: MirValue) =
            match value.Kind with
            | MirLoadLocal root -> Some root
            | MirErasedPack(_, _, nested)
            | MirPass(_, _, _, _, nested) -> mirErasedRoot nested
            | _ -> None

        let forgeMirArguments (arguments: MirValue list) =
            match arguments with
            | [ first; ({ Kind = MirPass(index, mode, retires, cleanup, nested) } as second) ] ->
                match mirErasedRoot first with
                | Some root ->
                    [ first
                      { second with
                          Kind = MirPass(index, mode, retires, cleanup, { nested with Kind = MirLoadLocal root }) } ]
                | None -> arguments
            | values -> values

        let forgeMirValue (value: MirValue) =
            match value.Kind with
            | MirCall(target, arguments) ->
                { value with
                    Kind = MirCall(target, forgeMirArguments arguments) }
            | _ -> value

        let forgeTerminator =
            function
            | Some(MirReturn value) -> Some(MirReturn(forgeMirValue value))
            | Some(MirInvoke(target, arguments, success, failure)) ->
                Some(MirInvoke(target, forgeMirArguments arguments, success, failure))
            | Some(MirInvokePanic(target, arguments, success, panic)) ->
                Some(MirInvokePanic(target, forgeMirArguments arguments, success, panic))
            | terminator -> terminator

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirStoreLocal(local, value) ->
                                                            MirStoreLocal(local, forgeMirValue value)
                                                        | instruction -> instruction)
                                                Terminator = forgeTerminator block.Terminator }) }) })
                generic
        with
        | Error problem -> Assert.Equal("MIR033 conflicting call authority", problem)
        | Ok() -> failwith "forged MIR erased borrow reached accepted semantics"

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "Architecture")>]
    member _.``hidden interface Self rejects through aggregate fields``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            "module Main; struct Inner { i32 Value; } struct Outer { Inner Value; } interface Reader { func Read(self): Outer [pure, noalloc, no_panic, no_trap]; } struct File { func Read(self): Outer [pure, noalloc, no_panic, no_trap] { return Outer { Value: Inner { Value: 1 } }; } } conform File to Reader; func Use(erased Reader reader): Outer { return reader.Read(); } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let selfType = program.Interfaces |> List.exactlyOne |> _.SelfTypeId

        let forgeHir (program: HirProgram) =
            { program with
                Types =
                    program.Types
                    |> List.map (fun definition ->
                        if definition.Name = "Inner" then
                            { definition with
                                Fields = definition.Fields |> List.map (fun field -> { field with Type = selfType }) }
                        else
                            definition) }

        match Hir.verify builtins (forgeHir program) with
        | Error problem -> Assert.StartsWith("HIR052", problem)
        | Ok _ -> failwith "aggregate-hidden interface Self reached verified HIR"

        let generic =
            program |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Types =
                            body.Types
                            |> List.map (fun definition ->
                                if definition.Name = "Inner" then
                                    { definition with
                                        Fields =
                                            definition.Fields
                                            |> List.map (fun field -> { field with Type = selfType }) }
                                else
                                    definition) })
                generic
        with
        | Error problem -> Assert.StartsWith("MIR060", problem)
        | Ok _ -> failwith "aggregate-hidden interface Self reached verified MIR"

    [<Fact; Trait("Category", "Architecture")>]
    member _.``semantic type containment follows cycle exits``() =
        let children =
            function
            | "A" -> [ "B" ]
            | "B" -> [ "A"; "Self" ]
            | _ -> []

        let contains =
            SemanticTypeGraph.containment (set [ "A"; "B"; "Self" ]) children
            |> SemanticTypeGraph.contains

        Assert.True(contains "Self" "A")

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects forged opaque constructors and hidden storage``() =
        let source =
            "module Main; interface Reader { func Read(self): i32; } struct File { i32 Value; func Read(self): i32 { return self.Value; } } conform File to Reader; func Open(): opaque Reader { return File { Value: 42 }; } export func Main(): i32 { let reader = Open(); return reader.Read(); }"

        let context = Helpers.semanticContext ()

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let opaque = program.OpaqueInterfaces |> List.exactlyOne

        let owner =
            program.Bodies |> List.find (fun body -> body.FunctionId = opaque.FunctionId)

        let pack =
            owner.Statements
            |> List.pick (function
                | HirReturn(_, ({ Kind = HirOpaquePack _ } as value), _) -> Some value
                | _ -> None)

        let main =
            program.Bodies
            |> List.find (fun body -> body.FunctionId = program.MainFunctionId.Value)

        let forgedConstructor =
            { program with
                Bodies =
                    program.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = main.FunctionId then
                            { body with
                                Statements = HirExpressionStatement(pack, pack.Origin) :: body.Statements }
                        else
                            body) }

        Assert.Equal(
            Error "HIR050 invalid opaque static pack origin",
            Hir.verify (Helpers.builtins context) forgedConstructor
        )

        let forgedStorage =
            { program with
                Types =
                    program.Types
                    |> List.map (fun definition ->
                        if definition.TypeId = opaque.ImplementerTypeId then
                            { definition with
                                Fields =
                                    definition.Fields |> List.map (fun field -> { field with Type = opaque.TypeId }) }
                        else
                            definition) }

        Assert.Equal(
            Error "HIR050 invalid opaque static type position",
            Hir.verify (Helpers.builtins context) forgedStorage
        )

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; export opaque Token; export func Main(): i32 { return 42; }", "SEM177")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32; } func Open(): opaque Reader { panic; } export func Main(): i32 { return 42; }",
                 "SEM186")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32; } func Use(erased Reader reader): i32 { return 0; } export func Main(): i32 { return 42; }",
                 "SEM193")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { i32 Value; } func Use(erased Reader reader): i32 { return reader.Read(); } export func Main(): i32 { let file = File { Value: 42 }; return Use(file); }",
                 "SEM195")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { i32 Value; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } conform File to Reader; func Use(erased Reader reader): i32 { return reader.Read(); } export func Main(): i32 { return Use(File { Value: 42 }); }",
                 "SEM194")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } func Open(): erased Reader { panic; } export func Main(): i32 { return 42; }",
                 "SEM180")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; func Peek(self): i32 [pure, noalloc, no_panic, no_trap]; } func Use(erased Reader reader): i32 { return reader.Read(); } export func Main(): i32 { return 42; }",
                 "SEM193")>]
    [<InlineData("module Main; interface Clone { func Clone(self): Self [pure, noalloc, no_panic, no_trap]; } func Use(erased Clone value): i32 { return 0; } export func Main(): i32 { return 42; }",
                 "SEM193")>]
    [<InlineData("module Main; func OnlyPure(): i32 [pure] { return 1; } export func Main(): i32 { return 42; }",
                 "SEM196")>]
    [<InlineData("module Main; interface Reader { type Item; func Read(self): Self.Item; } func Open(): opaque Reader { panic; } export func Main(): i32 { return 42; }",
                 "SEM188")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32; } @must_drop struct File { i32 Value; func Read(self): i32 { return self.Value; } @cleanup func Close(take self) { return; } } conform File to Reader; func Open(): opaque Reader { return File { Value: 42 }; } export func Main(): i32 { return 42; }",
                 "SEM189")>]
    member _.``unproved opaque and erased shapes fail closed``(source: string, id: string) =
        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = id)
        | Ok _ -> failwith "unsupported boundary reached accepted semantics"
