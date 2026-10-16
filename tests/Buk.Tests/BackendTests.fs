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

        let expected =
            Backend.emitVerifiedInspectedObject
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                false
                planned
            |> Helpers.get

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

        let actual =
            Backend.emitVerifiedInspectedObject
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                false
                planned
            |> Helpers.get

        Assert.Equal(expected.Inspection.Value.RawLlvmText, actual.Inspection.Value.RawLlvmText)
        Assert.Equal(expected.Inspection.Value.LlvmText, actual.Inspection.Value.LlvmText)
        Assert.Equal(expected.CodegenIdentity, actual.CodegenIdentity)
        NativeSupport.assertObjects expected.Objects actual.Objects

        let repeated =
            finish ()
            |> Abi.planVerified Helpers.target
            |> Helpers.get
            |> Backend.emitVerifiedInspectedObject
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                false
            |> Helpers.get

        Assert.Equal(expected.Inspection.Value.RawLlvmText, repeated.Inspection.Value.RawLlvmText)
        Assert.Equal(expected.Inspection.Value.LlvmText, repeated.Inspection.Value.LlvmText)
        Assert.Equal(expected.CodegenIdentity, repeated.CodegenIdentity)
        NativeSupport.assertObjects expected.Objects repeated.Objects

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

        // A missing nested value or kind is rejected by the flow verifier's first check with
        // MIR006 (malformedValues), before any binding of the verification reads a kind:
        // the async and provenance facts once threw a NullReferenceException on it.
        let forgeReturned rebuild =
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
                                                        MirReturn(rebuild value)
                                                    | terminator -> terminator) }) }) }

        for name, forged in
            [ "null nested value",
              forgeReturned (fun value ->
                  { value with
                      Kind = MirTransfer(false, None, Unchecked.defaultof<MirValue>) })
              "null kind",
              forgeReturned (fun value ->
                  { value with
                      Kind = Unchecked.defaultof<MirValueKind> }) ] do
            match Pipeline.tryAdmitUnchecked builtins forged with
            | Error problem ->
                Assert.StartsWith(
                    "MIR006 malformed value: a missing value or a string constant without its payload",
                    problem
                )
            | Ok _ -> failwithf "a forged %s was admitted" name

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
            Abi.planVerifiedForLoaderProfile "none" profile Helpers.target observation ready
            |> Helpers.get

        let raw =
            Abi.planForLoaderProfile "none" profile Helpers.target observation ready
            |> Helpers.get

        Assert.Equal(raw, Abi.value verified)
        Assert.True(Abi.verify raw)

        Assert.Equal(
            Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None raw
            |> Helpers.get,
            Backend.renderVerified Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None false verified
            |> Helpers.get
        )

        let expected =
            Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None raw
            |> Helpers.get

        let actual =
            Backend.emitVerifiedInspectedObject
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                false
                verified
            |> Helpers.get

        Assert.Equal(expected.Inspection.Value.RawLlvmText, actual.Inspection.Value.RawLlvmText)
        Assert.Equal(expected.Inspection.Value.LlvmText, actual.Inspection.Value.LlvmText)
        NativeSupport.assertObjects expected.Objects actual.Objects
        Assert.Equal(expected.CodegenIdentity, actual.CodegenIdentity)
        let forged = { raw with ModuleName = "forged" }
        Assert.True(Abi.admit forged |> Option.isNone)

        Assert.Equal(
            Error $"LLVM001 unsupported target '{raw.Abi.Target.Triple}'",
            Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None forged
        )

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
            Backend.emitInspectedObjectWithAsyncAbiAnchors
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                required
                raw
            |> Helpers.get

        let actual =
            Backend.emitVerifiedInspectedObjectWithAsyncAbiAnchors
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                false
                required
                verified
            |> Helpers.get

        Assert.Equal(expected.Inspection.Value.RawLlvmText, actual.Inspection.Value.RawLlvmText)
        NativeSupport.assertObjects expected.Objects actual.Objects
        let provided = raw.Runtime.AsyncAbiSymbol

        let expectedLibrary =
            Backend.emitInspectedLibraryObjectWithAsyncAbiAnchors
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                Map.empty
                provided
                required
                raw
            |> Helpers.get

        let actualLibrary =
            Backend.emitVerifiedInspectedLibraryObjectWithAsyncAbiAnchors
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                false
                Map.empty
                provided
                required
                verified
            |> Helpers.get

        Assert.Equal(expectedLibrary.Inspection.Value.RawLlvmText, actualLibrary.Inspection.Value.RawLlvmText)
        NativeSupport.assertObjects expectedLibrary.Objects actualLibrary.Objects
        let mismatch = [ provided + "_wrong" ]

        let expectedMismatch =
            Backend.emitInspectedObjectWithAsyncAbiAnchors
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                mismatch
                raw

        let actualMismatch =
            Backend.emitVerifiedInspectedObjectWithAsyncAbiAnchors
                Buk.Base.WorkerBudget.shared
                1
                None
                System.Threading.CancellationToken.None
                false
                mismatch
                verified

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
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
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

        Assert.True(
            Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None unit
            |> Result.isOk
        )

        let forgedLayout =
            { layout with
                Fields = { layout.Fields.Head with Offset = 1 } :: layout.Fields.Tail }

        let forged =
            { unit with
                Layout =
                    { unit.Layout with
                        Types = [ forgedLayout ] } }

        Assert.True(
            Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None forged
            |> Result.isError
        )

        let captured = unit.Layout.CapturedCapabilities |> List.exactlyOne

        let forgedCaptured =
            { unit with
                Layout =
                    { unit.Layout with
                        CapturedCapabilities = [ { captured with Size = 8 } ] } }

        Assert.True(
            Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None forgedCaptured
            |> Result.isError
        )

    [<Fact; Trait("Category", "LLVM")>]
    member _.``LLVM verifies and emits object from CodegenReady``() =
        let unit = Abi.plan Helpers.target (Helpers.codegenReady 42) |> Helpers.get

        let artifact =
            Backend.emitObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None unit
            |> Helpers.get

        Assert.NotEmpty(NativeObjects.entries artifact.Objects)
        Assert.True(artifact.Inspection.IsNone)
        Assert.Equal(0, artifact.LlvmTextRenderCount)

        let inspected =
            Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None unit
            |> Helpers.get

        Assert.Equal(2 * (NativeObjects.entries inspected.Objects).Length + 2, inspected.LlvmTextRenderCount)
        NativeSupport.assertObjects artifact.Objects inspected.Objects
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
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let raw = artifact.RawLlvmText.Value |> Helpers.get
        Assert.Contains($"[{length} x i8]", raw)
        Assert.Contains($"[{length} x i32]", raw)

        if length = 0 then
            Assert.Contains("undef", raw)

        // RA1: more than 64 elements lower to memory, never to a whole-array constant value.
        // Equal bytes (any u8 item, a zero i32) are a memset; a 42 i32 is copied from one
        // private constant; at most 64 elements keep the aggregate value.
        if length > 64 then
            Assert.Contains("@llvm.memset", raw)

            Assert.False(
                Text.RegularExpressions.Regex.IsMatch(raw, $@"(store|insertvalue) [^\n]*\[{length} x "),
                "a large repeat was built or stored as an aggregate value"
            )

            if item = 0 then
                Assert.DoesNotContain("@llvm.memcpy", raw)
            else
                Assert.Contains($"private unnamed_addr constant [{length} x i32]", raw)
                Assert.Contains("@llvm.memcpy", raw)
        else
            Assert.DoesNotContain("@llvm.memset", raw)
            Assert.DoesNotContain("@llvm.memcpy", raw)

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
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains($"[{length} x " + "%buk_type_", (artifact.RawLlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "LLVM"); Trait("Category", "Native")>]
    member _.``captured allocator operations authenticate and dispatch through provider tables``() =
        let source =
            "module Main; func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[i32].Create(42); var values = try List[i32].Create(1); try values.Reserve(1); owner.Release(); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let unit =
            Abi.plan Helpers.target (Helpers.codegenReadySource source) |> Helpers.get

        let text =
            Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None unit
            |> Helpers.get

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
            $"module Main; func Allocate(in storage: Allocator): i32 fails AllocError {{ var values = try List[{scalar}].Create(1); return 42; }} export func Main(in storage: Allocator): i32 {{ return Allocate(in: storage) catch {{ _ => 0, }}; }}"

        let ready = Helpers.codegenReadySource source

        let allocationBytes target =
            let llvm =
                ready
                |> Abi.plan target
                |> Helpers.get
                |> Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None
                |> Helpers.get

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
            match Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None unit with
            | Error problem -> Assert.StartsWith("LLVM003 value cleanup emission exceeds", problem)
            | Ok _ -> failwith "exponential cleanup emission was admitted"

            let unrelated =
                Helpers.codegenReadySource "module Main; export func Main(): i32 { return 17; }"
                |> Abi.plan Helpers.target
                |> Helpers.get

            Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None unrelated
            |> Helpers.get
            |> ignore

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
            Service.buildInspectedWithOptimization "o2" (Path.Combine(root, "buk.toml")) (Path.Combine(root, "o2"))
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

        match Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None forged with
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
                    Buk.Base.WorkerBudget.shared
                    1
                    System.Threading.CancellationToken.None
                    { unit with
                        Abi =
                            { unit.Abi with
                                ProcessArguments = forgedStartup } }
            with
            | Error message -> Assert.StartsWith("LLVM001", message)
            | Ok _ -> failwith "forged startup ABI reached LLVM emission"

        match
            Backend.render
                Buk.Base.WorkerBudget.shared
                1
                System.Threading.CancellationToken.None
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

            match Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None candidate with
            | Error message -> Assert.StartsWith("LLVM001", message)
            | Ok _ -> failwith "forged cleanup dependency facts reached LLVM emission"

    [<Fact; Trait("Category", "LLVM")>]
    member _.``backend rejects mutated scalar and foreign physical plans``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @repr(C) struct Triple { First: i32; Second: i32; Third: i32; } @export(.C) export func MakeTriple(): Triple [noalloc, no_panic, no_trap] { return Triple { First: 5, Second: 7, Third: 10 }; } export func Main(): i32 { return 42; }"

        let unit = Abi.plan Helpers.target ready |> Helpers.get
        Assert.True(Abi.verify unit)

        Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None unit
        |> Helpers.get
        |> ignore

        let reject candidate =
            Assert.False(Abi.verify candidate)

            match Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None candidate with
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

        Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None unit
        |> Helpers.get
        |> ignore

        let forged =
            { unit with
                Abi =
                    { unit.Abi with
                        ParameterPassing = Map.add whole.FunctionId [ PassByValue ] unit.Abi.ParameterPassing } }

        Assert.False(Abi.verify forged)

        match Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None forged with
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

        Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None unit
        |> Helpers.get
        |> ignore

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

        match Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None forged with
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
                    ToolchainFileLease.identity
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
            Assert.True(LinkPlan.verify ToolchainFileLease.identity resolved plan |> Result.isOk)
            let linkerHash = plan.LinkerIdentity |> Option.get |> ContentHash.value

            Assert.True(LinkPlan.matchesToolchainIdentity (Abi.toolchainIdentity linkerHash) plan)
            Assert.False(LinkPlan.matchesToolchainIdentity (Abi.toolchainIdentity (String.replicate 64 "0")) plan)

            Assert.True(
                LinkPlan.verify ToolchainFileLease.identity resolved { plan with SdkLibraries = [] }
                |> Result.isError
            )

            let wrong =
                { occurrence with
                    Identity = Some(ContentHash.ofBytes [| 2uy |]) }

            Assert.True(
                LinkPlan.verify
                    ToolchainFileLease.identity
                    resolved
                    { plan with
                        SdkLibraries = [ wrong; occurrence; occurrence ] }
                |> Result.isError
            )

            File.WriteAllBytes(library, [| 3uy |])
            Assert.True(LinkPlan.verify ToolchainFileLease.identity resolved plan |> Result.isError)

            File.WriteAllBytes(linker, [| 2uy |])
            Assert.True(LinkPlan.verify ToolchainFileLease.identity resolved plan |> Result.isError)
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
                ToolchainFileLease.identity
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

    // RECURSIVE-STORAGE-001 evidence item 5 (RS4): one content-named COMDAT reclaim routine per
    // recursive cleanup component (stable: byte-identical IR across runs). A
    // linked list, a mutual forest and a generic tree at one argument are three components.
    [<Fact; Trait("Category", "LLVM"); Trait("Category", "Native")>]
    member _.``recursive reclaim routines are one per component with stable names``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; struct Node { Value: i32; Next: Option[Box[Node]]; } struct Forest { Trees: List[Tree]; } struct Tree { Label: i32; Sub: Option[Box[Forest]]; } union G[T] { Leaf(T), Branch(Box[G[T]]) } func Make(in storage: Allocator): i32 { let n = Node { Value: 1, Next: .None }; let f = Forest { Trees: List[Tree].Create(0) catch { _ => trap, } }; let g: G[i32] = .Leaf(1); return 42; } export func Main(in storage: Allocator): i32 { return Make(); }"

        Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let emit () =
            Service.emitLlvm (Path.Combine(root, "buk.toml")) |> Helpers.get

        let first = emit ()

        let routines =
            Text.RegularExpressions.Regex.Matches(
                first,
                @"define linkonce_odr void @(__buk_helper_[0-9a-f]{64})\(i32 %0, ptr %1\) comdat"
            )
            |> Seq.map _.Groups[1].Value
            |> Seq.toList

        Assert.Equal(3, routines.Length)
        Assert.Equal(3, routines |> List.distinct |> List.length)

        Assert.Equal(first, emit ())

    // RECURSIVE-STORAGE-001 evidence item 5 (c), as amended: the backend trusts no forged
    // recursive cleanup plan. The program's one recursive component (Node through Link) is
    // obligation-free; the Handle reaches no component. Blocking that component, moving its
    // owner to another component, dropping the obligation types or dropping the MustDrop
    // payload types all fail admission (LLVM001) before emission, because admission replans
    // and compares. So no admitted plan reaches the recursive cut's LLVM003 backstop; it is
    // reachable only through a binder route that is missing (spec section 2).
    [<Fact; Trait("Category", "LLVM")>]
    member _.``forged recursive cleanup plans fail admission before emission``() =
        let source =
            "module Main; @must_drop struct Handle { Id: i32; @cleanup func Close(take self) { return; } } union Link[T] { End, More(Box[T]) } struct Node { Value: i32; Next: Link[Node]; } struct Holder { H: Handle; } func Hold(take h: Holder) { match h { Holder { H: handle } => handle.Close(), }; } export func Main(in storage: Allocator): i32 { let n = Node { Value: 1, Next: Link[Node].End }; Hold(Holder { H: Handle { Id: 1 } }); return 42; }"

        let unit =
            Helpers.codegenReadySource source |> Abi.plan Helpers.target |> Helpers.get

        Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None unit
        |> Helpers.get
        |> ignore

        let cleanup = unit.Layout.Cleanup
        let recursive = cleanup.Recursive
        Assert.NotEmpty recursive.Components

        let flip =
            recursive.Components
            |> List.map (fun component' ->
                { component' with
                    Blocked = not component'.Blocked })

        let reject (forged: CleanupDependencyPlan) =
            let candidate =
                { unit with
                    Layout = { unit.Layout with Cleanup = forged } }

            Assert.True(Abi.admit candidate |> Option.isNone)

            match Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None candidate with
            | Error message -> Assert.StartsWith("LLVM001", message)
            | Ok _ -> failwith "a forged recursive cleanup plan reached LLVM emission"

        reject
            { cleanup with
                Recursive = { recursive with Components = flip } }

        reject
            { cleanup with
                Recursive =
                    { recursive with
                        OwnerComponent = recursive.OwnerComponent |> Map.map (fun _ id -> id + 1) } }

        reject
            { cleanup with
                Recursive =
                    { recursive with
                        ObligationTypes = Set.empty } }

        reject
            { cleanup with
                MustDropTypes = Set.empty }

    // RECURSIVE-STORAGE-001 evidence item 5 (b) and (d): the cleanup plan over forged MIR,
    // which no admitted program can produce (the MIR value-cycle verifier and SEM044 come
    // first). (b) A cycle of plain structs is "LLVM003 inline recursive cleanup graph", while
    // the same cycle through a Box is one recursive component whose owner is the Box. (d)
    // Depth admission weighs a recursive component by its longest inline path once its
    // owners' payload edges are removed, not by its member count: a component whose longest
    // path is 12 types (Node, ten inline links, the Box) among 18 members admits a chain of
    // 500 plain wrappers above it (512) and refuses 501.
    [<Fact; Trait("Category", "LLVM")>]
    member _.``the cleanup plan refuses inline cycles and weighs recursive components by their inline path``() =
        let mir =
            Helpers.codegenReadySource "module Main; export func Main(): i32 { return 42; }"
            |> Pipeline.value

        let definition id name kind (fields: TypeId list) : MirTypeDefinition =
            { TypeId = TypeId.create id
              Name = name
              Kind = kind
              Representation = None
              Sealed = false
              InlineOpaque = false
              ModuleOwned = false
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              EmptyCaseUpdateEligible = false
              Fields =
                fields
                |> List.mapi (fun index target ->
                    ({ FieldId = FieldId.create (id * 100 + index)
                       Name = $"F{index}"
                       Type = target }
                    : MirFieldDefinition))
              Cases = []
              FiniteScalar = None }

        let plan types =
            LayoutPlanning.cleanupPlan { mir with Types = mir.Types @ types }

        let structs (first: int) count next =
            [ for index in 0 .. count - 1 ->
                  let target =
                      if index = count - 1 then
                          next
                      else
                          TypeId.create (first + index + 1)

                  definition (first + index) $"S{first + index}" MirStruct [ target ] ]

        // (b) A -> B -> A inline: no owner breaks the cycle.
        match plan (structs 900000 2 (TypeId.create 900000)) with
        | Error message -> Assert.Equal("LLVM003 inline recursive cleanup graph", message)
        | Ok _ -> failwith "an inline-only cleanup cycle was planned"

        // The same pair through a Box: one unblocked component, cut at the Box.
        let boxed = TypeId.create 900102

        match
            plan (
                structs 900100 2 boxed
                @ [ definition 900102 "Box" (MirBox(TypeId.create 900100)) [] ]
            )
        with
        | Ok cleanup ->
            let component' =
                cleanup.Recursive.Components
                |> List.find (fun candidate -> List.contains boxed candidate.Members)

            Assert.Equal<TypeId list>([ boxed ], component'.Owners)
            Assert.False component'.Blocked
        | Error message -> failwith message

        // (d) Node -> I1..I10 -> Box[Node] (longest inline path 12) and Node -> J1..J5 ->
        // Box[Node] (7): 18 members. Wrappers W1..Wm each hold the previous one, W1 the Node.
        let node = 910000

        let cycle =
            [ definition node "Node" MirStruct [ TypeId.create 910001; TypeId.create 910101 ] ]
            @ structs 910001 10 (TypeId.create 910011)
            @ [ definition 910011 "BoxA" (MirBox(TypeId.create node)) [] ]
            @ structs 910101 5 (TypeId.create 910106)
            @ [ definition 910106 "BoxB" (MirBox(TypeId.create node)) [] ]

        let wrappers count =
            [ for index in 1..count ->
                  let held = if index = 1 then node else 920000 + index - 1
                  definition (920000 + index) $"W{index}" MirStruct [ TypeId.create held ] ]

        match plan (cycle @ wrappers 500) with
        | Ok cleanup ->
            let recursive =
                cleanup.Recursive.Components
                |> List.find (fun candidate -> List.contains (TypeId.create node) candidate.Members)

            Assert.Equal(18, recursive.Members.Length)
        | Error message -> failwith $"a cleanup depth of 512 was refused: {message}"

        match plan (cycle @ wrappers 501) with
        | Error message -> Assert.Equal("LLVM003 value cleanup nesting exceeds the admitted backend depth", message)
        | Ok _ -> failwith "a cleanup depth of 513 was admitted"

    // RECURSIVE-STORAGE-001 AST-scale acceptance (Step 5): six mutually recursive unions and
    // structs with derived Eq form one component. The program builds in well under 120 s with
    // exactly one reclaim routine, runs, and its check stays within twice the MIR work recorded
    // when the slice landed (165,465), so the Step 5 walkers do not blow up on a dense component.
    [<Fact; Trait("Category", "Native")>]
    member _.``an AST-scale recursive component builds with one routine and bounded MIR work``() =
        let root =
            Helpers.tempKernelSourcePackage
                """module Main;
import Std.Kernel.{Eq};

@derive(Eq) union Expr { Name(u32), Call(Box[Expr], List[Expr]), Lambda(List[Pattern], Box[Block]), Typed(Box[Expr], Box[Type]) }
@derive(Eq) union Stmt { Let(Pattern, Expr), Do(Expr), Nested(Block) }
@derive(Eq) union Decl { Func(u32, List[Pattern], Type, Block), Alias(u32, Type) }
@derive(Eq) union Type { Named(u32), Apply(Box[Type], List[Type]), Fn(List[Type], Box[Type]), Typeof(Box[Expr]) }
@derive(Eq) union Pattern { Bind(u32), Tuple(List[Pattern]), Annot(Box[Pattern], Box[Type]), Guard(Box[Expr]) }
@derive(Eq) struct Block { Stmts: List[Stmt]; Decls: List[Decl]; Result: Box[Expr]; }

func BoxExpr(take value: Expr, in storage: Allocator): Box[Expr]
{
    return Box[Expr].Create(take value) catch { _ => panic, };
}

func BoxType(take value: Type, in storage: Allocator): Box[Type]
{
    return Box[Type].Create(take value) catch { _ => panic, };
}

func Leaf(id: u32, in storage: Allocator): Block
{
    let stmts = List[Stmt].Create(0) catch { _ => panic, };
    let decls = List[Decl].Create(0) catch { _ => panic, };
    let result = BoxExpr(Expr.Name(id));
    return Block { Stmts: take stmts, Decls: take decls, Result: take result };
}

func Arguments(seed: u32, in storage: Allocator): List[Expr]
{
    var args = List[Expr].Create(2) catch { _ => panic, };
    args.AddReserved(Expr.Name(seed));
    let inner = BoxExpr(Expr.Name(3));
    let typed = BoxType(Type.Typeof(take inner));
    let operand = BoxExpr(Expr.Name(2));
    args.AddReserved(Expr.Typed(take operand, take typed));
    return args;
}

func Parameters(in storage: Allocator): List[Pattern]
{
    var parameters = List[Pattern].Create(2) catch { _ => panic, };
    parameters.AddReserved(Pattern.Bind(4));
    let guard = BoxExpr(Expr.Name(5));
    let annotated = Box[Pattern].Create(Pattern.Guard(take guard)) catch { _ => panic, };
    let annotation = BoxType(Type.Named(6));
    parameters.AddReserved(Pattern.Annot(take annotated, take annotation));
    return parameters;
}

func FnType(in storage: Allocator): Type
{
    var arguments = List[Type].Create(1) catch { _ => panic, };
    arguments.AddReserved(Type.Named(7));
    let head = BoxType(Type.Named(8));
    let applied = List[Type].Create(0) catch { _ => panic, };
    let result = BoxType(Type.Apply(take head, take applied));
    return Type.Fn(take arguments, take result);
}

func Sample(seed: u32, in storage: Allocator): Block
{
    let args = Arguments(seed);
    let callee = BoxExpr(Expr.Name(1));
    let call = Expr.Call(take callee, take args);

    var stmts = List[Stmt].Create(3) catch { _ => panic, };
    stmts.AddReserved(Stmt.Let(Pattern.Bind(9), take call));
    stmts.AddReserved(Stmt.Do(Expr.Name(10)));
    let nested = Leaf(11);
    stmts.AddReserved(Stmt.Nested(take nested));

    var decls = List[Decl].Create(2) catch { _ => panic, };
    let fnType = FnType();
    decls.AddReserved(Decl.Alias(12, take fnType));
    let parameters = Parameters();
    let funcBody = Leaf(15);
    decls.AddReserved(Decl.Func(13, take parameters, Type.Named(14), take funcBody));

    var lambdaParameters = List[Pattern].Create(1) catch { _ => panic, };
    let empty = List[Pattern].Create(0) catch { _ => panic, };
    lambdaParameters.AddReserved(Pattern.Tuple(take empty));
    let body = Box[Block].Create(Leaf(16)) catch { _ => panic, };
    let result = BoxExpr(Expr.Lambda(take lambdaParameters, take body));
    return Block { Stmts: take stmts, Decls: take decls, Result: take result };
}

export func Main(in storage: Allocator): i32
{
    let first = Sample(1);
    let second = Sample(1);
    let third = Sample(2);
    if first != second { return 1; }
    if first == third { return 2; }
    if not (third == third) { return 3; }
    return 42;
}"""

        let manifest = Path.Combine(root, "buk.toml")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let watch = Diagnostics.Stopwatch.StartNew()
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        watch.Stop()
        Assert.True(watch.Elapsed.TotalSeconds < 120.0, $"AST build took {watch.Elapsed.TotalSeconds} s")
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let llvm = Service.emitLlvm manifest |> Helpers.get

        Assert.Single(
            Text.RegularExpressions.Regex.Matches(
                llvm,
                @"define linkonce_odr void @__buk_helper_[0-9a-f]{64}\(i32 %0, ptr %1\) comdat"
            )
        )
        |> ignore

        let sample = Path.Combine(root, "requests.json")
        Service.measureSessionRequests manifest sample |> Helpers.get |> ignore
        use document = Text.Json.JsonDocument.Parse(File.ReadAllText sample)

        let mirWork =
            document.RootElement.GetProperty("sessionOperations").EnumerateArray()
            |> Seq.filter (fun operation -> operation.GetProperty("label").GetString() = "cold-check")
            |> Seq.collect (fun operation -> operation.GetProperty("requestWork").EnumerateArray())
            |> Seq.filter (fun counter -> counter.GetProperty("name").GetString() = "mir-work")
            |> Seq.map (fun counter -> counter.GetProperty("value").GetInt64())
            |> Seq.exactlyOne

        Assert.True(mirWork > 0L && mirWork <= 2L * 165465L, $"AST check MIR work {mirWork}")
