// What this file is:
// LLVM backend tests. `BackendTests` is one xUnit collection in that domain.
// What it does:
// Renders and rejects native plans through the admitted LLVM owner.
// Why and how:
// Each emission creates its own LLVM context, so collections can run in parallel with a bounded thread cap. Class-level Slice traits select product filters without replacing Category traits.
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

[<Trait("Slice", "backend")>]
type BackendTests() =

    [<Fact; Trait("Category", "LLVM")>]
    member _.``literal views cannot mutate retained semantic and sealed native products``() =
        let bound =
            Helpers.bind
                "module Main; func Marker(): StringView { return \"abc\"; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get
        let marker = (Hir.value hir).Bodies |> List.find (fun body -> body.Name = "Marker")

        let hirBytes =
            marker.Statements
            |> List.choose (function
                | HirReturn(_, { Kind = HirStringConstant bytes }, _) -> Some bytes
                | _ -> None)
            |> List.exactlyOne

        let boundBytes =
            (bound.Module.Functions |> List.find (fun body -> body.Name = "Marker")).Body.Statements
            |> List.choose (function
                | BoundReturn(_, { Kind = BoundStringConstant bytes }, _) -> Some bytes
                | _ -> None)
            |> List.exactlyOne

        let generic = Pipeline.lower builtins hir

        let finish () =
            generic
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get

        let ready = finish ()

        let mirBytes =
            (Pipeline.value ready).Functions
            |> List.find (fun body -> body.FunctionId = marker.FunctionId)
            |> _.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn { Kind = MirStringConstant bytes }) -> Some bytes
                | _ -> None)
            |> List.exactlyOne

        let planned = Abi.planVerified Helpers.target ready |> Helpers.get
        let expected = Backend.emitVerifiedInspectedObject planned |> Helpers.get
        let boundIdentity = StructuralFingerprint.ofValue bound
        let hirIdentity = Hir.value hir |> Hir.fingerprint
        let hirText = Hir.dump hir
        let mirText = Pipeline.dump ready
        let mirIdentity = Pipeline.verifiedFingerprint ready

        for bytes in [ boundBytes; hirBytes; mirBytes ] do
            let copy = bytes.ToArray()
            copy[0] <- byte 'X'
            Assert.Equal<byte>([| byte 'a'; byte 'b'; byte 'c' |], bytes.ToArray())

        Assert.Equal(boundIdentity, StructuralFingerprint.ofValue bound)
        Assert.Equal(hirIdentity, Hir.value hir |> Hir.fingerprint)
        Assert.Equal(hirText, Hir.dump hir)
        Assert.Equal(mirText, Pipeline.dump ready)
        Assert.Equal(mirIdentity, Pipeline.verifiedFingerprint ready)
        Assert.Equal(mirIdentity, finish () |> Pipeline.verifiedFingerprint)
        let actual = Backend.emitVerifiedInspectedObject planned |> Helpers.get
        Assert.Equal(expected.Inspection.Value.RawLlvmText, actual.Inspection.Value.RawLlvmText)
        Assert.Equal(expected.Inspection.Value.LlvmText, actual.Inspection.Value.LlvmText)
        Assert.Equal(expected.CodegenIdentity, actual.CodegenIdentity)
        Assert.Equal<byte>(expected.ObjectBytes, actual.ObjectBytes)

        let repeated =
            finish ()
            |> Abi.planVerified Helpers.target
            |> Helpers.get
            |> Backend.emitVerifiedInspectedObject
            |> Helpers.get

        Assert.Equal(expected.Inspection.Value.RawLlvmText, repeated.Inspection.Value.RawLlvmText)
        Assert.Equal(expected.Inspection.Value.LlvmText, repeated.Inspection.Value.LlvmText)
        Assert.Equal(expected.CodegenIdentity, repeated.CodegenIdentity)
        Assert.Equal<byte>(expected.ObjectBytes, repeated.ObjectBytes)

        let rawHir = Hir.value hir
        let nullLiteral = Unchecked.defaultof<ImmutableBytes>

        let forgedHir =
            { rawHir with
                Bodies =
                    rawHir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> marker.FunctionId then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirReturn(local, ({ Kind = HirStringConstant _ } as value), origin) ->
                                            HirReturn(
                                                local,
                                                { value with
                                                    Kind = HirStringConstant nullLiteral },
                                                origin
                                            )
                                        | statement -> statement) }) }

        match Hir.verify builtins forgedHir with
        | Error problem -> Assert.StartsWith("HIR003", problem)
        | Ok _ -> failwith "a null HIR text literal was admitted"

        let rawMir = Pipeline.value ready

        let forgedMir =
            { rawMir with
                Functions =
                    rawMir.Functions
                    |> List.map (fun body ->
                        if body.FunctionId <> marker.FunctionId then
                            body
                        else
                            { body with
                                Blocks =
                                    body.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Terminator =
                                                block.Terminator
                                                |> Option.map (function
                                                    | MirReturn({ Kind = MirStringConstant _ } as value) ->
                                                        MirReturn
                                                            { value with
                                                                Kind = MirStringConstant nullLiteral }
                                                    | terminator -> terminator) }) }) }

        match Pipeline.tryAdmitUnchecked builtins forgedMir with
        | Error problem -> Assert.StartsWith("MIR006", problem)
        | Ok _ -> failwith "a null text literal was admitted"

        let replaceLiteral (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirReturn({ Kind = MirStringConstant _ } as value) ->
                                                    MirReturn
                                                        { value with
                                                            Kind =
                                                                MirStringConstant(ImmutableBytes.ofArray [| 88uy |]) }
                                                | terminator -> terminator) }) }) }

        Assert.Equal(
            Error "MIR064 CodegenReady body differs from authenticated content",
            Pipeline.tryAdmitCodegenReadyUnchecked replaceLiteral ready
        )

    [<Theory; Trait("Category", "LLVM")>]
    [<InlineData("release")>]
    [<InlineData("o2")>]
    [<InlineData("size")>]
    member _.``planner sealed units emit the exact raw admitted product``(profile: string) =
        let ready =
            Helpers.codegenReadySource
                "module Main; struct Pair { First: i32; Second: i32; } func Answer(): i32 fails i32 { return 42; } export func Main(): i32 { let values: [Pair; 3] = [Pair { First: 20, Second: 22 }; 3]; return Answer() catch { _ => values[0].First + values[0].Second, }; }"

        let root =
            Helpers.tempSourcePackage "module Main; export func Main(): i32 { return 42; }"

        let session, _ =
            PackageCompilation.createSession (Path.Combine(root, "buk.toml")) |> Helpers.get

        let observation =
            (session.CodegenUnit() |> Helpers.get).ToolchainObservation |> Option.get

        let verified =
            Abi.planVerifiedForLoaderProfile profile Helpers.target observation ready
            |> Helpers.get

        let raw =
            Abi.planForLoaderProfile profile Helpers.target observation ready |> Helpers.get

        Assert.Equal(raw, Abi.value verified)
        Assert.True(Abi.verify raw)
        Assert.Equal(Backend.render raw |> Helpers.get, Backend.renderVerified verified |> Helpers.get)
        let expected = Backend.emitInspectedObject raw |> Helpers.get
        let actual = Backend.emitVerifiedInspectedObject verified |> Helpers.get
        Assert.Equal(expected.Inspection.Value.RawLlvmText, actual.Inspection.Value.RawLlvmText)
        Assert.Equal(expected.Inspection.Value.LlvmText, actual.Inspection.Value.LlvmText)
        Assert.Equal<byte>(expected.ObjectBytes, actual.ObjectBytes)
        Assert.Equal(expected.CodegenIdentity, actual.CodegenIdentity)
        let forged = { raw with ModuleName = "forged" }
        Assert.True(Abi.admit forged |> Option.isNone)
        Assert.Equal(Error $"LLVM001 unsupported target '{raw.Abi.Target.Triple}'", Backend.render forged)

    [<Fact; Trait("Category", "LLVM"); Trait("Category", "Async")>]
    member _.``planner sealed async plans preserve anchors and library object bytes``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pause(waiter: erased Waiter): i32 { let live = 1; return live + await waiter.Wait(); } export func Main(): i32 { return 42; }"

        let verified = Abi.planVerified Helpers.target ready |> Helpers.get
        let raw = Abi.value verified
        Assert.Single raw.Runtime.AsyncFunctions |> ignore
        let required = [ raw.Runtime.AsyncAbiSymbol ]

        let expected =
            Backend.emitInspectedObjectWithAsyncAbiAnchors required raw |> Helpers.get

        let actual =
            Backend.emitVerifiedInspectedObjectWithAsyncAbiAnchors required verified
            |> Helpers.get

        Assert.Equal(expected.Inspection.Value.RawLlvmText, actual.Inspection.Value.RawLlvmText)
        Assert.Equal<byte>(expected.ObjectBytes, actual.ObjectBytes)
        let provided = raw.Runtime.AsyncAbiSymbol

        let expectedLibrary =
            Backend.emitInspectedLibraryObjectWithAsyncAbiAnchors Map.empty provided required raw
            |> Helpers.get

        let actualLibrary =
            Backend.emitVerifiedInspectedLibraryObjectWithAsyncAbiAnchors Map.empty provided required verified
            |> Helpers.get

        Assert.Equal(expectedLibrary.Inspection.Value.RawLlvmText, actualLibrary.Inspection.Value.RawLlvmText)
        Assert.Equal<byte>(expectedLibrary.ObjectBytes, actualLibrary.ObjectBytes)
        let mismatch = [ provided + "_wrong" ]
        let expectedMismatch = Backend.emitInspectedObjectWithAsyncAbiAnchors mismatch raw

        let actualMismatch =
            Backend.emitVerifiedInspectedObjectWithAsyncAbiAnchors mismatch verified

        Assert.Equal(expectedMismatch, actualMismatch)

    [<Fact; Trait("Category", "LLVM"); Trait("Category", "Native")>]
    member _.``failure ABI keeps success and failure tags stable``() =
        let source =
            "module Main; func Answer(): i32 fails i32 { return 42; } func Checked(value: i32): i32 fails i32 { return value + 1; } export func Main(): i32 { return Answer() catch { _ => 0, }; }"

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
                "module Main; func Empty() { return; } func Value(value: Unit): i32 { return 42; } export func Main(): i32 { return Value(Empty()); }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.DoesNotContain("noalias", (artifact.LlvmText.Value |> Helpers.get), StringComparison.OrdinalIgnoreCase)
        Assert.DoesNotContain("nonnull", (artifact.LlvmText.Value |> Helpers.get), StringComparison.OrdinalIgnoreCase)

        Assert.DoesNotContain(
            "dereferenceable",
            (artifact.LlvmText.Value |> Helpers.get),
            StringComparison.OrdinalIgnoreCase
        )

    [<Fact; Trait("Category", "LLVM")>]
    member _.``layout plan owns aggregate offsets consumed by LLVM``() =
        let mir =
            Helpers.codegenReadySource
                "module Main; struct Padded { Flag: bool; Value: i32; } export func Main(): i32 { let value = Padded { Flag: true, Value: 42 }; if value.Flag { return value.Value; } return 0; }"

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
        Assert.True(artifact.Inspection.IsNone)
        Assert.Equal(0, artifact.LlvmTextRenderCount)
        let inspected = Backend.emitInspectedObject unit |> Helpers.get
        Assert.Equal(2, inspected.LlvmTextRenderCount)
        Assert.Equal<byte[]>(artifact.ObjectBytes, inspected.ObjectBytes)
        Assert.Contains("ret i32", inspected.Inspection.Value.LlvmText)

    [<Theory; Trait("Category", "LLVM"); Trait("Category", "Native")>]
    [<InlineData(0, 0); InlineData(1, 0); InlineData(3, 0); InlineData(4096, 0)>]
    [<InlineData(0, 42); InlineData(1, 42); InlineData(3, 42); InlineData(4096, 42)>]
    member _.``constant fixed-array repeats retain exact payloads and empty shape``(length: int, item: int) =
        let compositeLength = min length 3

        let access =
            if length = 0 then
                ""
            else
                $"if bytes[{length - 1}] != {item} {{ return 1; }} if integers[{length - 1}] != {item} {{ return 2; }} if nested[{compositeLength - 1}][1] != {item} {{ return 3; }} if cells[{compositeLength - 1}].Value != {item} {{ return 4; }}"

        let root =
            Helpers.tempSourcePackage
                $"module Main; struct Cell {{ Value: i32; }} export func Main(): i32 {{ let bytes: [u8; {length}] = [{item}; {length}]; let integers: [i32; {length}] = [{item}; {length}]; let nested: [[i32; 2]; {compositeLength}] = [[{item}; 2]; {compositeLength}]; let cells: [Cell; {compositeLength}] = [Cell {{ Value: {item} }}; {compositeLength}]; {access} return 42; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains($"[{length} x i8]", (artifact.RawLlvmText.Value |> Helpers.get))
        Assert.Contains($"[{length} x i32]", (artifact.RawLlvmText.Value |> Helpers.get))

        if length = 0 then
            Assert.Contains("undef", (artifact.RawLlvmText.Value |> Helpers.get))

        // Retain the ordinary artifacts for before/after emitter byte comparisons.
        File.WriteAllText(Path.Combine(root, "raw.ll"), (artifact.RawLlvmText.Value |> Helpers.get))
        File.WriteAllText(Path.Combine(root, "optimized.ll"), (artifact.LlvmText.Value |> Helpers.get))

    [<Theory; Trait("Category", "LLVM"); Trait("Category", "Native")>]
    [<InlineData(0); InlineData(3)>]
    member _.``zero size fixed-array repeats keep their logical extent``(length: int) =
        let root =
            Helpers.tempSourcePackage
                $"module Main; export func Main(): i32 {{ let values: [[i32; 0]; {length}] = [[]; {length}]; if values.Count() != {length} {{ return 1; }} return 42; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains($"[{length} x " + "%buk_type_", (artifact.RawLlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "LLVM"); Trait("Category", "Native")>]
    member _.``captured allocator operations authenticate and dispatch through provider tables``() =
        let source =
            "module Main; func Run(in storage: Allocator): i32 fails AllocError { use owner = Shared[i32].Create(42); var values = List[i32].Create(1); values.Reserve(1); owner.Release(); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let unit =
            Abi.plan Helpers.target (Helpers.codegenReadySource source) |> Helpers.get

        let text = Backend.render unit |> Helpers.get

        for operation in [ "allocate"; "list_reserve"; "reclaim"; "shared_release_implicit_weak" ] do
            Assert.Contains($"{operation}_allocator_provider_present", text)
            Assert.Contains($"{operation}_allocator_context_valid", text)
            Assert.Contains($"{operation}_allocator_rejected", text)
            Assert.Contains($"{operation}_allocator_abi_matches", text)
            Assert.Contains($"{operation}_allocator_operation", text)

        if Helpers.target.Triple = "x86_64-pc-windows-msvc" then
            Assert.Contains("call void @buk.trap", text)
            Assert.Contains("call void @ExitProcess", text)
        else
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
            $"module Main; func Allocate(in storage: Allocator): i32 fails AllocError {{ var values = List[{scalar}].Create(1); return 42; }} export func Main(in storage: Allocator): i32 {{ return Allocate(in: storage) catch {{ _ => 0, }}; }}"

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
            $"module Main; interface Waiter {{ func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; }} func Pause(value: {scalar}, waiter: erased Waiter): {scalar} {{ let resumed = await waiter.Wait(); resumed; return value; }} export func Main(): i32 {{ return 42; }}"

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
                "module Main; struct Huge { First: [u8; 1500000000]; Second: [u8; 1500000000]; } export func Main(): i32 { return 42; }"

        match Abi.plan Helpers.target ready with
        | Error problem -> Assert.Contains("ABI008", problem)
        | Ok _ -> failwith "overflowing aggregate layout was admitted"

    [<Fact; Trait("Category", "LLVM")>]
    member _.``fixed array byte multiplication rejects before logical admission``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; struct Huge { Values: [i64; 268435456]; } export func Main(): i32 { return 42; }"

        match Abi.plan Helpers.target ready with
        | Error problem -> Assert.Contains("ABI008 fixed-array", problem)
        | Ok _ -> failwith "overflowing array stride multiplication was admitted"

    [<Theory; Trait("Category", "LLVM")>]
    [<InlineData(15, true)>]
    [<InlineData(16, false)>]
    member _.``layout request logical budget counts shared inline fields``(count: int, admitted: bool) =
        let definitions =
            [ for index in 1..count -> $"struct Group{index} {{ Values: [u8; 65536]; }}" ]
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
            [ yield "struct Wrapper0 { Value: List[i32]; }"
              for index in 1..256 do
                  yield $"struct Wrapper{index} {{ Value: Wrapper{index - 1}; }}" ]
            |> String.concat " "

        let ready =
            Helpers.codegenReadySource $"module Main; {wrappers} export func Main(): i32 {{ return 42; }}"

        match Abi.plan Helpers.target ready with
        | Error problem -> Assert.Contains("ABI024", problem)
        | Ok _ -> failwith "unbounded storage-owner nesting was admitted"

    [<Fact; Trait("Category", "LLVM"); Trait("Category", "Architecture")>]
    member _.``diamond cleanup emission is globally bounded``() =
        let wrappers =
            [ yield "struct Leaf { Value: List[i32]; }"
              for index in 1..15 do
                  yield $"struct Node{index} {{ Left: Node{index - 1}; Right: Node{index - 1}; }}" ]
            |> String.concat " "
            |> fun declarations -> declarations.Replace("Node0", "Leaf")

        let source =
            $"module Main; {wrappers} func Drop(take value: Shared[Node15]) {{ value.Release(); return; }} export func Main(): i32 {{ return 42; }}"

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

    // CALLABLE-ENV-DROP-001 (B1): a capture-free closure converted to an unmarked `func take`
    // carries a null cleanup word. Its storage reclaim is the guarded indirect cleanup call in
    // the raw IR; the null check folds in the optimized IR, which keeps no indirect call.
    [<Fact; Trait("Category", "LLVM"); Trait("Category", "Callable")>]
    member _.``a capture-free closure reclaim folds to no cleanup call``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; type Work = func take(): i32; export func Main(): i32 { let w: Work = || 41; return 42; }"

        let artifact =
            Service.buildWithOptimization "o2" (Path.Combine(root, "buk.toml")) (Path.Combine(root, "o2"))
            |> Helpers.get

        let raw = artifact.RawLlvmText.Value |> Helpers.get
        let optimized = artifact.LlvmText.Value |> Helpers.get
        Assert.Contains("reclaim_callable_has_cleanup", raw)
        Assert.Matches(@"call\s+void\s+%reclaim_callable_cleanup", raw)
        Assert.DoesNotContain("reclaim_callable", optimized)
        Assert.DoesNotMatch(@"call\s+void\s+%", optimized)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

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
                "module Main; @repr(C) struct Triple { First: i32; Second: i32; Third: i32; } @export(.C) export func MakeTriple(): Triple [noalloc, no_panic, no_trap] { return Triple { First: 5, Second: 7, Third: 10 }; } export func Main(): i32 { return 42; }"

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

    // The ABI plan owns parameter passing: a Look receiver that a result relation names
    // is an address, one that no relation names is a value, a relation-named handle is
    // a value, and a callable type lends a borrow-capable Look argument by address but
    // keeps a scalar by value.
    [<Fact; Trait("Category", "LLVM")>]
    member _.``ABI plan lends relation-named Look parameters by address``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; struct Buffer { Bytes: [u8; 8]; Start: usize; func Whole(self): Span[u8] { return self.Bytes.AsSpan(); } func Size(self): usize { return self.Start; } } type Project = func(Buffer): usize; type Scale = func(usize): usize; func Count(buffer: Buffer): usize { return buffer.Start; } func Twice(value: usize): usize { return value; } func Same(bytes: Span[u8]): Span[u8] { return bytes; } export func Main(): i32 { let buffer = Buffer { Bytes: [7; 8], Start: 2 }; let whole = Same(buffer.Whole()); let project: Project = Count; let scale: Scale = Twice; if whole.Count() + buffer.Size() + project(buffer) + scale(0) == 12 { return 42; } return 0; }"

        let unit = Abi.plan Helpers.target ready |> Helpers.get
        let mir = Pipeline.value unit.Mir

        let span typeId =
            mir.Types
            |> List.exists (fun definition ->
                definition.TypeId = typeId
                && (match definition.Kind with
                    | MirSpan _ -> true
                    | _ -> false))

        let receivers =
            mir.Functions |> List.filter (fun function' -> function'.HasReceiver)

        let whole = receivers |> List.find (fun function' -> span function'.ResultType)

        let size = receivers |> List.find (fun function' -> not (span function'.ResultType))

        Assert.Equal<MirParameterPassing list>([ PassByAddress ], unit.Abi.ParameterPassing[whole.FunctionId])
        Assert.Equal<MirParameterPassing list>([ PassByValue ], unit.Abi.ParameterPassing[size.FunctionId])

        // A relation-named Span handle stays by value: a copy lends the same storage.
        let same =
            mir.Functions
            |> List.find (fun function' ->
                not function'.HasReceiver
                && span function'.ResultType
                && function'.Parameters |> List.exists (fun parameter -> span parameter.Type))

        Assert.NotEmpty(RelationDescriptor.relations same.Relations)
        Assert.Equal<MirParameterPassing list>([ PassByValue ], unit.Abi.ParameterPassing[same.FunctionId])

        let callablePassing =
            unit.Abi.CallablePassing |> Map.toList |> List.map snd |> List.sort

        Assert.Equal<MirParameterPassing list list>([ [ PassByValue ]; [ PassByAddress ] ], callablePassing)
        Assert.True(Abi.verify unit)
        Backend.render unit |> Helpers.get |> ignore

        let forged =
            { unit with
                Abi =
                    { unit.Abi with
                        ParameterPassing = Map.add whole.FunctionId [ PassByValue ] unit.Abi.ParameterPassing } }

        Assert.False(Abi.verify forged)

        match Backend.render forged with
        | Error message -> Assert.StartsWith("LLVM001", message)
        | Ok _ -> failwith "a forged parameter passing plan reached LLVM emission"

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
            let linkerHash = plan.LinkerIdentity |> Option.get |> ContentHash.value

            Assert.True(LinkPlan.matchesToolchainIdentity (Abi.toolchainIdentity linkerHash) plan)
            Assert.False(LinkPlan.matchesToolchainIdentity (Abi.toolchainIdentity (String.replicate 64 "0")) plan)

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

            File.WriteAllBytes(linker, [| 2uy |])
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
              "-Wl,--no-whole-archive"
              // The float C ABI's libm goes last on Linux (FLOAT-001).
              "-lm" ],
            plan.Arguments |> List.skip 4
        )

        Assert.Empty plan.SdkLibraries
